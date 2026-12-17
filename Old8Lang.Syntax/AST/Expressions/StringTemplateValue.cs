using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>单个插值表达式的对齐与格式说明（D6）。</summary>
public sealed class TemplateFormatSpec
{
    public TemplateFormatSpec(string? format, int? alignment, SourcePosition position)
    {
        Format = format;
        Alignment = alignment;
        Position = position;
    }

    public string? Format { get; }
    public int? Alignment { get; }
    public SourcePosition Position { get; }
    public bool HasFormatting => !string.IsNullOrEmpty(Format) || Alignment.HasValue;
}

/// <summary>
/// 字符串插值
/// </summary>
/// <param name="list"></param>
/// <param name="position"></param>
public partial class StringTemplateValue(
    List<LangExpression> list,
    SourcePosition position = default,
    bool isRaw = false,
    IReadOnlyList<TemplateFormatSpec?>? formatSpecs = null) : LangExpression(position)
{
    /// <summary>
    /// 字符串模板中的表达式列表
    /// </summary>
    public List<LangExpression> ExpressionList { get; } = list;

    /// <summary>与 ExpressionList 一一对应的格式说明；null 表示按旧模板输出。</summary>
    public IReadOnlyList<TemplateFormatSpec?> FormatSpecs { get; } =
        formatSpecs ?? new TemplateFormatSpec?[list.Count];

    /// <summary>是否来自 $"""...""" 原始模板。</summary>
    public bool IsRaw { get; } = isRaw;

    public bool HasFormatting => FormatSpecs.Any(spec => spec is { HasFormatting: true });

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitStringTemplateValue(this);
}
