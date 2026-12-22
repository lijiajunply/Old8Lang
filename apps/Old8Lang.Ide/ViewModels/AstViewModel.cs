using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Ide.ViewModels;

public sealed class AstTreeItemViewModel
{
    public required string NodeId { get; init; }
    public required string Kind { get; init; }
    public required string Label { get; init; }
    public string? Summary { get; init; }
    public SourceLocationDto? Location { get; init; }
    public required IReadOnlyDictionary<string, string> Properties { get; init; }
    public ObservableCollection<AstTreeItemViewModel> Children { get; } = [];
    public string LocationText => Location is null ? "" : $"L{Location.Line}:{Location.Column + 1}";

    public static AstTreeItemViewModel FromDto(AstNodeDto dto)
    {
        var vm = new AstTreeItemViewModel
        {
            NodeId = dto.NodeId,
            Kind = dto.Kind,
            Label = dto.Label,
            Summary = dto.Summary,
            Location = dto.Location,
            Properties = dto.Properties
        };

        foreach (var child in dto.Children)
        {
            vm.Children.Add(FromDto(child));
        }

        return vm;
    }
}

public sealed record PropertyKeyValue(string Key, string Value);

/// <summary>
/// 右侧实时 AST 面板 ViewModel：带版本号、解析失败/过期提示、搜索过滤与属性检查。
/// </summary>
public partial class AstViewModel : ViewModelBase
{
    private AstNodeDto? _lastValidRoot;

    [ObservableProperty]
    public partial string StatusText { get; set; } = "等待打开 .old8 文档";

    [ObservableProperty]
    public partial bool IsSupported { get; set; }

    [ObservableProperty]
    public partial string VersionBadge { get; set; } = "v-";

    [ObservableProperty]
    public partial bool IsStale { get; set; }

    [ObservableProperty]
    public partial bool HasParseError { get; set; }

    [ObservableProperty]
    public partial string SearchQuery { get; set; } = "";

    [ObservableProperty]
    public partial AstTreeItemViewModel? SelectedNode { get; set; }

    public ObservableCollection<AstTreeItemViewModel> RootNodes { get; } = [];
    public ObservableCollection<PropertyKeyValue> SelectedProperties { get; } = [];

    partial void OnSelectedNodeChanged(AstTreeItemViewModel? value)
    {
        SelectedProperties.Clear();
        if (value is null) return;
        SelectedProperties.Add(new PropertyKeyValue("Kind", value.Kind));
        SelectedProperties.Add(new PropertyKeyValue("NodeId", value.NodeId));
        if (value.Location is not null)
        {
            SelectedProperties.Add(new PropertyKeyValue("位置", $"行 {value.Location.Line}, 列 {value.Location.Column + 1}"));
        }

        foreach (var (k, v) in value.Properties)
        {
            SelectedProperties.Add(new PropertyKeyValue(k, v));
        }
    }

    partial void OnSearchQueryChanged(string value)
    {
        _ = value;
        RebuildTree();
    }

    public void ApplySnapshot(AstSnapshotDto? snapshot)
    {
        IsSupported = true;
        if (snapshot is null)
        {
            StatusText = "AST 暂不可用";
            return;
        }

        VersionBadge = snapshot.DocumentVersion.HasValue
            ? $"v{snapshot.DocumentVersion.Value} (#{snapshot.InternalVersion})"
            : $"#{snapshot.InternalVersion}";

        switch (snapshot.Status)
        {
            case "ok" when snapshot.Root is not null:
                _lastValidRoot = snapshot.Root;
                HasParseError = false;
                IsStale = false;
                StatusText = snapshot.Truncated
                    ? $"已解析 {snapshot.NodeCount} 节点（已截断）"
                    : $"已解析 {snapshot.NodeCount} 节点";
                RebuildTree();
                break;

            case "parse_failed":
                HasParseError = true;
                IsStale = _lastValidRoot is not null;
                StatusText = _lastValidRoot is not null
                    ? $"{snapshot.StatusMessage ?? "当前版本解析失败"}（保留上次成功树，已过期）"
                    : snapshot.StatusMessage ?? "当前版本解析失败";
                break;

            case "version_mismatch":
                IsStale = true;
                StatusText = snapshot.StatusMessage ?? "版本不匹配，等待最新解析";
                break;

            default:
                StatusText = snapshot.StatusMessage ?? snapshot.Status;
                break;
        }
    }

    public void MarkStale(string reason)
    {
        IsStale = true;
        StatusText = reason;
    }

    public void PrepareForDocument()
    {
        _lastValidRoot = null;
        RootNodes.Clear();
        SelectedProperties.Clear();
        SelectedNode = null;
        IsStale = false;
        HasParseError = false;
        IsSupported = true;
        VersionBadge = "v-";
        StatusText = "正在解析 AST...";
    }

    public void SetUnsupportedFile(string? fileName = null)
    {
        _lastValidRoot = null;
        RootNodes.Clear();
        SelectedProperties.Clear();
        SelectedNode = null;
        IsStale = false;
        HasParseError = false;
        IsSupported = false;
        VersionBadge = "v-";
        StatusText = string.IsNullOrWhiteSpace(fileName)
            ? "仅 .old8 文件显示 AST"
            : $"仅 .old8 文件显示 AST（当前：{fileName}）";
    }

    public void Clear(string statusText = "等待打开 .old8 文档")
    {
        _lastValidRoot = null;
        RootNodes.Clear();
        SelectedProperties.Clear();
        SelectedNode = null;
        IsStale = false;
        HasParseError = false;
        IsSupported = false;
        VersionBadge = "v-";
        StatusText = statusText;
    }

    private void RebuildTree()
    {
        RootNodes.Clear();
        if (_lastValidRoot is null) return;

        var filter = SearchQuery.Trim();
        if (string.IsNullOrEmpty(filter))
        {
            RootNodes.Add(AstTreeItemViewModel.FromDto(_lastValidRoot));
        }
        else
        {
            var filtered = FilterNode(_lastValidRoot, filter);
            if (filtered is not null)
            {
                RootNodes.Add(filtered);
            }
        }
    }

    private static AstTreeItemViewModel? FilterNode(AstNodeDto dto, string query)
    {
        var selfMatch = dto.Label.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        dto.Kind.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        (dto.Summary?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

        var matchedChildren = new List<AstTreeItemViewModel>();
        foreach (var child in dto.Children)
        {
            var mc = FilterNode(child, query);
            if (mc is not null) matchedChildren.Add(mc);
        }

        if (!selfMatch && matchedChildren.Count == 0) return null;

        var vm = new AstTreeItemViewModel
        {
            NodeId = dto.NodeId,
            Kind = dto.Kind,
            Label = dto.Label,
            Summary = dto.Summary,
            Location = dto.Location,
            Properties = dto.Properties
        };

        foreach (var mc in matchedChildren)
        {
            vm.Children.Add(mc);
        }

        return vm;
    }
}
