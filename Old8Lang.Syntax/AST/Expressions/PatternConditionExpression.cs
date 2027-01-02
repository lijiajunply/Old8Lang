using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Expression;

/// <summary>if/elif 条件中的类型或结构模式判定；成功后把绑定写进当前分支作用域。</summary>
public sealed class PatternConditionExpression : Operation
{
    public PatternConditionExpression(
        LangExpression value,
        string? typeName,
        string? bindingName,
        StructuralPattern? structure,
        SourcePosition position = default)
        : base(value, LangTokenType.Is, null, position)
    {
        MatchedValue = value;
        TypeName = typeName;
        BindingName = bindingName;
        Structure = structure;
    }

    public LangExpression MatchedValue { get; }
    public string? TypeName { get; internal set; }
    public string? BindingName { get; }
    public StructuralPattern? Structure { get; }

    public IReadOnlyList<string> BindingNames
    {
        get
        {
            if (Structure is not null)
            {
                var names = new List<string>();
                CollectNames(Structure, names);
                return names;
            }
            if (TypeName is not null && !string.IsNullOrEmpty(BindingName) && BindingName != "_")
                return [BindingName];
            return [];
        }
    }

    private static void CollectNames(StructuralPattern? pattern, List<string> names)
    {
        switch (pattern)
        {
            case StructuralBindingPattern binding:
                names.Add(binding.Name);
                break;
            case StructuralObjectPattern objectPattern:
                foreach (var field in objectPattern.Fields)
                    CollectNames(field.Target, names);
                break;
            case StructuralListPattern listPattern:
                foreach (var element in listPattern.Elements)
                    CollectNames(element, names);
                if (listPattern.Rest is { IsDiscard: false } rest)
                    names.Add(rest.Name);
                break;
            case StructuralUnionPattern unionPattern:
                foreach (var payload in unionPattern.PayloadPatterns)
                    CollectNames(payload, names);
                break;
            case StructuralTypePattern typePattern:
                if (!string.IsNullOrEmpty(typePattern.BindingName) && typePattern.BindingName != "_")
                    names.Add(typePattern.BindingName);
                break;
            case StructuralTuplePattern tuplePattern:
                foreach (var element in tuplePattern.Elements)
                    CollectNames(element, names);
                break;
            case StructuralOrPattern orPattern:
                if (orPattern.Alternatives.Count > 0)
                    CollectNames(orPattern.Alternatives[0], names);
                break;
        }
    }

    public override string ToString() =>
        Structure is not null
            ? $"{MatchedValue} is <pattern>"
            : BindingName is null
                ? $"{MatchedValue} is {TypeName}"
                : $"{MatchedValue} is {BindingName}:{TypeName}";
}
