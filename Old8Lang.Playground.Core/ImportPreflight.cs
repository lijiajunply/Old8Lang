using Old8Lang.AST.Statement;

namespace Old8Lang.Playground.Core;

/// <summary>
/// 编译前检查顶层导入。函数和块内部的导入由 <see cref="BytecodePreflight"/> 检查。
/// </summary>
internal static class ImportPreflight
{
    public const string DynamicImportMessage = "浏览器中不支持动态导入";

    public static IReadOnlyList<PlaygroundDiagnostic> Scan(BlockStatement ast)
    {
        List<PlaygroundDiagnostic> diagnostics = [];
        foreach (var import in ast.ImportStatements.Concat(ast.OtherStatements).OfType<ImportStatement>())
        {
            var message = import.IsDynamicImport ? DynamicImportMessage : Explain(import.ImportString);
            if (message is null) continue;
            diagnostics.Add(new PlaygroundDiagnostic(
                PlaygroundSeverity.Error,
                PlaygroundErrorCodes.Unsupported,
                message,
                import.ModuleNamePosition.Line,
                import.ModuleNamePosition.Column));
        }

        return [.. diagnostics.OrderBy(diagnostic => diagnostic.Line).ThenBy(diagnostic => diagnostic.Column)];
    }

    /// <summary>模块可用时返回 null，否则返回原因。</summary>
    public static string? Explain(string module)
    {
        if (PlaygroundModules.Names.Contains(module, StringComparer.Ordinal)) return null;
        var isFile = module.StartsWith('.') || module.Contains('/') || module.Contains('\\') ||
                     module.EndsWith(".old8", StringComparison.OrdinalIgnoreCase) ||
                     module.EndsWith(".ol", StringComparison.OrdinalIgnoreCase);
        return isFile
            ? $"Playground 只支持单文件，无法导入 '{module}'"
            : $"模块 '{module}' 在浏览器中不可用，可用模块：{string.Join("、", PlaygroundModules.Names)}";
    }
}
