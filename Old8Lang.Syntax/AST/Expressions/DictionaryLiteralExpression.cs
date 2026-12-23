using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression;

/// <summary>字典字面量中的一项：显式键值对或展开来源。</summary>
public abstract class DictionaryLiteralItem
{
    protected DictionaryLiteralItem(SourcePosition position) => Position = position;
    public SourcePosition Position { get; }
}

/// <summary>显式键值对 <c>key: value</c>。</summary>
public sealed class DictionaryKeyValueItem(LangExpression key, LangExpression value, SourcePosition position = default)
    : DictionaryLiteralItem(position)
{
    public LangExpression Key { get; } = key;
    public LangExpression Value { get; } = value;
}

/// <summary>展开项 <c>...source</c>，按来源字典的迭代顺序浅复制并覆盖同名键。</summary>
public sealed class DictionarySpreadItem(LangExpression source, SourcePosition position = default)
    : DictionaryLiteralItem(position)
{
    public LangExpression Source { get; } = source;
}

/// <summary>字典字面量的键值语法，不保存运行时字典状态。</summary>
public sealed class DictionaryLiteralExpression : LangExpression
{
    public DictionaryLiteralExpression(
        IReadOnlyList<KeyValuePair<LangExpression, LangExpression>> entries,
        SourcePosition position = default)
        : this(entries.Select(entry => new DictionaryKeyValueItem(entry.Key, entry.Value)).ToList(), position)
    {
    }

    public DictionaryLiteralExpression(
        IReadOnlyList<DictionaryLiteralItem> items,
        SourcePosition position = default) : base(position)
    {
        Items = [.. items];
        Entries = [.. items.OfType<DictionaryKeyValueItem>()
            .Select(item => new KeyValuePair<LangExpression, LangExpression>(item.Key, item.Value))];
    }

    /// <summary>按源码顺序排列的全部条目（含展开项）。</summary>
    public IReadOnlyList<DictionaryLiteralItem> Items { get; }

    /// <summary>仅显式键值对，保留给依赖原有字形结构的分析与工具。</summary>
    public IReadOnlyList<KeyValuePair<LangExpression, LangExpression>> Entries { get; }

    /// <inheritdoc />
    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitDictionaryLiteralExpression(this);

    /// <inheritdoc />
    public override string ToString() => $"{{{string.Join(", ", Items.Select(item => item switch
    {
        DictionaryKeyValueItem pair => $"{pair.Key}: {pair.Value}",
        DictionarySpreadItem spread => $"...{spread.Source}",
        _ => item.ToString()
    }))}}}";
}
