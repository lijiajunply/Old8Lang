namespace Old8Lang.GuiLib;

/// <summary>
/// 每个 Old8Lang 宿主目录对应的桌面实现注册表，避免跨宿主共享。
/// </summary>
public static class GuiDesktopRegistry
{
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, Holder> Registry = new();

    private sealed class Holder(IGuiDesktop desktop)
    {
        public IGuiDesktop Desktop { get; } = desktop;
    }

    public static void Register(object hostOwner, IGuiDesktop desktop)
    {
        ArgumentNullException.ThrowIfNull(hostOwner);
        ArgumentNullException.ThrowIfNull(desktop);
        Registry.AddOrUpdate(hostOwner, new Holder(desktop));
    }

    public static bool TryGet(object? hostOwner, out IGuiDesktop desktop)
    {
        if (hostOwner is not null && Registry.TryGetValue(hostOwner, out var holder))
        {
            desktop = holder.Desktop;
            return true;
        }

        desktop = null!;
        return false;
    }

    public static IGuiDesktop GetRequired(object? hostOwner)
    {
        if (TryGet(hostOwner, out var desktop))
        {
            return desktop;
        }

        throw new GuiException("Gui.Run: 当前主机未注册 Gui 桌面适配器；请使用包含 GUI 组件的 Old8Lang 发行版运行");
    }
}

/// <summary>
/// 桌面应用实现：同步进入事件循环，窗口关闭后返回。
/// </summary>
public interface IGuiDesktop
{
    void Run(string title, GuiSession session);
}
