using Old8Lang.AST.Visitor;
using Old8Lang.Syntax;

namespace Old8Lang.AST.Statement;

/// <summary>字面量类型中的一个精确值约束。</summary>
public sealed record TypeAliasLiteralConstraint(LiteralKind Kind, object? Value, SourcePosition Position);

/// <summary>模块级类型声明：透明类型别名、字面量类型、精化类型或强类型别名。</summary>
public sealed class TypeAliasDeclaration : OldStatement
{
    public TypeAliasDeclaration(
        string name,
        IReadOnlyList<string> typeParameters,
        string targetType,
        IReadOnlyList<TypeAliasLiteralConstraint> literals,
        IReadOnlyList<string> broadTypes,
        LangExpression? refinement,
        bool isDistinct,
        string? baseType,
        SourcePosition position = default) : base(position)
    {
        Name = name;
        TypeParameters = [.. typeParameters];
        TargetType = targetType;
        Literals = [.. literals];
        BroadTypes = [.. broadTypes];
        Refinement = refinement;
        IsDistinct = isDistinct;
        BaseType = baseType;
        Identity = $"{position.FileName ?? ""}#{name}@{position.Line}:{position.Column}";
    }

    public string Name { get; }
    public IReadOnlyList<string> TypeParameters { get; }
    public string TargetType { get; internal set; }
    public IReadOnlyList<TypeAliasLiteralConstraint> Literals { get; }
    public IReadOnlyList<string> BroadTypes { get; private set; }
    public LangExpression? Refinement { get; }
    public bool IsDistinct { get; }
    public string? BaseType { get; internal set; }
    public string Identity { get; }

    /// <summary>模块别名改写时同步替换记录的基础类型集合（仅保留单个声明基准类型）。</summary>
    internal void RewriteBroadTypes(string rewrittenBaseType)
    {
        if (BroadTypes.Count == 1)
            BroadTypes = [rewrittenBaseType];
    }

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitTypeAliasDeclaration(this);

    public override OldStatement? this[int index] => null;
    public override int Count => 0;

    public override string ToString() =>
        $"{(IsDistinct ? "distinct" : "type")} {Name}{(TypeParameters.Count > 0 ? $"<{string.Join(", ", TypeParameters)}>" : "")} <- {BaseType ?? TargetType}";
}
