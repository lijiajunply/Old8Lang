using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private const string ErrorOps = "global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics";

    private void EmitTry(CSharpSourceWriter writer, TryStatement tryStatement)
    {
        if (_inGenerator && tryStatement.CatchClauses.Count > 0)
        {
            EmitGeneratorTryCatch(writer, tryStatement);
            return;
        }

        if (tryStatement.CatchClauses.Count == 0 && tryStatement.FinallyBlock is null)
        {
            throw new CompilerException("Incorrect code generation for exception block.", tryStatement.Position);
        }

        if ((_inAsyncFunction || _inGenerator) && tryStatement.FinallyBlock is not null &&
            ContainsControlTransfer(tryStatement.FinallyBlock))
        {
            throw new CompilerException("Incorrect code generation for exception block.", tryStatement.Position);
        }

        var guard = tryStatement.FinallyBlock is not null && ContainsControlTransfer(tryStatement.FinallyBlock)
            ? "__finallyEx_" + _localCounter++
            : null;
        var doneLabel = guard is not null ? "__finallyDone_" + _localCounter++ : null;
        if (guard is not null)
        {
            var pending = "__finallySig_" + _localCounter++;
            writer.WriteLine($"global::Old8Lang.Runtime.IlSupport.IlControlSignalException? {pending} = null;");
            writer.WriteLine($"bool {guard} = false;");
            writer.WriteLine("try");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine("try");
            writer.WriteLine("{");
            writer.Indent();
            var savedPending = _pendingFinallySignal;
            _pendingFinallySignal = pending;
            EmitTryCore(writer, tryStatement, includeFinally: false);
            _pendingFinallySignal = savedPending;
            writer.Dedent();
            writer.WriteLine("}");
            var guardSignal = "__finallySignalEx_" + _localCounter++;
            writer.WriteLine(
                $"catch (global::Old8Lang.Runtime.IlSupport.IlControlSignalException {guardSignal})");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine($"{pending} = {guardSignal};");
            writer.Dedent();
            writer.WriteLine("}");
            var guardException = "__finallyGuardEx_" + _localCounter++;
            writer.WriteLine($"catch (global::System.Exception {guardException})");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine($"{guard} = true;");
            writer.WriteLine("throw;");
            writer.Dedent();
            writer.WriteLine("}");
            writer.Dedent();
            writer.WriteLine("}");
            EmitFinallyBlock(writer, tryStatement.FinallyBlock!, guard, pending, doneLabel);
            writer.WriteLine($"if ({pending} is not null) throw {pending};");
            return;
        }

        EmitTryCore(writer, tryStatement, includeFinally: true);
    }

    private void EmitTryCore(CSharpSourceWriter writer, TryStatement tryStatement, bool includeFinally)
    {
        if (tryStatement.CatchClauses.Count == 0 &&
            (includeFinally ? tryStatement.FinallyBlock : null) is null &&
            tryStatement.ElseBlock is null)
        {
            PushScope();
            try
            {
                PreRegisterFunctions(tryStatement.TryBlock);
                EmitBlockLocals(writer, tryStatement.TryBlock);
                EmitStatements(writer, tryStatement.TryBlock.ImportStatements);
                EmitStatements(writer, tryStatement.TryBlock.OtherStatements);
                EmitPendingFunctions(writer);
            }
            finally
            {
                PopScope();
            }

            return;
        }

        var noException = "__tryOk_" + _localCounter++;
        var handlerDepth = "__handlerDepth_" + _localCounter++;
        var finallyBlock = includeFinally ? tryStatement.FinallyBlock : null;
        var wrapFinally = tryStatement.ElseBlock is not null && finallyBlock is not null;
        if (wrapFinally)
        {
            writer.WriteLine("try");
            writer.WriteLine("{");
            writer.Indent();
        }

        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"bool {noException} = false;");
        writer.WriteLine($"int {handlerDepth} = {ErrorOps}.GetHandlerDepth();");
        writer.WriteLine("try");
        writer.WriteLine("{");
        writer.Indent();
        PushScope();
        try
        {
            PreRegisterFunctions(tryStatement.TryBlock);
            EmitBlockLocals(writer, tryStatement.TryBlock);
            EmitStatements(writer, tryStatement.TryBlock.ImportStatements);
            EmitStatements(writer, tryStatement.TryBlock.OtherStatements);
            EmitPendingFunctions(writer);
            writer.WriteLine($"{noException} = true;");
        }
        finally
        {
            PopScope();
            writer.Dedent();
            writer.WriteLine("}");
        }

        if (tryStatement.CatchClauses.Count > 0)
        {
            EmitCatchDispatcher(writer, tryStatement, handlerDepth);
        }

        if (finallyBlock is not null && !wrapFinally)
        {
            EmitFinallyBlock(writer, finallyBlock, null);
        }

        if (tryStatement.ElseBlock is not null)
        {
            writer.WriteLine($"if ({noException})");
            EmitBlock(writer, tryStatement.ElseBlock);
        }

        writer.Dedent();
        writer.WriteLine("}");
        if (wrapFinally)
        {
            writer.Dedent();
            writer.WriteLine("}");
            EmitFinallyBlock(writer, finallyBlock!, null);
        }
    }

    private void EmitFinallyBlock(CSharpSourceWriter writer, BlockStatement finallyBlock, string? guard,
        string? pending = null, string? doneLabel = null)
    {
        writer.WriteLine("finally");
        writer.WriteLine("{");
        writer.Indent();
        PushScope();
        var savedInFinally = _inFinally;
        var savedGuard = _finallyExceptionGuard;
        var savedPending = _pendingFinallySignal;
        var savedLabel = _finallyDoneLabel;
        var savedFinallyLoopDepth = _finallyLoopDepth;
        _inFinally = true;
        _finallyExceptionGuard = guard;
        _pendingFinallySignal = pending;
        _finallyDoneLabel = doneLabel;
        _finallyLoopDepth = _loopDepth;
        try
        {
            PreRegisterFunctions(finallyBlock);
            EmitBlockLocals(writer, finallyBlock);
            EmitStatements(writer, finallyBlock.ImportStatements);
            EmitStatements(writer, finallyBlock.OtherStatements);
            EmitPendingFunctions(writer);
            if (doneLabel is not null)
            {
                writer.WriteLine($"{doneLabel}: ;");
            }
        }
        finally
        {
            _finallyDoneLabel = savedLabel;
            _pendingFinallySignal = savedPending;
            _finallyExceptionGuard = savedGuard;
            _finallyLoopDepth = savedFinallyLoopDepth;
            _inFinally = savedInFinally;
            PopScope();
            writer.Dedent();
            writer.WriteLine("}");
        }
    }

    private void EmitCatchDispatcher(CSharpSourceWriter writer, TryStatement tryStatement, string handlerDepth)
    {
        var exName = "__ex_" + _localCounter++;
        var handledName = "__handled_" + _localCounter++;
        // 使用 catch 体内的 IsCatchable 检查而不是 when 过滤块：Roslyn 会把 when 编成
        // filter 处理程序；嵌套在 finally 内时 ILVerify 会误报过滤器入口栈下溢。
        // 改为 catch + 原地重抛既保持控制信号不进入用户捕获，又让嵌套 finally 通过验证。
        writer.WriteLine($"catch (global::System.Exception {exName})");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"if (!{ErrorOps}.IsCatchable({exName})) throw;");
        writer.WriteLine($"{ErrorOps}.TrimHandlers({handlerDepth});");
        writer.WriteLine($"bool {handledName} = false;");
        foreach (var clause in tryStatement.CatchClauses)
        {
            EmitCatchClause(writer, clause, exName, handledName);
        }

        writer.WriteLine($"if (!{handledName}) throw;");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitCatchClause(CSharpSourceWriter writer, CatchClause clause, string exName, string handledName)
    {
        var typeNames = string.Join(", ", clause.Types.Select(type => CSharpLiteralEncoder.String(type.Name)));
        var identities = string.Join(", ", clause.Types.Select(type =>
        {
            if (_classes.TryGetValue(type.Name, out var classDecl) && !classDecl.IsExternal)
            {
                return $"typeof({classDecl.CSharpName})";
            }

            if (_imports.Classes.TryGetValue(type.Name, out var imported))
            {
                var csharpName = CSharpIdentifierEscaper.Escape(
                    imported.ModulePrefix + "__cls_" + imported.Name);
                return $"typeof({csharpName})";
            }

            return "null";
        }));
        writer.WriteLine(
            $"if (!{handledName} && {ErrorOps}.MatchesCatch({exName}, " +
            $"new string[] {{ {typeNames} }}, new global::System.Type?[] {{ {identities} }}))");
        writer.WriteLine("{");
        writer.Indent();
        var boundNameVar = "__bound_" + _localCounter++;
        writer.WriteLine($"object? {boundNameVar} = {ErrorOps}.BindCatch({exName});");
        writer.WriteLine(
            $"{ErrorOps}.PushHandler({exName}, {boundNameVar}, {PositionExpression(clause.Position)});");
        writer.WriteLine("try");
        writer.WriteLine("{");
        writer.Indent();
        PushScope();
        try
        {
            var boundName = clause.BoundName;
            if (!string.IsNullOrEmpty(boundName))
            {
                var slot = DeclareLocal(writer, boundName);
                writer.WriteLine($"{slot.CSharpName} = {boundNameVar};");
            }

            if (clause.Filter is not null)
            {
                var accepted = "__accepted_" + _localCounter++;
                var filterException = "__filterEx_" + _localCounter++;
                writer.WriteLine($"bool {accepted} = false;");
                writer.WriteLine("try");
                writer.WriteLine("{");
                writer.Indent();
                writer.WriteLine(
                    $"{accepted} = {ErrorOps}.IsFilterAccepted({EmitExpression(clause.Filter)});");
                writer.Dedent();
                writer.WriteLine("}");
                writer.WriteLine($"catch (global::System.Exception {filterException})");
                writer.WriteLine("{");
                writer.Indent();
                writer.WriteLine($"if (!{ErrorOps}.IsCatchable({filterException})) throw;");
                writer.WriteLine($"{accepted} = false;");
                writer.Dedent();
                writer.WriteLine("}");
                writer.WriteLine($"if ({accepted})");
            }

            writer.WriteLine("{");
            writer.Indent();
            EmitBlock(writer, clause.Body);
            writer.WriteLine($"{handledName} = true;");
            writer.Dedent();
            writer.WriteLine("}");
        }
        finally
        {
            PopScope();
            writer.Dedent();
            writer.WriteLine("}");
        }

        writer.WriteLine("finally");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"{ErrorOps}.PopHandler();");
        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitUsing(CSharpSourceWriter writer, UsingStatement usingStatement)
    {
        if (usingStatement.IsAwait)
        {
            if (!_inAsyncFunction)
                throw new CompilerException("await using 只能在异步函数内使用", usingStatement.Position);
            foreach (var statement in Old8Lang.Execution.AwaitUsingLowering.Lower(usingStatement))
                EmitStatement(writer, statement);
            return;
        }

        var resource = "__resource_" + _localCounter++;
        var bindingSlot = usingStatement.VariableName is { } variableName
            ? DeclareLocal(writer, variableName)
            : null;
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"object? {resource} = {EmitExpression(usingStatement.ResourceExpression)};");
        if (bindingSlot is not null)
        {
            writer.WriteLine($"{bindingSlot.CSharpName} = {resource};");
        }

        try
        {
            writer.WriteLine("try");
            writer.WriteLine("{");
            writer.Indent();
            EmitBlock(writer, usingStatement.BlockStatement);
            writer.Dedent();
            writer.WriteLine("}");
            writer.WriteLine("finally");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine($"global::Old8Lang.Execution.LifecycleRuntime.Dispose({resource});");
            writer.Dedent();
            writer.WriteLine("}");
        }
        finally
        {
            writer.Dedent();
            writer.WriteLine("}");
        }
    }
}
