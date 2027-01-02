using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser.Core;

namespace Old8Lang.LangParser.Parsers;

/// <summary>函数/Lambda 解析后的形参列表：供调用入口绑定的参数、需要登记到函数体作用域的名字，以及函数体首行的解构赋值语句。</summary>
internal sealed class ParsedParameterList
{
    public List<LangId> Parameters { get; } = [];
    public List<string> DeclaredNames { get; } = [];
    public HashSet<string> DestructuredNames { get; } = new(StringComparer.Ordinal);
    public List<OldStatement> DestructuringStatements { get; } = [];

    public void ApplyTo(BlockStatement block)
    {
        if (DestructuringStatements.Count == 0) return;
        block.OtherStatements.InsertRange(0, DestructuringStatements);
    }
}

/// <summary>
/// 把形参位置的元组/对象/数组解构模式降级为「隐藏形参 + 函数体首行的既有解构赋值语句」。
/// 解释器、IL 与虚拟机因此共享同一份解构运行时语义，不需要各自的参数绑定分支。
/// </summary>
internal static class ParameterPatternLowerer
{
    public static void Lower(StructuralPattern pattern, LangId source, ParserContext context,
        List<OldStatement> statements)
    {
        switch (pattern)
        {
            case StructuralBindingPattern binding:
                if (binding.Name == "_")
                {
                    statements.Add(Discard(source, binding.Position));
                    return;
                }

                statements.Add(new SetStatement(
                    new LangId(binding.Name, position: binding.Position), source, binding.Position));
                return;

            case StructuralTypePattern typed:
            {
                if (string.IsNullOrEmpty(typed.BindingName) || typed.BindingName == "_")
                {
                    var ignored = new LangId(context.CreateTempName("pd"), typed.TypeName, position: typed.Position);
                    statements.Add(new SetStatement(ignored, source, typed.Position));
                    return;
                }

                statements.Add(new SetStatement(
                    new LangId(typed.BindingName, typed.TypeName, position: typed.Position), source, typed.Position));
                return;
            }

            case StructuralWildcardPattern wildcard:
                statements.Add(Discard(source, wildcard.Position));
                return;

            case StructuralTuplePattern tuple:
            {
                var elements = new List<LangExpression>();
                var pending = new List<(StructuralPattern Target, LangId Temp)>();
                foreach (var element in tuple.Elements)
                {
                    if (element is StructuralWildcardPattern or StructuralBindingPattern { Name: "_" })
                    {
                        elements.Add(new LangId("_", position: element.Position));
                        continue;
                    }

                    var temp = new LangId(context.CreateTempName("pd"), position: element.Position);
                    elements.Add(temp);
                    pending.Add((element, temp));
                }

                statements.Add(new SetStatement(
                    new TupleLiteralExpression(elements, position: tuple.Position), source, tuple.Position));
                foreach (var (target, temp) in pending)
                    Lower(target, temp, context, statements);
                return;
            }

            case StructuralObjectPattern obj:
            {
                var properties = new List<string>();
                var pending = new List<(StructuralPattern Target, LangId Temp)>();
                foreach (var field in obj.Fields)
                {
                    switch (field.Target)
                    {
                        case StructuralBindingPattern binding when binding.Name != "_":
                            properties.Add($"{field.MemberName}:{binding.Name}");
                            break;
                        case StructuralWildcardPattern:
                        case StructuralBindingPattern { Name: "_" }:
                            properties.Add($"{field.MemberName}:_");
                            break;
                        default:
                        {
                            var temp = new LangId(context.CreateTempName("pd"), position: field.Position);
                            properties.Add($"{field.MemberName}:{temp.IdName}");
                            pending.Add((field.Target, temp));
                            break;
                        }
                    }
                }

                var destruct = new Operation(
                    new LangId("object_destruct", position: obj.Position),
                    LangTokenType.LeftBrace,
                    new LangId(string.Join(",", properties), position: obj.Position),
                    obj.Position);
                statements.Add(new SetStatement(destruct, source, obj.Position));
                foreach (var (target, temp) in pending)
                    Lower(target, temp, context, statements);
                return;
            }

            case StructuralListPattern list:
            {
                if (list.Rest is null)
                {
                    var names = new List<string>();
                    var pending = new List<(StructuralPattern Target, LangId Temp)>();
                    foreach (var element in list.Elements)
                    {
                        if (element is StructuralWildcardPattern or StructuralBindingPattern { Name: "_" })
                        {
                            names.Add("null");
                            continue;
                        }

                        if (element is StructuralBindingPattern binding and not { Name: "_" })
                        {
                            names.Add(binding.Name);
                            continue;
                        }

                        var temp = new LangId(context.CreateTempName("pd"), position: element.Position);
                        names.Add(temp.IdName);
                        pending.Add((element, temp));
                    }

                    var destruct = new Operation(
                        new LangId("array_destruct", position: list.Position),
                        LangTokenType.LeftBracket,
                        new LangId(string.Join(",", names), position: list.Position),
                        list.Position);
                    statements.Add(new SetStatement(destruct, source, list.Position));
                    foreach (var (target, temp) in pending)
                        Lower(target, temp, context, statements);
                    return;
                }

                var targets = new List<DestructuringTarget>();
                var restPending = new List<(StructuralPattern Target, LangId Temp)>();
                foreach (var element in list.Elements)
                {
                    if (element is StructuralWildcardPattern or StructuralBindingPattern { Name: "_" })
                    {
                        targets.Add(new DestructuringTarget("_", element.Position));
                        continue;
                    }

                    if (element is StructuralBindingPattern binding and not { Name: "_" })
                    {
                        targets.Add(new DestructuringTarget(binding.Name, element.Position));
                        continue;
                    }

                    var temp = new LangId(context.CreateTempName("pd"), position: element.Position);
                    targets.Add(new DestructuringTarget(temp.IdName, element.Position));
                    restPending.Add((element, temp));
                }

                var rest = new DestructuringRestTarget(list.Rest.Name, list.Rest.Position);
                statements.Add(new SetStatement(
                    new ArrayDestructuringPattern(targets, rest, list.Position), source, list.Position));
                foreach (var (target, temp) in restPending)
                    Lower(target, temp, context, statements);
                return;
            }

            default:
                throw new Old8Lang.Error.SyntaxError(pattern.Position,
                    $"参数解构不支持模式类型 {pattern.GetType().Name}");
        }
    }

    private static SetStatement Discard(LangId source, SourcePosition position) =>
        new(new LangId("_", position: position), source, position);
}
