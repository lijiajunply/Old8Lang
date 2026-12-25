namespace Old8Lang.Runtime.Dsl;

/// <summary>
/// 可选的编辑器功能：插件工厂实现本接口后，编辑器会用它检查和补全 DSL 正文
/// </summary>
/// <remarks>
/// <para>用户输入时会反复调用，因此实现**不得写文件、访问网络或产生其他副作用**，也不得执行 DSL。</para>
/// <para>调用来自编辑器的独立进程，不会并发；请求过期时取消 <c>token</c>，应尽快返回。</para>
/// <para>位置相对正文：行从 1 开始，列从 0 开始，按 UTF-16 计数，与 <see cref="DslPluginException"/> 相同。</para>
/// </remarks>
public interface IDslLanguageService
{
    /// <summary>检查正文，没有问题时返回空列表</summary>
    IReadOnlyList<DslTextDiagnostic> Analyze(DslTextDocument document, CancellationToken token);

    /// <summary>返回光标处可以插入的内容</summary>
    IReadOnlyList<DslCompletion> Complete(DslTextDocument document, DslTextPosition position, CancellationToken token) => [];

    /// <summary>返回光标处内容的说明，没有时为 <c>null</c></summary>
    DslHover? Hover(DslTextDocument document, DslTextPosition position, CancellationToken token) => null;

    /// <summary>返回需要高亮的片段</summary>
    IReadOnlyList<DslToken> Tokenize(DslTextDocument document, CancellationToken token) => [];
}

/// <summary>编辑器中的一段 DSL 正文，内容可能尚未保存</summary>
/// <param name="DslId">DSL 标识</param>
/// <param name="Text">未转义、未去缩进的正文</param>
/// <param name="SourceFile">所在源文件；没有时为空字符串</param>
/// <param name="SourceDirectory">相对导入的基准目录</param>
public sealed record DslTextDocument(string DslId, string Text, string SourceFile, string SourceDirectory);

/// <summary>正文内的位置</summary>
/// <param name="Line">行，从 1 开始</param>
/// <param name="Column">列，从 0 开始，按 UTF-16 计数</param>
public readonly record struct DslTextPosition(int Line, int Column);

/// <summary>检查结果的级别</summary>
public enum DslDiagnosticSeverity
{
    Error,
    Warning,
    Information,
    Hint
}

/// <summary>正文中的一个问题</summary>
/// <param name="End">结束位置（不含）；为空时由编辑器选取起点处的单词</param>
public sealed record DslTextDiagnostic(
    string Code,
    string Message,
    DslTextPosition Start,
    DslTextPosition? End = null,
    DslDiagnosticSeverity Severity = DslDiagnosticSeverity.Error);

/// <summary>一个补全项</summary>
/// <param name="InsertText">插入的文本；为空时使用 <paramref name="Label"/></param>
public sealed record DslCompletion(string Label, string? InsertText = null, string? Detail = null, string? Documentation = null);

/// <summary>悬停说明</summary>
/// <param name="Markdown">说明内容</param>
public sealed record DslHover(string Markdown);

/// <summary>一个高亮片段，不能跨行</summary>
/// <param name="Kind">LSP 语义标记类型，如 <c>keyword</c>、<c>string</c>、<c>number</c>、<c>comment</c>、<c>function</c>；其他值忽略</param>
public sealed record DslToken(DslTextPosition Start, int Length, string Kind);
