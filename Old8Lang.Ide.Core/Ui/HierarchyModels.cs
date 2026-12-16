using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Ide.Core.Ui;

public enum HierarchyKind
{
    Call,
    Type
}

public enum HierarchyNodeRole
{
    Root,
    Caller,
    Callee,
    Supertype,
    Subtype,
    CallSite
}

public sealed record HierarchyCallSite(string FilePath, int Line, int Column, string Label);

public sealed class HierarchyNode
{
    public required LspHierarchyItem Item { get; init; }
    public required HierarchyKind Kind { get; init; }
    public required HierarchyNodeRole Role { get; init; }
    public required string Identity { get; init; }
    public required IReadOnlySet<string> Ancestors { get; init; }
    public required string Label { get; init; }
    public required string Detail { get; init; }
    public required string FilePath { get; init; }
    public required int Line { get; init; }
    public required int Column { get; init; }
    public bool IsCycle { get; init; }
    public bool CanExpandHint { get; init; }
    public IReadOnlyList<HierarchyCallSite> CallSites { get; init; } = [];
}

/// <summary>调用/类型层次树的纯数据构建：保留 data、标注调用者/被调用者、记录多位置并检测递归回边。</summary>
public static class HierarchyTreeBuilder
{
    public static string IdentityOf(LspHierarchyItem item) =>
        $"{item.Name}@{item.Uri}#{item.SelectionRange.Start.Line}:{item.SelectionRange.Start.Character}-" +
        $"{item.SelectionRange.End.Line}:{item.SelectionRange.End.Character}";

    public static string FormatLabel(HierarchyNodeRole role, string name, bool isCycle)
    {
        var prefix = role switch
        {
            HierarchyNodeRole.Caller => "调用者 · ",
            HierarchyNodeRole.Callee => "被调用者 · ",
            HierarchyNodeRole.Supertype => "父类型 · ",
            HierarchyNodeRole.Subtype => "子类型 · ",
            _ => ""
        };
        return prefix + name + (isCycle ? "（递归）" : "");
    }

    public static HierarchyNode CreateRoot(LspHierarchyItem item, HierarchyKind kind)
    {
        var path = LspClient.FromDocumentUri(item.Uri);
        var start = item.SelectionRange.Start;
        return new HierarchyNode
        {
            Item = item,
            Kind = kind,
            Role = HierarchyNodeRole.Root,
            Identity = IdentityOf(item),
            Ancestors = new HashSet<string>(StringComparer.Ordinal),
            Label = item.Name,
            Detail = item.Detail ?? "",
            FilePath = path,
            Line = start.Line + 1,
            Column = start.Character + 1,
            IsCycle = false,
            CanExpandHint = true
        };
    }

    public static IReadOnlyList<HierarchyNode> BuildCallChildren(
        HierarchyNode parent,
        IReadOnlyList<LspCallHierarchyEdge> edges,
        bool incoming)
    {
        var role = incoming ? HierarchyNodeRole.Caller : HierarchyNodeRole.Callee;
        var result = new List<HierarchyNode>();
        foreach (var edge in edges)
        {
            if (edge?.Item is null) continue;
            var item = edge.Item;
            var childFile = LspClient.FromDocumentUri(item.Uri);
            var childIdentity = IdentityOf(item);
            var ancestors = NextAncestors(parent);
            var isCycle = ancestors.Contains(childIdentity);

            var callSites = BuildCallSites(edge.FromRanges, incoming ? childFile : parent.FilePath, childFile);
            var start = incoming && callSites.Count > 0
                ? new Position(callSites[0].Line, callSites[0].Column)
                : new Position(item.SelectionRange.Start.Line + 1, item.SelectionRange.Start.Character + 1);

            result.Add(new HierarchyNode
            {
                Item = item,
                Kind = HierarchyKind.Call,
                Role = role,
                Identity = childIdentity,
                Ancestors = ancestors,
                Label = FormatLabel(role, item.Name, isCycle),
                Detail = item.Detail ?? "",
                FilePath = childFile,
                Line = start.Line,
                Column = start.Column,
                IsCycle = isCycle,
                CanExpandHint = !isCycle,
                CallSites = callSites
            });
        }

        return result;
    }

    public static IReadOnlyList<HierarchyNode> BuildTypeChildren(
        HierarchyNode parent,
        IReadOnlyList<LspHierarchyItem> items,
        bool supertypes)
    {
        var role = supertypes ? HierarchyNodeRole.Supertype : HierarchyNodeRole.Subtype;
        var result = new List<HierarchyNode>();
        foreach (var item in items)
        {
            if (item is null) continue;
            var childFile = LspClient.FromDocumentUri(item.Uri);
            var childIdentity = IdentityOf(item);
            var ancestors = NextAncestors(parent);
            var isCycle = ancestors.Contains(childIdentity);
            var start = item.SelectionRange.Start;
            result.Add(new HierarchyNode
            {
                Item = item,
                Kind = HierarchyKind.Type,
                Role = role,
                Identity = childIdentity,
                Ancestors = ancestors,
                Label = FormatLabel(role, item.Name, isCycle),
                Detail = item.Detail ?? "",
                FilePath = childFile,
                Line = start.Line + 1,
                Column = start.Character + 1,
                IsCycle = isCycle,
                CanExpandHint = !isCycle,
                CallSites = []
            });
        }

        return result;
    }

    private static HashSet<string> NextAncestors(HierarchyNode parent)
    {
        var ancestors = new HashSet<string>(parent.Ancestors, StringComparer.Ordinal)
        {
            parent.Identity
        };
        return ancestors;
    }

    private static IReadOnlyList<HierarchyCallSite> BuildCallSites(
        IReadOnlyList<LspRange> ranges,
        string rangeFilePath,
        string itemFilePath)
    {
        var sites = new List<HierarchyCallSite>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var range in ranges)
        {
            var line = range.Start.Line + 1;
            var column = range.Start.Character + 1;
            var key = $"{rangeFilePath}#{line}:{column}";
            if (!seen.Add(key)) continue;
            var label = string.Equals(rangeFilePath, itemFilePath, StringComparison.OrdinalIgnoreCase)
                ? $"调用位置 {line}:{column}"
                : $"调用位置 {Path.GetFileName(rangeFilePath)}:{line}:{column}";
            sites.Add(new HierarchyCallSite(rangeFilePath, line, column, label));
        }

        return sites;
    }

    private readonly record struct Position(int Line, int Column);
}
