using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.Ide;

/// <summary>
/// 真实 macOS 桌面验收：启动完整 Old8Lang Studio 窗口，通过系统辅助功能树与真实鼠标/键盘事件驱动交互，
/// 验证断点暂停、右键语义操作、不完整代码补全、输入/签名/片段与 IL 临时调试流程。
/// 默认档与 PR 档不运行；需在带桌面会话和辅助功能权限的 macOS 实机用 EnvironmentRequired 档执行。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "EnvironmentRequired")]
public class IdeRealDesktopTests : IDisposable
{
    private const string MainSource = """
        func helper(value: int) -> int {
            return value + 1
        }

        func main() -> void {
            userName <- "Ada"
            userAge <- 36
            result <- helper(41)
            PrintLine(result)
        }

        main()
        """;

    private static readonly Lazy<string> HelperBinary = new(CompileHelper, LazyThreadSafetyMode.ExecutionAndPublication);

    private readonly string _tempDir;
    private readonly string _workspaceDir;
    private readonly string _dataDir;
    private readonly string _settingsPath;
    private readonly string _mainFile;
    private Process? _app;
    private Task<string>? _stdoutTask;
    private Task<string>? _stderrTask;

    public IdeRealDesktopTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "old8_ide_desktop_" + Guid.NewGuid().ToString("N"));
        _workspaceDir = Path.Combine(_tempDir, "ws");
        _dataDir = Path.Combine(_tempDir, "data");
        _settingsPath = Path.Combine(_dataDir, "settings.json");
        _mainFile = Path.Combine(_workspaceDir, "src", "main.old8");
        Directory.CreateDirectory(Path.Combine(_workspaceDir, "src"));
        Directory.CreateDirectory(Path.Combine(_dataDir, "Old8Lang.Ide"));
    }

    public void Dispose()
    {
        KillApp();
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }
    }

    [Fact]
    public async Task MacOS_CompletionRecoveryAutoCloseSignatureAndSnippetFlow()
    {
        RequireMacDesktop();
        await StartIdeAsync(selectedMode: 1, MainSource);

        var window = await GetWindowFrameAsync();
        var script = new StringBuilder();
        script.AppendLine("activate");
        script.AppendLine("wait 400");
        script.AppendLine($"click {F(window.X + 396)} {F(LineY(window, 1))}");
        script.AppendLine("wait 200");
        script.AppendLine("key 0 cmd");
        script.AppendLine("wait 120");
        script.AppendLine("paste " + B64("func greet(userName: string) -> void {\n    userAge <- 2\n    PrintLine("));
        script.AppendLine("wait 300");
        script.AppendLine("key 124");
        script.AppendLine("wait 120");
        script.AppendLine("typeascii " + B64("us"));
        script.AppendLine("wait 1300");
        script.AppendLine("status");
        script.AppendLine("dump");
        var recovery = await RunHelperAsync(script.ToString());
        Assert.True(recovery.ExitCode == 0, recovery.Output);
        Assert.StartsWith("STATUS=Ln 3, Col 17", recovery.Stdout);

        var recoveryNodes = ParseAx(recovery.Stdout);
        var labels = recoveryNodes
            .Where(node => node.Role == "AXStaticText")
            .Select(node => node.Value)
            .ToList();
        Assert.Contains("userAge", labels);
        Assert.Contains("userName", labels);
        Assert.Contains(recoveryNodes, node => node.Role == "AXGroup" &&
                                              node.Title.StartsWith("userAge int", StringComparison.Ordinal));
        Assert.Contains(recoveryNodes, node => node.Role == "AXGroup" &&
                                              node.Title.StartsWith("userName string", StringComparison.Ordinal));

        // Tab 接受当前首选，单次 Cmd+Z 恢复原文。
        var acceptScript = new StringBuilder();
        acceptScript.AppendLine("activate");
        acceptScript.AppendLine("wait 120");
        acceptScript.AppendLine("key 48");
        acceptScript.AppendLine("wait 350");
        acceptScript.AppendLine("key 0 cmd");
        acceptScript.AppendLine("wait 100");
        acceptScript.AppendLine("key 8 cmd");
        acceptScript.AppendLine("wait 150");
        acceptScript.AppendLine("readclipboard");
        acceptScript.AppendLine("key 124");
        acceptScript.AppendLine("wait 100");
        acceptScript.AppendLine("key 6 cmd");
        acceptScript.AppendLine("wait 350");
        acceptScript.AppendLine("key 0 cmd");
        acceptScript.AppendLine("wait 100");
        acceptScript.AppendLine("key 8 cmd");
        acceptScript.AppendLine("wait 150");
        acceptScript.AppendLine("readclipboard");
        acceptScript.AppendLine("key 124");
        var accept = await RunHelperAsync(acceptScript.ToString());
        Assert.True(accept.ExitCode == 0, accept.Output);
        var clips = ParseClipboards(accept.Stdout);
        Assert.Equal(2, clips.Count);
        Assert.EndsWith("PrintLine(userAge", clips[0]);
        Assert.EndsWith("PrintLine(us", clips[1]);

        // Enter 直接接受默认高亮首项（userAge），不插入换行。
        var replaceScript = new StringBuilder();
        replaceScript.AppendLine("activate");
        replaceScript.AppendLine($"click {F(window.X + 396)} {F(LineY(window, 1))}");
        replaceScript.AppendLine("wait 150");
        replaceScript.AppendLine("key 0 cmd");
        replaceScript.AppendLine("wait 100");
        replaceScript.AppendLine("paste " + B64("func greet(userName: string) -> void {\n    userAge <- 2\n    PrintLine("));
        replaceScript.AppendLine("wait 300");
        replaceScript.AppendLine("key 124");
        replaceScript.AppendLine("wait 120");
        replaceScript.AppendLine("typeascii " + B64("us"));
        replaceScript.AppendLine("wait 1100");
        replaceScript.AppendLine("key 36");
        replaceScript.AppendLine("wait 350");
        replaceScript.AppendLine("key 0 cmd");
        replaceScript.AppendLine("wait 100");
        replaceScript.AppendLine("key 8 cmd");
        replaceScript.AppendLine("wait 150");
        replaceScript.AppendLine("readclipboard");
        replaceScript.AppendLine("key 124");
        replaceScript.AppendLine("wait 80");
        replaceScript.AppendLine("key 6 cmd");
        replaceScript.AppendLine("wait 250");
        var enter = await RunHelperAsync(replaceScript.ToString());
        Assert.True(enter.ExitCode == 0, enter.Output);
        var enterClip = ParseClipboards(enter.Stdout).Single();
        Assert.Equal("func greet(userName: string) -> void {\n    userAge <- 2\n    PrintLine(userAge", enterClip);

        // 自动闭合括号、跳过重复右括号、签名帮助与顶部翻转。
        var editScript = new StringBuilder();
        editScript.AppendLine("activate");
        editScript.AppendLine($"click {F(window.X + 396)} {F(LineY(window, 1))}");
        editScript.AppendLine("wait 150");
        editScript.AppendLine("key 0 cmd");
        editScript.AppendLine("wait 100");
        editScript.AppendLine("paste " + B64("func main() -> void {\n    PrintLine"));
        editScript.AppendLine("wait 300");
        editScript.AppendLine("key 124");
        editScript.AppendLine("wait 100");
        editScript.AppendLine("typeascii " + B64("("));
        editScript.AppendLine("wait 900");
        editScript.AppendLine("status");
        editScript.AppendLine("dump");
        editScript.AppendLine("typeascii " + B64(")"));
        editScript.AppendLine("wait 250");
        editScript.AppendLine("key 0 cmd");
        editScript.AppendLine("wait 100");
        editScript.AppendLine("key 8 cmd");
        editScript.AppendLine("wait 150");
        editScript.AppendLine("readclipboard");
        editScript.AppendLine("key 124");
        var edit = await RunHelperAsync(editScript.ToString());
        Assert.True(edit.ExitCode == 0, edit.Output);
        Assert.Contains("STATUS=Ln 2, Col 15", edit.Stdout);
        var editNodes = ParseAx(edit.Stdout);
        Assert.Contains(editNodes, node => node.Role == "AXGroup" &&
                                           node.Title.Contains("PrintLine(values)", StringComparison.Ordinal) &&
                                           node.Title.Contains("参数 1", StringComparison.Ordinal));
        Assert.Contains("PrintLine(", editNodes.Where(node => node.Role == "AXStaticText").Select(node => node.Value));
        Assert.EndsWith("PrintLine()", ParseClipboards(edit.Stdout).Single());

        var topScript = new StringBuilder();
        topScript.AppendLine("activate");
        topScript.AppendLine($"click {F(window.X + 396)} {F(LineY(window, 1))}");
        topScript.AppendLine("wait 150");
        topScript.AppendLine("key 0 cmd");
        topScript.AppendLine("wait 100");
        topScript.AppendLine("paste " + B64(string.Join('\n', Enumerable.Repeat("value <- 1", 45)) + "\nPrintLine"));
        topScript.AppendLine("wait 350");
        topScript.AppendLine("key 124");
        topScript.AppendLine("wait 100");
        topScript.AppendLine("typeascii " + B64("("));
        topScript.AppendLine("wait 900");
        topScript.AppendLine("status");
        topScript.AppendLine("dump");
        var top = await RunHelperAsync(topScript.ToString());
        Assert.True(top.ExitCode == 0, top.Output);
        Assert.Contains("STATUS=Ln 46, Col 11", top.Stdout);
        var topNodes = ParseAx(top.Stdout);
        var signatureBar = topNodes.First(node => node.Role == "AXGroup" &&
                                                  node.Title.StartsWith("PrintLine(values)", StringComparison.Ordinal));
        Assert.True(signatureBar.Y < window.Y + 300,
            $"光标位于底部时应把签名栏翻转到顶部，实际 y={signatureBar.Y.ToString(CultureInfo.InvariantCulture)}");

        // 手工补全：本地片段与 LSP 片段去重，占位符可 Tab 导航且不被自动补全抢键。
        var snippetPrep = new StringBuilder();
        snippetPrep.AppendLine("activate");
        snippetPrep.AppendLine($"click {F(window.X + 396)} {F(LineY(window, 1))}");
        snippetPrep.AppendLine("wait 150");
        snippetPrep.AppendLine("key 0 cmd");
        snippetPrep.AppendLine("wait 100");
        snippetPrep.AppendLine("paste " + B64("fu"));
        snippetPrep.AppendLine("wait 250");
        snippetPrep.AppendLine("key 124");
        snippetPrep.AppendLine("wait 200");
        snippetPrep.AppendLine("rightclick " + $"{F(window.X + 396)} {F(LineY(window, 1))}");
        snippetPrep.AppendLine("wait 450");
        snippetPrep.AppendLine("press AXMenuItem " + B64("触发代码补全"));
        snippetPrep.AppendLine("wait 1000");
        snippetPrep.AppendLine("dump");
        var snippetMenu = await RunHelperAsync(snippetPrep.ToString());
        Assert.True(snippetMenu.ExitCode == 0, snippetMenu.Output);
        Assert.Contains("PRESS role=AXMenuItem title=触发代码补全 error=0", snippetMenu.Stdout);
        var snippetNodes = ParseAx(snippetMenu.Stdout);
        var localSnippet = snippetNodes.FirstOrDefault(node => node.Role == "AXStaticText" &&
                                                               node.Value == "[片段] 声明 Old8Lang 函数");
        Assert.NotNull(localSnippet);
        Assert.DoesNotContain(snippetNodes, node => node.Role == "AXGroup" &&
                                                   node.Title.Contains("Function", StringComparison.Ordinal) &&
                                                   node.Title.Contains("[片段]", StringComparison.Ordinal) &&
                                                   !node.Title.StartsWith("func", StringComparison.Ordinal));

        var snippetNav = new StringBuilder();
        snippetNav.AppendLine("activate");
        snippetNav.AppendLine($"click {F(localSnippet.X + 20)} {F(localSnippet.Y + 8)}");
        snippetNav.AppendLine("wait 450");
        snippetNav.AppendLine("key 48");
        snippetNav.AppendLine("wait 120");
        snippetNav.AppendLine("typeascii " + B64("greet"));
        snippetNav.AppendLine("wait 350");
        snippetNav.AppendLine("key 48");
        snippetNav.AppendLine("wait 120");
        snippetNav.AppendLine("typeascii " + B64("x: int"));
        snippetNav.AppendLine("wait 350");
        snippetNav.AppendLine("key 48");
        snippetNav.AppendLine("wait 120");
        snippetNav.AppendLine("typeascii " + B64("int"));
        snippetNav.AppendLine("wait 300");
        snippetNav.AppendLine("key 0 cmd");
        snippetNav.AppendLine("wait 100");
        snippetNav.AppendLine("key 8 cmd");
        snippetNav.AppendLine("wait 150");
        snippetNav.AppendLine("readclipboard");
        snippetNav.AppendLine("key 124");
        var snippet = await RunHelperAsync(snippetNav.ToString());
        Assert.True(snippet.ExitCode == 0, snippet.Output);
        Assert.Equal("func greet(x: int) -> int {\n\t\n}", ParseClipboards(snippet.Stdout).Single());

        await CloseIdeAsync();
    }

    [Fact]
    public async Task MacOS_BreakpointMarginRightClickAndVmDebugLifecycle()
    {
        RequireMacDesktop();
        await StartIdeAsync(selectedMode: 1, MainSource);
        var window = await GetWindowFrameAsync();

        // 空白热区悬停预览只更新提示，不写入断点。
        var hoverScript = new StringBuilder();
        hoverScript.AppendLine("activate");
        hoverScript.AppendLine($"move {F(window.X + 500)} {F(window.Y + 400)}");
        hoverScript.AppendLine("wait 150");
        hoverScript.AppendLine($"move {F(window.X + 271)} {F(LineY(window, 3))}");
        hoverScript.AppendLine("wait 900");
        hoverScript.AppendLine("dump");
        hoverScript.AppendLine($"move {F(window.X + 500)} {F(window.Y + 400)}");
        hoverScript.AppendLine("wait 200");
        var hoverResult = await RunHelperAsync(hoverScript.ToString());
        Assert.True(hoverResult.ExitCode == 0, hoverResult.Output);
        Assert.Contains(ParseAx(hoverResult.Stdout), node =>
            node.Role == "AXGroup" &&
            node.Title.Contains("第 3 行", StringComparison.Ordinal) &&
            node.Title.Contains("点击设置断点", StringComparison.Ordinal));

        // 右键断点栏只出现断点菜单，不切换断点，也不弹出编辑器菜单。
        var menuScript = new StringBuilder();
        menuScript.AppendLine("activate");
        menuScript.AppendLine($"rightclick {F(window.X + 271)} {F(LineY(window, 2))}");
        menuScript.AppendLine("wait 550");
        menuScript.AppendLine("dump");
        var menuResult = await RunHelperAsync(menuScript.ToString());
        Assert.True(menuResult.ExitCode == 0, menuResult.Output);
        var menuNodes = ParseAx(menuResult.Stdout);
        var menuItems = menuNodes.Where(node => node.Role == "AXMenuItem").Select(node => node.Title).ToList();
        Assert.Contains("添加断点", menuItems);
        Assert.Contains("查看所有断点", menuItems);
        Assert.DoesNotContain(menuItems, item => item.Contains("转到定义", StringComparison.Ordinal) ||
                                                 item.Contains("触发代码补全", StringComparison.Ordinal));
        Assert.Equal(1, menuNodes.Count(node => node.Role == "AXWindow" && node.Title.Length == 0));

        // 点击断点栏设置第 2 行，F5 启动 VM 调试并暂停。
        var debugScript = new StringBuilder();
        debugScript.AppendLine("activate");
        debugScript.AppendLine("key 53");
        debugScript.AppendLine("wait 200");
        debugScript.AppendLine($"click {F(window.X + 271)} {F(LineY(window, 2))}");
        debugScript.AppendLine("wait 500");
        debugScript.AppendLine("key 96");
        debugScript.AppendLine("wait 2000");
        debugScript.AppendLine("status");
        debugScript.AppendLine("dump");
        var debug = await RunHelperAsync(debugScript.ToString());
        Assert.True(debug.ExitCode == 0, debug.Output);
        Assert.Contains("STATUS=Ln 2,", debug.Stdout);
        var debugNodes = ParseAx(debug.Stdout);
        var debugTexts = debugNodes.Where(node => node.Role == "AXStaticText").Select(node => node.Value).ToList();
        Assert.Contains("正在调试 (vm)：main.old8", debugTexts);
        Assert.Contains("已暂停：breakpoint", debugTexts);
        Assert.Contains(debugNodes, node => node.Role == "AXRow" && node.Title == "helper");
        Assert.Contains(debugNodes, node => node.Role == "AXRow" && node.Title == "main");

        // 展开 Locals 作用域验证变量树显示调试值（内联值在编辑器中绘制，不依赖控件树）。
        var localsNode = debugNodes.FirstOrDefault(node => node.Role == "AXStaticText" && node.Value == "Locals = ");
        Assert.NotNull(localsNode);
        var expandScript = new StringBuilder();
        expandScript.AppendLine("activate");
        expandScript.AppendLine($"click {F(localsNode.X - 9)} {F(localsNode.Y + 7)}");
        expandScript.AppendLine("wait 500");
        expandScript.AppendLine("dump");
        var expanded = await RunHelperAsync(expandScript.ToString());
        var expandedTexts = ParseAx(expanded.Stdout)
            .Where(node => node.Role == "AXStaticText")
            .Select(node => node.Value)
            .ToList();
        Assert.Contains("value (int) = 41", expandedTexts);

        // 右键已有断点显示禁用/移除操作且不改状态；随后继续并结束会话。
        var existingMenuScript = new StringBuilder();
        existingMenuScript.AppendLine("activate");
        existingMenuScript.AppendLine($"rightclick {F(window.X + 271)} {F(LineY(window, 2))}");
        existingMenuScript.AppendLine("wait 500");
        existingMenuScript.AppendLine("dump");
        var existing = await RunHelperAsync(existingMenuScript.ToString());
        var existingNodes = ParseAx(existing.Stdout);
        var existingItems = existingNodes.Where(node => node.Role == "AXMenuItem").Select(node => node.Title).ToList();
        Assert.Contains("禁用断点", existingItems);
        Assert.Contains("移除断点", existingItems);
        Assert.Contains("查看所有断点", existingItems);
        Assert.DoesNotContain(existingItems, item => item.Contains("触发代码补全", StringComparison.Ordinal));

        var continueScript = new StringBuilder();
        continueScript.AppendLine("activate");
        continueScript.AppendLine("key 53");
        continueScript.AppendLine("wait 200");
        continueScript.AppendLine("press AXButton " + B64("继续"));
        continueScript.AppendLine("wait 1200");
        continueScript.AppendLine("waittext " + B64("调试会话已结束") + " 4000");
        var continued = await RunHelperAsync(continueScript.ToString());
        Assert.True(continued.ExitCode == 0, continued.Output);
        Assert.Contains("WAIT_TEXT=1", continued.Stdout);

        // F9 在光标行（第 3 行）添加断点，不依赖鼠标命中。
        var f9Script = new StringBuilder();
        f9Script.AppendLine("activate");
        f9Script.AppendLine($"click {F(window.X + 396)} {F(LineY(window, 3))}");
        f9Script.AppendLine("wait 250");
        f9Script.AppendLine("key 101");
        f9Script.AppendLine("wait 500");
        f9Script.AppendLine("status");
        var f9 = await RunHelperAsync(f9Script.ToString());
        Assert.True(f9.ExitCode == 0, f9.Output);
        Assert.Contains("STATUS=Ln 3,", f9.Stdout);

        await CloseIdeAsync();
        var sessionJson = await ReadWorkspaceSessionAsync();
        var breakpoints = sessionJson.RootElement.GetProperty("breakpoints");
        Assert.Contains(breakpoints.EnumerateArray(), bp =>
            bp.GetProperty("filePath").GetString() == _mainFile &&
            bp.GetProperty("line").GetInt32() == 2 &&
            bp.GetProperty("enabled").GetBoolean());
        Assert.Contains(breakpoints.EnumerateArray(), bp =>
            bp.GetProperty("filePath").GetString() == _mainFile &&
            bp.GetProperty("line").GetInt32() == 3 &&
            bp.GetProperty("enabled").GetBoolean());

        // 重开同一工作区：断点恢复，禁用后保留本地配置，其他断点不变。
        await StartIdeAsync(selectedMode: 1, MainSource, reuseWorkspaceSession: true);
        var reopenedWindow = await GetWindowFrameAsync();
        var reopenedScript = new StringBuilder();
        reopenedScript.AppendLine("activate");
        reopenedScript.AppendLine("wait 700");
        reopenedScript.AppendLine($"rightclick {F(reopenedWindow.X + 271)} {F(LineY(reopenedWindow, 2))}");
        reopenedScript.AppendLine("wait 450");
        reopenedScript.AppendLine("press AXMenuItem " + B64("禁用断点"));
        reopenedScript.AppendLine("wait 500");
        reopenedScript.AppendLine("close");
        reopenedScript.AppendLine("wait 500");
        var disabled = await RunHelperAsync(reopenedScript.ToString());
        Assert.True(disabled.ExitCode == 0, disabled.Output);
        Assert.True(await WaitForAppExitAsync(5000), "IDE 应在关闭窗口后退出");
        var disabledSession = await ReadWorkspaceSessionAsync();
        var disabledBreakpoints = disabledSession.RootElement.GetProperty("breakpoints")
            .EnumerateArray().ToList();
        var line2 = disabledBreakpoints.Single(bp => bp.GetProperty("line").GetInt32() == 2);
        Assert.False(line2.GetProperty("enabled").GetBoolean());
        var line3 = disabledBreakpoints.Single(bp => bp.GetProperty("line").GetInt32() == 3);
        Assert.True(line3.GetProperty("enabled").GetBoolean());
    }

    [Fact]
    public async Task MacOS_InterpreterDebug_StopsNavigatesAndShowsVariables()
    {
        RequireMacDesktop();
        Directory.CreateDirectory(Path.Combine(_dataDir, "Old8Lang.Ide"));
        await File.WriteAllTextAsync(_settingsPath, """{"debug":{"defaultDebugMode":"interpreter"}}""");
        await StartIdeAsync(selectedMode: 0, MainSource);
        var window = await GetWindowFrameAsync();

        var script = new StringBuilder();
        script.AppendLine("activate");
        script.AppendLine("wait 700");
        script.AppendLine($"click {F(window.X + 271)} {F(LineY(window, 9))}");
        script.AppendLine("wait 500");
        script.AppendLine("key 96");
        script.AppendLine("wait 2000");
        script.AppendLine("status");
        script.AppendLine("dump");
        var result = await RunHelperAsync(script.ToString());
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.Contains("STATUS=Ln 9, Col 4", result.Stdout);
        var nodes = ParseAx(result.Stdout);
        var texts = nodes.Where(node => node.Role == "AXStaticText").Select(node => node.Value).ToList();
        Assert.Contains("正在调试 (interpreter)：main.old8", texts);
        Assert.Contains("已暂停：breakpoint", texts);
        Assert.Contains(nodes, node => node.Role == "AXRow" && node.Title == "main");

        var localsNode = nodes.FirstOrDefault(node => node.Role == "AXStaticText" && node.Value == "Locals = ");
        Assert.NotNull(localsNode);
        var expandScript = new StringBuilder();
        expandScript.AppendLine("activate");
        expandScript.AppendLine($"click {F(localsNode.X - 9)} {F(localsNode.Y + 7)}");
        expandScript.AppendLine("wait 500");
        expandScript.AppendLine("dump");
        var expanded = await RunHelperAsync(expandScript.ToString());
        var expandedTexts = ParseAx(expanded.Stdout)
            .Where(node => node.Role == "AXStaticText")
            .Select(node => node.Value)
            .ToList();
        Assert.Contains("result (IntLangValue) = 42", expandedTexts);
        Assert.Contains("userAge (IntLangValue) = 36", expandedTexts);
        Assert.Contains("userName (StringLangValue) = \"Ada\"", expandedTexts);

        var finish = new StringBuilder();
        finish.AppendLine("activate");
        finish.AppendLine("press AXButton " + B64("继续"));
        finish.AppendLine("wait 1200");
        finish.AppendLine("waittext " + B64("调试会话已结束") + " 4000");
        var finished = await RunHelperAsync(finish.ToString());
        Assert.True(finished.ExitCode == 0, finished.Output);
        Assert.Contains("WAIT_TEXT=1", finished.Stdout);
        await CloseIdeAsync();
    }

    [Fact]
    public async Task MacOS_IlModeF5PickerCancelAndTemporaryVmDebug()
    {
        RequireMacDesktop();
        await StartIdeAsync(selectedMode: 2, MainSource);
        var window = await GetWindowFrameAsync();

        var script = new StringBuilder();
        script.AppendLine("activate");
        script.AppendLine("wait 700");
        script.AppendLine($"click {F(window.X + 271)} {F(LineY(window, 2))}");
        script.AppendLine("wait 500");
        script.AppendLine("key 96");
        script.AppendLine("wait 700");
        script.AppendLine("waittext " + B64("使用 VM 临时调试") + " 3000");
        script.AppendLine("dump");
        var picker = await RunHelperAsync(script.ToString());
        Assert.True(picker.ExitCode == 0, picker.Output);
        Assert.Contains("WAIT_TEXT=1", picker.Stdout);
        var pickerNodes = ParseAx(picker.Stdout);
        var pickerTexts = pickerNodes.Where(node => node.Role == "AXStaticText").Select(node => node.Value).ToList();
        Assert.Contains(pickerNodes, node => node.Role == "AXButton" && node.Title == "使用 VM 临时调试");
        Assert.Contains(pickerNodes, node => node.Role == "AXButton" && node.Title == "使用解释模式临时调试");
        Assert.Contains(pickerNodes, node => node.Role == "AXButton" && node.Title == "取消");
        Assert.Contains(pickerTexts, text => text.Contains("IL 运行不会停在源码断点", StringComparison.Ordinal));

        var cancelScript = new StringBuilder();
        cancelScript.AppendLine("activate");
        cancelScript.AppendLine("press AXButton " + B64("取消"));
        cancelScript.AppendLine("wait 500");
        cancelScript.AppendLine("waittext " + B64("已取消从 IL 启动源码调试") + " 2000");
        cancelScript.AppendLine("dump");
        var cancel = await RunHelperAsync(cancelScript.ToString());
        Assert.True(cancel.ExitCode == 0, cancel.Output);
        Assert.Contains("WAIT_TEXT=1", cancel.Stdout);
        var cancelTexts = ParseAx(cancel.Stdout)
            .Where(node => node.Role == "AXStaticText")
            .Select(node => node.Value)
            .ToList();
        Assert.DoesNotContain(cancelTexts, text => text.StartsWith("正在调试", StringComparison.Ordinal));

        var vmScript = new StringBuilder();
        vmScript.AppendLine("activate");
        vmScript.AppendLine("key 96");
        vmScript.AppendLine("wait 700");
        vmScript.AppendLine("waittext " + B64("使用 VM 临时调试") + " 3000");
        vmScript.AppendLine("press AXButton " + B64("使用 VM 临时调试"));
        vmScript.AppendLine("wait 2200");
        vmScript.AppendLine("waittext " + B64("已暂停：breakpoint") + " 4000");
        vmScript.AppendLine("status");
        vmScript.AppendLine("dump");
        var vm = await RunHelperAsync(vmScript.ToString());
        Assert.True(vm.ExitCode == 0, vm.Output);
        Assert.Contains("WAIT_TEXT=1", vm.Stdout);
        Assert.Contains("STATUS=Ln 2,", vm.Stdout);
        var vmTexts = ParseAx(vm.Stdout)
            .Where(node => node.Role == "AXStaticText")
            .Select(node => node.Value)
            .ToList();
        Assert.Contains("正在调试 (vm)：main.old8", vmTexts);
        Assert.Contains("已暂停：breakpoint", vmTexts);
        var vmNodes = ParseAx(vm.Stdout);
        var vmLocals = vmNodes.FirstOrDefault(node => node.Role == "AXStaticText" && node.Value == "Locals = ");
        Assert.NotNull(vmLocals);
        var vmExpandScript = new StringBuilder();
        vmExpandScript.AppendLine("activate");
        vmExpandScript.AppendLine($"click {F(vmLocals.X - 9)} {F(vmLocals.Y + 7)}");
        vmExpandScript.AppendLine("wait 500");
        vmExpandScript.AppendLine("dump");
        var vmExpanded = await RunHelperAsync(vmExpandScript.ToString());
        Assert.Contains("value (int) = 41", ParseAx(vmExpanded.Stdout)
            .Where(node => node.Role == "AXStaticText")
            .Select(node => node.Value));

        var runScript = new StringBuilder();
        runScript.AppendLine("activate");
        runScript.AppendLine("press AXButton " + B64("继续"));
        runScript.AppendLine("wait 1300");
        runScript.AppendLine("waittext " + B64("调试会话已结束") + " 4000");
        runScript.AppendLine("press AXButton " + B64("运行"));
        runScript.AppendLine("wait 1500");
        runScript.AppendLine("waittext " + B64("运行 (Il)完成（退出码 0）") + " 6000");
        runScript.AppendLine("dump");
        var run = await RunHelperAsync(runScript.ToString());
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Contains("WAIT_TEXT=1", run.Stdout);
        var runNodes = ParseAx(run.Stdout);
        Assert.DoesNotContain(runNodes, node => node.Role == "AXWindow" && node.Title == "IL 模式源码调试");
        var runTexts = runNodes.Where(node => node.Role == "AXStaticText").Select(node => node.Value).ToList();
        Assert.Contains(runTexts, text => text.Contains("运行 (Il)完成（退出码 0）", StringComparison.Ordinal));

        await CloseIdeAsync();
        var session = await ReadWorkspaceSessionAsync();
        Assert.Equal(2, session.RootElement.GetProperty("selectedMode").GetInt32());
    }

    [Fact]
    public async Task MacOS_EditorContextMenuSemanticQuickDocRenameAndShiftF10()
    {
        RequireMacDesktop();
        await StartIdeAsync(selectedMode: 1, MainSource);
        var window = await GetWindowFrameAsync();
        var helperX = window.X + 337 + (15 - 1) * 7.5 + 3;
        var helperY = LineY(window, 8);

        // Shift+F10 在光标处打开同一上下文菜单。
        var keyboardMenu = new StringBuilder();
        keyboardMenu.AppendLine("activate");
        keyboardMenu.AppendLine("wait 700");
        keyboardMenu.AppendLine($"click {F(helperX)} {F(helperY)}");
        keyboardMenu.AppendLine("wait 200");
        keyboardMenu.AppendLine("status");
        keyboardMenu.AppendLine("key 109 shift");
        keyboardMenu.AppendLine("wait 300");
        keyboardMenu.AppendLine("waittext " + B64("转到定义") + " 2000");
        keyboardMenu.AppendLine("dump");
        var keyMenu = await RunHelperAsync(keyboardMenu.ToString());
        Assert.True(keyMenu.ExitCode == 0, keyMenu.Output);
        Assert.Contains("WAIT_TEXT=1", keyMenu.Stdout);
        Assert.Contains("STATUS=Ln 8,", keyMenu.Stdout);
        var keyMenuItems = ParseAx(keyMenu.Stdout)
            .Where(node => node.Role == "AXMenuItem")
            .Select(node => node.Title)
            .ToList();
        Assert.Contains("转到定义", keyMenuItems);
        Assert.Contains("查找引用", keyMenuItems);
        Assert.Contains("重命名符号", keyMenuItems);
        Assert.Contains("快速文档", keyMenuItems);

        // 快速文档悬浮层显示函数签名与定义位置。
        var quickDoc = new StringBuilder();
        quickDoc.AppendLine("activate");
        quickDoc.AppendLine("press AXMenuItem " + B64("快速文档"));
        quickDoc.AppendLine("wait 900");
        quickDoc.AppendLine("dump");
        var doc = await RunHelperAsync(quickDoc.ToString());
        Assert.True(doc.ExitCode == 0, doc.Output);
        var docNodes = ParseAx(doc.Stdout);
        Assert.Contains(docNodes, node => node.Value.Contains("func helper(value:int):int", StringComparison.Ordinal) &&
                                          node.Value.Contains("main.old8:1", StringComparison.Ordinal));

        // 行尾空白右键不误选符号；清掉菜单后右击 helper 重命名并保存。
        var renameScript = new StringBuilder();
        renameScript.AppendLine("activate");
        renameScript.AppendLine("key 53");
        renameScript.AppendLine("wait 250");
        renameScript.AppendLine($"rightclick {F(window.X + 396 + 360)} {F(helperY)}");
        renameScript.AppendLine("wait 450");
        renameScript.AppendLine("dump");
        var tailMenu = await RunHelperAsync(renameScript.ToString());
        var tailItems = ParseAx(tailMenu.Stdout)
            .Where(node => node.Role == "AXMenuItem")
            .Select(node => node.Title)
            .ToList();
        Assert.DoesNotContain(tailItems, item => item is "转到定义" or "重命名符号");

        var renameApply = new StringBuilder();
        renameApply.AppendLine("activate");
        renameApply.AppendLine("key 53");
        renameApply.AppendLine("wait 200");
        renameApply.AppendLine($"rightclick {F(helperX)} {F(helperY)}");
        renameApply.AppendLine("wait 450");
        renameApply.AppendLine("press AXMenuItem " + B64("重命名符号"));
        renameApply.AppendLine("wait 800");
        renameApply.AppendLine("dump");
        var renameDialog = await RunHelperAsync(renameApply.ToString());
        Assert.True(renameDialog.ExitCode == 0, renameDialog.Output);
        var dialogNodes = ParseAx(renameDialog.Stdout);
        Assert.Contains(dialogNodes, node => node.Role == "AXWindow" && node.Title == "重命名符号");
        Assert.Contains(dialogNodes, node => node.Role == "AXTextField" && node.Value == "helper");

        var confirm = new StringBuilder();
        confirm.AppendLine("activate");
        confirm.AppendLine("key 0 cmd");
        confirm.AppendLine("wait 100");
        confirm.AppendLine("typeascii " + B64("compute"));
        confirm.AppendLine("wait 250");
        confirm.AppendLine("press AXButton " + B64("重命名"));
        confirm.AppendLine("wait 1000");
        confirm.AppendLine("waittext " + B64("已重命名为 compute") + " 3000");
        confirm.AppendLine("key 1 cmd");
        confirm.AppendLine("wait 500");
        var apply = await RunHelperAsync(confirm.ToString());
        Assert.True(apply.ExitCode == 0, apply.Output);
        Assert.Contains("WAIT_TEXT=1", apply.Stdout);
        var saved = await File.ReadAllTextAsync(_mainFile);
        Assert.Contains("func compute(value: int) -> int", saved);
        Assert.Contains("result <- compute(41)", saved);
        Assert.DoesNotContain("helper", saved);

        await CloseIdeAsync();
    }

    private async Task StartIdeAsync(int selectedMode, string source, bool reuseWorkspaceSession = false)
    {
        await File.WriteAllTextAsync(_mainFile, source);
        if (!reuseWorkspaceSession)
        {
            var sessionPath = Path.Combine(_dataDir, "Old8Lang.Ide", "session.json");
            var session = new
            {
                workspaceRoot = _workspaceDir,
                openFiles = new[] { _mainFile },
                activeFile = _mainFile,
                selectedMode,
                leftTabIndex = 3
            };
            await File.WriteAllTextAsync(sessionPath, JsonSerializer.Serialize(session));
        }

        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = _workspaceDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(BuildArtifactLocator.IdeAssemblyPath);
        psi.Environment["OLD8LANG_IDE_DATA_ROOT"] = _dataDir;
        psi.Environment["OLD8LANG_IDE_SETTINGS_PATH"] = _settingsPath;
        _app = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 Old8Lang.Ide");
        _stdoutTask = _app.StandardOutput.ReadToEndAsync();
        _stderrTask = _app.StandardError.ReadToEndAsync();

        var wait = await RunHelperAsync($"waitwindow 12000\nwaittext {B64("索引: 1 个文件")} 12000\n", timeoutMs: 20_000);
        Assert.True(wait.ExitCode == 0, wait.Output);
        Assert.Contains("WINDOW_READY=1", wait.Stdout);
        Assert.Contains("WAIT_TEXT=1", wait.Stdout);
        await Task.Delay(300);
    }

    private async Task CloseIdeAsync()
    {
        if (_app is null || _app.HasExited) return;
        var result = await RunHelperAsync("activate\nwait 120\nclose\nwait 300\n");
        Assert.True(result.ExitCode == 0, result.Output);
        Assert.True(await WaitForAppExitAsync(8000), "IDE 未在关闭窗口后退出");
        await CleanupProcessOutputAsync();
    }

    private async Task<bool> WaitForAppExitAsync(int timeoutMs)
    {
        if (_app is null) return true;
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            await _app.WaitForExitAsync(cts.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private async Task<JsonDocument> ReadWorkspaceSessionAsync()
    {
        var path = Path.Combine(_workspaceDir, ".old8ide", "session.json");
        Assert.True(File.Exists(path), $"缺少工作区会话文件：{path}");
        var text = await File.ReadAllTextAsync(path);
        return JsonDocument.Parse(text);
    }

    private async Task<AxNode> GetWindowFrameAsync(int timeoutMs = 5000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            var dump = await RunHelperAsync("activate\nwait 100\ndump\n");
            var nodes = ParseAx(dump.Stdout);
            var window = nodes.FirstOrDefault(node => node.Role == "AXWindow" && node.Title == "Old8Lang Studio");
            if (window is not null) return window;
            await Task.Delay(150);
        }

        throw new InvalidOperationException("未找到 Old8Lang Studio 主窗口");
    }

    private async Task<HelperResult> RunHelperAsync(string script, int timeoutMs = 15_000)
    {
        if (_app is null) throw new InvalidOperationException("IDE 未启动");
        var scriptPath = Path.Combine(_tempDir, $"ax-{Guid.NewGuid():N}.txt");
        await File.WriteAllTextAsync(scriptPath, script);
        var psi = new ProcessStartInfo(HelperBinary.Value)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(_app.Id.ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add(scriptPath);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动桌面辅助程序");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }

            throw new TimeoutException($"桌面辅助脚本超时（{timeoutMs}ms）：{script.Split('\n')[0]}");
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        return new HelperResult(process.ExitCode, stdout, stderr, stdout + stderr);
    }

    private async Task CleanupProcessOutputAsync()
    {
        if (_app is null) return;
        try
        {
            if (_stdoutTask is not null) await _stdoutTask.WaitAsync(TimeSpan.FromSeconds(2));
            if (_stderrTask is not null) await _stderrTask.WaitAsync(TimeSpan.FromSeconds(2));
        }
        catch (Exception caughtException) when (caughtException is TimeoutException or OperationCanceledException or IOException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }
    }

    private void KillApp()
    {
        try
        {
            if (_app is { HasExited: false })
            {
                _app.Kill(entireProcessTree: true);
                _app.WaitForExit(2000);
            }
        }
        catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }
        _app?.Dispose();
        _app = null;
    }

    private static void RequireMacDesktop()
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException(
                "真实桌面 IDE 自动化验收目前只在 macOS 实机执行；Windows/Linux 需在各目标平台实机验收。");
        }

        if (!File.Exists(HelperSourcePath))
        {
            throw new InvalidOperationException($"缺少 IDE 桌面辅助脚本：{HelperSourcePath}");
        }
    }

    private static string HelperSourcePath =>
        Path.Combine(AppContext.BaseDirectory, "Ide", "macos_ide_ax_helper.swift");

    private static string CompileHelper()
    {
        var output = Path.Combine(Path.GetTempPath(), "old8_ide_ax_helper_" + Guid.NewGuid().ToString("N"));
        var psi = new ProcessStartInfo("swiftc")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add("-O");
        psi.ArgumentList.Add(HelperSourcePath);
        psi.ArgumentList.Add("-o");
        psi.ArgumentList.Add(output);
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 swiftc");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(120_000))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }

            throw new TimeoutException("编译 IDE 桌面辅助脚本超时");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"编译 IDE 桌面辅助脚本失败：{stdoutTask.GetAwaiter().GetResult()}{stderrTask.GetAwaiter().GetResult()}");
        }

        return output;
    }

    private static string B64(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value));

    private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private static double LineY(AxNode window, int line) =>
        window.Y + 118 + (line - 1) * 17.15;

    private static IReadOnlyList<AxNode> ParseAx(string stdout)
    {
        var nodes = new List<AxNode>();
        foreach (var raw in stdout.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (!line.StartsWith("AX ", StringComparison.Ordinal)) continue;
            using var doc = JsonDocument.Parse(line[3..]);
            var root = doc.RootElement;
            nodes.Add(new AxNode(
                GetInt(root, "depth"),
                GetString(root, "role"),
                GetString(root, "title"),
                GetString(root, "value"),
                GetString(root, "description"),
                GetString(root, "help"),
                GetDouble(root, "x"),
                GetDouble(root, "y"),
                GetDouble(root, "width"),
                GetDouble(root, "height")));
        }
        return nodes;
    }

    private static IReadOnlyList<string> ParseClipboards(string stdout) =>
        [.. stdout.Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(line => line.StartsWith("CLIPBOARD=", StringComparison.Ordinal))
            .Select(line => Encoding.UTF8.GetString(Convert.FromBase64String(line["CLIPBOARD=".Length..])))];

    private static string GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static int GetInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : 0;

    private static double GetDouble(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetDouble()
            : 0;

    private sealed record HelperResult(int ExitCode, string Stdout, string Stderr, string Output);

    private sealed record AxNode(
        int Depth,
        string Role,
        string Title,
        string Value,
        string Description,
        string Help,
        double X,
        double Y,
        double Width,
        double Height);
}
