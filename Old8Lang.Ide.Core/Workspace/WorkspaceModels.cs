using Old8Lang.ProjectManagement;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.Core.Workspace;

public enum WorkspaceKind
{
    None,
    SingleFile,
    Folder,
    Project
}

/// <summary>
/// 文件树节点。
/// </summary>
public sealed class FileTreeNode
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public required bool IsDirectory { get; init; }
    public List<FileTreeNode> Children { get; } = [];
}

/// <summary>
/// 项目文本搜索命中项。
/// </summary>
public sealed record TextSearchMatch(
    string FilePath,
    string RelativePath,
    int Line,
    int Column,
    string LineText);

/// <summary>
/// 运行/构建配置（兼容项目默认、环境覆盖、单文件默认）。
/// </summary>
public sealed class RunConfiguration
{
    public string? EntryFilePath { get; set; }
    public ExecutionMode? ExplicitMode { get; set; }
    public string? EnvironmentName { get; set; }
    public string? WorkingDirectory { get; set; }
    public List<string> Arguments { get; set; } = [];
    public List<string> PreprocessorSymbols { get; set; } = [];
    public Dictionary<string, string> ExtraEnvironmentVariables { get; set; } = new(StringComparer.Ordinal);
}

/// <summary>
/// 持久化在本地 <c>.old8ide/session.json</c> 的会话与断点状态（绝不写入 o8package.json，绝不保存远程令牌或机密）。
/// </summary>
public sealed class IdeSessionState
{
    public string? WorkspaceRoot { get; set; }
    public List<string> OpenFiles { get; set; } = [];
    public string? ActiveFile { get; set; }
    public List<string> RecentFiles { get; set; } = [];
    public List<string> RecentFolders { get; set; } = [];
    public string? EntryFileOverride { get; set; }
    public ExecutionMode? SelectedMode { get; set; }
    public string? SelectedEnvironment { get; set; }
    public List<string> PreprocessorSymbols { get; set; } = [];
    public List<PersistedBreakpoint> Breakpoints { get; set; } = [];
    public string? LastScriptName { get; set; }
    public double LeftPaneWidth { get; set; } = 250;
    public double RightPaneWidth { get; set; } = 320;
    public double BottomPaneHeight { get; set; } = 220;
    public string? ThemePreference { get; set; }
    public string? DensityPreference { get; set; }
    public bool IsLeftSidebarVisible { get; set; } = true;
    public bool IsRightInspectorVisible { get; set; }
    public bool IsBottomDebugAreaVisible { get; set; } = true;
    public int LeftTabIndex { get; set; }
    public int RightTabIndex { get; set; }
    public int BottomTabIndex { get; set; }
    public bool DoubleShiftSearchEnabled { get; set; } = true;
    public bool HighContrastEnabled { get; set; }
    public string? MotionPreference { get; set; }
}

/// <summary>
/// 持久化断点信息。
/// </summary>
public sealed record PersistedBreakpoint(
    string FilePath,
    int Line,
    bool Enabled = true,
    string? Condition = null,
    string? HitCondition = null,
    string? LogMessage = null);

/// <summary>
/// 当前已打开工作区快照。
/// </summary>
public sealed class WorkspaceState
{
    public WorkspaceKind Kind { get; init; } = WorkspaceKind.None;
    public string? RootDirectory { get; init; }
    public string? ConfigFilePath { get; init; }
    public ProjectConfig? ProjectConfig { get; init; }
    public string? ConfigError { get; init; }
    public IReadOnlyList<string> AvailableEnvironments =>
        ProjectConfig?.Old8Lang.Environments.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToArray() ?? [];
}
