using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private bool _inGenerator;

    private static bool ContainsYield(BlockStatement block) =>
        block.ImportStatements.Concat(block.OtherStatements).Any(ContainsYieldStatement);

    private static bool ContainsYieldStatement(OldStatement statement)
    {
        return statement switch
        {
            YieldStatement => true,
            UsingStatement resource => ContainsYieldStatement(resource.BlockStatement),
            BlockStatement block => ContainsYield(block),
            IfStatement ifStatement => ifStatement.Children.Any(child => ContainsYieldStatement(child.Block)) ||
                                       (ifStatement.ElseBlock is not null && ContainsYieldStatement(ifStatement.ElseBlock)),
            WhileStatement whileStatement => ContainsYieldStatement(whileStatement.Block),
            ForStatement forStatement => ContainsYieldStatement(forStatement.Block),
            ForInStatement forIn => ContainsYieldStatement(forIn.Body),
            AsyncForInStatement asyncForIn => ContainsYieldStatement(asyncForIn.Body),
            TryStatement tryStatement => ContainsYieldStatement(tryStatement.TryBlock) ||
                                         tryStatement.CatchClauses.Any(clause => ContainsYieldStatement(clause.Body)) ||
                                         (tryStatement.ElseBlock is not null && ContainsYieldStatement(tryStatement.ElseBlock)) ||
                                         (tryStatement.FinallyBlock is not null && ContainsYieldStatement(tryStatement.FinallyBlock)),
            SwitchStatement switchStatement => switchStatement.SwitchCaseList.Any(c => ContainsYieldStatement(c.BlockStatement)) ||
                                               (switchStatement.DefaultBlockStatement is not null &&
                                                ContainsYieldStatement(switchStatement.DefaultBlockStatement)),
            FuncInit or AsyncFuncInit or ClassInit or ExtensionDeclaration => false,
            _ => false
        };
    }

    private void EmitGeneratorFunctionBody(CSharpSourceWriter writer, FunctionDecl decl)
    {
        var frameName = _currentClassName is null ? decl.Name : _currentClassName + "." + decl.Name;
        writer.WriteLine(
            $"using var __frame_{_localCounter++} = " +
            $"global::Old8Lang.Error.Enhanced.LangErrorRuntime.BeginFunctionScope(" +
            $"{CSharpLiteralEncoder.String(frameName)}, {PositionExpression(decl.Position)});");
        PushScope();
        _functionDepth++;
        var previousAsync = _inAsyncFunction;
        var previousGenerator = _inGenerator;
        var genericMark = PushGenericParameters(decl.GenericParameters);
        try
        {
            EmitParameterBindings(writer, decl);
            var coreName = "__gen_core_" + _localCounter++;
            writer.WriteLine($"global::System.Collections.Generic.IEnumerable<object?> {coreName}()");
            writer.WriteLine("{");
            writer.Indent();
            PushScope();
            _inGenerator = true;
            var previousDefer = _deferStackName;
            var deferName = "__defer_" + _localCounter++;
            _deferStackName = deferName;
            try
            {
                writer.WriteLine($"var {deferName} = new global::Old8Lang.Execution.DeferredStack();");
                writer.WriteLine("try");
                writer.WriteLine("{");
                writer.Indent();
                PreRegisterFunctions(decl.Body);
                DeclareHoistedLocals(writer, decl.Body);
                EmitBlockLocals(writer, decl.Body);
                EmitStatements(writer, decl.Body.ImportStatements);
                EmitStatements(writer, decl.Body.OtherStatements);
                EmitPendingFunctions(writer);
                if (!EndsWithReturn(decl.Body.OtherStatements))
                {
                    writer.WriteLine("yield break;");
                }
                writer.Dedent();
                writer.WriteLine("}");
                writer.WriteLine("finally");
                writer.WriteLine("{");
                writer.Indent();
                writer.WriteLine($"{deferName}.RunAll();");
                writer.Dedent();
                writer.WriteLine("}");
            }
            finally
            {
                _deferStackName = previousDefer;
                _inGenerator = previousGenerator;
                PopScope();
                writer.Dedent();
                writer.WriteLine("}");
            }

            writer.WriteLine(
                $"return new global::Old8Lang.Runtime.IlSupport.IlSingleShotSequence({coreName}(), " +
                $"{PositionExpression(decl.Position)});");
        }
        finally
        {
            PopGenericParameters(genericMark);
            _inAsyncFunction = previousAsync;
            _inGenerator = previousGenerator;
            _functionDepth--;
            PopScope();
        }
    }

    private void EmitAsyncGeneratorFunctionBody(CSharpSourceWriter writer, FunctionDecl decl)
    {
        PushScope();
        _functionDepth++;
        var previousAsync = _inAsyncFunction;
        var previousGenerator = _inGenerator;
        var genericMark = PushGenericParameters(decl.GenericParameters);
        try
        {
            EmitParameterBindings(writer, decl);
            var coreName = "__agen_core_" + _localCounter++;
            writer.WriteLine(
                $"async global::System.Collections.Generic.IAsyncEnumerable<object?> {coreName}()");
            writer.WriteLine("{");
            writer.Indent();
            PushScope();
            _inAsyncFunction = true;
            _inGenerator = true;
            var frameName = _currentClassName is null ? decl.Name : _currentClassName + "." + decl.Name;
            writer.WriteLine(
                $"using var __frame_{_localCounter++} = " +
                $"global::Old8Lang.Error.Enhanced.LangErrorRuntime.BeginFunctionScope(" +
                $"{CSharpLiteralEncoder.String(frameName)}, {PositionExpression(decl.Position)});");
            var previousDefer = _deferStackName;
            var deferName = "__defer_" + _localCounter++;
            _deferStackName = deferName;
            try
            {
                writer.WriteLine($"var {deferName} = new global::Old8Lang.Execution.DeferredStack();");
                writer.WriteLine("try");
                writer.WriteLine("{");
                writer.Indent();
                PreRegisterFunctions(decl.Body);
                DeclareHoistedLocals(writer, decl.Body);
                EmitBlockLocals(writer, decl.Body);
                EmitStatements(writer, decl.Body.ImportStatements);
                EmitStatements(writer, decl.Body.OtherStatements);
                EmitPendingFunctions(writer);
                if (!EndsWithReturn(decl.Body.OtherStatements))
                {
                    writer.WriteLine("yield break;");
                }
                writer.Dedent();
                writer.WriteLine("}");
                writer.WriteLine("finally");
                writer.WriteLine("{");
                writer.Indent();
                writer.WriteLine($"{deferName}.RunAll();");
                writer.Dedent();
                writer.WriteLine("}");
            }
            finally
            {
                _deferStackName = previousDefer;
                _inGenerator = previousGenerator;
                _inAsyncFunction = previousAsync;
                PopScope();
                writer.Dedent();
                writer.WriteLine("}");
            }

            writer.WriteLine(
                $"return new global::Old8Lang.Runtime.IlSupport.IlAsyncEnumerableAdapter({coreName}(), " +
                $"{PositionExpression(decl.Position)});");
        }
        finally
        {
            PopGenericParameters(genericMark);
            _inAsyncFunction = previousAsync;
            _inGenerator = previousGenerator;
            _functionDepth--;
            PopScope();
        }
    }

    private void EmitYield(CSharpSourceWriter writer, YieldStatement statement)
    {
        if (!_inGenerator)
        {
            throw Unsupported("yield 只能在生成器函数中使用", statement.Position);
        }

        writer.WriteLine($"yield return {EmitExpression(statement.YieldExpression)};");
    }

    private void EmitGeneratorTryCatch(CSharpSourceWriter writer, TryStatement tryStatement)
    {
        var id = _localCounter++;
        var tryCore = $"__gen_try_{id}";
        writer.WriteLine($"global::System.Collections.Generic.IEnumerable<object?> {tryCore}()");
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
            writer.WriteLine("yield break;");
        }
        finally
        {
            PopScope();
            writer.Dedent();
            writer.WriteLine("}");
        }

        var catchCores = new List<(string Name, CatchClause Clause)>();
        foreach (var clause in tryStatement.CatchClauses)
        {
            var catchCore = $"__gen_catch_{id}_{catchCores.Count}";
            catchCores.Add((catchCore, clause));
            writer.WriteLine(
                $"global::System.Collections.Generic.IEnumerable<object?> {catchCore}(object? __caught, " +
                $"global::Old8Lang.Error.Enhanced.CapturedLangError __capture)");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine("global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.PushHandlerValue(__caught, __capture);");
            writer.WriteLine("try");
            writer.WriteLine("{");
            writer.Indent();
            PushScope();
            try
            {
                if (!string.IsNullOrEmpty(clause.BoundName))
                {
                    var slot = DeclareLocal(writer, clause.BoundName);
                    writer.WriteLine($"{slot.CSharpName} = __caught;");
                }

                PreRegisterFunctions(clause.Body);
                EmitBlockLocals(writer, clause.Body);
                EmitStatements(writer, clause.Body.ImportStatements);
                EmitStatements(writer, clause.Body.OtherStatements);
                EmitPendingFunctions(writer);
                writer.WriteLine("yield break;");
            }
            finally
            {
                PopScope();
                writer.Dedent();
                writer.WriteLine("}");
                writer.WriteLine("finally");
                writer.WriteLine("{");
                writer.Indent();
                writer.WriteLine("global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.PopHandler();");
                writer.Dedent();
                writer.WriteLine("}");
                writer.Dedent();
                writer.WriteLine("}");
            }
        }

        var enumerator = $"__gen_try_it_{id}";
        var caught = $"__gen_caught_{id}";
        var capture = $"__gen_capture_{id}";
        var hasCaught = $"__gen_has_caught_{id}";
        if (tryStatement.FinallyBlock is not null)
        {
            writer.WriteLine("try");
            writer.WriteLine("{");
            writer.Indent();
        }
        writer.WriteLine($"object? {caught} = null;");
        writer.WriteLine($"global::Old8Lang.Error.Enhanced.CapturedLangError? {capture} = null;");
        writer.WriteLine($"bool {hasCaught} = false;");
        writer.WriteLine($"using (var {enumerator} = {tryCore}().GetEnumerator())");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("while (true)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("bool __has_next;");
        writer.WriteLine("object? __current = null;");
        writer.WriteLine("try");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"__has_next = {enumerator}.MoveNext();");
        writer.WriteLine($"if (__has_next) __current = {enumerator}.Current;");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine("catch (global::System.Exception __ex)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("if (!global::Old8Lang.Runtime.IlSupport.IlAsyncIntrinsics.IsLanguageException(__ex)) throw;");
        writer.WriteLine(
            $"{caught} = global::Old8Lang.Runtime.IlSupport.IlAsyncIntrinsics.NormalizeCatchValue(__ex);");
        writer.WriteLine(
            $"{capture} = global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.GetCatchCapture(" +
            $"__ex, new global::Old8Lang.SourcePosition());");
        writer.WriteLine($"{hasCaught} = true;");
        writer.WriteLine("break;");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine("if (!__has_next) break;");
        writer.WriteLine("yield return __current;");
        writer.Dedent();
        writer.WriteLine("}");
        writer.Dedent();
        writer.WriteLine("}");

        if (catchCores.Count > 0)
        {
            writer.WriteLine($"if ({hasCaught})");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine($"foreach (var __gen_catch_value in {catchCores[0].Name}({caught}, {capture}!))");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine("yield return __gen_catch_value;");
            writer.Dedent();
            writer.WriteLine("}");
            writer.Dedent();
            writer.WriteLine("}");
        }

        if (tryStatement.ElseBlock is not null)
        {
            writer.WriteLine($"if (!{hasCaught})");
            writer.WriteLine("{");
            writer.Indent();
            PushScope();
            try
            {
                PreRegisterFunctions(tryStatement.ElseBlock);
                EmitBlockLocals(writer, tryStatement.ElseBlock);
                EmitStatements(writer, tryStatement.ElseBlock.ImportStatements);
                EmitStatements(writer, tryStatement.ElseBlock.OtherStatements);
                EmitPendingFunctions(writer);
            }
            finally
            {
                PopScope();
                writer.Dedent();
                writer.WriteLine("}");
            }
        }

        if (tryStatement.FinallyBlock is not null)
        {
            writer.Dedent();
            writer.WriteLine("}");
            writer.WriteLine("finally");
            writer.WriteLine("{");
            writer.Indent();
            PushScope();
            try
            {
                PreRegisterFunctions(tryStatement.FinallyBlock);
                EmitBlockLocals(writer, tryStatement.FinallyBlock);
                EmitStatements(writer, tryStatement.FinallyBlock.ImportStatements);
                EmitStatements(writer, tryStatement.FinallyBlock.OtherStatements);
                EmitPendingFunctions(writer);
            }
            finally
            {
                PopScope();
                writer.Dedent();
                writer.WriteLine("}");
            }
        }
    }
}
