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
            EmitContractClauseCheck(writer, clause, "PreconditionError", owner, index + 1,
                new Dictionary<string, string>(StringComparer.Ordinal));
        }

        // 入口 requires 通过后、执行第一条主体语句前保存 old(this.field) 快照。
        var oldSnapshots = EmitOldFieldSnapshots(writer, decl, clauses, invariantOwner);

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
                EmitContractClauseCheck(writer, clause, "PostconditionError", owner, index + 1, oldSnapshots);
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


    private void EmitContractClauseCheck(
        CSharpSourceWriter writer,
        ContractClauseSyntax clause,
        string errorType,
        string owner,
        int clauseIndex,
        IReadOnlyDictionary<string, string> oldSnapshots)
    {
        var okName = $"__contract_ok_{_localCounter++}";
        var reasonName = $"__contract_reason_{_localCounter++}";
        writer.WriteLine($"bool {okName} = false;");
        writer.WriteLine($"string? {reasonName} = null;");
        writer.WriteLine("try");
        writer.WriteLine("{");
        writer.Indent();
        var condition = EmitContractExpression(clause.Predicate, oldSnapshots);
        writer.WriteLine(
            $"{okName} = global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({condition});");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine("catch (global::System.OverflowException)");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine($"{reasonName} = \"整数算术运算溢出\";");
        writer.Dedent();
        writer.WriteLine("}");
        writer.WriteLine($"if (!{okName})");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine(
            $"throw new global::Old8Lang.Error.{errorType}({PositionExpression(clause.Position)}, " +
            $"{CSharpLiteralEncoder.String(owner)}, {clauseIndex}, {CSharpLiteralEncoder.String(clause.Text)}, " +
            $"null, {reasonName});");
        writer.Dedent();
        writer.WriteLine("}");
    }

    private Dictionary<string, string> EmitOldFieldSnapshots(
        CSharpSourceWriter writer,
        FunctionDecl decl,
        IReadOnlyList<ContractClauseSyntax> clauses,
        ClassDecl? owner)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (owner is null)
            return result;
        var fieldNames = new List<string>();
        foreach (var clause in clauses)
        {
            if (clause.Kind != ContractClauseKind.Ensures) continue;
            CollectOldFieldNames(clause.Predicate, fieldNames);
        }

        foreach (var fieldName in fieldNames.Distinct(StringComparer.Ordinal))
        {
            var field = owner.Fields.FirstOrDefault(candidate =>
                string.Equals(candidate.Name, fieldName, StringComparison.Ordinal));
            if (field is null)
                continue;
            var snapshotName = $"__old_{_localCounter++}";
            writer.WriteLine($"object? {snapshotName} = this.{field.CSharpName};");
            result[fieldName] = snapshotName;
        }

        return result;
    }

    private static bool IsOldLangId(LangId id) =>
        id.ContextualKeyword == Old8Lang.LangParser.ContextualKeywordType.Old;

    private static void CollectOldFieldNames(LangExpression expression, List<string> names)
    {
        switch (expression)
        {
            case FunctionCallExpression { FunctionExpression: LangId oldId } call when IsOldLangId(oldId):
                if (call.Arguments.Count == 1 &&
                    call.Arguments[0] is Operation { Right: LangId memberId })
                    names.Add(memberId.IdName);
                return;
            case CallExpression call when IsOldLangId(call.Id):
                if (call.Arguments.Count == 1 &&
                    call.Arguments[0] is Operation { Right: LangId callMemberId })
                    names.Add(callMemberId.IdName);
                return;
            case ChainedComparisonExpression chain:
                foreach (var operand in chain.Operands)
                    CollectOldFieldNames(operand, names);
                return;
            case Operation operation:
                if (operation.Left is not null)
                    CollectOldFieldNames(operation.Left, names);
                if (operation.Right is not null)
                    CollectOldFieldNames(operation.Right, names);
                return;
        }
    }

    private string EmitContractExpression(LangExpression expression,
        IReadOnlyDictionary<string, string> oldSnapshots)
    {
        switch (expression)
        {
            case FunctionCallExpression { FunctionExpression: LangId oldId } call
                when IsOldLangId(oldId) && call.Arguments.Count == 1 &&
                     call.Arguments[0] is Operation { Right: LangId memberId }:
                if (oldSnapshots.TryGetValue(memberId.IdName, out var oldSnapshot))
                    return oldSnapshot;
                return $"this.{memberId.IdName}";
            case CallExpression call
                when IsOldLangId(call.Id) && call.Arguments.Count == 1 &&
                     call.Arguments[0] is Operation { Right: LangId callMemberId }:
                if (oldSnapshots.TryGetValue(callMemberId.IdName, out var oldSnapshot2))
                    return oldSnapshot2;
                return $"this.{callMemberId.IdName}";
            case ChainedComparisonExpression chain:
            {
                var parts = new List<string>(chain.Operators.Count);
                for (var index = 0; index < chain.Operators.Count; index++)
                {
                    var left = EmitContractExpression(chain.Operands[index], oldSnapshots);
                    var right = EmitContractExpression(chain.Operands[index + 1], oldSnapshots);
                    parts.Add(EmitContractComparison(chain.Operators[index], left, right));
                }

                return "(" + string.Join(" && ", parts.Select(part => $"({part})")) + ")";
            }
            case Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot } memberAccess:
                return EmitExpression(memberAccess);
            case Operation operation:
                return EmitContractOperation(operation, oldSnapshots);
            default:
                return EmitExpression(expression);
        }
    }

    private string EmitContractOperation(Operation operation, IReadOnlyDictionary<string, string> oldSnapshots)
    {
        if (operation.Left is null)
        {
            var right = EmitContractExpression(operation.Right!, oldSnapshots);
            return operation.Opera switch
            {
                LangTokenType.Minus =>
                    $"global::Old8Lang.Runtime.IlSupport.IlContractArithmetic.Negate({right})",
                LangTokenType.Exclamation or LangTokenType.Not =>
                    $"!global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({right})",
                _ => throw Unsupported($"规约谓词不支持一元操作符 {operation.Opera}", operation.Position)
            };
        }

        var leftExpr = EmitContractExpression(operation.Left, oldSnapshots);
        var rightExpr = EmitContractExpression(operation.Right!, oldSnapshots);
        return operation.Opera switch
        {
            LangTokenType.Plus => $"global::Old8Lang.Runtime.IlSupport.IlContractArithmetic.Add({leftExpr}, {rightExpr})",
            LangTokenType.Minus => $"global::Old8Lang.Runtime.IlSupport.IlContractArithmetic.Subtract({leftExpr}, {rightExpr})",
            LangTokenType.Star => $"global::Old8Lang.Runtime.IlSupport.IlContractArithmetic.Multiply({leftExpr}, {rightExpr})",
            LangTokenType.And =>
                $"(global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({leftExpr}) && " +
                $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({rightExpr}))",
            LangTokenType.Or =>
                $"(global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({leftExpr}) || " +
                $"global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics.RequireConditionBool({rightExpr}))",
            _ => EmitContractComparison(operation.Opera, leftExpr, rightExpr, operation.Position)
        };
    }

    private string EmitContractComparison(LangTokenType op, string left, string right,
        SourcePosition position = default)
    {
        const string ops = "global::Old8Lang.Runtime.IlSupport.IlDynamicIntrinsics";
        return op switch
        {
            LangTokenType.Equals => $"{ops}.Equal({left}, {right})",
            LangTokenType.NotEquals => $"{ops}.NotEqual({left}, {right})",
            LangTokenType.LessThan => $"{ops}.Less({left}, {right})",
            LangTokenType.LessThanEquals => $"{ops}.LessEqual({left}, {right})",
            LangTokenType.GreaterThan => $"{ops}.Greater({left}, {right})",
            LangTokenType.GreaterThanEquals => $"{ops}.GreaterEqual({left}, {right})",
            _ => throw Unsupported($"规约谓词不支持比较操作 {op}", position)
        };
    }
}
