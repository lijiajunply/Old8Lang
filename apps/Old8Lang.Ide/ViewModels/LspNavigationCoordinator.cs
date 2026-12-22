using System.Collections.ObjectModel;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.Models;

namespace Old8Lang.Ide.ViewModels;

/// <summary>LSP 导航状态协调器：导航历史、问题/引用列表、层次视图根节点与项目过滤选项。</summary>
public sealed class LspNavigationCoordinator
{
    public NavigationHistory Navigation { get; } = new();
    public ObservableCollection<ProblemItemViewModel> Problems { get; } = [];
    public ObservableCollection<ReferenceItemViewModel> References { get; } = [];
    public ObservableCollection<HierarchyNodeViewModel> HierarchyRoots { get; } = [];
    public ObservableCollection<string> ProblemProjectFilterOptions { get; } = ["全部"];

    public void ReplaceProblems(IEnumerable<ProblemItemViewModel> items)
    {
        Problems.Clear();
        foreach (var item in items)
        {
            Problems.Add(item);
        }
    }

    public void ReplaceReferences(IEnumerable<ReferenceItemViewModel> items)
    {
        References.Clear();
        foreach (var item in items)
        {
            References.Add(item);
        }
    }

    public void ReplaceHierarchyRoots(IEnumerable<HierarchyNodeViewModel> items)
    {
        HierarchyRoots.Clear();
        foreach (var item in items)
        {
            HierarchyRoots.Add(item);
        }
    }
}
