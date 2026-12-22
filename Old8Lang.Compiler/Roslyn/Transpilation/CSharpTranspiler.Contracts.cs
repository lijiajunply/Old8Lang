using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void EmitContractFunctionBody(CSharpSourceWriter writer, FunctionDecl decl,
        ClassDecl? invariantOwner = null)
    {
        var classContract = invariantOwner?.InvariantContract;
        var isConstructor = invariantOwner is not null && decl.Name == "init";
        if (classContract is { HasInvariants: true } && !isConstructor)
        {
            EmitInvariantCheck(writer, invariantOwner!, "this");
        }

        var snapshots = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var parameter in decl.Parameters)
        {
            if (parameter.IdName == "_") continue;
            if (FindLocal(parameter.IdName) is not { } slot) continue;
            var snapshot = "__snap_" + _localCounter++;
            writer.WriteLine($"object? {snapshot} = {slot.CSharpName};");
            snapshots[parameter.IdName] = snapshot;
        }

        var owner = _currentClassName is null ? decl.Name : _currentClassName + "." + decl.Name;
        var clauses = decl.ContractClauses ?? [];
        for (var index = 0; index < clauses.Count; index++)
        {
            var clause = clauses[index];
            if (clause.Kind != ContractClauseKind.Requires) continue;
            var condition = EmitExpression(clause.Predicate);
            writer.WriteLine(
                $"if (!global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({condition}))");
            writer.WriteLine("{");
            writer.Indent();
            writer.WriteLine(
                $"throw new global::Old8Lang.Error.PreconditionError({PositionExpression(clause.Position)}, " +
                $"{CSharpLiteralEncoder.String(owner)}, {index + 1}, {CSharpLiteralEncoder.String(clause.Text)});");
            writer.Dedent();
            writer.WriteLine("}");
        }

        var bodyName = "__body_" + _localCounter++;
        writer.WriteLine($"object? {bodyName}()");
        writer.WriteLine("{");
        writer.Indent();
        PushScope();
        _functionDepth++;
        var previousDefer = _deferStackName;
        var hasDefer = DeferStatementScanner.ContainsDefer(decl.Body);
        try
        {
            PreRegisterFunctions(decl.Body);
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
            EmitStatements(writer, decl.Body.ImportStatements);
            EmitStatements(writer, decl.Body.OtherStatements);
            EmitPendingFunctions(writer);
            if (!EndsWithReturn(decl.Body.OtherStatements))
            {
                writer.WriteLine("return global::Old8Lang.AST.Expression.Intermediates.VoidLangValue.Instance;");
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
            _deferStackName = previousDefer;
            _functionDepth--;
            PopScope();
        }

        writer.Dedent();
        writer.WriteLine("}");
        var resultName = "__result_" + _localCounter++;
        writer.WriteLine($"object? {resultName} = {bodyName}();");

        PushScope();
        try
        {
            foreach (var (name, snapshot) in snapshots)
            {
                _scopes.Peek()[name] = new LocalSlot(snapshot, false, "__unused_alive");
            }

            _scopes.Peek()["result"] = new LocalSlot(resultName, false, "__unused_alive");
            for (var index = 0; index < clauses.Count; index++)
            {
                var clause = clauses[index];
                if (clause.Kind != ContractClauseKind.Ensures) continue;
                var condition = EmitExpression(clause.Predicate);
                writer.WriteLine(
                    $"if (!global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({condition}))");
                writer.WriteLine("{");
                writer.Indent();
                writer.WriteLine(
                    $"throw new global::Old8Lang.Error.PostconditionError({PositionExpression(clause.Position)}, " +
                    $"{CSharpLiteralEncoder.String(owner)}, {index + 1}, {CSharpLiteralEncoder.String(clause.Text)});");
                writer.Dedent();
                writer.WriteLine("}");
            }
        }
        finally
        {
            PopScope();
        }

        if (classContract is { HasInvariants: true })
        {
            EmitInvariantCheck(writer, invariantOwner!, "this");
        }

        writer.WriteLine($"return {resultName};");
    }

}
