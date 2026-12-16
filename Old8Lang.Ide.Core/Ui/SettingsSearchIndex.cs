namespace Old8Lang.Ide.Core.Ui;

public sealed record SettingsCategoryDescriptor(
    string Id,
    string Title,
    string Subtitle);

public sealed record SettingsSearchEntry(
    string Id,
    string CategoryId,
    string CategoryTitle,
    string Title,
    string Description,
    IReadOnlyList<string> Keywords);

public sealed record SettingsCategoryMatch(
    SettingsCategoryDescriptor Category,
    IReadOnlyList<SettingsSearchEntry> Entries);

/// <summary>
/// 统一设置中心的纯数据搜索索引：支持中英文多词过滤与按分类聚合。
/// </summary>
public static class SettingsSearchIndex
{
    public const string CategoryAppearance = "appearance";
    public const string CategoryEditor = "editor";
    public const string CategoryNavigation = "navigation";
    public const string CategoryRun = "run";
    public const string CategoryDebug = "debug";
    public const string CategoryServices = "services";

    public static IReadOnlyList<SettingsCategoryDescriptor> Categories { get; } =
    [
        new(CategoryAppearance, "外观与布局", "主题、界面密度、Islands 岛屿布局、高对比度与动效"),
        new(CategoryEditor, "编辑器", "字体、字号、缩进、换行、空白字符与保存格式化"),
        new(CategoryNavigation, "导航与快捷键", "双 Shift 统一搜索窗口、快捷键预设与常用快捷键速查"),
        new(CategoryRun, "运行与构建", "默认执行模式、预处理符号 (-D) 与运行行为"),
        new(CategoryDebug, "调试", "默认调试模式、入口暂停与远程附加默认地址"),
        new(CategoryServices, "语言服务与诊断", "LSP 通信跟踪、服务重启、工具路径与配置文件路径")
    ];

    public static IReadOnlyList<SettingsSearchEntry> Entries { get; } =
    [
        // 外观与布局
        new("appearance.theme", CategoryAppearance, "外观与布局", "主题外观", "跟随系统、浅色或深色主题",
            ["theme", "dark", "light", "system", "主题", "外观", "深色", "浅色"]),
        new("appearance.density", CategoryAppearance, "外观与布局", "界面密度", "标准或紧凑控件高度与内边距",
            ["density", "compact", "standard", "密度", "紧凑", "标准"]),
        new("appearance.islands", CategoryAppearance, "外观与布局", "Islands 岛屿化布局", "工作区四板块圆角岛屿与底框间隙",
            ["islands", "layout", "radius", "gap", "岛屿", "圆角", "布局"]),
        new("appearance.highContrast", CategoryAppearance, "外观与布局", "高对比度模式", "启用满足 WCAG AAA 正文对比度的高对比度色板并关闭透明",
            ["contrast", "a11y", "accessibility", "wcag", "高对比", "无障碍"]),
        new("appearance.transparency", CategoryAppearance, "外观与布局", "窗口透明材质", "在非高对比度且未减少动画时启用原生 Acrylic 透明材质",
            ["transparency", "acrylic", "blur", "glass", "透明", "毛玻璃", "材质"]),
        new("appearance.motion", CategoryAppearance, "外观与布局", "动效模式", "跟随系统、正常或减少动画（关闭位移动效）",
            ["motion", "animation", "reduce", "动画", "动效", "减少动画"]),
        new("appearance.resetLayout", CategoryAppearance, "外观与布局", "恢复默认布局", "重置左右下三面板宽度与可见性",
            ["reset", "layout", "pane", "恢复", "默认布局"]),

        // 编辑器
        new("editor.fontFamily", CategoryEditor, "编辑器", "代码字体", "自定义等宽字体族，留空使用默认等宽字体链",
            ["font", "family", "monospace", "字体", "等宽"]),
        new("editor.fontSize", CategoryEditor, "编辑器", "代码字号", "编辑器字体大小（11–24 pt）",
            ["font", "size", "字号", "字体大小"]),
        new("editor.tabSize", CategoryEditor, "编辑器", "Tab 宽度", "缩进宽度（2 / 4 / 8 空格）",
            ["tab", "indent", "indentation", "缩进", "制表符"]),
        new("editor.convertTabsToSpaces", CategoryEditor, "编辑器", "使用空格替代 Tab", "按 Tab 键时插入空格而非制表符",
            ["spaces", "tab", "indent", "空格", "制表符"]),
        new("editor.wordWrap", CategoryEditor, "编辑器", "自动换行", "长行超出视口时自动折行显示",
            ["wrap", "wordwrap", "line", "换行", "自动换行"]),
        new("editor.showLineNumbers", CategoryEditor, "编辑器", "显示行号", "在编辑器左侧边栏显示行号",
            ["line", "number", "行号"]),
        new("editor.showWhitespace", CategoryEditor, "编辑器", "显示空白字符", "可视化空格与制表符",
            ["whitespace", "space", "tab", "空白", "空格"]),
        new("editor.formatOnSave", CategoryEditor, "编辑器", "保存时自动格式化", "保存可编辑的 .old8 文件前通过 LSP 自动格式化",
            ["format", "save", "lsp", "格式化", "保存"]),
        new("editor.parameterHints", CategoryEditor, "编辑器", "参数名提示", "在调用处显示参数名与未知参数占位",
            ["inlay", "hint", "parameter", "参数", "提示", "内联"]),
        new("editor.inferredTypeHints", CategoryEditor, "编辑器", "推断类型提示", "显示语言服务推断的局部变量类型",
            ["inlay", "type", "inferred", "类型", "推断", "提示"]),
        new("editor.codeLensReferences", CategoryEditor, "编辑器", "引用 CodeLens", "在声明上方显示引用数量",
            ["codelens", "reference", "引用", "计数"]),
        new("editor.documentHighlights", CategoryEditor, "编辑器", "文档符号高亮", "高亮光标所在符号的引用位置",
            ["highlight", "occurrence", "高亮", "符号"]),
        new("editor.folding", CategoryEditor, "编辑器", "代码折叠", "按语言服务范围折叠代码块",
            ["fold", "folding", "range", "折叠"]),
        new("editor.documentLinks", CategoryEditor, "编辑器", "文档链接", "支持 Ctrl/Cmd+点击链接跳转",
            ["link", "documentlink", "链接"]),
        new("editor.semanticTokens", CategoryEditor, "编辑器", "语义令牌", "按语言服务语义类型着色",
            ["semantic", "token", "color", "语义", "令牌", "着色"]),
        new("editor.diagnosticsLevel", CategoryEditor, "编辑器", "诊断级别", "语言服务发送的最低诊断严重级别",
            ["diagnostic", "severity", "level", "诊断", "级别"]),

        // 导航与快捷键
        new("navigation.shortcutPreset", CategoryNavigation, "导航与快捷键", "快捷键预设", "在 Old8Lang 默认键位与 Visual Studio 2022 键位之间切换，切换前列出将改变用途的键",
            ["shortcut", "keymap", "keyboard", "preset", "visual studio", "vs", "快捷键", "键位", "预设"]),
        new("navigation.doubleShiftEnabled", CategoryNavigation, "导航与快捷键", "双 Shift 统一搜索", "连续两次轻按 Shift 打开统一搜索浮层",
            ["shift", "double", "search", "everywhere", "双shift", "统一搜索"]),
        new("navigation.doubleShiftWindowMs", CategoryNavigation, "导航与快捷键", "双 Shift 时间窗口", "两次按下 Shift 的最大间隔（200–600 ms）",
            ["shift", "window", "delay", "ms", "间隔", "时间窗口"]),
        new("navigation.shortcuts", CategoryNavigation, "导航与快捷键", "快捷键速查表", "查看桌面 IDE 已注册命令与快捷键映射",
            ["shortcut", "keymap", "hotkey", "快捷键", "键位"]),

        // 运行与构建
        new("run.defaultMode", CategoryRun, "运行与构建", "默认执行模式", "新建或未指定工作区覆盖时的默认模式（Interpreter / VM / IL）",
            ["run", "mode", "interpreter", "vm", "il", "执行模式", "运行"]),
        new("run.preprocessorSymbols", CategoryRun, "运行与构建", "预处理符号 (-D)", "默认注入的条件编译预处理符号",
            ["preprocessor", "define", "-d", "symbol", "预处理", "符号", "宏"]),
        new("run.autoSaveBeforeRun", CategoryRun, "运行与构建", "运行前自动保存", "启动运行或构建前自动保存已修改的文档",
            ["autosave", "save", "run", "自动保存", "运行"]),
        new("run.focusOutputOnRun", CategoryRun, "运行与构建", "运行后聚焦输出面板", "开启后运行会自动把焦点切到底部输出控制台（默认关闭以保持编辑器焦点）",
            ["focus", "output", "console", "焦点", "输出"]),

        // 调试
        new("debug.defaultMode", CategoryDebug, "调试", "默认调试模式", "DAP 调试默认使用的后端（Interpreter / VM）",
            ["debug", "dap", "mode", "vm", "interpreter", "调试模式"]),
        new("debug.stopOnEntry", CategoryDebug, "调试", "入口暂停", "启动调试时在程序首行自动暂停",
            ["stop", "entry", "breakpoint", "入口暂停", "断点"]),
        new("debug.remoteAddress", CategoryDebug, "调试", "默认远程调试地址", "远程 TCP 附加默认主机与端口（不含令牌）",
            ["remote", "tcp", "host", "port", "attach", "远程", "附加", "端口"]),

        // 语言服务与诊断
        new("services.lspTrace", CategoryServices, "语言服务与诊断", "LSP 通信跟踪", "在「构建与服务」面板输出 LSP JSON-RPC 通信日志",
            ["lsp", "trace", "log", "rpc", "跟踪", "语言服务", "日志"]),
        new("services.actions", CategoryServices, "语言服务与诊断", "重启语言服务与构建进程", "手动重启 LSP 或 Worker 后台进程",
            ["restart", "lsp", "worker", "重启", "服务", "诊断"]),
        new("services.toolPaths", CategoryServices, "语言服务与诊断", "工具路径", "覆盖 Old8Lang CLI、LSP 与 Worker 的可执行路径；留空自动探测",
            ["tool", "path", "cli", "lsp", "worker", "工具", "路径", "探测", "命令"]),
        new("services.repositoryRoot", CategoryServices, "语言服务与诊断", "开发仓库目录", "指定包含 Old8Lang.slnx 的源码仓库根目录；留空自动探测",
            ["repository", "repo", "source", "root", "仓库", "源码", "开发", "路径"])
    ];

    public static IReadOnlyList<SettingsSearchEntry> Search(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return Entries;
        }

        var tokens = query.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return Entries;
        }

        return Entries
            .Where(entry => tokens.All(token => MatchesToken(entry, token)))
            .ToArray();
    }

    public static IReadOnlyList<SettingsCategoryMatch> SearchGrouped(string? query)
    {
        var matched = Search(query);
        var byCategory = matched
            .GroupBy(e => e.CategoryId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<SettingsSearchEntry>)g.ToArray(), StringComparer.Ordinal);

        var result = new List<SettingsCategoryMatch>(Categories.Count);
        foreach (var category in Categories)
        {
            if (byCategory.TryGetValue(category.Id, out var items) && items.Count > 0)
            {
                result.Add(new SettingsCategoryMatch(category, items));
            }
        }

        return result;
    }

    private static bool MatchesToken(SettingsSearchEntry entry, string token)
    {
        if (entry.Title.Contains(token, StringComparison.OrdinalIgnoreCase) ||
            entry.Description.Contains(token, StringComparison.OrdinalIgnoreCase) ||
            entry.CategoryTitle.Contains(token, StringComparison.OrdinalIgnoreCase) ||
            entry.Id.Contains(token, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return entry.Keywords.Any(k => k.Contains(token, StringComparison.OrdinalIgnoreCase));
    }
}
