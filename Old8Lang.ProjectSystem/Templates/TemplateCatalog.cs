namespace Old8Lang.ProjectManagement.Templates;

/// <summary>
/// 模板目录：汇总内置模板与用户已安装模板（内置模板优先，按短名排序）
/// </summary>
public sealed class TemplateCatalog
{
    private readonly List<TemplateEntry> _entries;
    private readonly Dictionary<string, TemplateEntry> _byShortName;

    public IReadOnlyList<TemplateEntry> Entries => _entries;
    public IReadOnlyList<string> Warnings { get; }
    public IReadOnlySet<string> BuiltInShortNames { get; }

    public TemplateCatalog(
        IEnumerable<TemplateEntry> builtInEntries,
        TemplateStore? store = null)
    {
        var builtIns = builtInEntries.ToList();
        var builtInNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var byShortName = new Dictionary<string, TemplateEntry>(StringComparer.OrdinalIgnoreCase);
        var warnings = new List<string>();

        foreach (var entry in builtIns)
        {
            if (!builtInNames.Add(entry.Descriptor.ShortName))
            {
                throw new TemplateException($"内置模板存在重复的短名: '{entry.Descriptor.ShortName}'。");
            }

            byShortName[entry.Descriptor.ShortName] = entry;
        }

        if (store is not null)
        {
            var (installedEntries, storeWarnings) = store.LoadInstalledTemplates();
            warnings.AddRange(storeWarnings);

            foreach (var entry in installedEntries)
            {
                if (byShortName.ContainsKey(entry.Descriptor.ShortName))
                {
                    warnings.Add(
                        $"已安装模板 '{entry.Descriptor.ShortName}'（来自 {entry.PackageId}@{entry.Version}）与更高优先级的模板重名，已跳过。");
                    continue;
                }

                byShortName[entry.Descriptor.ShortName] = entry;
            }
        }

        BuiltInShortNames = builtInNames;
        Warnings = warnings;
        _byShortName = byShortName;
        _entries = byShortName.Values
            .OrderBy(e => e.Descriptor.ShortName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public TemplateEntry? FindByShortName(string shortName) =>
        _byShortName.GetValueOrDefault(shortName);
}
