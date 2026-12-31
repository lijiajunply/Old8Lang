using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private sealed record FunctionDecl(
        string Name,
        string CSharpName,
        IReadOnlyList<LangId> Parameters,
        BlockStatement Body,
        bool IsAsync,
        bool IsLambda,
        bool IsLocal,
        SourcePosition Position,
        IReadOnlyList<string>? GenericParameters = null,
        IReadOnlyList<FunctionDecorator>? Decorators = null,
        IReadOnlyList<ContractClauseSyntax>? ContractClauses = null,
        IReadOnlyList<GenericParameter>? GenericParameterDecls = null,
        string? ReturnAnnotation = null);

    private readonly Dictionary<string, List<FunctionDecl>> _topLevelFunctions = new(StringComparer.Ordinal);
    private readonly Stack<Dictionary<string, FunctionDecl>> _functionScopes = new();
    private readonly Stack<List<FunctionDecl>> _pendingFunctions = new();
    private int _functionDepth;
    private int _currentFunctionScopeBaseDepth;
    private string? _deferStackName;
    private HashSet<string>? _hiddenDefaultParameters;

    private bool _inAsyncFunction;
    private bool _inFinally;
    private string? _finallyExceptionGuard;
    private string _thisExpression = "this";
    private bool _bindThisToFirstParameter;
    private bool _inInstanceMethod;
    private string? _currentReturnAnnotation;
    private string? _pendingFinallySignal;
    private string? _finallyDoneLabel;
    private int _loopDepth;
    private int _finallyLoopDepth;
    private readonly List<string> _activeGenericParameters = [];

    private int PushGenericParameters(IEnumerable<string>? names)
    {
        var mark = _activeGenericParameters.Count;
        if (names is not null)
        {
            foreach (var name in names)
            {
                if (!string.IsNullOrWhiteSpace(name))
                    _activeGenericParameters.Add(name);
            }
        }

        return mark;
    }

    private void PopGenericParameters(int mark)
    {
        if (_activeGenericParameters.Count > mark)
            _activeGenericParameters.RemoveRange(mark, _activeGenericParameters.Count - mark);
    }

    private static List<string>? ClassGenericParameters(ClassDecl decl) =>
        decl.Node.Syntax.GenericParameters?.Select(static parameter => parameter.Name).ToList();

    private bool AnnotationReferencesGenericParameter(string annotation)
    {
        if (_activeGenericParameters.Count == 0) return false;
        for (var index = 0; index < annotation.Length; index++)
        {
            if (!char.IsLetter(annotation[index]) && annotation[index] != '_') continue;
            var start = index;
            while (index < annotation.Length &&
                   (char.IsLetterOrDigit(annotation[index]) || annotation[index] == '_'))
            {
                index++;
            }

            if (_activeGenericParameters.Contains(annotation[start..index])) return true;
        }

        return false;
    }

    /// <summary>
    /// 当前编译上下文中的泛型形参在运行期没有具体实参映射，带这些形参的注解跳过运行期校验，
    /// 避免将泛型形参误判为用户类（CMD-051 之后恢复原语义）。
    /// </summary>
    private string? RuntimeAnnotation(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return null;
        var trimmed = annotation.Trim();
        return AnnotationReferencesGenericParameter(trimmed) ? null : trimmed;
    }

    private void ResetScopes()
    {
        _scopes.Clear();
        _functionScopes.Clear();
        _pendingFunctions.Clear();
        _directLambdaScopes.Clear();
        _pendingDirectLambdas.Clear();
        _currentFunctionScopeBaseDepth = 0;
    }

    private void InitializeFunctions()
    {
        _topLevelFunctions.Clear();
        var declaredSignatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var statement in _program.ImportStatements.Concat(_program.OtherStatements))
        {
            if (statement is FuncInit func && func.Id is not null)
            {
                var name = func.Id.IdName;
                var signature = BuildAliasExpandedOverloadKey(name, func.Syntax.GenericParameters?.Count ?? 0,
                    func.Parameters);
                if (!declaredSignatures.Add(signature))
                    throw new Old8Lang.Error.DuplicateNameError(func.Position, name, "函数");
                AddTopLevelFunction(new FunctionDecl(
                    name,
                    NextTopLevelFunctionCSharpName(name),
                    func.Parameters,
                    func.Body,
                    false,
                    false,
                    false,
                    func.Position,
                    func.Syntax.GenericParameters?.Select(static parameter => parameter.Name).ToArray(),
                    func.Syntax.Decorators,
                    func.Syntax.ContractClauses,
                    func.Syntax.GenericParameters,
                    func.Id.AssumptionType));
            }
            else if (statement is AsyncFuncInit asyncFunc && asyncFunc.Id is not null)
            {
                var name = asyncFunc.Id.IdName;
                var signature = BuildAliasExpandedOverloadKey(name, asyncFunc.Syntax.GenericParameters?.Count ?? 0,
                    asyncFunc.Parameters);
                if (!declaredSignatures.Add(signature))
                    throw new Old8Lang.Error.DuplicateNameError(asyncFunc.Position, name, "函数");
                AddTopLevelFunction(new FunctionDecl(
                    name,
                    NextTopLevelFunctionCSharpName(name),
                    asyncFunc.Parameters,
                    asyncFunc.Body,
                    true,
                    false,
                    false,
                    asyncFunc.Position,
                    asyncFunc.Syntax.GenericParameters?.Select(static parameter => parameter.Name).ToArray(),
                    asyncFunc.Syntax.Decorators,
                    null,
                    asyncFunc.Syntax.GenericParameters,
                    asyncFunc.Id.AssumptionType));
            }
        }
    }

    private static string BuildAliasExpandedOverloadKey(string name, int genericParameterCount,
        IReadOnlyList<LangId> parameters)
    {
        var parameterTypes = parameters.Select(parameter =>
            Old8Lang.TypeSystem.TypeAliasRuntime.ExpandAnnotation(parameter.AssumptionType).Trim());
        return $"{name}|{genericParameterCount}|{string.Join("\u001f", parameterTypes)}";
    }

    private void AddTopLevelFunction(FunctionDecl decl)
    {
        if (!_topLevelFunctions.TryGetValue(decl.Name, out var group))
        {
            group = [];
            _topLevelFunctions[decl.Name] = group;
        }

        group.Add(decl);
    }

    private string NextTopLevelFunctionCSharpName(string name)
    {
        var count = _topLevelFunctions.TryGetValue(name, out var existing) ? existing.Count : 0;
        var suffix = count == 0 ? string.Empty : "__" + (count + 1);
        return CSharpIdentifierEscaper.Escape(_modulePrefix + "__fn_" + name + suffix);
    }

    private IEnumerable<FunctionDecl> AllTopLevelFunctions() =>
        _topLevelFunctions.Values.SelectMany(static group => group);

    private void WriteTopLevelFunctions(CSharpSourceWriter writer)
    {
        foreach (var decl in AllTopLevelFunctions())
        {
            ResetScopes();
            _functionDepth = 0;
            EmitFunctionMethod(writer, decl);
        }
    }

    private void EmitFunctionBody(CSharpSourceWriter writer, FunctionDecl decl, ClassDecl? invariantOwner = null,
        CoreFunction? core = null)
    {
        var genericMark = PushGenericParameters(decl.GenericParameters);
        var previousInFinally = _inFinally;
        var previousFinallyGuard = _finallyExceptionGuard;
        var previousPendingSignal = _pendingFinallySignal;
        var previousFinallyDoneLabel = _finallyDoneLabel;
        var previousLoopDepth = _loopDepth;
        var previousFinallyLoopDepth = _finallyLoopDepth;
        (_inFinally, _finallyExceptionGuard, _pendingFinallySignal, _finallyDoneLabel) =
            (false, null, null, null);
        (_loopDepth, _finallyLoopDepth) = (0, 0);
        var (previousCoreReturn, previousProven) = (_coreReturn, _returnProven);
        _coreReturn = core?.Signature.ReturnType ?? StaticType.Object;
        _returnProven = true;
        string? quietScope = null;
        var quietScopePoint = default(CSharpSourceWriter.Position);
        var frameName = _currentClassName is null ? decl.Name : _currentClassName + "." + decl.Name;
        var recursionEnter = decl.IsAsync
            ? "global::Old8Lang.Runtime.IlSupport.IlRecursionGuard.EnterAsync"
            : "global::Old8Lang.Runtime.IlSupport.IlRecursionGuard.Enter";
        writer.WriteLine(
            $"using var __rec_{_localCounter++} = " +
            $"{recursionEnter}({PositionExpression(decl.Position)});");
        if (Old8Lang.Execution.ErrorSyntaxScanner.ContainsTryOrThrow(decl.Body))
        {
            writer.WriteLine(
                $"using var __frame_{_localCounter++} = " +
                $"global::Old8Lang.Error.Enhanced.LangErrorRuntime.BeginFunctionScope(" +
                $"{CSharpLiteralEncoder.String(frameName)}, {PositionExpression(decl.Position)});");
        }
        else
        {
            // 纯计算函数/闭包保持无分配入口：无活跃异常处理器时 BeginFunctionScope() 返回共享空作用域。
            quietScope = $"using var __frame_{_localCounter++} = " +
                         "global::Old8Lang.Error.Enhanced.LangErrorRuntime.BeginFunctionScope();";
            quietScopePoint = writer.Checkpoint();
        }

        var previousPosition = _statementPosition;
        if (decl.Position.Line > 0) _statementPosition = decl.Position;
        var previousUsesRuntime = _functionUsesRuntime;
        _functionUsesRuntime = !_typedLowering;
        var wrapSignals = HasFinallyControl(decl.Body);
        if (wrapSignals)
        {
            writer.WriteLine("try");
            writer.WriteLine("{");
            writer.Indent();
        }
        var previousPrivateLists = _privateLists;
        _privateLists = FindPrivateLists(decl);
        var previousFunctionScopeBaseDepth = _currentFunctionScopeBaseDepth;
        _currentFunctionScopeBaseDepth = _scopes.Count;
        PushScope();
        _functionDepth++;
        var hasDefer = DeferStatementScanner.ContainsDefer(decl.Body);
        var previousDefer = _deferStackName;
        var previousThis = _thisExpression;
        var previousBindThis = _bindThisToFirstParameter;
        var previousReturnAnnotation = _currentReturnAnnotation;
        _currentReturnAnnotation = decl.ReturnAnnotation;
        try
        {
            PreRegisterFunctions(decl.Body);
            if (UsesFixedEntry(decl)) EmitFixedParameterBindings(writer, decl);
            else if (core is null) EmitParameterBindings(writer, decl);
            else BindCoreParameters(writer, decl, core);
            if (_inAsyncFunction)
            {
                writer.WriteLine("await global::System.Threading.Tasks.Task.CompletedTask;");
            }

            if (decl.ContractClauses is { Count: > 0 } ||
                invariantOwner?.InvariantContract is { HasInvariants: true })
            {
                EmitContractFunctionBody(writer, decl, invariantOwner);
                return;
            }

            if (hasDefer)
            {
                var deferName = "__defer_" + _localCounter++;
                _deferStackName = deferName;
                writer.WriteLine($"var {deferName} = new global::Old8Lang.Execution.DeferredStack();");
                writer.WriteLine("try");
                writer.WriteLine("{");
                writer.Indent();
            }

            DeclareHoistedLocals(writer, decl.Body);
            EmitBlockLocals(writer, decl.Body);
            RegisterDirectLambdas(decl.Body);
            EmitStatements(writer, decl.Body.ImportStatements);
            EmitStatements(writer, decl.Body.OtherStatements);
            EmitPendingFunctions(writer);
            EmitPendingDirectLambdas(writer);
            WriteLocalAdapters(writer);
            if (!EndsWithReturn(decl.Body.OtherStatements) && _coreReturn.IsNative)
            {
                writer.WriteLine($"return {DefaultLiteral(_coreReturn.ClrText.TrimEnd('?'))};");
            }
            else if (!EndsWithReturn(decl.Body.OtherStatements))
            {
                var returnAnnotation = RuntimeAnnotation(NormalizeAnnotation(decl.ReturnAnnotation));
                if (returnAnnotation is not (null or "void" or "any" or "object" or "function" or "null"))
                {
                    writer.WriteLine(
                        "return global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.DefaultReturnValue(" +
                        $"{CSharpLiteralEncoder.String(returnAnnotation)});");
                }
                else
                {
                    writer.WriteLine("return global::Old8Lang.AST.Expression.Intermediates.VoidLangValue.Instance;");
                }
            }

            if (hasDefer)
            {
                writer.Dedent();
                writer.WriteLine("}");
                writer.WriteLine("finally");
                writer.WriteLine("{");
                writer.Indent();
                writer.WriteLine($"{_deferStackName}.RunAll();");
                writer.Dedent();
                writer.WriteLine("}");
            }
        }
        finally
        {
            if (wrapSignals)
            {
                writer.Dedent();
                writer.WriteLine("}");
                writer.WriteLine("catch (global::Old8Lang.Runtime.IlSupport.IlControlSignalException __sig)");
                writer.WriteLine("{");
                writer.Indent();
                writer.WriteLine("if (__sig.Kind == global::Old8Lang.Runtime.IlSupport.IlControlKind.Return) return __sig.Value;");
                writer.WriteLine("throw;");
                writer.Dedent();
                writer.WriteLine("}");
            }

            _privateLists = previousPrivateLists;
            _deferStackName = previousDefer;
            _thisExpression = previousThis;
            _bindThisToFirstParameter = previousBindThis;
            _currentReturnAnnotation = previousReturnAnnotation;
            _functionDepth--;
            PopScope();
            _currentFunctionScopeBaseDepth = previousFunctionScopeBaseDepth;
            // 处理器作用域只影响语言级抛出与动态调用；全部语句都已静态降级时无需建立。
            if (quietScope is not null && _functionUsesRuntime) writer.InsertLine(quietScopePoint, quietScope);
            _functionUsesRuntime = previousUsesRuntime;
            _statementPosition = previousPosition;
            if (core is not null) core.Signature.ReturnProven = _returnProven;
            (_coreReturn, _returnProven) = (previousCoreReturn, previousProven);
            (_inFinally, _finallyExceptionGuard, _pendingFinallySignal, _finallyDoneLabel) =
                (previousInFinally, previousFinallyGuard, previousPendingSignal, previousFinallyDoneLabel);
            (_loopDepth, _finallyLoopDepth) = (previousLoopDepth, previousFinallyLoopDepth);
            PopGenericParameters(genericMark);
        }
    }

    private void EmitDefer(CSharpSourceWriter writer, DeferStatement defer)
    {
        if (_deferStackName is null)
        {
            throw Unsupported("defer 只能在函数体中使用", defer.Position);
        }

        writer.WriteLine($"{_deferStackName}.Push((global::System.Action)(() => {{");
        writer.Indent();
        EmitStatement(writer, defer.Statement);
        writer.Dedent();
        writer.WriteLine("}));");
    }

    private static bool EndsWithReturn(IReadOnlyList<OldStatement> statements)
    {
        if (statements.Count == 0) return false;
        var last = statements[^1];
        return last is ReturnStatement or ThrowStatement;
    }

    /// <summary>
    /// 生成形参默认值表达式：默认值在调用方作用域求值，不能读取本函数的形参
    /// （引用形参名应在求值时抛 NAME_ERROR，而不是被 lambda 捕获为局部变量）。
    /// </summary>
    private string EmitParameterDefaultExpression(FunctionDecl decl, LangId parameter)
    {
        var hidden = new List<(Dictionary<string, LocalSlot> Scope, string Name, LocalSlot Slot)>();
        foreach (var scope in _scopes)
        {
            foreach (var p in decl.Parameters)
            {
                if (scope.Remove(p.IdName, out var slot))
                    hidden.Add((scope, p.IdName, slot));
            }
        }

        var previous = _hiddenDefaultParameters;
        _hiddenDefaultParameters = new HashSet<string>(decl.Parameters.Select(static p => p.IdName), StringComparer.Ordinal);
        try
        {
            return EmitExpression(parameter.DefaultValue!);
        }
        finally
        {
            _hiddenDefaultParameters = previous;
            foreach (var (scope, name, slot) in hidden)
                scope[name] = slot;
        }
    }

    private void EmitParameterBindings(CSharpSourceWriter writer, FunctionDecl decl)
    {
        var hasParams = decl.Parameters.Any(static parameter => parameter.IsParams);
        var names = decl.Parameters.Select(static parameter => CSharpLiteralEncoder.String(parameter.IdName));
        writer.WriteLine(
            $"global::Old8Lang.Runtime.IlSupport.IlArgumentBinder.Validate(__call, {decl.Parameters.Count}, " +
            $"new string[] {{ {string.Join(", ", names)} }}, {(hasParams ? "true" : "false")}, " +
            $"{CSharpLiteralEncoder.String(decl.Name)}, {PositionExpression(decl.Position)});");
        for (var index = 0; index < decl.Parameters.Count; index++)
        {
            var parameter = decl.Parameters[index];
            var parameterName = CSharpLiteralEncoder.String(parameter.IdName);
            var functionName = CSharpLiteralEncoder.String(decl.Name);
            if (parameter.IdName == "_")
            {
                writer.WriteLine(
                    $"_ = global::Old8Lang.Runtime.IlSupport.IlArgumentBinder.BindRequired(__call, {index}, " +
                    $"{parameterName}, {functionName}, {PositionExpression(decl.Position)});");
                continue;
            }

            var slot = DeclareLocal(null, parameter.IdName, parameter.AssumptionType);
            if (NormalizeAnnotation(parameter.AssumptionType) is { } declaredAnnotation)
            {
                slot = slot with { AnnotationName = null, AnnotationText = declaredAnnotation, ClassType = null };
                _scopes.Peek()[parameter.IdName] = slot;
            }

            if (slot.HasDeletion) writer.WriteLine($"bool {slot.AliveName} = true;");
            if (_bindThisToFirstParameter && index == 0)
            {
                _thisExpression = slot.CSharpName;
            }

            string valueExpression;
            if (parameter.IsParams)
            {
                valueExpression =
                    $"global::Old8Lang.Runtime.IlSupport.IlArgumentBinder.BindParams(__call, {index}, " +
                    $"{parameterName}, {functionName}, {PositionExpression(decl.Position)})";
            }
            else if (HasRealDefaultValue(parameter))
            {
                valueExpression =
                    $"global::Old8Lang.Runtime.IlSupport.IlArgumentBinder.BindOptional(__call, {index}, " +
                    $"{parameterName}, {functionName}, {PositionExpression(decl.Position)}, " +
                    $"() => {EmitParameterDefaultExpression(decl, parameter)})";
            }
            else
            {
                valueExpression =
                    $"global::Old8Lang.Runtime.IlSupport.IlArgumentBinder.BindRequired(__call, {index}, " +
                    $"{parameterName}, {functionName}, {PositionExpression(decl.Position)})";
            }

            var annotation = RuntimeAnnotation(NormalizeAnnotation(parameter.AssumptionType));
            if (annotation is not null)
            {
                var runtimePosition = "global::Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.CurrentPosition ?? " +
                                      PositionExpression(decl.Position);
                valueExpression =
                    $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateParameterType(" +
                    $"{valueExpression}, {CSharpLiteralEncoder.String(annotation)}, " +
                    $"{parameterName}, {functionName}, {runtimePosition})";
            }

            if (slot.ClrType is not null)
            {
                writer.WriteLine(
                    $"{ClrTypeKeyword(slot.ClrType)} {slot.CSharpName} = " +
                    $"{ConvertObjectToScalar(valueExpression, slot.ClrType)};");
            }
            else
            {
                writer.WriteLine($"object? {slot.CSharpName} = {valueExpression};");
            }
        }
    }

    private void PreRegisterFunctions(BlockStatement block)
    {
        if (_functionScopes.Count == 0 || _pendingFunctions.Count == 0) return;
        foreach (var statement in block.ImportStatements.Concat(block.OtherStatements))
        {
            if (statement is AsyncFuncInit { Id: { } asyncId } asyncFunc)
            {
                if (_functionScopes.Peek().ContainsKey(asyncId.IdName)) continue;
                var asyncDecl = new FunctionDecl(
                    asyncId.IdName,
                    CSharpIdentifierEscaper.Escape("__fn_" + asyncId.IdName) + "_" + _localCounter++,
                    asyncFunc.Parameters, asyncFunc.Body, true, false, true, asyncFunc.Position,
                    asyncFunc.Syntax.GenericParameters?.Select(static parameter => parameter.Name).ToArray(),
                    asyncFunc.Syntax.Decorators, null, asyncFunc.Syntax.GenericParameters, asyncId.AssumptionType);
                _functionScopes.Peek()[asyncId.IdName] = asyncDecl;
                _pendingFunctions.Peek().Add(asyncDecl);
                continue;
            }

            if (statement is not FuncInit func || func.Id is null) continue;
            var name = func.Id.IdName;
            if (_functionScopes.Peek().ContainsKey(name)) continue;
            var decl = new FunctionDecl(
                name,
                CSharpIdentifierEscaper.Escape("__fn_" + name) + "_" + _localCounter++,
                func.Parameters,
                func.Body,
                false,
                false,
                true,
                func.Position,
                func.Syntax.GenericParameters?.Select(static parameter => parameter.Name).ToArray(),
                func.Syntax.Decorators,
                func.Syntax.ContractClauses,
                func.Syntax.GenericParameters,
                func.Id.AssumptionType);
            _functionScopes.Peek()[name] = decl;
            _pendingFunctions.Peek().Add(decl);
            RegisterLocalSignature(decl);
        }
    }

    /// <summary>为推导式等嵌套生成块建立独立的待发射局部函数作用域。</summary>
    private void PushPendingFunctionScope() => _pendingFunctions.Push([]);

    private void PopPendingFunctionScope()
    {
        if (_pendingFunctions.Count > 0) _pendingFunctions.Pop();
    }

    /// <summary>把当前作用域累积的局部函数发射到指定生成块内，使其能捕获块内循环变量。</summary>
    private void FlushPendingFunctionsTo(CSharpSourceWriter writer)
    {
        if (_pendingFunctions.Count == 0) return;
        var pending = _pendingFunctions.Peek();
        if (pending.Count == 0) return;
        var declarations = pending.ToArray();
        pending.Clear();
        var definite = _definiteTopLevel;
        foreach (var decl in declarations)
        {
            _definiteTopLevel = _definiteAtCreation.TryGetValue(decl.Body, out var snapshot) ? snapshot : [];
            EmitLocalFunction(writer, decl);
        }

        _definiteTopLevel = definite;
    }

    private void EmitPendingFunctions(CSharpSourceWriter writer)
    {
        if (_pendingFunctions.Count == 0) return;
        var pending = _pendingFunctions.Peek();
        if (pending.Count == 0)
        {
            WriteLocalAdapters(writer);
            return;
        }

        var declarations = pending.ToArray();
        pending.Clear();
        var definite = _definiteTopLevel;
        foreach (var decl in declarations)
        {
            _definiteTopLevel = _definiteAtCreation.TryGetValue(decl.Body, out var snapshot) ? snapshot : [];
            EmitLocalFunction(writer, decl);
        }

        _definiteTopLevel = definite;
        WriteLocalAdapters(writer);
    }

}
