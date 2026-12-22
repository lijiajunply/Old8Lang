using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Old8Lang.Ide.Core.Ui;

namespace Old8Lang.Ide.ViewModels;

public sealed partial class HierarchyNodeViewModel : ObservableObject
{
    public HierarchyNode? Model { get; }
    public ObservableCollection<HierarchyNodeViewModel> Children { get; } = [];

    [ObservableProperty]
    public partial string Label { get; set; } = "";

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    [ObservableProperty]
    public partial bool IsLoaded { get; set; }

    public bool IsPlaceholder { get; private init; }
    public bool IsOccurrence => Model?.Role == HierarchyNodeRole.CallSite;
    public bool IsCycle => Model?.IsCycle == true;
    public bool CanExpand => !IsPlaceholder && !IsOccurrence && Model is { CanExpandHint: true };
    public string FilePath => Model?.FilePath ?? "";
    public int Line => Model?.Line ?? 0;
    public int Column => Model?.Column ?? 0;

    public string Detail => Model?.Detail ?? "";
    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);

    public string LocationText => IsPlaceholder || string.IsNullOrWhiteSpace(FilePath)
        ? ""
        : $"{Path.GetFileName(FilePath)}:{Line}:{Column}";

    public string ToolTipText => IsPlaceholder
        ? Label
        : string.IsNullOrWhiteSpace(Detail)
            ? $"{Label} · {LocationText}"
            : $"{Label} · {Detail} · {LocationText}";

    private HierarchyNodeViewModel(HierarchyNode? model)
    {
        Model = model;
    }

    public static HierarchyNodeViewModel Create(HierarchyNode model)
    {
        var node = new HierarchyNodeViewModel(model) { Label = model.Label };
        if (model.CallSites.Count > 1)
        {
            foreach (var site in model.CallSites)
            {
                var siteModel = new HierarchyNode
                {
                    Item = model.Item,
                    Kind = model.Kind,
                    Role = HierarchyNodeRole.CallSite,
                    Identity = model.Identity + "@site",
                    Ancestors = model.Ancestors,
                    Label = site.Label,
                    Detail = "",
                    FilePath = site.FilePath,
                    Line = site.Line,
                    Column = site.Column,
                    IsCycle = false,
                    CanExpandHint = false
                };
                node.Children.Add(new HierarchyNodeViewModel(siteModel) { Label = site.Label });
            }
        }

        if (model.CanExpandHint)
        {
            node.Children.Add(CreatePlaceholder("展开以加载…"));
        }

        return node;
    }

    public static HierarchyNodeViewModel CreatePlaceholder(string text) =>
        new(null) { IsPlaceholder = true, Label = text };

    public void BeginLoading()
    {
        IsLoading = true;
        var placeholder = Children.FirstOrDefault(child => child.IsPlaceholder);
        if (placeholder is not null) placeholder.Label = "加载中…";
    }

    public void CompleteLoading(IReadOnlyList<HierarchyNodeViewModel> children, string? error)
    {
        IsLoading = false;
        IsLoaded = true;
        for (var i = Children.Count - 1; i >= 0; i--)
        {
            if (Children[i].IsPlaceholder) Children.RemoveAt(i);
        }

        foreach (var child in children)
        {
            Children.Add(child);
        }

        if (!string.IsNullOrWhiteSpace(error))
        {
            Children.Add(CreatePlaceholder($"加载失败：{error}"));
        }
        else if (Children.Count == 0 && CanExpand)
        {
            Children.Add(CreatePlaceholder("（无更深层次）"));
        }
    }
}
