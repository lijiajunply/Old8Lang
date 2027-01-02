using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;
using Old8Lang.LangParser;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

/// <summary>
/// 三层函数入口：强类型核心承载函数体；定位适配层先求值全部实参再按序校验；
/// 通用入口绑定 <c>IlCallArguments</c> 后转发，供函数值、命名参数、展开与模块导出使用。
/// </summary>
public sealed partial class CSharpTranspiler
{
    private readonly Dictionary<FunctionDecl, FunctionSignature> _signatures = new(ReferenceEqualityComparer.Instance);

    private readonly Dictionary<ClassMethodDecl, FunctionDecl> _staticMethodFunctions =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>当前核心层函数的原生返回类型；不在核心层或返回动态值时为 Object。</summary>
    private StaticType _coreReturn = StaticType.Object;

    private bool _returnProven = true;

    /// <summary>正在试生成的签名；试生成的文本会丢弃，不登记适配层。</summary>
    private FunctionSignature? _trialSignature;

    private sealed record CoreFunction(FunctionSignature Signature, IReadOnlyList<LocalSlot?> Slots);

    private void PlanFunctionSignatures()
    {
        if (!_typedLowering) return;
        var candidates = new List<(FunctionDecl Decl, FunctionSignature Signature, Action<Action> InContext)>();
        foreach (var group in _topLevelFunctions.Values.Where(static group => group.Count == 1))
        {
            var decl = group[0];
            if (TryCreateSignature(decl, CSharpIdentifierEscaper.Escape($"{_modulePrefix}__fnT_{decl.Name}")) is { } signature)
                candidates.Add((decl, signature, InTopLevelFunctionContext));
        }

        foreach (var (owner, method) in StaticMethodCandidates())
        {
            var decl = StaticMethodFunction(method);
            var coreName = method.CSharpMethodName.Replace("__static_", "__staticT_", StringComparison.Ordinal);
            if (TryCreateSignature(decl, coreName) is { } signature)
                candidates.Add((decl, signature, body => InStaticMethodContext(owner, method, body)));
        }

        PlanMethodGroups(candidates);

        // 先假定全部注解返回类型成立，再反复试生成，把证明不了的降为动态值；只降不升，必然终止。
        bool changed;
        do
        {
            changed = false;
            foreach (var (decl, signature, inContext) in candidates)
            {
                if (!signature.ReturnType.IsNative || signature.IsRejected) continue;
                if (TryProveReturn(decl, signature, inContext)) continue;
                signature.ReturnType = StaticType.Object;
                changed = true;
            }
        } while (changed);
    }

    private IEnumerable<(ClassDecl Owner, ClassMethodDecl Method)> StaticMethodCandidates() =>
        from owner in _classOrder
        where (owner.IsClass || owner.IsMixin) && !owner.IsExternal && !owner.IsUnion &&
              owner.Node.Syntax.GenericParameters is not { Count: > 0 }
        from method in owner.OwnMethods
        where method.IsStatic && owner.OwnMethods.Count(other => other.IsStatic && other.Name == method.Name) == 1
        select (owner, method);

    private void InTopLevelFunctionContext(Action body)
    {
        ResetScopes();
        _functionDepth = 0;
        body();
        ResetScopes();
    }

    private FunctionDecl StaticMethodFunction(ClassMethodDecl method)
    {
        if (_staticMethodFunctions.TryGetValue(method, out var existing)) return existing;
        var decl = new FunctionDecl(
            method.Name,
            method.CSharpMethodName,
            method.Syntax.Parameters,
            method.Syntax.Body,
            method.IsAsync || method.Syntax.IsAsync,
            false,
            false,
            method.Position,
            method.Syntax.GenericParameters?.Select(static parameter => parameter.Name).ToArray(),
            method.Syntax.Decorators,
            method.Syntax.ContractClauses,
            method.Syntax.GenericParameters,
            method.Syntax.Id?.AssumptionType);
        _staticMethodFunctions[method] = decl;
        return decl;
    }

    /// <summary>为符合条件的函数建立核心签名；不符合时返回 null，沿用通用形态。</summary>
    private FunctionSignature? TryCreateSignature(FunctionDecl decl, string coreName, bool isLocal = false)
    {
        if (decl.IsAsync || decl.IsLambda || decl.GenericParameters is { Count: > 0 } ||
            decl.Decorators is { Count: > 0 } || decl.ContractClauses is { Count: > 0 } ||
            ContainsYield(decl.Body) || HasFinallyControl(decl.Body))
        {
            return null;
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        var parameters = new List<CoreParameter>(decl.Parameters.Count);
        foreach (var parameter in decl.Parameters)
        {
            if (parameter.IsParams) return null;
            if (parameter.IdName == "_")
            {
                parameters.Add(new CoreParameter(StaticType.Object, NeedsValidation: false));
                continue;
            }

            if (!names.Add(parameter.IdName)) return null;
            var annotation = NormalizeAnnotation(parameter.AssumptionType);
            var scalar = TryScalarClrType(annotation);
            var type = _deletedNames.Contains(parameter.IdName) ? StaticType.Object : NativeAnnotationType(annotation);
            // 被 lock() 锁定的类形参保持动态槽位；其余类形参写入仍须通过注解校验。
            if (type.Kind == StaticKind.Class && _lockedNames.Contains(parameter.IdName))
                type = StaticType.Object;
            // 别名遮蔽了标量注解名时，槽位类型与校验规则不一致，整个函数保持通用形态。
            if (scalar is not null && !IsPlainScalarAnnotation(annotation)) return null;
            parameters.Add(new CoreParameter(type,
                annotation is not (null or "any" or "object" or "function" or "void" or "null")));
        }

        var returnType = NativeAnnotationType(decl.ReturnAnnotation);
        var signature = new FunctionSignature(coreName, parameters, returnType)
        {
            IsSettled = !isLocal || !returnType.IsNative,
            ScopeDepth = _scopes.Count
        };
        _signatures[decl] = signature;
        return signature;
    }

    private void RegisterLocalSignature(FunctionDecl decl)
    {
        // 这些语境会改变 return 的含义，局部函数保持通用形态。
        if (!_typedLowering || _inGenerator || _inFinally || _pendingFinallySignal is not null) return;
        TryCreateSignature(decl, decl.CSharpName + "_T", isLocal: true);
    }

    private FunctionSignature? GetSignature(FunctionDecl decl)
    {
        if (!_signatures.TryGetValue(decl, out var signature) || signature.IsRejected) return null;
        if (signature.IsSettled || signature.IsSettling) return signature;
        signature.IsSettling = true;
        var proven = TryProveReturn(decl, signature, body => InDeclarationScope(signature.ScopeDepth, body));
        signature.IsSettling = false;
        signature.IsSettled = true;
        if (!proven) signature.ReturnType = StaticType.Object;
        return signature.IsRejected ? null : signature;
    }

    /// <summary>试生成一次函数体，判断每条 return 能否证明为原生返回类型。生成的文本与状态变化都丢弃。</summary>
    private bool TryProveReturn(FunctionDecl decl, FunctionSignature signature, Action<Action> inContext)
    {
        var saved = (_localCounter, _needsMark, _statementPosition, _functionUsesRuntime, _straightLineTopLevel,
            _definiteTopLevel, _inFinally, _finallyExceptionGuard, _pendingFinallySignal, _finallyDoneLabel,
            _inGenerator, _inAsyncFunction, _deferStackName, _functionDepth, _currentFunctionScopeBaseDepth, _trialSignature);
        var assigned = _topLevelAssignedInEmit.ToArray();
        var leaves = _loweredLeaves.ToArray();
        _definiteTopLevel = [];
        (_straightLineTopLevel, _inFinally, _inGenerator, _inAsyncFunction) = (false, false, false, false);
        (_finallyExceptionGuard, _pendingFinallySignal, _finallyDoneLabel, _deferStackName) = (null, null, null, null);
        _trialSignature = signature;
        try
        {
            inContext(() => EmitCoreFunction(new CSharpSourceWriter(), decl, signature));
            return signature.ReturnProven;
        }
        catch (Exception exception) when (exception is Old8Lang.Error.Old8Exception or InvalidOperationException)
        {
            // 编译期错误由正式生成按原有顺序报告。
            signature.IsRejected = true;
            return false;
        }
        finally
        {
            (_localCounter, _needsMark, _statementPosition, _functionUsesRuntime, _straightLineTopLevel,
                _definiteTopLevel, _inFinally, _finallyExceptionGuard, _pendingFinallySignal, _finallyDoneLabel,
                _inGenerator, _inAsyncFunction, _deferStackName, _functionDepth, _currentFunctionScopeBaseDepth, _trialSignature) = saved;
            _topLevelAssignedInEmit.Clear();
            _topLevelAssignedInEmit.UnionWith(assigned);
            _loweredLeaves.Clear();
            foreach (var (expression, lowered) in leaves) _loweredLeaves[expression] = lowered;
        }
    }

    /// <summary>暂时移除声明处之后进入的内层作用域，避免试生成时误用内层同名变量。</summary>
    private void InDeclarationScope(int depth, Action body)
    {
        var scopes = PopTo(_scopes, depth);
        var functions = PopTo(_functionScopes, depth);
        var pending = PopTo(_pendingFunctions, depth);
        var lambdas = PopTo(_directLambdaScopes, depth);
        var pendingLambdas = PopTo(_pendingDirectLambdas, depth);
        try
        {
            body();
        }
        finally
        {
            PushBack(_scopes, depth, scopes);
            PushBack(_functionScopes, depth, functions);
            PushBack(_pendingFunctions, depth, pending);
            PushBack(_directLambdaScopes, depth, lambdas);
            PushBack(_pendingDirectLambdas, depth, pendingLambdas);
        }
    }

    private static List<T> PopTo<T>(Stack<T> stack, int depth)
    {
        var removed = new List<T>();
        while (stack.Count > depth) removed.Add(stack.Pop());
        return removed;
    }

    private static void PushBack<T>(Stack<T> stack, int depth, List<T> removed)
    {
        while (stack.Count > depth) stack.Pop();
        for (var index = removed.Count - 1; index >= 0; index--) stack.Push(removed[index]);
    }

    private void EmitCoreFunction(CSharpSourceWriter writer, FunctionDecl decl, FunctionSignature signature,
        string? modifier = null, string? name = null)
    {
        var slots = new List<LocalSlot?>(decl.Parameters.Count);
        var texts = new List<string>(decl.Parameters.Count);
        PushScope();
        for (var index = 0; index < decl.Parameters.Count; index++)
        {
            var parameter = decl.Parameters[index];
            if (parameter.IdName == "_")
            {
                slots.Add(null);
                texts.Add($"object? __discard_{_localCounter++}");
                continue;
            }

            var slot = DeclareLocal(null, parameter.IdName, parameter.AssumptionType);
            if (NormalizeAnnotation(parameter.AssumptionType) is { } annotation)
                slot = slot with { AnnotationName = null, AnnotationText = annotation };
            slot = slot with { ClassType = signature.Parameters[index].Type.ClassName };
            slots.Add(slot);
            texts.Add($"{signature.Parameters[index].Type.ClrText} {slot.CSharpName}");
        }

        PopScope();
        writer.WriteLine();
        writer.WriteLine($"{modifier ?? Visibility(decl)}{signature.ReturnType.ClrText} " +
                         $"{name ?? signature.CoreName}({string.Join(", ", texts)})");
        writer.WriteLine("{");
        writer.Indent();
        WriteProfilingEnter(writer, _currentClassName is null || decl.IsLocal
            ? decl.Name
            : _currentClassName + "." + decl.Name);
        var previousAsync = _inAsyncFunction;
        _inAsyncFunction = false;
        try
        {
            EmitFunctionBody(writer, decl, core: new CoreFunction(signature, slots));
        }
        finally
        {
            _inAsyncFunction = previousAsync;
        }

        WriteProfilingExit(writer);
        writer.Dedent();
        writer.WriteLine("}");
    }

    private void BindCoreParameters(CSharpSourceWriter writer, FunctionDecl decl, CoreFunction core)
    {
        for (var index = 0; index < decl.Parameters.Count; index++)
        {
            if (core.Slots[index] is not { } slot) continue;
            _scopes.Peek()[decl.Parameters[index].IdName] = slot;
            if (slot.HasDeletion) writer.WriteLine($"bool {slot.AliveName} = true;");
        }
    }

    /// <summary>通用入口：绑定与校验规则不变，完成后转入核心层。</summary>
    private void EmitGenericForwarder(CSharpSourceWriter writer, FunctionDecl decl, FunctionSignature signature,
        string? modifier = null, string? target = null)
    {
        writer.WriteLine();
        writer.WriteLine($"{modifier ?? Visibility(decl)}object? {decl.CSharpName}(" +
                         "global::Old8Lang.Runtime.IlSupport.IlCallArguments __call)");
        writer.WriteLine("{");
        writer.Indent();
        var outerPosition = _statementPosition;
        if (decl.Position.Line > 0) _statementPosition = decl.Position;
        PushScope();
        _functionDepth++;
        try
        {
            EmitParameterBindings(writer, decl);
            var arguments = decl.Parameters.Select((parameter, index) => parameter.IdName == "_"
                ? "null"
                : signature.Parameters[index].Type.Kind == StaticKind.Class
                    ? ConvertNative(FindLocal(parameter.IdName)!.CSharpName, signature.Parameters[index].Type)
                    : FindLocal(parameter.IdName)!.CSharpName).ToArray();
            EmitPendingFunctions(writer);
            writer.WriteLine($"return {target ?? signature.CoreName}({string.Join(", ", arguments)});");
        }
        finally
        {
            _functionDepth--;
            PopScope();
            _statementPosition = outerPosition;
        }

        writer.Dedent();
        writer.WriteLine("}");
    }

    private string Visibility(FunctionDecl decl) => decl.IsLocal ? string.Empty : ModuleMemberVisibility + " ";

    /// <summary>函数体（不含嵌套函数）是否给该名称赋值。</summary>
    private bool IsAssignedIn(Old8Lang.AST.Statement.BlockStatement body, string name)
    {
        var names = new Dictionary<string, string?>(StringComparer.Ordinal);
        CollectHoistedNames(body, names);
        return names.ContainsKey(name);
    }

    private void WriteModuleAdapters(CSharpSourceWriter writer)
    {
        WriteMemberAdapters(writer);
        WriteTopLevelLambdas(writer);
        WriteCallableInfos(writer);
        foreach (var (decl, signature) in _signatures)
        {
            if (!decl.IsLocal) WriteAdapters(writer, decl, signature);
        }
    }

    private void WriteLocalAdapters(CSharpSourceWriter writer)
    {
        if (!_typedLowering || _functionScopes.Count == 0) return;
        foreach (var decl in _functionScopes.Peek().Values)
        {
            if (_signatures.TryGetValue(decl, out var signature)) WriteAdapters(writer, decl, signature);
        }
    }

    private void WriteAdapters(CSharpSourceWriter writer, FunctionDecl decl, FunctionSignature signature)
    {
        foreach (var shape in signature.TakePendingShapes())
        {
            var (parameters, arguments) = AdapterParameters(decl, signature, shape);
            writer.WriteLine($"{Visibility(decl)}{signature.ReturnType.ClrText} " +
                             $"{signature.AdapterName(shape)}({string.Join(", ", parameters)}) => " +
                             $"{signature.CoreName}({string.Join(", ", arguments)});");
        }
    }

    private (List<string> Parameters, List<string> Arguments) AdapterParameters(FunctionDecl decl,
        FunctionSignature signature, string shape)
    {
        var parameters = new List<string>(shape.Length);
        var arguments = new List<string>(shape.Length);
        for (var index = 0; index < shape.Length; index++)
        {
            var name = "__a" + index;
            var type = signature.Parameters[index].Type;
            parameters.Add($"{(shape[index] == 't' ? type.ClrText : "object?")} {name}");
            arguments.Add(shape[index] == 'o' ? ValidatedArgument(decl, index, name, type) : name);
        }

        return (parameters, arguments);
    }

    private string ValidatedArgument(FunctionDecl decl, int index, string value, StaticType type)
    {
        var parameter = decl.Parameters[index];
        var validated = $"{DynamicOps}.ValidateParameterType({value}, " +
                        $"{CSharpLiteralEncoder.String(RuntimeAnnotation(parameter.AssumptionType))}, " +
                        $"{CSharpLiteralEncoder.String(parameter.IdName)}, {CSharpLiteralEncoder.String(decl.Name)}, " +
                        $"global::Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.CurrentPosition ?? " +
                        $"{PositionExpression(decl.Position)})";
        return type.IsNative ? ConvertNative(validated, type) : validated;
    }

    private bool TryLowerCoreCall(FunctionDecl decl, string prefix, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments, out Lowered lowered)
    {
        lowered = default;
        if (!HasDirectShape(decl, arguments, namedArguments) || GetSignature(decl) is not { } signature) return false;
        var values = LowerArguments(signature, arguments, out var key);
        var target = signature.CoreName;
        if (key.Contains('o'))
        {
            target = signature.AdapterName(key);
            if (_trialSignature is null) signature.RequestAdapter(key);
        }

        // 互相调用的局部函数尚未定型时按动态值处理，只会更保守。
        var returnType = signature.IsSettling && !ReferenceEquals(signature, _trialSignature)
            ? StaticType.Object
            : signature.ReturnType;
        lowered = new Lowered($"{prefix}{target}({JoinCodes(values)})", returnType);
        return true;
    }

    private static bool HasDirectShape(FunctionDecl decl, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments) =>
        namedArguments.Count == 0 && arguments.Count == decl.Parameters.Count &&
        !arguments.Any(static argument => argument is SpreadElementExpression);

    private List<Lowered> LowerArguments(FunctionSignature signature, IReadOnlyList<LangExpression> arguments,
        out string shape)
    {
        var kinds = new StringBuilder(arguments.Count);
        var values = new List<Lowered>(arguments.Count);
        for (var index = 0; index < arguments.Count; index++)
        {
            var parameter = signature.Parameters[index];
            var value = Lower(arguments[index], default);
            if (parameter.Type.IsNative && TryCoerce(value, parameter.Type, out var code))
            {
                kinds.Append('t');
                values.Add(value with { Code = code });
                continue;
            }

            kinds.Append(parameter.NeedsValidation ? 'o' : 'a');
            values.Add(value);
        }

        shape = kinds.ToString();
        return values;
    }

    /// <summary>放弃直接调用时保留已降级的实参，供通用路径取用，避免重复发射。</summary>
    private void KeepLowered(IReadOnlyList<LangExpression> arguments, IReadOnlyList<Lowered> values)
    {
        for (var index = 0; index < arguments.Count; index++) _loweredLeaves[arguments[index]] = values[index];
    }

    /// <summary>按与 <c>EmitGlobalCall</c> 相同的名称优先级解析具名函数、当前类的方法和类构造。</summary>
    private bool TryLowerNamedFunctionCall(string name, IReadOnlyList<LangExpression> arguments,
        IReadOnlyList<NamedArgument> namedArguments, SourcePosition position, out Lowered lowered)
    {
        lowered = default;
        if (FindLocal(name) is not null || _plan.TopLevel.ContainsKey(name)) return false;
        var functions = FindFunctions(name);
        if (functions is [{ IsLocal: true } local])
            return TryLowerCoreCall(local, string.Empty, arguments, namedArguments, out lowered);
        if (_currentClassName is not null && _classes.TryGetValue(_currentClassName, out var currentClass) &&
            TryFindMember(currentClass, name, out _, out var method, out _))
        {
            if (method is { IsStatic: true })
                return TryLowerStaticMethodCall(currentClass, name, method, arguments, namedArguments, out lowered);
            return method is not null && CurrentLayout is { } layout && name != "init" &&
                   FindMethodMember(layout, name) is { } member &&
                   TryLowerMemberCall(new Lowered("this", layout.Type), member, member.VirtualName ?? member.ImplName,
                       arguments, namedArguments, position, out lowered);
        }

        if (functions.Count == 0) return TryLowerConstructor(name, arguments, namedArguments, out lowered);
        return functions is [var function] &&
               TryLowerCoreCall(function, _globalPrefix, arguments, namedArguments, out lowered);
    }

    private bool TryLowerStaticMethodCall(ClassDecl owner, string name, ClassMethodDecl method,
        IReadOnlyList<LangExpression> arguments, IReadOnlyList<NamedArgument> namedArguments, out Lowered lowered)
    {
        lowered = default;
        if (CollectClassMethods(owner, name, true).Count != 1 ||
            !_staticMethodFunctions.TryGetValue(method, out var decl) ||
            !TryLowerCoreCall(decl, _globalPrefix, arguments, namedArguments, out lowered))
        {
            return false;
        }

        // 返回动态值的方法可能返回任务，仍须登记到结构化并发作用域。
        if (lowered.Type.IsObject)
            lowered = lowered with
            {
                Code = "global::Old8Lang.Runtime.IlSupport.IlStructuredConcurrency.RegisterTaskResult(" +
                       $"{lowered.Code})"
            };
        return true;
    }

    /// <summary>形如 <c>Counter.make(3)</c> 的本模块静态方法调用；其他点访问交给通用成员发射。</summary>
    private bool TryLowerQualifiedStaticCall(Operation operation, out Lowered lowered)
    {
        lowered = default;
        if (operation is not { Opera: LangTokenType.Dot, Left: LangId classId } || operation.Right is null or LangId)
            return false;
        var className = classId.IdName;
        if (FindLocal(className) is not null || _plan.TopLevel.ContainsKey(className) ||
            _imports.ModuleAliases.ContainsKey(className) || _imports.StandardAliases.ContainsKey(className) ||
            _imports.Classes.ContainsKey(className) || _enums.ContainsKey(className) ||
            className is "Assert" or "Thread" or "TestRunner" or "Mock" or "DateTime" or "TimeSpan" or "Task" or "Bytes"
                or "TaskScheduler" ||
            Old8Lang.Error.Enhanced.LangErrorStaticApi.IsStaticOwner(className) ||
            !_classes.TryGetValue(className, out var owner) || !owner.IsClass || owner.IsExternal || owner.IsUnion ||
            owner.Node.Syntax.GenericParameters is { Count: > 0 })
        {
            return false;
        }

        var (name, arguments, namedArguments, _) = ExtractCall(operation.Right, operation.Position);
        return TryFindStaticMethod(owner, name, out var method, out var declaring) &&
               CanAccessMember(method.IsPrivate, method.IsProtected, declaring) &&
               TryLowerStaticMethodCall(owner, name, method, arguments, namedArguments, out lowered);
    }
}
