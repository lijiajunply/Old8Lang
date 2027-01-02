using Old8Lang.GuiLib;
using Old8Lang.GuiLib.Avalonia;
using Old8Lang.GuiLib.Web.Local;

namespace Old8Lang.App.Commands;

/// <summary>
/// 延迟解析的 GUI 后端选择包装器：首次 <c>Gui.Run</c> 时按
/// CLI <c>--gui</c> &gt; 环境变量 <c>OLD8_GUI_BACKEND</c>（此时项目环境已加载）&gt; 默认 <c>avalonia</c> 解析。
/// </summary>
internal sealed class SwitchingGuiDesktop : IGuiDesktop
{
    private readonly Lock _gate = new();
    private IGuiDesktop? _resolved;
    private string? _explicitBackend;
    private int? _explicitPort;
    private bool _noOpen;
    private string? _scriptBackend;
    private int? _scriptPort;
    private bool _scriptNoOpen;

    /// <summary>当前进程内由 Program 创建的桌面包装器，供项目脚本与交互输入补充 GUI 选项。</summary>
    public static SwitchingGuiDesktop? Active { get; private set; }

    public SwitchingGuiDesktop(string? explicitBackend, int? explicitPort, bool noOpen)
    {
        _explicitBackend = explicitBackend;
        _explicitPort = explicitPort;
        _noOpen = noOpen;
        Active = this;
    }

    /// <summary>在首次解析桌面之前合并来自交互输入的 GUI 选项（优先于项目脚本与环境变量）。</summary>
    public void ApplyOptions(string? backend, int? port, bool noOpen)
    {
        lock (_gate)
        {
            if (_resolved is not null)
            {
                return;
            }

            if (backend is not null) _explicitBackend = backend;
            if (port is not null) _explicitPort = port;
            if (noOpen) _noOpen = true;
        }
    }

    /// <summary>项目脚本中的 GUI 选项仅在命令行未显式设置对应项时作为默认值生效。</summary>
    public void ApplyScriptDefaults(string? backend, int? port, bool noOpen)
    {
        lock (_gate)
        {
            if (_resolved is not null)
            {
                return;
            }

            if (backend is not null) _scriptBackend = backend;
            if (port is not null) _scriptPort = port;
            if (noOpen) _scriptNoOpen = true;
        }
    }

    private IGuiDesktop Resolve()
    {
        var existing = Volatile.Read(ref _resolved);
        if (existing is not null)
        {
            return existing;
        }

        lock (_gate)
        {
            if (_resolved is not null)
            {
                return _resolved;
            }

            var backend = !string.IsNullOrWhiteSpace(_explicitBackend)
                ? _explicitBackend
                : !string.IsNullOrWhiteSpace(_scriptBackend)
                    ? _scriptBackend
                    : Environment.GetEnvironmentVariable("OLD8_GUI_BACKEND")?.Trim();
            if (string.IsNullOrWhiteSpace(backend))
            {
                backend = "avalonia";
            }

            _resolved = backend.Trim().ToLowerInvariant() switch
            {
                "avalonia" => new AvaloniaGuiDesktop(),
                "web" => new LocalWebGuiDesktop(_explicitPort ?? _scriptPort ?? 0,
                    openBrowser: !(_noOpen || _scriptNoOpen)),
                _ => throw new GuiException($"未知的 GUI 后端 '{backend}'，可选: avalonia, web")
            };
            return _resolved;
        }
    }

    public void Run(string title, GuiSession session) => Resolve().Run(title, session);

    public void OpenWindow(string title, GuiSession session) => Resolve().OpenWindow(title, session);

    public void Post(Action action)
    {
        var inner = Volatile.Read(ref _resolved);
        if (inner is not null)
        {
            inner.Post(action);
        }
    }
}
