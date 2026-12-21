using System.Collections.ObjectModel;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Core.Workspace;

namespace Old8Lang.Ide.ViewModels;

/// <summary>工作区侧边栏状态：文件树、环境、项目脚本与运行目标列表。</summary>
public sealed class WorkspaceExplorerViewModel
{
    public const string DefaultEnvironmentLabel = "项目默认";

    public ObservableCollection<FileTreeNode> FileTree { get; } = [];
    public ObservableCollection<string> AvailableEnvironments { get; } = [DefaultEnvironmentLabel];
    public ObservableCollection<ProjectScriptEntry> ProjectScripts { get; } = [];
    public ObservableCollection<RunTargetOption> RunTargets { get; } = [];
}
