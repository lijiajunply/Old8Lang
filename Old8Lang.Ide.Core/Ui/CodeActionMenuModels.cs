using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Ide.Core.Ui;

public sealed record CodeActionMenuGroup(string Title, IReadOnlyList<LspCodeAction> Actions);

/// <summary>桌面代码操作菜单分组与空状态文案：修复当前问题 / 重构选区 / 文件操作。</summary>
public static class CodeActionMenuBuilder
{
    public const string QuickFixGroup = "修复当前问题";
    public const string RefactorGroup = "重构选区";
    public const string FileGroup = "文件操作";

    public static string GroupTitleFor(LspCodeAction action)
    {
        var kind = action.Kind ?? "";
        if (kind.Equals("quickfix", StringComparison.OrdinalIgnoreCase)) return QuickFixGroup;
        if (kind.StartsWith("refactor", StringComparison.OrdinalIgnoreCase)) return RefactorGroup;
        return FileGroup;
    }

    public static IReadOnlyList<CodeActionMenuGroup> Group(IReadOnlyList<LspCodeAction> actions)
    {
        var grouped = new List<CodeActionMenuGroup>();
        foreach (var title in new[] { QuickFixGroup, RefactorGroup, FileGroup })
        {
            var items = actions.Where(action => GroupTitleFor(action) == title).ToList();
            if (items.Count > 0) grouped.Add(new CodeActionMenuGroup(title, items));
        }

        return grouped;
    }

    public static string DescribeEmptyState(bool lspAvailable, bool stillChecking)
    {
        if (!lspAvailable) return "语言服务未启动，无法获取代码操作。";
        if (stillChecking) return "语言服务仍在检查工作区，当前没有适用修改，请稍候重试。";
        return "当前位置没有适用的代码修改。";
    }
}

/// <summary>
/// 异步代码动作菜单的小型代次门闩：每次重新打开菜单递增代次，
/// 关闭或切换上下文时显式失效，旧响应只能丢弃。
/// </summary>
public sealed class CodeActionMenuRequestGate
{
    private long _generation;

    public long Begin() => ++_generation;

    public void Invalidate() => _generation++;

    public bool IsCurrent(long generation) => generation == _generation;
}
