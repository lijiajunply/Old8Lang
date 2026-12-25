namespace Old8Lang.Ide.Core.Ui;

/// <summary>
/// 命令可用性评估结果。禁用时必须给出明确原因，供工具栏提示与命令面板展示。
/// </summary>
public readonly record struct CommandAvailability(bool CanExecute, string? DisabledReason = null)
{
    public static CommandAvailability Enabled => new(true);
    public static CommandAvailability Disabled(string reason) => new(false, reason);
}

/// <summary>
/// 供命令目录评估可用条件的只读上下文快照；纯数据，不依赖 Avalonia。
/// </summary>
public sealed record IdeCommandContext
{
    public bool HasActiveDocument { get; init; }
    public bool ActiveDocumentIsOld8 { get; init; }
    public bool ActiveDocumentIsReadOnly { get; init; }
    public bool ActiveDocumentIsFormAvailable { get; init; }
    public bool ActiveDocumentIsProjectConfig { get; init; }
    public bool ActiveDocumentIsFormMode { get; init; }
    public bool HasWorkspace { get; init; }
    public bool IsProjectWorkspace { get; init; }
    public bool IsLspRunning { get; init; }
    public bool IsRunning { get; init; }
    public bool IsBuilding { get; init; }
    public bool IsDebugging { get; init; }
    public bool IsDebugPaused { get; init; }
    public bool CanDebugContinue { get; init; }
    public bool IsIlMode { get; init; }
    public bool HasLastScript { get; init; }
    public bool HasUnsavedDocuments { get; init; }
    public bool HasLocatableProblems { get; init; }
    public ShortcutPreset ShortcutPreset { get; init; } = ShortcutPreset.VSCode;
    public IdePlatform? Platform { get; init; }
    public bool IsMacOs { get; init; } = OperatingSystem.IsMacOS();

    public IdePlatform ResolvePlatform() => Platform ?? (IsMacOs ? IdePlatform.MacOs : IdePlatform.Windows);
}

/// <summary>
/// 统一命令描述：同一注册目录供菜单、工具栏、命令面板与上下文动作共用。
/// </summary>
public sealed record IdeCommandDescriptor(
    string Id,
    string Title,
    string Category,
    string? MacShortcut,
    string? DefaultShortcut,
    IReadOnlyList<string> Keywords,
    Func<IdeCommandContext, CommandAvailability> EvaluateAvailability,
    bool IsContextAction = false)
{
    public string? GetShortcutHint(bool isMacOs) => isMacOs ? MacShortcut : DefaultShortcut;
}

/// <summary>
/// 已评估可用性的命令视图项。
/// </summary>
public sealed record EvaluatedIdeCommand(
    IdeCommandDescriptor Descriptor,
    CommandAvailability Availability,
    string? ShortcutHint);

/// <summary>
/// 桌面 IDE 统一命令注册目录。
/// 所有命令 ID、标题、快捷键提示与可用条件集中于此，避免菜单/工具栏/命令面板各自维护一套判断。
/// </summary>
public sealed class IdeCommandRegistry
{
    public const string FileNewProject = "file.newProject";
    public const string FileOpen = "file.open";
    public const string FileOpenFolder = "file.openFolder";
    public const string FileSave = "file.save";
    public const string FileSaveAs = "file.saveAs";
    public const string FileSaveAll = "file.saveAll";
    public const string FileReload = "file.reload";
    public const string FileCloseTab = "file.closeTab";

    public const string EditFormat = "edit.format";
    public const string EditToggleComment = "edit.toggleComment";
    public const string EditCommentLines = "edit.commentLines";
    public const string EditUncommentLines = "edit.uncommentLines";
    public const string EditComplete = "edit.complete";
    public const string EditFind = "edit.find";
    public const string EditReplace = "edit.replace";
    public const string EditGoToLine = "edit.goToLine";
    public const string EditGoToDefinition = "edit.goToDefinition";
    public const string EditFindReferences = "edit.findReferences";
    public const string EditRename = "edit.rename";
    public const string EditChangeSignatureImpact = "edit.changeSignatureImpact";
    public const string EditToggleFormMode = "edit.toggleFormMode";
    public const string EditContextActions = "edit.contextActions";
    public const string EditNavigateBack = "edit.navigateBack";
    public const string EditNavigateForward = "edit.navigateForward";
    public const string EditGoToLastEdit = "edit.goToLastEdit";
    public const string EditRecentLocations = "edit.recentLocations";
    public const string EditCallHierarchy = "edit.callHierarchy";
    public const string EditTypeHierarchy = "edit.typeHierarchy";
    public const string EditExpandSelection = "edit.expandSelection";
    public const string EditShrinkSelection = "edit.shrinkSelection";
    public const string ProjectInspect = "project.inspect";
    public const string ProjectCancelInspection = "project.cancelInspection";
    public const string ProjectChangeTrust = "project.changeTrust";

    public const string SearchEverywhere = "search.everywhere";
    public const string SearchCommands = "search.commands";
    public const string SearchInProject = "search.inProject";

    public const string ViewToggleLeftSidebar = "view.toggleLeftSidebar";
    public const string ViewToggleBottomArea = "view.toggleBottomArea";
    public const string ViewToggleRightInspector = "view.toggleRightInspector";
    public const string ViewShowOutput = "view.showOutput";
    public const string ViewShowProblems = "view.showProblems";
    public const string ViewShowTests = "view.showTests";
    public const string ViewShowSession = "view.showSession";
    public const string ViewNextProblem = "view.nextProblem";
    public const string ViewPreviousProblem = "view.previousProblem";
    public const string ViewToggleNavFiles = "view.toggleNavFiles";
    public const string ViewToggleNavOutline = "view.toggleNavOutline";
    public const string ViewToggleNavSearch = "view.toggleNavSearch";
    public const string ViewToggleNavDebug = "view.toggleNavDebug";
    public const string ViewToggleDensity = "view.toggleDensity";
    public const string ViewToggleTheme = "view.toggleTheme";
    public const string ViewToggleHighContrast = "view.toggleHighContrast";
    public const string ViewToggleReducedMotion = "view.toggleReducedMotion";
    public const string ViewToggleDoubleShift = "view.toggleDoubleShift";
    public const string ViewResetLayout = "view.resetLayout";
    public const string AppOpenSettings = "app.openSettings";

    public const string RunStart = "run.start";
    public const string RunStop = "run.stop";
    public const string RunProjectEntry = "run.projectEntry";
    public const string RunLastScript = "run.lastScript";
    public const string BuildStart = "build.start";
    public const string RunSyntaxCheck = "run.syntaxCheck";
    public const string RunProfile = "run.profile";

    public const string DebugStart = "debug.start";
    public const string DebugStop = "debug.stop";
    public const string DebugContinue = "debug.continue";
    public const string DebugPause = "debug.pause";
    public const string DebugStepOver = "debug.stepOver";
    public const string DebugStepIn = "debug.stepIn";
    public const string DebugStepOut = "debug.stepOut";
    public const string DebugToggleBreakpoint = "debug.toggleBreakpoint";

    public const string ServiceRestartLsp = "service.restartLsp";
    public const string ServiceRestartWorker = "service.restartWorker";
    public const string SessionRunSelection = "session.runSelection";
    public const string SessionReset = "session.reset";
    public const string SessionCancelExecution = "session.cancelExecution";
    public const string SessionStop = "session.stop";
    public const string TestRefresh = "test.refresh";
    public const string TestRunAll = "test.runAll";
    public const string TestRunSelected = "test.runSelected";
    public const string TestDebugSelected = "test.debugSelected";
    public const string TestRerunFailed = "test.rerunFailed";
    public const string ServiceShowIndexStatus = "service.showIndexStatus";
    public const string ServiceContinueIndex = "service.continueIndex";
    public const string ServiceRebuildIndex = "service.rebuildIndex";

    private readonly Dictionary<string, IdeCommandDescriptor> _byId = new(StringComparer.Ordinal);
    private readonly List<IdeCommandDescriptor> _ordered = [];
    private readonly Dictionary<string, Func<Task>> _handlers = new(StringComparer.Ordinal);

    public IReadOnlyList<IdeCommandDescriptor> Commands => _ordered;

    public static IdeCommandRegistry CreateDefault()
    {
        var registry = new IdeCommandRegistry();

        registry.Register(new IdeCommandDescriptor(
            SearchEverywhere, "统一搜索（文件 / 符号 / 命令）", "导航",
            "双 Shift", "双 Shift",
            ["search", "everywhere", "find", "goto", "double shift", "双 Shift", "双shift", "搜索", "查找", "定位"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            SearchCommands, "命令面板", "导航",
            "Cmd+Shift+P", "Ctrl+Shift+P",
            ["command", "palette", "action", "命令", "面板"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            SearchInProject, "项目文本搜索（左侧面板）", "导航",
            null, null,
            ["find in files", "grep", "text", "项目搜索", "文本"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            EditContextActions, "显示上下文动作", "编辑",
            "Option+Enter", "Alt+Enter",
            ["context", "action", "quick", "上下文", "动作"],
            ctx => ctx.HasActiveDocument
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("未打开文档")));

        // 文件
        registry.Register(new IdeCommandDescriptor(
            FileNewProject, "新建项目...", "文件",
            "Cmd+Shift+N", "Ctrl+Shift+N",
            ["new", "project", "template", "create", "新建", "项目", "模板", "创建"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            FileOpen, "打开文件...", "文件",
            "Cmd+O", "Ctrl+O",
            ["open", "file", "打开"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            FileOpenFolder, "打开项目文件夹...", "文件",
            "Cmd+Shift+O", "Ctrl+Shift+O",
            ["open", "folder", "project", "workspace", "项目", "文件夹"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            FileSave, "保存当前文件", "文件",
            "Cmd+S", "Ctrl+S",
            ["save", "保存"],
            ctx => ctx.HasActiveDocument && !ctx.ActiveDocumentIsReadOnly
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled(ctx.HasActiveDocument ? "当前文档为只读" : "未打开文档")));

        registry.Register(new IdeCommandDescriptor(
            FileSaveAs, "另存为...", "文件",
            "Cmd+Shift+S", "Ctrl+Shift+S",
            ["save as", "另存为"],
            ctx => ctx.HasActiveDocument
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("未打开文档")));

        registry.Register(new IdeCommandDescriptor(
            FileSaveAll, "全部保存", "文件",
            "Ctrl+Shift+S", "Ctrl+Shift+S",
            ["save all", "save", "全部保存", "保存全部"],
            ctx => ctx.HasUnsavedDocuments
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("没有未保存的文档")));

        registry.Register(new IdeCommandDescriptor(
            FileReload, "重载磁盘版本", "文件",
            null, null,
            ["reload", "revert", "disk", "重载"],
            ctx => ctx.HasActiveDocument && !ctx.ActiveDocumentIsReadOnly
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("当前文档不可重载")));

        registry.Register(new IdeCommandDescriptor(
            FileCloseTab, "关闭当前标签页", "文件",
            "Cmd+W", "Ctrl+W",
            ["close", "tab", "关闭"],
            ctx => ctx.HasActiveDocument
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("没有已打开的标签页")));

        // 编辑与上下文动作（仅暴露已有真实能力，不伪造未实现的语义修复）
        registry.Register(new IdeCommandDescriptor(
            EditGoToDefinition, "转到定义", "编辑",
            "F12", "F12",
            ["goto", "definition", "symbol", "定义", "跳转"],
            ctx => EvaluateOld8LspAction(ctx, "转到定义"),
            IsContextAction: true));

        registry.Register(new IdeCommandDescriptor(
            EditFindReferences, "查找引用", "编辑",
            "Shift+F12", "Shift+F12",
            ["references", "usages", "引用"],
            ctx => EvaluateOld8LspAction(ctx, "查找引用"),
            IsContextAction: true));

        registry.Register(new IdeCommandDescriptor(
            EditRename, "重命名符号", "编辑",
            "F2", "F2",
            ["rename", "symbol", "重命名"],
            ctx => EvaluateOld8LspAction(ctx, "重命名"),
            IsContextAction: true));

        registry.Register(new IdeCommandDescriptor(
            EditChangeSignatureImpact, "查看签名影响", "编辑",
            null, null,
            ["signature", "impact", "parameter", "签名", "参数", "影响", "重构"],
            ctx => EvaluateOld8LspAction(ctx, "查看签名影响"),
            IsContextAction: true));

        registry.Register(new IdeCommandDescriptor(
            EditFormat, "格式化当前文档", "编辑",
            null, null,
            ["format", "pretty", "格式化"],
            ctx =>
            {
                if (!ctx.HasActiveDocument) return CommandAvailability.Disabled("未打开文档");
                if (ctx.ActiveDocumentIsReadOnly) return CommandAvailability.Disabled("只读文档不可格式化");
                if (!ctx.ActiveDocumentIsOld8) return CommandAvailability.Disabled("仅支持 .old8 源码文档");
                if (!ctx.IsLspRunning) return CommandAvailability.Disabled("LSP 未连接");
                return CommandAvailability.Enabled;
            },
            IsContextAction: true));

        registry.Register(new IdeCommandDescriptor(
            EditToggleComment, "切换行注释", "编辑",
            "Cmd+/", "Ctrl+/",
            ["comment", "注释"],
            ctx => ctx.HasActiveDocument && !ctx.ActiveDocumentIsReadOnly
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("当前文档不可编辑"),
            IsContextAction: true));

        registry.Register(new IdeCommandDescriptor(
            EditCommentLines, "注释选中行", "编辑",
            "Ctrl+K, Ctrl+C", "Ctrl+K, Ctrl+C",
            ["comment", "line", "selection", "注释", "选中行", "批量注释"],
            ctx => EvaluateEditorEditability(ctx),
            IsContextAction: true));

        registry.Register(new IdeCommandDescriptor(
            EditUncommentLines, "取消注释选中行", "编辑",
            "Ctrl+K, Ctrl+U", "Ctrl+K, Ctrl+U",
            ["uncomment", "comment", "line", "selection", "取消注释", "选中行"],
            ctx => EvaluateEditorEditability(ctx),
            IsContextAction: true));

        registry.Register(new IdeCommandDescriptor(
            EditComplete, "触发代码补全", "编辑",
            "Ctrl+Space", "Ctrl+Space",
            ["complete", "completion", "intellisense", "补全", "代码补全"],
            ctx =>
            {
                if (!ctx.HasActiveDocument) return CommandAvailability.Disabled("未打开文档");
                if (ctx.ActiveDocumentIsReadOnly) return CommandAvailability.Disabled("当前文档不可编辑");
                if (ctx.ActiveDocumentIsFormMode) return CommandAvailability.Disabled("当前文档处于表单视图");
                return CommandAvailability.Enabled;
            },
            IsContextAction: true));

        registry.Register(new IdeCommandDescriptor(
            EditFind, "查找", "编辑",
            "Ctrl+F", "Ctrl+F",
            ["find", "search", "查找", "当前文档查找"],
            ctx =>
            {
                if (!ctx.HasActiveDocument) return CommandAvailability.Disabled("未打开文档");
                if (ctx.ActiveDocumentIsFormMode) return CommandAvailability.Disabled("当前文档处于表单视图");
                return CommandAvailability.Enabled;
            },
            IsContextAction: true));

        registry.Register(new IdeCommandDescriptor(
            EditReplace, "替换", "编辑",
            "Ctrl+H", "Ctrl+H",
            ["replace", "find", "替换", "当前文档替换"],
            ctx =>
            {
                if (!ctx.HasActiveDocument) return CommandAvailability.Disabled("未打开文档");
                if (ctx.ActiveDocumentIsReadOnly) return CommandAvailability.Disabled("只读文档不可替换");
                if (ctx.ActiveDocumentIsFormMode) return CommandAvailability.Disabled("当前文档处于表单视图");
                return CommandAvailability.Enabled;
            },
            IsContextAction: true));

        registry.Register(new IdeCommandDescriptor(
            EditGoToLine, "转到行...", "编辑",
            "Ctrl+G", "Ctrl+G",
            ["goto", "line", "转到行", "跳转行"],
            ctx =>
            {
                if (!ctx.HasActiveDocument) return CommandAvailability.Disabled("未打开文档");
                if (ctx.ActiveDocumentIsFormMode) return CommandAvailability.Disabled("当前文档处于表单视图");
                return CommandAvailability.Enabled;
            },
            IsContextAction: true));

        registry.Register(new IdeCommandDescriptor(
            EditNavigateBack, "后退到上一个位置", "导航",
            "Cmd+Alt+Left", "Ctrl+Alt+Left",
            ["back", "navigate", "history", "后退", "返回", "位置"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            EditNavigateForward, "前进到下一个位置", "导航",
            "Cmd+Alt+Right", "Ctrl+Alt+Right",
            ["forward", "navigate", "history", "前进", "位置"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            EditGoToLastEdit, "回到最后编辑位置", "导航",
            "Cmd+Shift+Backspace", "Ctrl+Shift+Backspace",
            ["last", "edit", "location", "最后编辑", "最近修改"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            EditRecentLocations, "最近位置...", "导航",
            "Cmd+E", "Ctrl+E",
            ["recent", "locations", "history", "最近位置", "历史"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            EditCallHierarchy, "调用层次（调用者 / 被调用者）", "导航",
            "Cmd+Alt+H", "Ctrl+Alt+H",
            ["call", "hierarchy", "callers", "callees", "调用", "层次", "调用者", "被调用者"],
            ctx =>
            {
                if (!ctx.HasActiveDocument) return CommandAvailability.Disabled("未打开文档");
                if (!ctx.ActiveDocumentIsOld8) return CommandAvailability.Disabled("仅支持 .old8 源码文档");
                if (!ctx.IsLspRunning) return CommandAvailability.Disabled("LSP 未连接");
                return CommandAvailability.Enabled;
            }));

        registry.Register(new IdeCommandDescriptor(
            EditTypeHierarchy, "类型层次（父类型 / 子类型）", "导航",
            "Cmd+Alt+T", "Ctrl+Alt+T",
            ["type", "hierarchy", "supertypes", "subtypes", "类型", "层次", "父类型", "子类型"],
            ctx =>
            {
                if (!ctx.HasActiveDocument) return CommandAvailability.Disabled("未打开文档");
                if (!ctx.ActiveDocumentIsOld8) return CommandAvailability.Disabled("仅支持 .old8 源码文档");
                if (!ctx.IsLspRunning) return CommandAvailability.Disabled("LSP 未连接");
                return CommandAvailability.Enabled;
            }));

        registry.Register(new IdeCommandDescriptor(
            EditExpandSelection, "扩展选区（语法范围）", "编辑",
            "Alt+Up", "Alt+Up",
            ["expand", "selection", "range", "扩展", "选区"],
            ctx => EvaluateOld8LspAction(ctx, "扩展选区")));

        registry.Register(new IdeCommandDescriptor(
            EditShrinkSelection, "缩小选区（语法范围）", "编辑",
            "Alt+Down", "Alt+Down",
            ["shrink", "selection", "range", "缩小", "选区"],
            ctx => EvaluateOld8LspAction(ctx, "缩小选区")));

        registry.Register(new IdeCommandDescriptor(
            ProjectInspect, "检查当前项目（含未打开文件）", "项目",
            null, null,
            ["inspect", "project", "analyze", "check", "检查", "项目", "全项目"],
            ctx => !ctx.IsLspRunning
                ? CommandAvailability.Disabled("LSP 未连接")
                : ctx.HasWorkspace
                    ? CommandAvailability.Enabled
                    : CommandAvailability.Disabled("未打开项目")));

        registry.Register(new IdeCommandDescriptor(
            ProjectCancelInspection, "取消项目检查", "项目",
            null, null,
            ["cancel", "inspection", "中断", "取消", "检查"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ProjectChangeTrust, "更改项目信任（DSL 插件）", "项目",
            null, null,
            ["trust", "dsl", "plugin", "信任", "插件"],
            ctx => ctx.HasWorkspace ? CommandAvailability.Enabled : CommandAvailability.Disabled("未打开项目")));

        registry.Register(new IdeCommandDescriptor(
            EditToggleFormMode, "切换源码 / 表单视图", "编辑",
            null, null,
            ["form", "source", "env", "config", "表单", "源码"],
            ctx => ctx.ActiveDocumentIsFormAvailable
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("当前文档没有可用表单视图"),
            IsContextAction: true));

        // 视图与外观
        registry.Register(new IdeCommandDescriptor(
            ViewToggleLeftSidebar, "切换左侧导航栏", "视图",
            "Cmd+0", "Ctrl+0",
            ["sidebar", "left", "navigator", "左侧"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewToggleBottomArea, "切换底部调试区", "视图",
            "Cmd+Shift+Y", "Ctrl+Shift+Y",
            ["bottom", "output", "debug", "底部"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewToggleRightInspector, "切换右侧检查器", "视图",
            "Cmd+Option+0", "Ctrl+Alt+0",
            ["inspector", "right", "ast", "vm", "il", "检查器"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewShowOutput, "显示输出面板", "视图",
            "Ctrl+Alt+O", "Ctrl+Alt+O",
            ["output", "build", "console", "panel", "输出", "构建", "面板"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewShowProblems, "显示问题面板", "视图",
            null, null,
            ["problems", "errors", "warnings", "diagnostics", "问题", "诊断"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewShowTests, "显示测试面板", "视图",
            null, null,
            ["test", "tests", "explorer", "测试", "用例", "测试树"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewShowSession, "显示解释会话面板", "视图",
            null, null,
            ["session", "repl", "interpret", "解释会话", "交互", "选区"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewNextProblem, "转到下一条问题", "视图",
            "F8", "F8",
            ["problems", "diagnostics", "next", "问题", "诊断", "下一条"],
            ctx => ctx.HasLocatableProblems
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("没有可定位的问题")));

        registry.Register(new IdeCommandDescriptor(
            ViewPreviousProblem, "转到上一条问题", "视图",
            "Shift+F8", "Shift+F8",
            ["problems", "diagnostics", "previous", "问题", "诊断", "上一条"],
            ctx => ctx.HasLocatableProblems
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("没有可定位的问题")));

        registry.Register(new IdeCommandDescriptor(
            ViewToggleNavFiles, "切换文件导航栏", "视图",
            "Cmd+1", "Ctrl+1",
            ["nav", "files", "sidebar", "导航", "文件", "资源管理器"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewToggleNavOutline, "切换大纲导航栏", "视图",
            "Cmd+2", "Ctrl+2",
            ["nav", "outline", "symbols", "sidebar", "导航", "大纲"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewToggleNavSearch, "切换搜索导航栏", "视图",
            "Cmd+3", "Ctrl+3",
            ["nav", "search", "sidebar", "导航", "搜索"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewToggleNavDebug, "切换调试导航栏", "视图",
            "Cmd+4", "Ctrl+4",
            ["nav", "debug", "breakpoints", "sidebar", "导航", "调试"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewToggleDensity, "切换标准 / 紧凑密度", "视图",
            null, null,
            ["density", "compact", "standard", "密度", "紧凑"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewToggleTheme, "切换浅色 / 深色外观", "视图",
            null, null,
            ["theme", "light", "dark", "主题", "外观", "浅色", "深色"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewToggleHighContrast, "切换高对比度外观", "视图",
            null, null,
            ["contrast", "accessibility", "a11y", "高对比", "无障碍"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewToggleReducedMotion, "切换减少动画模式", "视图",
            null, null,
            ["motion", "animation", "reduce", "动画", "减少动画"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewToggleDoubleShift, "开关双 Shift 统一搜索", "视图",
            null, null,
            ["shift", "double shift", "search", "双shift"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ViewResetLayout, "恢复默认布局", "视图",
            null, null,
            ["reset", "layout", "布局", "恢复"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            AppOpenSettings, "打开设置...", "视图",
            "Cmd+,", "Ctrl+,",
            ["settings", "preferences", "config", "设置", "偏好"],
            _ => CommandAvailability.Enabled));

        // 运行与构建
        registry.Register(new IdeCommandDescriptor(
            RunStart, "运行", "运行",
            "Cmd+R", "Ctrl+R",
            ["run", "execute", "start", "运行"],
            ctx => ctx.IsRunning
                ? CommandAvailability.Disabled("已有运行会话进行中")
                : ctx.HasActiveDocument || ctx.IsProjectWorkspace
                    ? CommandAvailability.Enabled
                    : CommandAvailability.Disabled("请先打开 .old8 文件或项目")));

        registry.Register(new IdeCommandDescriptor(
            RunStop, "停止运行", "运行",
            "Cmd+.", "Ctrl+.",
            ["stop", "kill", "terminate", "停止"],
            ctx => ctx.IsRunning
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("当前没有运行中的会话")));

        registry.Register(new IdeCommandDescriptor(
            RunProjectEntry, "运行项目入口", "运行",
            null, null,
            ["run", "entry", "main", "project", "入口"],
            ctx => ctx.IsRunning
                ? CommandAvailability.Disabled("已有运行会话进行中")
                : ctx.IsProjectWorkspace
                    ? CommandAvailability.Enabled
                    : CommandAvailability.Disabled("当前不是项目模式")));

        registry.Register(new IdeCommandDescriptor(
            RunLastScript, "重新运行上次项目脚本", "运行",
            null, null,
            ["script", "last", "rerun", "脚本"],
            ctx => ctx.IsRunning
                ? CommandAvailability.Disabled("已有运行会话进行中")
                : ctx.HasLastScript
                    ? CommandAvailability.Enabled
                    : CommandAvailability.Disabled("尚无上次执行的项目脚本")));

        registry.Register(new IdeCommandDescriptor(
            BuildStart, "纯构建 (VM / IL 快照)", "构建",
            "Cmd+B", "Ctrl+B",
            ["build", "compile", "构建", "编译"],
            ctx => ctx.IsBuilding
                ? CommandAvailability.Disabled("正在构建中")
                : ctx.HasActiveDocument || ctx.IsProjectWorkspace
                    ? CommandAvailability.Enabled
                    : CommandAvailability.Disabled("请先打开 .old8 文件或项目")));

        registry.Register(new IdeCommandDescriptor(
            RunSyntaxCheck, "仅语法检查 (-s)", "运行",
            null, null,
            ["syntax", "check", "语法检查"],
            ctx => ctx.IsRunning
                ? CommandAvailability.Disabled("已有运行会话进行中")
                : ctx.HasActiveDocument || ctx.IsProjectWorkspace
                    ? CommandAvailability.Enabled
                    : CommandAvailability.Disabled("请先打开 .old8 文件或项目")));

        registry.Register(new IdeCommandDescriptor(
            RunProfile, "性能与内存分析 (--perf)", "运行",
            null, null,
            ["profile", "perf", "benchmark", "性能", "分析"],
            ctx => ctx.IsRunning
                ? CommandAvailability.Disabled("已有运行会话进行中")
                : ctx.HasActiveDocument || ctx.IsProjectWorkspace
                    ? CommandAvailability.Enabled
                    : CommandAvailability.Disabled("请先打开 .old8 文件或项目")));

        // 调试
        registry.Register(new IdeCommandDescriptor(
            DebugStart, "启动调试 (DAP)", "调试",
            "F5", "F5",
            ["debug", "dap", "调试"],
            ctx =>
            {
                if (ctx.IsDebugging) return CommandAvailability.Disabled("已有调试会话进行中");
                if (!ctx.HasActiveDocument && !ctx.IsProjectWorkspace) return CommandAvailability.Disabled("请先打开 .old8 文件或项目");
                return CommandAvailability.Enabled;
            }));

        registry.Register(new IdeCommandDescriptor(
            DebugStop, "停止调试", "调试",
            "Shift+F5", "Shift+F5",
            ["debug", "stop", "停止调试"],
            ctx => ctx.IsDebugging
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("当前没有活动调试会话")));

        registry.Register(new IdeCommandDescriptor(
            DebugContinue, "调试：继续", "调试",
            "F5", "F5",
            ["continue", "resume", "继续"],
            ctx => ctx.CanDebugContinue
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("仅在调试暂停时可继续")));

        registry.Register(new IdeCommandDescriptor(
            DebugPause, "调试：暂停", "调试",
            null, null,
            ["pause", "break", "暂停"],
            ctx => ctx.IsDebugging && !ctx.IsDebugPaused
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("仅在调试运行中可暂停")));

        registry.Register(new IdeCommandDescriptor(
            DebugStepOver, "调试：单步跳过", "调试",
            "F10", "F10",
            ["step over", "next", "跳过"],
            ctx => ctx.IsDebugPaused
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("仅在调试暂停时可单步")));

        registry.Register(new IdeCommandDescriptor(
            DebugStepIn, "调试：单步进入", "调试",
            "F11", "F11",
            ["step in", "into", "进入"],
            ctx => ctx.IsDebugPaused
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("仅在调试暂停时可单步")));

        registry.Register(new IdeCommandDescriptor(
            DebugStepOut, "调试：单步跳出", "调试",
            "Shift+F11", "Shift+F11",
            ["step out", "跳出"],
            ctx => ctx.IsDebugPaused
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("仅在调试暂停时可单步")));

        registry.Register(new IdeCommandDescriptor(
            DebugToggleBreakpoint, "切换当前行断点", "调试",
            "F9", "F9",
            ["breakpoint", "toggle", "断点"],
            ctx =>
            {
                if (!ctx.HasActiveDocument || !ctx.ActiveDocumentIsOld8 || ctx.ActiveDocumentIsReadOnly)
                    return CommandAvailability.Disabled("仅可在可编辑的 .old8 文件中设置断点");
                return CommandAvailability.Enabled;
            },
            IsContextAction: true));

        // 解释会话
        registry.Register(new IdeCommandDescriptor(
            SessionRunSelection, "在解释会话中运行选区/当前语句", "解释会话",
            null, null,
            ["session", "repl", "run", "selection", "解释会话", "选区", "语句"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            SessionReset, "重置解释会话", "解释会话",
            null, null,
            ["session", "reset", "解释会话", "重置"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            SessionCancelExecution, "取消当前解释会话片段", "解释会话",
            null, null,
            ["session", "cancel", "stop", "解释会话", "取消", "片段"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            SessionStop, "停止解释会话", "解释会话",
            null, null,
            ["session", "stop", "解释会话", "停止"],
            _ => CommandAvailability.Enabled));

        // 测试
        registry.Register(new IdeCommandDescriptor(
            TestRefresh, "刷新静态发现的测试用例", "测试",
            null, null,
            ["test", "refresh", "discover", "测试", "刷新", "发现"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            TestRunAll, "运行全部测试", "测试",
            null, null,
            ["test", "run", "all", "测试", "运行", "全部"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            TestRunSelected, "运行所选测试用例", "测试",
            null, null,
            ["test", "run", "selected", "测试", "运行", "所选", "单个"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            TestDebugSelected, "DAP 调试所选测试用例", "测试",
            null, null,
            ["test", "debug", "selected", "dap", "测试", "调试", "所选"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            TestRerunFailed, "重跑失败测试", "测试",
            null, null,
            ["test", "rerun", "failed", "测试", "重跑", "失败"],
            _ => CommandAvailability.Enabled));

        // 服务
        registry.Register(new IdeCommandDescriptor(
            ServiceRestartLsp, "重启语言服务器 (LSP)", "服务",
            null, null,
            ["lsp", "restart", "语言服务器"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ServiceRestartWorker, "重启构建工作进程 (Worker)", "服务",
            null, null,
            ["worker", "restart", "构建进程"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ServiceShowIndexStatus, "显示工作区索引状态", "服务",
            null, null,
            ["index", "workspace", "status", "索引", "状态", "工作区"],
            _ => CommandAvailability.Enabled));

        registry.Register(new IdeCommandDescriptor(
            ServiceContinueIndex, "继续索引工作区（追加预算）", "服务",
            null, null,
            ["index", "continue", "budget", "索引", "继续", "预算"],
            ctx => ctx.IsLspRunning
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("LSP 未连接")));

        registry.Register(new IdeCommandDescriptor(
            ServiceRebuildIndex, "重建工作区索引", "服务",
            null, null,
            ["index", "rebuild", "refresh", "索引", "重建", "刷新"],
            ctx => ctx.IsLspRunning
                ? CommandAvailability.Enabled
                : CommandAvailability.Disabled("LSP 未连接")));

        return registry;
    }

    private static CommandAvailability EvaluateOld8LspAction(IdeCommandContext ctx, string actionName)
    {
        if (!ctx.HasActiveDocument) return CommandAvailability.Disabled("未打开文档");
        if (!ctx.ActiveDocumentIsOld8) return CommandAvailability.Disabled($"{actionName}仅支持 .old8 源码文档");
        if (!ctx.IsLspRunning) return CommandAvailability.Disabled("LSP 未连接");
        return CommandAvailability.Enabled;
    }

    private static CommandAvailability EvaluateEditorEditability(IdeCommandContext ctx)
    {
        if (!ctx.HasActiveDocument) return CommandAvailability.Disabled("未打开文档");
        if (ctx.ActiveDocumentIsReadOnly) return CommandAvailability.Disabled("当前文档不可编辑");
        if (ctx.ActiveDocumentIsFormMode) return CommandAvailability.Disabled("当前文档处于表单视图");
        return CommandAvailability.Enabled;
    }

    /// <summary>快捷键绑定表（提示、命令面板、菜单与设置页的唯一来源）。</summary>
    public ShortcutBindingTable Shortcuts { get; set; } = ShortcutBindingTable.Default;

    /// <summary>查询命令在当前预设/平台下的主快捷键提示。</summary>
    public string? GetShortcutHint(string commandId, ShortcutPreset preset, IdePlatform platform) =>
        Shortcuts.GetHint(commandId, preset, platform);

    /// <summary>查询命令在给定命令上下文（含预设与平台）下的主快捷键提示。</summary>
    public string? GetShortcutHint(string commandId, IdeCommandContext context) =>
        Shortcuts.GetHint(commandId, context.ShortcutPreset, context.ResolvePlatform());

    private string? ResolveShortcutHint(IdeCommandDescriptor descriptor, IdeCommandContext context) =>
        GetShortcutHint(descriptor.Id, context);

    public void Register(IdeCommandDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (_byId.ContainsKey(descriptor.Id))
        {
            var idx = _ordered.FindIndex(c => c.Id == descriptor.Id);
            if (idx >= 0) _ordered[idx] = descriptor;
        }
        else
        {
            _ordered.Add(descriptor);
        }

        _byId[descriptor.Id] = descriptor;
    }

    public void BindHandler(string commandId, Func<Task> handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handlers[commandId] = handler;
    }

    public void BindHandler(string commandId, Action handler)
    {
        ArgumentNullException.ThrowIfNull(handler);
        _handlers[commandId] = () =>
        {
            handler();
            return Task.CompletedTask;
        };
    }

    public IdeCommandDescriptor? Find(string commandId) =>
        _byId.TryGetValue(commandId, out var desc) ? desc : null;

    public CommandAvailability Evaluate(string commandId, IdeCommandContext context) =>
        _byId.TryGetValue(commandId, out var desc)
            ? desc.EvaluateAvailability(context)
            : CommandAvailability.Disabled($"未知命令：{commandId}");

    public IReadOnlyList<EvaluatedIdeCommand> EvaluateAll(IdeCommandContext context) =>
        [.. _ordered.Select(d => new EvaluatedIdeCommand(d, d.EvaluateAvailability(context), ResolveShortcutHint(d, context)))];

    public IReadOnlyList<EvaluatedIdeCommand> GetContextActions(IdeCommandContext context) =>
        [.. _ordered.Where(d => d.IsContextAction)
            .Select(d => new EvaluatedIdeCommand(d, d.EvaluateAvailability(context), ResolveShortcutHint(d, context)))
            .Where(e => e.Availability.CanExecute)];

    public async Task<(bool Executed, string? Reason)> ExecuteAsync(string commandId, IdeCommandContext context)
    {
        if (!_byId.TryGetValue(commandId, out var desc))
        {
            return (false, $"未知命令：{commandId}");
        }

        var availability = desc.EvaluateAvailability(context);
        if (!availability.CanExecute)
        {
            return (false, availability.DisabledReason ?? "命令当前不可用");
        }

        if (!_handlers.TryGetValue(commandId, out var handler))
        {
            return (false, $"命令 {desc.Title} 尚未绑定执行入口");
        }

        await handler();
        return (true, null);
    }
}
