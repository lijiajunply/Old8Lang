namespace Old8Lang.AST.Statement;

/// <summary>数组剩余解构 <c>[a, b, ..tail] &lt;- value</c> 的显式目标结构。</summary>
public sealed class ArrayDestructuringPattern(
    IReadOnlyList<DestructuringTarget> targets,
    DestructuringRestTarget rest,
    SourcePosition position = default)
{
    public IReadOnlyList<DestructuringTarget> Targets { get; } = targets.ToArray();
    public DestructuringRestTarget Rest { get; } = rest;
    public SourcePosition Position { get; } = position;
}

/// <summary>固定位置解构目标；<c>_</c> 表示弃元。</summary>
public sealed class DestructuringTarget(string name, SourcePosition position = default)
{
    public string Name { get; } = name;
    public bool IsDiscard => Name == "_";
    public SourcePosition Position { get; } = position;
}

/// <summary>末尾剩余目标；<c>.._</c> 表示只校验长度、不建绑定。</summary>
public sealed class DestructuringRestTarget(string name, SourcePosition position = default)
{
    public string Name { get; } = name;
    public bool IsDiscard => Name == "_";
    public SourcePosition Position { get; } = position;
}
