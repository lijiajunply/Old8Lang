using Old8Lang.AST.Statement;
using Old8Lang.ModuleSystem.StandardLibrary;

namespace Old8Lang.Semantic;

/// <summary>
/// 静态检查与 CLI/LSP 共享的目标模式限制规则；模块限制来自宿主注册的标准库元数据。
/// </summary>
public sealed record StaticModeImportRestriction(
    string ModuleName,
    string Feature,
    SemanticTargetMode Mode,
    string DiagnosticCode,
    string Source,
    string Category,
    string Reason,
    int Line,
    int Column,
    int Length)
{
    public int EndColumn => Column + Length;
}

public static class StaticModeCompatibility
{
    public static StaticModeImportRestriction? GetImportRestriction(
        string? moduleName,
        SourcePosition position,
        int? length,
        SemanticTargetMode mode,
        StandardLibraryCatalog? standardLibraries = null)
    {
        if (mode is not (SemanticTargetMode.Il or SemanticTargetMode.Vm))
        {
            return null;
        }

        var normalized = NormalizeModuleName(moduleName);
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        var catalog = standardLibraries ?? StandardLibraryRegistry.DefaultCatalog;
        var info = catalog.GetLibraryInfo(normalized);
        if (info is null || (!info.InterpreterOnly && !info.StaticInterpreterOnly))
        {
            return null;
        }

        var modeLabel = mode == SemanticTargetMode.Il ? "IL" : "VM";
        var line = Math.Max(1, position.Line);
        var column = Math.Max(0, position.Column);
        var width = Math.Max(1, length ?? normalized.Length);
        return new StaticModeImportRestriction(
            normalized,
            normalized,
            mode,
            StaticDiagnosticCodes.ModeIncompatible,
            StaticDiagnosticSource.ModeSourceName,
            "mode",
            $"{modeLabel} 模式不支持 {normalized} 模块（仅解释模式可用）；请显式切换到解释模式（-f）。",
            line,
            column,
            width);
    }

    public static IReadOnlyList<StaticModeImportRestriction> FindImportRestrictions(
        BlockStatement ast,
        SemanticTargetMode? mode,
        StandardLibraryCatalog? standardLibraries = null)
    {
        if (mode is not (SemanticTargetMode.Il or SemanticTargetMode.Vm))
        {
            return [];
        }

        var restrictions = new List<StaticModeImportRestriction>();
        foreach (var statement in ast.ImportStatements)
        {
            if (statement is not ImportStatement import || import.IsDynamicImport)
            {
                continue;
            }

            var normalized = NormalizeModuleName(import.ImportString);
            var restriction = GetImportRestriction(
                normalized,
                import.ModuleNamePosition,
                normalized.Length,
                mode.Value,
                standardLibraries);
            if (restriction is not null)
            {
                restrictions.Add(restriction);
            }
        }

        return restrictions;
    }

    private static string NormalizeModuleName(string? moduleName)
    {
        return moduleName is null ? string.Empty : moduleName.Trim().Trim('"', '\'');
    }
}
