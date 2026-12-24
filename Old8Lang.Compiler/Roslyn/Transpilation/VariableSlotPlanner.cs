using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

/// <summary>变量槽类别。</summary>
public enum VariableSlotKind
{
    /// <summary>单态强类型标量槽。</summary>
    MonomorphicTyped,
    /// <summary>多态 object? 槽。</summary>
    PolymorphicObject
}

/// <summary>单个变量的槽位规划结果。</summary>
public sealed record VariableSlotInfo(
    string Name,
    string CSharpType,
    VariableSlotKind Kind,
    bool HasDeletion);

/// <summary>顶层作用域槽位规划结果。</summary>
public sealed class VariableSlotPlan(IReadOnlyDictionary<string, VariableSlotInfo> topLevel)
{
    public IReadOnlyDictionary<string, VariableSlotInfo> TopLevel { get; } = topLevel;
}

/// <summary>
/// R1 变量槽规划器：按声明注解与赋值表达式静态类型划分单态强类型槽与多态 object? 槽，
/// 并记录 del 变量以生成存活守卫。
/// </summary>
public static class VariableSlotPlanner
{
    private static readonly HashSet<string> ScalarTypes = ["int", "double", "bool", "string", "char"];

    public static VariableSlotPlan Plan(BlockStatement program)
    {
        var topLevelNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var statement in program.ImportStatements.Concat(program.OtherStatements))
        {
            CollectTopLevelNames(statement, topLevelNames);
        }

        var assignments = new Dictionary<string, List<SetStatement>>(StringComparer.Ordinal);
        var deletions = new HashSet<string>(StringComparer.Ordinal);
        var destructured = new HashSet<string>(StringComparer.Ordinal);
        foreach (var statement in program.ImportStatements.Concat(program.OtherStatements))
        {
            CollectAssignments(statement, topLevelNames, assignments, deletions);
            CollectDestructuredTargets(statement, destructured);
        }

        var result = new Dictionary<string, VariableSlotInfo>(StringComparer.Ordinal);
        foreach (var name in topLevelNames)
        {
            var annotation = assignments.TryGetValue(name, out var list)
                ? list.Select(set => NormalizeAnnotation(set.Id?.AssumptionType)).FirstOrDefault(type => type is not null)
                : null;
            var inferred = InferVariableType(name, assignments, result, annotation);
            var polymorphicDestructure = destructured.Contains(name) && annotation is null;
            var csharpType = inferred is not null && ScalarTypes.Contains(inferred) && !deletions.Contains(name) &&
                             !polymorphicDestructure
                ? inferred
                : "object?";
            var kind = csharpType == "object?" ? VariableSlotKind.PolymorphicObject : VariableSlotKind.MonomorphicTyped;
            result[name] = new VariableSlotInfo(name, csharpType, kind, deletions.Contains(name));
        }

        return new VariableSlotPlan(result);
    }

    private static string? InferVariableType(
        string name,
        Dictionary<string, List<SetStatement>> assignments,
        Dictionary<string, VariableSlotInfo> resolved,
        string? annotation)
    {
        if (annotation is not null)
        {
            return annotation;
        }

        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (variable, info) in resolved)
        {
            env[variable] = info.CSharpType;
        }

        string? common = null;
        if (!assignments.TryGetValue(name, out var sets))
        {
            return null;
        }

        foreach (var set in sets)
        {
            var inferred = InferExpression(set.Value, env);
            if (inferred is null || !ScalarTypes.Contains(inferred))
            {
                return null;
            }

            if (common is null)
            {
                common = inferred;
            }
            else if (common != inferred)
            {
                if ((common == "int" && inferred == "double") || (common == "double" && inferred == "int"))
                {
                    common = "double";
                }
                else
                {
                    return null;
                }
            }
        }

        if (common is not null)
        {
            env[name] = common;
        }

        return common;
    }

    private static string? InferExpression(LangExpression expression, Dictionary<string, string> env)
    {
        switch (expression)
        {
            case ScalarLiteralExpression literal:
                return literal.Kind switch
                {
                    LiteralKind.Int => "int",
                    LiteralKind.Double => "double",
                    LiteralKind.Bool => "bool",
                    LiteralKind.String or LiteralKind.RawString => "string",
                    LiteralKind.Char => "char",
                    LiteralKind.Null => null,
                    _ => null
                };
            case LangId id:
                return env.TryGetValue(id.IdName, out var type) ? type : null;
            case Operation operation:
                return InferOperation(operation, env);
            default:
                return null;
        }
    }

    private static string? InferOperation(Operation operation, Dictionary<string, string> env)
    {
        if (operation.Left is null)
        {
            var right = operation.Right is null ? null : InferExpression(operation.Right, env);
            return operation.Opera switch
            {
                LangTokenType.Minus when right is "int" or "double" => right,
                LangTokenType.Exclamation when right == "bool" => "bool",
                _ => null
            };
        }

        var left = InferExpression(operation.Left, env);
        var rhs = InferExpression(operation.Right ?? throw new InvalidOperationException(), env);
        if (left is null || rhs is null)
        {
            return null;
        }

        return operation.Opera switch
        {
            LangTokenType.Plus when left == "string" && rhs == "string" => "string",
            LangTokenType.Plus or LangTokenType.Minus or LangTokenType.Star
                or LangTokenType.Slash or LangTokenType.Percent
                when left is "int" or "double" && rhs is "int" or "double"
                => left == "double" || rhs == "double" ? "double" : "int",
            LangTokenType.LessThan or LangTokenType.LessThanEquals
                or LangTokenType.GreaterThan or LangTokenType.GreaterThanEquals
                or LangTokenType.Equals or LangTokenType.NotEquals when left == rhs => "bool",
            LangTokenType.And or LangTokenType.Or when left == "bool" && rhs == "bool" => "bool",
            _ => null
        };
    }

    private static string? NormalizeAnnotation(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation))
        {
            return null;
        }

        var trimmed = annotation.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed["const ".Length..].Trim();
        }

        return ScalarTypes.Contains(trimmed) ? trimmed : null;
    }

    private static void CollectDestructuredTargets(OldStatement statement, HashSet<string> names)
    {
        switch (statement)
        {
            case SetStatement set:
                if (set.DestructuringPattern is { } pattern)
                {
                    foreach (var target in pattern.Targets)
                        if (!target.IsDiscard) names.Add(target.Name);
                    if (!pattern.Rest.IsDiscard) names.Add(pattern.Rest.Name);
                }

                if (set.LeftExpression is Operation { Left: LangId { IdName: "array_destruct" } } arrayOp)
                {
                    foreach (var name in (arrayOp.Right?.ToString() ?? string.Empty).Split(','))
                    {
                        var trimmed = name.Trim();
                        if (trimmed is not ("null" or "" or "_")) names.Add(trimmed);
                    }
                }
                else if (set.LeftExpression is Operation { Left: LangId { IdName: "object_destruct" } } objectOp)
                {
                    foreach (var property in (objectOp.Right?.ToString() ?? string.Empty).Split(','))
                    {
                        var parts = property.Split(':', 2, StringSplitOptions.TrimEntries);
                        var target = parts.Length > 1 ? parts[1] : parts[0];
                        if (!string.IsNullOrEmpty(target) && target != "_") names.Add(target);
                    }
                }
                else if (set.LeftExpression is TupleLiteralExpression tuple)
                {
                    CollectTupleNames(tuple.Elements, names);
                }

                break;
            case BlockStatement block:
                foreach (var child in block.ImportStatements.Concat(block.OtherStatements))
                    CollectDestructuredTargets(child, names);
                break;
            case IfStatement ifStatement:
                foreach (var child in ifStatement.Children) CollectDestructuredTargets(child.Block, names);
                if (ifStatement.ElseBlock is not null) CollectDestructuredTargets(ifStatement.ElseBlock, names);
                break;
            case WhileStatement whileStatement:
                CollectDestructuredTargets(whileStatement.Block, names);
                break;
            case ForStatement forStatement:
                CollectDestructuredTargets(forStatement.Block, names);
                break;
            case ForInStatement forIn:
                CollectDestructuredTargets(forIn.Body, names);
                break;
            case FuncInit func:
                CollectDestructuredTargets(func.Body, names);
                break;
            case AsyncFuncInit asyncFunc:
                CollectDestructuredTargets(asyncFunc.Body, names);
                break;
            case TryStatement tryStatement:
                CollectDestructuredTargets(tryStatement.TryBlock, names);
                foreach (var clause in tryStatement.CatchClauses) CollectDestructuredTargets(clause.Body, names);
                if (tryStatement.ElseBlock is not null) CollectDestructuredTargets(tryStatement.ElseBlock, names);
                if (tryStatement.FinallyBlock is not null) CollectDestructuredTargets(tryStatement.FinallyBlock, names);
                break;
        }
    }

    private static void CollectTopLevelNames(OldStatement statement, HashSet<string> names)
    {
        switch (statement)
        {
            case SetStatement set:
                CollectSetTargetNames(set, names);
                return;
            case TryStatement tryStatement:
                CollectScopeTransparentNames(tryStatement, names);
                return;
            case SwitchStatement switchStatement:
                CollectScopeTransparentNames(switchStatement, names);
                return;
            case SelectStatement selectStatement:
                CollectScopeTransparentNames(selectStatement, names);
                return;
        }
    }

    private static void CollectScopeTransparentNames(OldStatement statement, HashSet<string> names)
    {
        switch (statement)
        {
            case SetStatement set:
                CollectSetTargetNames(set, names);
                return;
            case BlockStatement block:
                foreach (var child in block.ImportStatements.Concat(block.OtherStatements))
                    CollectScopeTransparentNames(child, names);
                return;
            case TryStatement tryStatement:
                CollectScopeTransparentNames(tryStatement.TryBlock, names);
                foreach (var clause in tryStatement.CatchClauses)
                    CollectScopeTransparentNames(clause.Body, names);
                if (tryStatement.ElseBlock is not null)
                    CollectScopeTransparentNames(tryStatement.ElseBlock, names);
                if (tryStatement.FinallyBlock is not null)
                    CollectScopeTransparentNames(tryStatement.FinallyBlock, names);
                return;
            case SwitchStatement switchStatement:
                foreach (var switchCase in switchStatement.SwitchCaseList)
                    CollectScopeTransparentNames(switchCase.BlockStatement, names);
                if (switchStatement.DefaultBlockStatement is not null)
                    CollectScopeTransparentNames(switchStatement.DefaultBlockStatement, names);
                return;
            case SelectStatement selectStatement:
                foreach (var selectCase in selectStatement.Cases)
                    CollectScopeTransparentNames(selectCase.BlockStatement, names);
                if (selectStatement.DefaultCase is not null)
                    CollectScopeTransparentNames(selectStatement.DefaultCase, names);
                return;
        }
    }

    /// <summary>
    /// 收集一条赋值写入的全部变量名。固定数组与对象解构的目标被解析器合并在同一个 <see cref="LangId"/> 中
    /// （如 <c>add,other</c>、<c>x:add,y:other</c>），需要识别写入目标的分析都应经此拆分。
    /// </summary>
    internal static void CollectSetTargetNames(SetStatement set, HashSet<string> names)
    {
        if (set.Id is { } id && id.IdName != "_") names.Add(id.IdName);
        if (set.DestructuringPattern is { } pattern)
        {
            foreach (var target in pattern.Targets)
                if (!target.IsDiscard) names.Add(target.Name);
            if (!pattern.Rest.IsDiscard) names.Add(pattern.Rest.Name);
        }

        if (set.LeftExpression is Operation { Left: LangId { IdName: "array_destruct" } } arrayOp)
        {
            foreach (var name in (arrayOp.Right?.ToString() ?? string.Empty).Split(','))
            {
                var trimmed = name.Trim();
                if (trimmed is not ("null" or "" or "_")) names.Add(trimmed);
            }
        }
        else if (set.LeftExpression is Operation { Left: LangId { IdName: "object_destruct" } } objectOp)
        {
            foreach (var property in (objectOp.Right?.ToString() ?? string.Empty).Split(','))
            {
                var parts = property.Split(':', 2, StringSplitOptions.TrimEntries);
                var target = parts.Length > 1 ? parts[1] : parts[0];
                if (!string.IsNullOrEmpty(target) && target != "_") names.Add(target);
            }
        }
        else if (set.LeftExpression is TupleLiteralExpression tuple)
        {
            CollectTupleNames(tuple.Elements, names);
        }
    }

    private static void CollectTupleNames(IReadOnlyList<LangExpression> elements, HashSet<string> names)
    {
        foreach (var element in elements)
        {
            switch (element)
            {
                case LangId id when id.IdName != "_":
                    names.Add(id.IdName);
                    break;
                case TupleLiteralExpression nested:
                    CollectTupleNames(nested.Elements, names);
                    break;
            }
        }
    }

    private static void CollectAssignments(
        OldStatement statement,
        HashSet<string> topLevelNames,
        Dictionary<string, List<SetStatement>> assignments,
        HashSet<string> deletions,
        bool insideFunctionScope = false)
    {
        switch (statement)
        {
            case SetStatement { Id: { } id } set:
                // 函数/lambda 内带类型注解的赋值是局部声明，不参与顶层槽位类型与注解推断。
                if (id.IdName != "_" && topLevelNames.Contains(id.IdName) &&
                    (!insideFunctionScope || string.IsNullOrWhiteSpace(id.AssumptionType)))
                {
                    if (!assignments.TryGetValue(id.IdName, out var list))
                    {
                        list = [];
                        assignments[id.IdName] = list;
                    }

                    list.Add(set);
                }

                if (set.Value is not null)
                    CollectAssignmentsFromExpression(set.Value, topLevelNames, assignments, deletions,
                        insideFunctionScope);
                break;
            case DelStatement { Id.IdName: var deletedName } when topLevelNames.Contains(deletedName):
                deletions.Add(deletedName);
                break;
            case BlockStatement block:
                foreach (var child in block.ImportStatements.Concat(block.OtherStatements))
                {
                    CollectAssignments(child, topLevelNames, assignments, deletions, insideFunctionScope);
                }

                break;
            case IfStatement ifStatement:
                foreach (var child in ifStatement.Children)
                {
                    CollectAssignments(child.Block, topLevelNames, assignments, deletions, insideFunctionScope);
                }

                if (ifStatement.ElseBlock is not null)
                {
                    CollectAssignments(ifStatement.ElseBlock, topLevelNames, assignments, deletions, insideFunctionScope);
                }

                break;
            case WhileStatement whileStatement:
                CollectAssignments(whileStatement.Block, topLevelNames, assignments, deletions, insideFunctionScope);
                break;
            case ForStatement forStatement:
                CollectAssignments(forStatement.Init, topLevelNames, assignments, deletions, insideFunctionScope);
                CollectAssignments(forStatement.Operation, topLevelNames, assignments, deletions, insideFunctionScope);
                CollectAssignments(forStatement.Block, topLevelNames, assignments, deletions, insideFunctionScope);
                break;
            case ForInStatement forIn:
                CollectAssignments(forIn.Body, topLevelNames, assignments, deletions, insideFunctionScope);
                break;
            case FuncInit func:
                CollectAssignments(func.Body, topLevelNames, assignments, deletions, insideFunctionScope: true);
                break;
            case AsyncFuncInit asyncFunc:
                CollectAssignments(asyncFunc.Body, topLevelNames, assignments, deletions, insideFunctionScope: true);
                break;
            case TryStatement tryStatement:
                CollectAssignments(tryStatement.TryBlock, topLevelNames, assignments, deletions, insideFunctionScope);
                foreach (var clause in tryStatement.CatchClauses)
                    CollectAssignments(clause.Body, topLevelNames, assignments, deletions, insideFunctionScope);
                if (tryStatement.ElseBlock is not null)
                    CollectAssignments(tryStatement.ElseBlock, topLevelNames, assignments, deletions, insideFunctionScope);
                if (tryStatement.FinallyBlock is not null)
                    CollectAssignments(tryStatement.FinallyBlock, topLevelNames, assignments, deletions, insideFunctionScope);
                break;
            case SwitchStatement switchStatement:
                foreach (var switchCase in switchStatement.SwitchCaseList)
                    CollectAssignments(switchCase.BlockStatement, topLevelNames, assignments, deletions, insideFunctionScope);
                if (switchStatement.DefaultBlockStatement is not null)
                    CollectAssignments(switchStatement.DefaultBlockStatement, topLevelNames, assignments, deletions, insideFunctionScope);
                break;
            case SelectStatement selectStatement:
                foreach (var selectCase in selectStatement.Cases)
                    CollectAssignments(selectCase.BlockStatement, topLevelNames, assignments, deletions, insideFunctionScope);
                if (selectStatement.DefaultCase is not null)
                    CollectAssignments(selectStatement.DefaultCase, topLevelNames, assignments, deletions, insideFunctionScope);
                break;
            case UsingStatement usingStatement:
                CollectAssignments(usingStatement.BlockStatement, topLevelNames, assignments, deletions, insideFunctionScope);
                break;
            case DeferStatement deferStatement:
                CollectAssignments(deferStatement.Statement, topLevelNames, assignments, deletions, insideFunctionScope);
                break;
            case AsyncForInStatement asyncForIn:
                CollectAssignments(asyncForIn.Body, topLevelNames, assignments, deletions, insideFunctionScope);
                break;
        }
    }

    private static void CollectAssignmentsFromExpression(
        LangExpression expression,
        HashSet<string> topLevelNames,
        Dictionary<string, List<SetStatement>> assignments,
        HashSet<string> deletions,
        bool insideFunctionScope = false)
    {
        switch (expression)
        {
            case LambdaExpression lambda:
                CollectAssignments(lambda.Body, topLevelNames, assignments, deletions,
                    insideFunctionScope: true);
                break;
            case FunctionCallExpression call:
                CollectAssignmentsFromExpression(call.FunctionExpression, topLevelNames, assignments, deletions,
                    insideFunctionScope);
                foreach (var argument in call.Arguments)
                    CollectAssignmentsFromExpression(argument, topLevelNames, assignments, deletions,
                        insideFunctionScope);
                break;
            case CallExpression call:
                foreach (var argument in call.Arguments)
                    CollectAssignmentsFromExpression(argument, topLevelNames, assignments, deletions,
                        insideFunctionScope);
                break;
            case Instance instance:
                foreach (var argument in instance.Ids)
                    CollectAssignmentsFromExpression(argument, topLevelNames, assignments, deletions,
                        insideFunctionScope);
                break;
            case Operation { Left: not null, Right: not null } operation:
                CollectAssignmentsFromExpression(operation.Left, topLevelNames, assignments, deletions,
                    insideFunctionScope);
                CollectAssignmentsFromExpression(operation.Right, topLevelNames, assignments, deletions,
                    insideFunctionScope);
                break;
            case Operation { Left: null, Right: not null } operation:
                CollectAssignmentsFromExpression(operation.Right, topLevelNames, assignments, deletions,
                    insideFunctionScope);
                break;
            case Operation { Left: not null, Right: null } operation:
                CollectAssignmentsFromExpression(operation.Left, topLevelNames, assignments, deletions,
                    insideFunctionScope);
                break;
            case DictionaryLiteralExpression dictionary:
                foreach (var item in dictionary.Items)
                {
                    if (item is DictionaryKeyValueItem pair)
                    {
                        CollectAssignmentsFromExpression(pair.Key, topLevelNames, assignments, deletions,
                            insideFunctionScope);
                        CollectAssignmentsFromExpression(pair.Value, topLevelNames, assignments, deletions,
                            insideFunctionScope);
                    }
                    else if (item is DictionarySpreadItem spread)
                        CollectAssignmentsFromExpression(spread.Source, topLevelNames, assignments, deletions,
                            insideFunctionScope);
                }
                break;
            case DictionaryComprehensionExpression comprehension:
                foreach (var clause in comprehension.Clauses)
                {
                    CollectAssignmentsFromExpression(clause.Iterable, topLevelNames, assignments, deletions,
                        insideFunctionScope);
                    if (clause.Condition is not null)
                        CollectAssignmentsFromExpression(clause.Condition, topLevelNames, assignments, deletions,
                            insideFunctionScope);
                }
                CollectAssignmentsFromExpression(comprehension.Key, topLevelNames, assignments, deletions,
                    insideFunctionScope);
                CollectAssignmentsFromExpression(comprehension.Value, topLevelNames, assignments, deletions,
                    insideFunctionScope);
                break;
            case ChainedComparisonExpression chain:
                foreach (var operand in chain.Operands)
                    CollectAssignmentsFromExpression(operand, topLevelNames, assignments, deletions,
                        insideFunctionScope);
                break;
        }
    }
}
