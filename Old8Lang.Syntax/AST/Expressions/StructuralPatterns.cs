using Old8Lang.AST;

namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>结构模式（对象/列表）的语法结构；匹配语义由 Runtime 共享实现。</summary>
public abstract class StructuralPattern(SourcePosition position = default)
{
    public SourcePosition Position { get; } = position;
}

/// <summary>匹配任意成员值且不绑定。</summary>
public sealed class StructuralWildcardPattern(SourcePosition position = default) : StructuralPattern(position);

/// <summary>把成员值绑定到变量。</summary>
public sealed class StructuralBindingPattern(string name, SourcePosition position = default) : StructuralPattern(position)
{
    public string Name { get; } = name;
}

/// <summary>对象模式中的一个字段：成员名与目标子模式。</summary>
public sealed class StructuralObjectField(string memberName, StructuralPattern target, SourcePosition position = default)
{
    public string MemberName { get; } = memberName;
    public StructuralPattern Target { get; } = target;
    public SourcePosition Position { get; } = position;
}

/// <summary>对象模式 <c>{a: x, b}</c>；按源码顺序读取成员。</summary>
public sealed class StructuralObjectPattern(
    IReadOnlyList<StructuralObjectField> fields,
    SourcePosition position = default) : StructuralPattern(position)
{
    public IReadOnlyList<StructuralObjectField> Fields { get; } = fields.ToArray();
}

/// <summary>列表模式末尾的剩余捕获 <c>..name</c> 或 <c>.._</c>。</summary>
public sealed class StructuralRestPattern(string name, bool isDiscard, SourcePosition position = default)
    : StructuralPattern(position)
{
    public string Name { get; } = name;
    public bool IsDiscard { get; } = isDiscard;
}

/// <summary>定长列表模式，可选末尾剩余捕获。</summary>
public sealed class StructuralListPattern(
    IReadOnlyList<StructuralPattern> elements,
    StructuralRestPattern? rest,
    SourcePosition position = default) : StructuralPattern(position)
{
    public IReadOnlyList<StructuralPattern> Elements { get; } = elements.ToArray();
    public StructuralRestPattern? Rest { get; } = rest;
}


/// <summary>标量字面量模式，用于 union 负载等结构位置。</summary>
public sealed class StructuralLiteralPattern(object? literalValue, SourcePosition position = default)
    : StructuralPattern(position)
{
    public object? LiteralValue { get; } = literalValue;
}

/// <summary>闭合可辨识联合标签模式 <c>Type.Tag(payload...)</c>。</summary>
public sealed class StructuralUnionPattern : StructuralPattern
{
    public StructuralUnionPattern(
        string typeName,
        string tagName,
        IReadOnlyList<StructuralPattern> payloadPatterns,
        SourcePosition position = default) : this(typeName, tagName, payloadPatterns, null, position)
    {
    }

    public StructuralUnionPattern(
        string typeName,
        string tagName,
        IReadOnlyList<StructuralPattern> payloadPatterns,
        IReadOnlyList<string>? typeArguments,
        SourcePosition position = default) : base(position)
    {
        TypeName = typeName;
        TagName = tagName;
        PayloadPatterns = payloadPatterns.ToArray();
        TypeArguments = typeArguments?.ToArray() ?? [];
    }

    public string TypeName { get; }
    public string TagName { get; }
    public IReadOnlyList<StructuralPattern> PayloadPatterns { get; }
    public IReadOnlyList<string> TypeArguments { get; }
}
