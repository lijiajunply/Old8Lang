namespace Old8Lang.LanguageServer.Models;

/// <summary>
/// 服务端发布的稳定诊断规则编号，与语言运行时异常码分开维护。
/// </summary>
public static class DiagnosticCodes
{
    public const string UndefinedSymbol = "O8-SEM-001";
    public const string SpeculativeBinding = "O8-SEM-002";
    public const string SyntaxError = "O8-SYN-001";
    public const string ParseError = "O8-SYN-002";
    public const string UnsupportedModeFeature = "O8-MODE-001";
}
