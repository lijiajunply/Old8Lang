using System.Reflection;
using System.Text;

namespace Old8Lang.ProjectManagement.Templates;

/// <summary>
/// 从 Old8Lang.ProjectSystem 程序集嵌入资源中加载并校验全部内置模板（供 CLI 与桌面 IDE 共享）
/// </summary>
public static class BuiltInTemplateRegistry
{
    public const string BuiltInPackageId = "Old8Lang.Templates.BuiltIn";

    public static IReadOnlyList<TemplateEntry> LoadBuiltInTemplates(Assembly? assembly = null)
    {
        var targetAssembly = assembly ?? typeof(BuiltInTemplateRegistry).Assembly;
        var version = targetAssembly.GetName().Version is { } v
            ? $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}"
            : "1.0.0";

        var resourceNames = targetAssembly.GetManifestResourceNames();
        var normalizedMap = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var rawName in resourceNames)
        {
            var normalized = rawName.Replace('\\', '/');
            if (!normalized.StartsWith("templates/", StringComparison.Ordinal))
            {
                continue;
            }

            if (!normalizedMap.TryAdd(normalized, rawName))
            {
                throw new TemplateException($"内置模板嵌入资源存在重复逻辑路径: '{normalized}'。");
            }
        }

        var manifestKeys = normalizedMap.Keys
            .Where(k => k.EndsWith("/o8template.json", StringComparison.Ordinal))
            .OrderBy(k => k, StringComparer.Ordinal)
            .ToList();

        var entries = new List<TemplateEntry>();
        foreach (var manifestKey in manifestKeys)
        {
            var prefix = manifestKey[..^"o8template.json".Length];
            var contentPrefix = prefix + "content/";

            var contentMap = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (logicalPath, rawResourceName) in normalizedMap)
            {
                if (logicalPath.StartsWith(contentPrefix, StringComparison.Ordinal))
                {
                    var relPath = logicalPath[contentPrefix.Length..];
                    contentMap[relPath] = rawResourceName;
                }
            }

            var contentProvider = new EmbeddedTemplateContentProvider(targetAssembly, contentMap);
            var manifestJson = ReadResourceText(targetAssembly, normalizedMap[manifestKey]);
            var descriptor = TemplateValidator.ParseAndValidateDescriptor(
                manifestJson,
                contentProvider,
                manifestKey);

            entries.Add(new TemplateEntry
            {
                Descriptor = descriptor,
                SourceKind = TemplateSourceKind.BuiltIn,
                PackageId = BuiltInPackageId,
                Version = version,
                SourceLocation = "built-in",
                ContentProvider = contentProvider
            });
        }

        return entries;
    }

    private static string ReadResourceText(Assembly assembly, string resourceName)
    {
        using var stream = assembly.GetManifestResourceStream(resourceName)
            ?? throw new TemplateException($"无法读取内置模板资源: '{resourceName}'。");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }
}
