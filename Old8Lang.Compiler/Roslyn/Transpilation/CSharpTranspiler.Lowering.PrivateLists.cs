using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Lowering;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

/// <summary>
/// 私有列表：只接收列表字面量、且从未逃逸出当前函数的局部变量。其他线程看不到它，
/// <c>Add</c> 不必加锁，槽位也可以直接声明为 <c>List&lt;object?&gt;</c>。
/// </summary>
public sealed partial class CSharpTranspiler
{
    private const string ListType = "global::System.Collections.Generic.List<object?>";

    /// <summary>当前函数体内的私有列表名。</summary>
    private HashSet<string> _privateLists = [];

    private bool IsPrivateList(LangExpression? expression) =>
        expression is LangId id && FindLocal(id.IdName) is { IsPrivateList: true };

    private HashSet<string> FindPrivateLists(FunctionDecl decl)
    {
        if (!_typedLowering || decl.IsAsync || _inAsyncFunction || ContainsYield(decl.Body)) return [];
        var names = new HashSet<string>(StringComparer.Ordinal);
        CollectListLiteralTargets(decl.Body, names);
        foreach (var parameter in decl.Parameters) names.Remove(parameter.IdName);
        names.RemoveWhere(name => _deletedNames.Contains(name) || _lockedNames.Contains(name));
        return names.Count > 0 && new ListEscapeScanner(names).VisitStatement(decl.Body) ? names : [];
    }

    private static void CollectListLiteralTargets(OldStatement? statement, HashSet<string> names)
    {
        switch (statement)
        {
            case SetStatement { Id: { } id, Value: ListLiteralExpression }:
                names.Add(id.IdName);
                break;
            case BlockStatement block:
                foreach (var child in block.OtherStatements) CollectListLiteralTargets(child, names);
                break;
            case IfStatement ifStatement:
                foreach (var child in ifStatement.Children) CollectListLiteralTargets(child.Block, names);
                CollectListLiteralTargets(ifStatement.ElseBlock, names);
                break;
            case WhileStatement whileStatement:
                CollectListLiteralTargets(whileStatement.Block, names);
                break;
            case ForStatement forStatement:
                CollectListLiteralTargets(forStatement.Block, names);
                break;
            case ForInStatement forIn:
                CollectListLiteralTargets(forIn.Body, names);
                break;
        }
    }

    /// <summary>私有列表的元素个数；尚未赋值时按读取或调用 <c>null</c> 报错。</summary>
    private bool TryLowerPrivateListCount(Operation operation, out Lowered lowered)
    {
        lowered = default;
        if (!IsPrivateList(operation.Left)) return false;
        string name, error;
        var position = operation.Position;
        if (operation.Right is LangId member)
        {
            (name, error) = (member.IdName, "NullMember");
        }
        else
        {
            var (method, arguments, namedArguments, callPosition) = ExtractCall(operation.Right!, operation.Position);
            if (arguments.Count != 0 || namedArguments.Count != 0) return false;
            (name, error, position) = (method, "NullReceiver", callPosition);
        }

        if (name is not ("Count" or "Length")) return false;
        lowered = new Lowered(
            $"({EmitIdentifier((LangId)operation.Left!)} ?? throw {FastOps}.{error}(" +
            $"{CSharpLiteralEncoder.String(name)}, {SourceArguments(position)})).Count",
            StaticType.Int);
        return true;
    }

    /// <summary>
    /// 逃逸检查。只认得列出的语法形式，遇到其他节点返回 false，由调用方放弃整个函数；
    /// 候选名出现在不允许的位置时从集合中移除。
    /// </summary>
    private sealed class ListEscapeScanner(HashSet<string> names)
    {
        /// <summary>这些内置方法只读写元素，不返回也不保存列表本身。</summary>
        private static readonly HashSet<string> SafeMethods =
        [
            "Add", "Count", "Length", "IsEmpty", "Contains", "IndexOf", "Clear", "First", "Last", "Pop", "Remove",
            "Insert"
        ];

        /// <summary>位于 lambda 内：任何引用都是捕获。</summary>
        private bool _captured;

        public bool VisitStatement(OldStatement? statement)
        {
            switch (statement)
            {
                case null or BreakStatement or ContinueStatement:
                    return true;
                case SetStatement { DestructuringPattern: null, LeftExpression: null, Id: { } id } set:
                    if (_captured || set.Value is not ListLiteralExpression ||
                        id.AssumptionType?.Trim() is not (null or "" or "list") ||
                        TypeAliasRuntime.MayRequireValidation("list"))
                        names.Remove(id.IdName);
                    return VisitExpression(set.Value);
                case SetStatement
                {
                    DestructuringPattern: null,
                    LeftExpression: IndexExpression or NestedIndexExpression or Operation { Opera: LangTokenType.Dot }
                } set:
                    return VisitExpression(set.LeftExpression) && VisitExpression(set.Value);
                case ReturnStatement { Expression: LangId } when !_captured:
                    // 返回后本函数不再访问该列表。
                    return true;
                case ReturnStatement returnStatement:
                    return VisitExpression(returnStatement.Expression);
                case FuncRunStatement run:
                    return VisitExpression(run.Expression);
                case ThrowStatement throwStatement:
                    return VisitExpression(throwStatement.Expression) && VisitExpression(throwStatement.CauseExpression);
                case BlockStatement block:
                    return block.ImportStatements.Count == 0 && block.OtherStatements.All(VisitStatement);
                case IfStatement ifStatement:
                    return ifStatement.Children.All(child =>
                               VisitExpression(child.Condition) && VisitStatement(child.Block)) &&
                           VisitStatement(ifStatement.ElseBlock);
                case WhileStatement { Invariants.Count: 0 } whileStatement:
                    return VisitExpression(whileStatement.Condition) && VisitStatement(whileStatement.Block);
                case ForStatement forStatement:
                    // 头部的初始化与迭代赋值按 object? 槽位发射，其目标不能是私有列表。
                    if (forStatement.Init.Id is { } counter) names.Remove(counter.IdName);
                    if (forStatement.Operation is SetStatement { Id: { } updated }) names.Remove(updated.IdName);
                    return VisitStatement(forStatement.Init) && VisitExpression(forStatement.Condition) &&
                           VisitStatement(forStatement.Operation) && VisitStatement(forStatement.Block);
                case ForInStatement forIn:
                    foreach (var id in forIn.Ids) names.Remove(id.IdName);
                    return VisitReceiver(forIn.Expression) && VisitExpression(forIn.Filter) &&
                           VisitStatement(forIn.Body);
                default:
                    return false;
            }
        }

        private bool VisitReceiver(LangExpression expression) =>
            (!_captured && expression is LangId) || VisitExpression(expression);

        private bool VisitExpression(LangExpression? expression)
        {
            switch (expression)
            {
                case null or ScalarLiteralExpression or ThisExpression:
                    return true;
                case LangId id:
                    names.Remove(id.IdName);
                    return true;
                case PatternConditionExpression:
                    return false;
                case Operation { Opera: LangTokenType.Dot, Left: { } receiver } member:
                    return VisitMember(receiver, member.Right);
                case Operation operation:
                    return VisitExpression(operation.Left) && VisitExpression(operation.Right);
                case IndexExpression index:
                    return VisitReceiver(index.Target) && VisitExpression(index.Key);
                case NestedIndexExpression nested:
                    return VisitReceiver(nested.Target) && VisitExpression(nested.Index);
                case CallExpression or FunctionCallExpression or Instance:
                    return VisitCall(expression, out _);
                case TernaryExpression ternary:
                    return VisitExpression(ternary.Condition) && VisitExpression(ternary.TrueExpression) &&
                           VisitExpression(ternary.FalseExpression);
                case ListLiteralExpression list:
                    return list.Elements.All(VisitExpression);
                case ArrayLiteralExpression array:
                    return array.Elements.All(VisitExpression);
                case TupleLiteralExpression tuple:
                    return tuple.Elements.All(VisitExpression);
                case DictionaryLiteralExpression dictionary:
                    return dictionary.Items.All(item => item switch
                    {
                        DictionaryKeyValueItem pair => VisitExpression(pair.Key) && VisitExpression(pair.Value),
                        DictionarySpreadItem source => VisitExpression(source.Source),
                        _ => false
                    });
                case StringTemplateValue template:
                    return template.ExpressionList.All(VisitExpression);
                case SpreadElementExpression spread:
                    return VisitExpression(spread.Expression);
                case LambdaExpression lambda:
                    var outer = _captured;
                    _captured = true;
                    foreach (var parameter in lambda.Parameters) names.Remove(parameter.IdName);
                    var known = lambda.Parameters.All(parameter => VisitExpression(parameter.DefaultValue)) &&
                                VisitStatement(lambda.Body);
                    _captured = outer;
                    return known;
                default:
                    return false;
            }
        }

        private bool VisitMember(LangExpression receiver, LangExpression? member)
        {
            if (member is LangId property)
            {
                return !_captured && receiver is LangId && property.IdName is "Count" or "Length" ||
                       VisitExpression(receiver);
            }

            return member is CallExpression or FunctionCallExpression or Instance &&
                   VisitCall(member, out var method) &&
                   ((!_captured && receiver is LangId && SafeMethods.Contains(method)) || VisitExpression(receiver));
        }

        private bool VisitCall(LangExpression call, out string method)
        {
            method = string.Empty;
            switch (call)
            {
                case CallExpression { Initializers: not { Count: > 0 } } item:
                    method = item.Id.IdName;
                    names.Remove(method);
                    return VisitArguments(item.Arguments, item.NamedArguments);
                case FunctionCallExpression { Initializers: not { Count: > 0 } } item:
                    method = (item.FunctionExpression as LangId)?.IdName ?? string.Empty;
                    return VisitExpression(item.FunctionExpression) &&
                           VisitArguments(item.Arguments, item.NamedArguments);
                case Instance { Initializers: not { Count: > 0 } } item:
                    method = item.Id.IdName;
                    names.Remove(method);
                    return VisitArguments(item.Ids, item.NamedArgs);
                default:
                    return false;
            }
        }

        private bool VisitArguments(IEnumerable<LangExpression> arguments, IEnumerable<NamedArgument> namedArguments) =>
            arguments.All(VisitExpression) && namedArguments.All(argument => VisitExpression(argument.Value));
    }
}
