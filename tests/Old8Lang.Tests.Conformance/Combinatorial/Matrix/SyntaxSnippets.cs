namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>片段对所在语境的要求。</summary>
internal enum SnippetScope
{
    /// <summary>可以出现在任何语句位置。</summary>
    Anywhere,

    /// <summary>只能直接写在函数体内。</summary>
    FunctionBody,

    /// <summary>只能写在显式返回 Result 的同步函数内。</summary>
    ResultFunction,

    /// <summary>只能写在异步函数内。</summary>
    AsyncFunction,

    /// <summary>不能写在异步函数或生成器内。</summary>
    SyncOnly,

    /// <summary>只能位于文件开头，没有语境可换。</summary>
    FileHeader,

    /// <summary>依赖平台或外部运行时，由专门用例约束。</summary>
    Platform
}

/// <summary>一项语法的最小可运行片段。预期按语言设计手写，不取自任何执行模式。</summary>
/// <param name="FeatureId">语法清单编号。</param>
/// <param name="Prelude">只能写在顶层的声明与导入。</param>
/// <param name="Body">放进各语境的语句。</param>
/// <param name="Output">预期输出。</param>
internal sealed record SyntaxSnippet(string FeatureId, string Prelude, string Body, string Output)
{
    public SnippetScope Scope { get; init; }

    /// <summary>限制语境的原因。</summary>
    public string? ScopeReason { get; init; }

    /// <summary>规定该限制的文档位置；有值时为不允许的语境生成负例。</summary>
    public string? ScopeAnchor { get; init; }

    /// <summary>片段含 await，defer 语境按语法规定必须报 SYNTAX_ERROR。</summary>
    public bool RejectsDeferred { get; init; }

    /// <summary>由 defer 产生的语言输出：在常规语境中排在片段主体之后、语境收尾之前；生成器语境中延后到迭代结束。</summary>
    public string DeferredOutput { get; init; } = "";

    /// <summary>不允许的语境报的错误码。</summary>
    public string ForbiddenCode => Scope == SnippetScope.SyncOnly ? "CONTRACT_DECLARATION_ERROR" : "SYNTAX_ERROR";

    /// <summary>受限语法位于片段的第几行，从 0 开始。</summary>
    public int ForbiddenLine => Scope == SnippetScope.SyncOnly ? 2 : 0;

    public bool HasContexts => Scope is not (SnippetScope.FileHeader or SnippetScope.Platform);
}

/// <summary>语法清单每项一个片段，按语法族分文件。</summary>
internal static partial class SyntaxSnippets
{
    // 各语法族用属性而不是字段：分部类之间的字段初始化顺序没有保证。
    public static IReadOnlyList<SyntaxSnippet> All { get; } = [.. Expressions, .. Declarations, .. Flow];
}
