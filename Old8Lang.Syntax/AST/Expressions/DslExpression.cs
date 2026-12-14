using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression;

/// <summary>
/// 原文嵌入的 DSL 表达式：<c>dsl &lt;identifier&gt; """ ... """</c>。
/// </summary>
/// <remarks>
/// 节点只保存 DSL id、原文正文和位置，不保存插件或 CLR 对象；求值时由当前宿主的
/// 插件目录解析。正文保持源文件原样，不转义、不插值、不去缩进。
/// </remarks>
/// <param name="dslId">DSL 标识符（区分大小写）。</param>
/// <param name="body">原文正文，从开启行换行之后到关闭行起始之前。</param>
/// <param name="bodyPosition">正文起始位置（文件、行、列）。</param>
/// <param name="position">表达式前缀 <c>dsl</c> 的位置。</param>
public partial class DslExpression(
    string dslId,
    string body,
    SourcePosition bodyPosition,
    SourcePosition position = default)
    : LangExpression(position)
{
    /// <summary>DSL 标识符。</summary>
    public string DslId { get; } = dslId;

    /// <summary>原文正文。</summary>
    public string Body { get; } = body;

    /// <summary>正文起始位置，用于把插件诊断映射回源文件。</summary>
    public SourcePosition BodyPosition { get; } = bodyPosition;

    /// <inheritdoc />
    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitDslExpression(this);

    public override string ToString() => $"dsl {DslId} \"\"\"…\"\"\"";
}
