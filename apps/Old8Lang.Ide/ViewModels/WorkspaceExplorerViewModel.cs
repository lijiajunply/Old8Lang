using System.Collections.ObjectModel;
using Old8Lang.Ide.Core.Documents;
using Old8Lang.Ide.Core.Ui;
using System.Text;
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

    public void ReplaceFileTree(IEnumerable<FileTreeNode> nodes)
    {
        FileTree.Clear();
        foreach (var node in nodes)
        {
            FileTree.Add(node);
        }
    }

    public void ReplaceProjectScripts(IEnumerable<ProjectScriptEntry> scripts)
    {
        ProjectScripts.Clear();
        foreach (var script in scripts)
        {
            ProjectScripts.Add(script);
        }
    }

    public void ReplaceRunTargets(IEnumerable<RunTargetOption> targets)
    {
        RunTargets.Clear();
        foreach (var target in targets)
        {
            RunTargets.Add(target);
        }
    }

    public void ReplaceEnvironments(IEnumerable<string> environments)
    {
        AvailableEnvironments.Clear();
        AvailableEnvironments.Add(DefaultEnvironmentLabel);
        foreach (var environment in environments)
        {
            AvailableEnvironments.Add(environment);
        }
    }

    public readonly record struct ProjectScriptLoadResult(
        string? LastScriptName,
        bool HasLastScript,
        string? Status,
        ProjectScriptEntry? ActiveScript,
        bool RefreshRunTargets,
        bool RefreshTests);

    public ProjectScriptLoadResult LoadProjectScripts(WorkspaceState state, string? lastScriptName)
    {
        ReplaceProjectScripts([]);
        if (state is not { Kind: WorkspaceKind.Project, ConfigFilePath: { } configPath } || !File.Exists(configPath))
        {
            return new ProjectScriptLoadResult(
                null,
                false,
                state.Kind == WorkspaceKind.Project ? "项目配置不可用" : "当前不是项目模式",
                null,
                RefreshRunTargets: false,
                RefreshTests: false);
        }

        if (state.ConfigError is not null)
        {
            return new ProjectScriptLoadResult(
                lastScriptName,
                false,
                $"项目配置错误：{state.ConfigError}",
                null,
                RefreshRunTargets: true,
                RefreshTests: false);
        }

        string text;
        try
        {
            text = File.ReadAllText(configPath, Encoding.UTF8);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            text = "";
        }

        ReplaceProjectScripts(ProjectScriptIndex.Parse(text));

        var last = lastScriptName is null
            ? null
            : ProjectScripts.FirstOrDefault(e =>
                !e.IsEnvironmentScript && string.Equals(e.Name, lastScriptName, StringComparison.Ordinal));
        var status = last is not null
            ? null
            : ProjectScripts.Count == 0 ? "项目未声明脚本" : "未选择脚本（上次脚本已失效）";
        return new ProjectScriptLoadResult(
            last?.Name,
            last is not null,
            status,
            last,
            RefreshRunTargets: true,
            RefreshTests: true);
    }

    public RunTargetOption? RefreshRunTargets(
        WorkspaceState workspace,
        DocumentTabViewModel? activeTab,
        string? selectedTargetId)
    {
        ReplaceRunTargets(BuildRunTargets(workspace, activeTab, ProjectScripts));
        return (selectedTargetId is not null ? RunTargets.FirstOrDefault(t => t.Id == selectedTargetId) : null)
               ?? RunTargets.FirstOrDefault(t => t.IsSupported)
               ?? RunTargets.FirstOrDefault();
    }

    public static IReadOnlyList<RunTargetOption> BuildRunTargets(
        WorkspaceState workspace,
        DocumentTabViewModel? activeTab,
        IReadOnlyList<ProjectScriptEntry> scripts,
        string? selectedEnvironment = null)
    {
        _ = selectedEnvironment;
        var items = new List<RunTargetOption>();
        if (workspace.Kind == WorkspaceKind.Project && workspace.ConfigError is { } configError)
        {
            items.Add(new RunTargetOption(
                "project:invalid",
                RunTargetKind.ProjectEntry,
                "项目配置错误",
                configError,
                IsSupported: false,
                UnsupportedReason: configError));
        }
        else if (workspace.Kind == WorkspaceKind.Project && workspace.ProjectConfig is { } config)
        {
            if (!string.IsNullOrWhiteSpace(config.Main))
            {
                items.Add(new RunTargetOption(
                    "project:entry",
                    RunTargetKind.ProjectEntry,
                    $"项目入口 ({config.Main})",
                    $"运行项目 main 入口：{config.Main}"));
            }
            else
            {
                items.Add(new RunTargetOption(
                    "project:entry",
                    RunTargetKind.ProjectEntry,
                    "项目入口（未配置）",
                    "o8package.json 未声明 main 字段",
                    IsSupported: false,
                    UnsupportedReason: "请在 o8package.json 中配置 main 入口，或选择当前文件/脚本"));
            }
        }

        if (activeTab is { } tab)
        {
            if (tab.IsOld8File)
            {
                items.Add(new RunTargetOption(
                    "file:current",
                    RunTargetKind.CurrentFile,
                    $"当前文件 ({tab.Title})",
                    $"运行当前打开的文件：{tab.FilePath}"));
            }
            else
            {
                items.Add(new RunTargetOption(
                    "file:current",
                    RunTargetKind.CurrentFile,
                    $"当前文件 ({tab.Title})",
                    $"当前文档 {tab.Title} 不是 .old8 源码",
                    IsSupported: false,
                    UnsupportedReason: "仅支持运行 .old8 源码文件"));
            }
        }

        foreach (var script in scripts)
        {
            items.Add(new RunTargetOption(
                $"script:{script.DisplayLabel}",
                RunTargetKind.ProjectScript,
                $"脚本：{script.DisplayLabel}",
                script.MaskedCommand,
                IsSupported: !script.IsEnvironmentScript,
                UnsupportedReason: script.IsEnvironmentScript ? "环境内脚本当前 CLI 不合并执行" : null,
                ScriptEntry: script));
        }

        return items;
    }
}
