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
    private string? _deferStackName;
    private bool _inAsyncFunction;
    private bool _inFinally;
    private string? _finallyExceptionGuard;
    private string _thisExpression = "this";
    private bool _bindThisToFirstParameter;
    private bool _inInstanceMethod;
    private string? _currentReturnAnnotation;
    private string? _pendingFinallySignal;
    private string? _finallyDoneLabel;

    private void ResetScopes()
    {
        _scopes.Clear();
        _functionScopes.Clear();
        _pendingFunctions.Clear();
        _directLambdaScopes.Clear();
        _pendingDirectLambdas.Clear();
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
        var (previousCoreReturn, previousProven) = (_coreReturn, _returnProven);
        _coreReturn = core?.Signature.ReturnType ?? StaticType.Object;
        _returnProven = true;
        string? quietScope = null;
        var quietScopePoint = default(CSharpSourceWriter.Position);
        var frameName = _currentClassName is null ? decl.Name : _currentClassName + "." + decl.Name;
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
                var returnAnnotation = NormalizeAnnotation(decl.ReturnAnnotation);
                var genericReturn = returnAnnotation is not null &&
                                    (decl.GenericParameters?.Contains(returnAnnotation) ?? false);
                if (returnAnnotation is not null && !genericReturn &&
                    returnAnnotation is not ("void" or "any" or "object" or "function" or "null"))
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
                writer.WriteLine(
                    "catch (global::Old8Lang.Runtime.IlSupport.IlControlSignalException __sig) " +
                    "when (__sig.Kind == global::Old8Lang.Runtime.IlSupport.IlControlKind.Return)");
                writer.WriteLine("{");
                writer.Indent();
                writer.WriteLine("return __sig.Value;");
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
            // 处理器作用域只影响语言级抛出与动态调用；全部语句都已静态降级时无需建立。
            if (quietScope is not null && _functionUsesRuntime) writer.InsertLine(quietScopePoint, quietScope);
            _functionUsesRuntime = previousUsesRuntime;
            _statementPosition = previousPosition;
            if (core is not null) core.Signature.ReturnProven = _returnProven;
            (_coreReturn, _returnProven) = (previousCoreReturn, previousProven);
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
                    $"() => {EmitExpression(parameter.DefaultValue!)})";
            }
            else
            {
                valueExpression =
                    $"global::Old8Lang.Runtime.IlSupport.IlArgumentBinder.BindRequired(__call, {index}, " +
                    $"{parameterName}, {functionName}, {PositionExpression(decl.Position)})";
            }

            var annotation = NormalizeAnnotation(parameter.AssumptionType);
            if (annotation is not null && !(decl.GenericParameters?.Contains(annotation) ?? false))
            {
                valueExpression =
                    $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ValidateParameterType(" +
                    $"{valueExpression}, {CSharpLiteralEncoder.String(annotation)}, " +
                    $"{parameterName}, {functionName}, {PositionExpression(decl.Position)})";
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

    private string EmitReturnValue(ReturnStatement statement)
    {
        if (_typedLowering) return EmitLoweredReturnValue(statement);
        var value = EmitExpression(statement.Expression!);
        var annotation = _currentReturnAnnotation;
        if (string.IsNullOrWhiteSpace(annotation)) return value;
        var trimmed = annotation.Trim();
        if (trimmed is "void" or "any" or "object" or "function" or "null") return value;
        return $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.ConvertReturnValue(" +
               $"{value}, {CSharpLiteralEncoder.String(trimmed)}, " +
               $"{PositionExpression(statement.Position)})";
    }

    private void EmitReturn(CSharpSourceWriter writer, ReturnStatement statement)
    {
        if (_inFinally)
        {
            var value = statement.Expression is null
                ? "null"
                : EmitReturnValue(statement);
            var signal = $"global::Old8Lang.Runtime.IlSupport.IlControlSignalException.Return({value})";
            if (_finallyExceptionGuard is null)
            {
                writer.WriteLine($"throw {signal};");
            }
            else if (_finallyDoneLabel is not null)
            {
                writer.WriteLine($"if (!{_finallyExceptionGuard}) throw {signal};");
                writer.WriteLine($"goto {_finallyDoneLabel};");
            }
            else
            {
                writer.WriteLine($"if (!{_finallyExceptionGuard}) throw {signal};");
            }

            return;
        }

        if (_pendingFinallySignal is not null)
        {
            var pendingValue = statement.Expression is null ? "null" : EmitReturnValue(statement);
            writer.WriteLine(
                $"throw global::Old8Lang.Runtime.IlSupport.IlControlSignalException.Return({pendingValue});");
            return;
        }

        if (_inGenerator)
        {
            if (statement.Expression is not null)
            {
                writer.WriteLine($"_ = {EmitExpression(statement.Expression)};");
            }

            writer.WriteLine("yield break;");
            return;
        }

        if (statement.Expression is null && _coreReturn.IsNative)
        {
            _returnProven = false;
            writer.WriteLine($"return {DefaultLiteral(_coreReturn.ClrText.TrimEnd('?'))};");
            return;
        }

        if (statement.Expression is null)
        {
            writer.WriteLine("return global::Old8Lang.AST.Expression.Intermediates.VoidLangValue.Instance;");
            return;
        }

        writer.WriteLine($"return {EmitReturnValue(statement)};");
    }

    private void PreRegisterFunctions(BlockStatement block)
    {
        if (_functionScopes.Count == 0 || _pendingFunctions.Count == 0) return;
        foreach (var statement in block.ImportStatements.Concat(block.OtherStatements))
        {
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

    private FunctionDecl? FindFunction(string name)
    {
        foreach (var scope in _functionScopes)
        {
            if (scope.TryGetValue(name, out var local)) return local;
        }

        return _topLevelFunctions.TryGetValue(name, out var global) && global.Count > 0 ? global[0] : null;
    }

    private IReadOnlyList<FunctionDecl> FindFunctions(string name)
    {
        foreach (var scope in _functionScopes)
        {
            if (scope.TryGetValue(name, out var local)) return [local];
        }

        return _topLevelFunctions.TryGetValue(name, out var global) ? global : [];
    }

    private string EmitFunctionValueReference(FunctionDecl decl)
    {
        if (decl.Decorators is { Count: > 0 } && !decl.IsLocal)
        {
            return _globalPrefix + DecoratedFieldName(decl.Name);
        }

        return EmitRawFunctionValueReference(decl);
    }

    private string EmitRawFunctionValueReference(FunctionDecl decl)
    {
        if (UsesFixedEntry(decl)) return EmitFixedCallable(decl);
        var names = decl.Parameters.Select(static parameter => CSharpLiteralEncoder.String(parameter.IdName));
        var parameterTypes = decl.Parameters.Select(static parameter =>
            CSharpLiteralEncoder.String(parameter.AssumptionType ?? string.Empty));
        var hasParams = decl.Parameters.Any(static parameter => parameter.IsParams);
        var target = decl.IsLocal ? decl.CSharpName : _globalPrefix + decl.CSharpName;
        var invoker = decl.IsAsync
            ? $"new global::System.Func<global::Old8Lang.Runtime.IlSupport.IlCallArguments, object?>(__call => {target}(__call))"
            : $"new global::System.Func<global::Old8Lang.Runtime.IlSupport.IlCallArguments, object?>({target})";
        var displayName = decl.IsLambda ? "<lambda>" : decl.Name;
        var hasDefaultParams = decl.Parameters.Any(static parameter => HasRealDefaultValue(parameter));
        var isGeneric = decl.GenericParameters is { Count: > 0 };
        var returnType = string.IsNullOrWhiteSpace(decl.ReturnAnnotation)
            ? "null"
            : CSharpLiteralEncoder.String(decl.ReturnAnnotation!);
        return $"new global::Old8Lang.Runtime.IlSupport.IlCallable(" +
               $"{CSharpLiteralEncoder.String(displayName)}, " +
               $"new string[] {{ {string.Join(", ", names)} }}, {(hasParams ? "true" : "false")}, {invoker}, " +
               $"{(hasDefaultParams ? "true" : "false")}, {(isGeneric ? "true" : "false")}, " +
               $"{(decl.IsAsync ? "true" : "false")}, " +
               $"new string[] {{ {string.Join(", ", parameterTypes)} }}, {returnType})";
    }

    private void EmitThrow(CSharpSourceWriter writer, ThrowStatement statement)
    {
        if (statement.IsBare)
        {
            writer.WriteLine(
                $"throw global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.Rethrow(" +
                $"{RuntimePositionExpression(statement.Position)});");
            return;
        }

        var value = EmitExpression(statement.Expression!);
        var cause = statement.CauseExpression is null ? "null" : EmitExpression(statement.CauseExpression);
        writer.WriteLine(
            $"throw global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.Throw(" +
            $"{value}, {cause}, {(statement.HasExplicitCause ? "true" : "false")}, " +
            $"{RuntimePositionExpression(statement.Position)});");
    }

}
