using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void DeclareHoistedLocals(CSharpSourceWriter writer, BlockStatement body)
    {
        var names = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var statement in body.ImportStatements.Concat(body.OtherStatements))
        {
            if (statement is TryStatement)
            {
                CollectHoistedNames(statement, names);
            }
        }

        foreach (var statement in body.ImportStatements.Concat(body.OtherStatements))
        {
            if (statement is SetStatement { Id: { } id })
            {
                names.Remove(id.IdName);
            }
        }

        DeclareHoistedNames(writer, names);
    }

    private void DeclareTryHoistedLocals(CSharpSourceWriter writer, BlockStatement body)
    {
        var names = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var statement in body.ImportStatements.Concat(body.OtherStatements))
        {
            if (statement is TryStatement)
            {
                CollectHoistedNames(statement, names);
            }
        }

        DeclareHoistedNames(writer, names);
    }

    private void DeclareHoistedNames(CSharpSourceWriter writer, Dictionary<string, string?> names)
    {
        foreach (var (name, annotation) in names)
        {
            if (name == "_" || FindLocal(name) is not null || _plan.TopLevel.ContainsKey(name)) continue;
            if (_imports.Variables.ContainsKey(name)) continue;
            if (_currentClassName is not null && _classes.TryGetValue(_currentClassName, out var currentClass) &&
                TryFindMember(currentClass, name, out var field, out _, out _) && field is not null)
            {
                continue;
            }

            DeclareLocal(writer, name, annotation);
        }
    }

    private void CollectHoistedNames(OldStatement statement, Dictionary<string, string?> names)
    {
        switch (statement)
        {
            case SetStatement set:
                CollectSetTargets(set, names);
                break;
            case BlockStatement block:
                foreach (var child in block.ImportStatements.Concat(block.OtherStatements))
                    CollectHoistedNames(child, names);
                break;
            case IfStatement ifStatement:
                foreach (var child in ifStatement.Children) CollectHoistedNames(child.Block, names);
                if (ifStatement.ElseBlock is not null) CollectHoistedNames(ifStatement.ElseBlock, names);
                break;
            case WhileStatement whileStatement:
                CollectHoistedNames(whileStatement.Block, names);
                break;
            case ForStatement forStatement:
                CollectHoistedNames(forStatement.Block, names);
                break;
            case ForInStatement forIn:
                CollectHoistedNames(forIn.Body, names);
                break;
            case AsyncForInStatement asyncFor:
                CollectHoistedNames(asyncFor.Body, names);
                break;
            case TryStatement tryStatement:
                CollectHoistedNames(tryStatement.TryBlock, names);
                foreach (var clause in tryStatement.CatchClauses)
                {
                    var bound = clause.BoundName;
                    CollectHoistedNames(clause.Body, names);
                    if (!string.IsNullOrEmpty(bound)) names.Remove(bound);
                }

                if (tryStatement.ElseBlock is not null) CollectHoistedNames(tryStatement.ElseBlock, names);
                if (tryStatement.FinallyBlock is not null) CollectHoistedNames(tryStatement.FinallyBlock, names);
                break;
            case SwitchStatement switchStatement:
                foreach (var switchCase in switchStatement.SwitchCaseList)
                    CollectHoistedNames(switchCase.BlockStatement, names);
                if (switchStatement.DefaultBlockStatement is not null)
                    CollectHoistedNames(switchStatement.DefaultBlockStatement, names);
                break;
            case UsingStatement usingStatement:
                CollectHoistedNames(usingStatement.BlockStatement, names);
                break;
            case DeferStatement deferStatement:
                CollectHoistedNames(deferStatement.Statement, names);
                break;
            case FuncInit or AsyncFuncInit or ClassInit or ExtensionDeclaration:
                break;
        }
    }

    private void CollectSetTargets(SetStatement set, Dictionary<string, string?> names)
    {
        if (set.Id is { } id && id.IdName != "_")
        {
            AddHoistedName(names, id.IdName, id.AssumptionType);
        }

        if (set.DestructuringPattern is { } pattern)
        {
            foreach (var target in pattern.Targets)
            {
                if (!target.IsDiscard) AddHoistedName(names, target.Name, null);
            }

            if (!pattern.Rest.IsDiscard) AddHoistedName(names, pattern.Rest.Name, null);
        }

        if (set.LeftExpression is TupleLiteralExpression tuple)
        {
            CollectTupleTargets(tuple, names);
        }

        if (set.LeftExpression is Operation { Left: LangId { IdName: "array_destruct" or "object_destruct" } } operation)
        {
            var text = operation.Right?.ToString() ?? string.Empty;
            foreach (var raw in text.Split(','))
            {
                var part = raw.Trim();
                if (part.Length == 0) continue;
                var alias = part.Split(':', 2, StringSplitOptions.TrimEntries)[^1];
                if (alias.Length > 0 && alias != "_" && alias.All(c => char.IsLetterOrDigit(c) || c == '_'))
                {
                    AddHoistedName(names, alias, null);
                }
            }
        }
    }

    private static void CollectTupleTargets(TupleLiteralExpression tuple, Dictionary<string, string?> names)
    {
        foreach (var element in tuple.Elements)
        {
            switch (element)
            {
                case LangId id when id.IdName != "_":
                    AddHoistedName(names, id.IdName, id.AssumptionType);
                    break;
                case TupleLiteralExpression nested:
                    CollectTupleTargets(nested, names);
                    break;
            }
        }
    }

    private static void AddHoistedName(Dictionary<string, string?> names, string name, string? annotation)
    {
        if (!names.TryGetValue(name, out var existing) || string.IsNullOrWhiteSpace(existing))
        {
            names[name] = annotation;
        }
    }
}
