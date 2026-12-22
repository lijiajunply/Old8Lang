using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Testing;
using Old8Lang.Ide.Core.Workspace;

namespace Old8Lang.Ide.Services;

/// <summary>解析项目 o8package.json 中指向现存测试入口文件的项目级 test 脚本。</summary>
public readonly record struct ResolvedTestEntry(ProjectScriptEntry Entry, string FilePath, string ScriptName);

public static class TestEntryResolver
{
    public static ResolvedTestEntry? Resolve(
        WorkspaceState workspace,
        IReadOnlyList<ProjectScriptEntry> projectScripts)
    {
        if (workspace.Kind != WorkspaceKind.Project ||
            string.IsNullOrWhiteSpace(workspace.RootDirectory) ||
            workspace.ConfigError is not null)
        {
            return null;
        }

        var entry = projectScripts.FirstOrDefault(e =>
            !e.IsEnvironmentScript && string.Equals(e.Name, "test", StringComparison.Ordinal));
        if (entry is null)
        {
            return null;
        }

        var target = TestProtocol.ExtractScriptTarget(entry.Command);
        if (string.IsNullOrWhiteSpace(target))
        {
            return null;
        }

        var filePath = Path.GetFullPath(Path.Combine(workspace.RootDirectory, target));
        if (!File.Exists(filePath))
        {
            return null;
        }

        return new ResolvedTestEntry(entry, filePath, entry.Name);
    }
}
