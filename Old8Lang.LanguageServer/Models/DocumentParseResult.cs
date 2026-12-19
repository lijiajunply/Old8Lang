using Old8Lang.LangParser;
using Old8Lang.AST.Statement;

namespace Old8Lang.LanguageServer.Models;

/// <summary>
/// 表示一个文档的解析结果
/// </summary>
public class DocumentParseResult
{
    private List<LangToken>? _tokens;
    private TokenLineIndex? _tokenIndex;

    /// <summary>
    /// 文档 URI
    /// </summary>
    public required string Uri { get; set; }

    /// <summary>
    /// 文档文本内容
    /// </summary>
    public required string Text { get; set; }

    /// <summary>
    /// 内部单调版本号（由 DocumentManager 递增分配，用于后台诊断竞态过滤）
    /// </summary>
    public long Version { get; set; }

    /// <summary>
    /// LSP 客户端文档版本号（来自 didOpen / didChange 的 TextDocument.Version，用于丢弃过期诊断与回传 PublishDiagnosticsParams.Version）
    /// </summary>
    public int? DocumentVersion { get; set; }

    /// <summary>
    /// 词法分析的 Token 列表（赋值时自动失效并按需重建按行索引）
    /// </summary>
    public List<LangToken>? Tokens
    {
        get => _tokens;
        set
        {
            _tokens = value;
            _tokenIndex = null;
        }
    }

    /// <summary>
    /// 按行建立的 Token 索引（O(1) 行定位 + O(log K) 列查找）
    /// </summary>
    public TokenLineIndex TokenIndex
    {
        get
        {
            if (_tokenIndex != null)
            {
                return _tokenIndex;
            }

            _tokenIndex = _tokens is { Count: > 0 }
                ? new TokenLineIndex(_tokens)
                : TokenLineIndex.Empty;
            return _tokenIndex;
        }
    }

    /// <summary>
    /// 语法分析的 AST
    /// </summary>
    public BlockStatement? Ast { get; set; }

    /// <summary>
    /// 顶层符号表（保持向后兼容，仅包含全局作用域符号）
    /// </summary>
    public Dictionary<string, SymbolInfo>? SymbolTable { get; set; }

    /// <summary>
    /// 词法作用域树根结点（全局作用域，包含嵌套的函数、类、方法、块作用域）
    /// </summary>
    public SymbolScope? RootScope { get; set; }

    /// <summary>
    /// 顶层脚本作用域中的直接调用点列表（供 Call Hierarchy 查询）
    /// </summary>
    public List<CallSite> TopLevelCalls { get; set; } = [];

    /// <summary>
    /// 诊断信息列表
    /// </summary>
    public required List<DiagnosticInfo> Diagnostics { get; set; }

    /// <summary>第三阶段只读语义分析结果（供诊断、代码操作与提示复用）。</summary>
    public Old8Lang.Semantic.StaticSemanticResult? SemanticResult { get; set; }

    /// <summary>第三阶段语义缓存键（包含配置、模式、推断与依赖指纹）。</summary>
    public string? SemanticCacheKey { get; set; }

    /// <summary>3.0 只读语义模型快照，供第三阶段诊断、提示与代码操作复用符号身份和项目快照。</summary>
    public Old8Lang.Semantic.SemanticAnalysisSnapshot? SemanticSnapshot { get; set; }

    /// <summary>
    /// 同一文档在本次解析失败前最近一次成功解析的快照（不包含恢复/占位 AST）。
    /// 仅用于受限补全回退，不写回缓存或正式索引。
    /// </summary>
    public DocumentParseResult? LastValidSnapshot { get; set; }
}

/// <summary>
/// 诊断信息
/// </summary>
public class DiagnosticInfo
{
    public required DiagnosticSeverity Severity { get; set; }
    public required string Message { get; set; }
    public required int Line { get; set; }
    public required int Column { get; set; }

    /// <summary>可选的显式结束位置，保留共享语义诊断给出的范围。</summary>
    public int? EndLine { get; set; }
    public int? EndColumn { get; set; }

    public required string Source { get; set; }

    /// <summary>稳定规则编号（例如 O8-SEM-001），与语言运行时异常码分开维护。</summary>
    public string? Code { get; set; }

    /// <summary>第三阶段提供的只读快速修复方案（仅用于当前文档时生成代码操作）。</summary>
    public Old8Lang.Semantic.StaticQuickFix? QuickFix { get; set; }
}

/// <summary>
/// 诊断严重级别
/// </summary>
public enum DiagnosticSeverity
{
    Error = 1,
    Warning = 2,
    Information = 3,
    Hint = 4
}
