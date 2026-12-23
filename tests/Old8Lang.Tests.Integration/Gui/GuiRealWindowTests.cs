using System.Diagnostics;
using Old8Lang.ProjectManagement.Templates;
using Old8Lang.Tests.Shared.Processes;

namespace Old8Lang.Tests.Integration.Gui;

/// <summary>
/// 真实桌面窗口验收：独立进程启动生成/示例脚本，经系统辅助功能树驱动交互。
/// 默认档与 PR 档不运行；需在带桌面会话和辅助功能权限的 macOS 实机用 EnvironmentRequired 档执行。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "EnvironmentRequired")]
public class GuiRealWindowTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _templatesHome;

    public GuiRealWindowTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"old8_gui_window_{Guid.NewGuid():N}");
        _templatesHome = Path.Combine(_tempDir, ".templates-home");
        Directory.CreateDirectory(_tempDir);
        Directory.CreateDirectory(_templatesHome);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-c")]
    [InlineData("-vm")]
    public async Task MacOS_CounterTemplate_WindowClicksKeyboardResizeAndCleanExit(string modeFlag)
    {
        RequireMacDesktop();

        var create = await RunApp(_tempDir, "new", "gui", "-n", "Counter");
        Assert.True(create.ExitCode == 0, create.Stdout + create.Stderr);
        var projectDir = Path.Combine(_tempDir, "Counter");

        var process = StartGui(projectDir, modeFlag, "src/main.old8");
        try
        {
            var result = await RunSwift(process.Id, "counter");
            Assert.True(result.ExitCode == 0, result.Output);

            Assert.Contains("AX_TRUSTED=1", result.Stdout);
            Assert.Contains("WINDOW_TITLE=Counter", result.Stdout);
            Assert.Contains("INITIAL_TEXTS=点击次数 0|Counter", result.Stdout);
            Assert.Contains("CLICK1_TEXTS=点击次数 1|Counter", result.Stdout);
            Assert.Contains("CLICK2_TEXTS=点击次数 2|Counter", result.Stdout);
            Assert.Contains("CLEAR_TEXTS=点击次数 0|Counter", result.Stdout);
            Assert.Contains("KEYBOARD_FOCUSED=AXButton/加一/", result.Stdout);
            Assert.Contains("KEYBOARD_TEXTS=点击次数 1|Counter", result.Stdout);
            Assert.Contains("RESIZE_ERROR=0", result.Stdout);
            Assert.Contains("RESIZED=820x610", result.Stdout);
            Assert.Contains("CLOSE_PRESSED=1", result.Stdout);

            await WaitForExit(process, TimeSpan.FromSeconds(10));
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            KillIfAlive(process);
        }
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public async Task MacOS_Form_ChineseImeSelectionFocusAndDeferredWriteSurviveRefresh(string modeFlag)
    {
        RequireMacDesktop();

        var scriptPath = Path.Combine(_tempDir, $"form_{modeFlag.TrimStart('-')}.old8");
        await File.WriteAllTextAsync(scriptPath, """
            import "Gui"

            name <- Gui.State("")
            ticks <- Gui.State(0)

            func Bump() {
                ticks.Set(ticks.Get() + 1)
            }

            func Overwrite() {
                name.Set("外部")
            }

            func Body() {
                return Gui.VStack([
                    Gui.TextField("姓名", name.Bind()).Key("name"),
                    Gui.HStack([
                        Gui.Button("刷新", Bump),
                        Gui.Button("外部写入", Overwrite)
                    ]).Spacing(8),
                    Gui.Text("你好，" + name.Get()).Key("preview"),
                    Gui.Text("tick=" + ticks.Get().ToStr()).Key("tick")
                ]).Spacing(8).Padding(16)
            }

            Gui.Run("Form2", Body)
            """);

        var process = StartGui(_tempDir, modeFlag, scriptPath);
        try
        {
            var result = await RunSwift(process.Id, "form", timeoutSeconds: 45);
            Assert.True(result.ExitCode == 0, result.Output);

            Assert.Contains("AX_TRUSTED=1", result.Stdout);
            Assert.Contains("WINDOW_TITLE=Form2", result.Stdout);
            Assert.Contains("INITIAL_TEXTS=姓名|你好，|tick=0|Form2", result.Stdout);
            Assert.Contains("FOCUS_ERROR=0", result.Stdout);
            Assert.Contains("FOCUSED=AXTextField//", result.Stdout);
            Assert.Contains("REFRESH_DURING_COMPOSING_TEXTS=你好，|tick=1|Form2", result.Stdout);
            Assert.Contains("COMPOSING_FOCUSED_AFTER_REFRESH=AXTextField//", result.Stdout);
            Assert.Contains("COMMITTED_FIELD=你好", result.Stdout);
            Assert.Contains("COMMITTED_FOCUSED=AXTextField//你好", result.Stdout);
            Assert.Contains("COMMITTED_TEXTS=你好，你好|tick=1|Form2", result.Stdout);
            Assert.Contains("SELECTION_REFRESH_FOCUSED=AXTextField//你好abcd", result.Stdout);
            Assert.Contains("SELECTION_FIELD=你好abX", result.Stdout);
            Assert.Contains("SELECTION_TEXTS=你好，你好abX|tick=2|Form2", result.Stdout);
            Assert.Contains("DEFERRED_FIELD=你好abX", result.Stdout);
            Assert.Contains("DEFERRED_FOCUSED=AXTextField//你好abX", result.Stdout);
            Assert.Contains("EXTERNAL_WRITE_TEXTS=你好，外部|tick=2|Form2", result.Stdout);
            Assert.Contains("BLURRED_FIELD=外部", result.Stdout);
            Assert.Contains("BLURRED_TEXTS=你好，外部|tick=2|Form2", result.Stdout);
            Assert.Contains("CLOSE_PRESSED=1", result.Stdout);

            await WaitForExit(process, TimeSpan.FromSeconds(10));
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            KillIfAlive(process);
        }
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public async Task MacOS_KeyedReorder_PreservesFocusAndText(string modeFlag)
    {
        RequireMacDesktop();

        var scriptPath = Path.Combine(_tempDir, $"reorder_{modeFlag.TrimStart('-')}.old8");
        await File.WriteAllTextAsync(scriptPath, """
            import "Gui"

            swapped <- Gui.State(false)
            text <- Gui.State("")

            func Swap() {
                swapped.Set(not swapped.Get())
            }

            func Children() {
                if (swapped.Get()) {
                    return [
                        Gui.Text("second").Key("second"),
                        Gui.TextField("输入", text.Bind()).Key("field"),
                        Gui.Text("first").Key("first"),
                        Gui.Button("交换", Swap).Key("swap")
                    ]
                }

                return [
                    Gui.Text("first").Key("first"),
                    Gui.TextField("输入", text.Bind()).Key("field"),
                    Gui.Text("second").Key("second"),
                    Gui.Button("交换", Swap).Key("swap")
                ]
            }

            func Body() {
                return Gui.VStack(Children()).Spacing(8).Padding(16)
            }

            Gui.Run("Reorder", Body)
            """);

        var process = StartGui(_tempDir, modeFlag, scriptPath);
        try
        {
            var result = await RunSwift(process.Id, "reorder", timeoutSeconds: 45);
            Assert.True(result.ExitCode == 0, result.Output);

            Assert.Contains("AX_TRUSTED=1", result.Stdout);
            Assert.Contains("WINDOW_TITLE=Reorder", result.Stdout);
            Assert.Contains("INITIAL_TEXTS=first|输入|second|Reorder", result.Stdout);
            Assert.Contains("REORDER_FOCUS_ERROR=0", result.Stdout);
            Assert.Contains("TYPED_FOCUSED=AXTextField//keep", result.Stdout);
            Assert.Contains("TYPED_TEXTS=first|second|Reorder", result.Stdout);
            Assert.Contains("SWAPPED_FOCUSED=AXTextField//keep", result.Stdout);
            Assert.Contains("SWAPPED_FIELD=keep", result.Stdout);
            Assert.Contains("SWAPPED_TEXTS=second|first|Reorder", result.Stdout);
            Assert.Contains("RESTORED_FOCUSED=AXTextField//keep", result.Stdout);
            Assert.Contains("RESTORED_FIELD=keep", result.Stdout);
            Assert.Contains("RESTORED_TEXTS=first|second|Reorder", result.Stdout);
            Assert.Contains("CLOSE_PRESSED=1", result.Stdout);

            await WaitForExit(process, TimeSpan.FromSeconds(10));
            Assert.Equal(0, process.ExitCode);
        }
        finally
        {
            KillIfAlive(process);
        }
    }

    [Theory]
    [InlineData("-f")]
    [InlineData("-il")]
    [InlineData("-vm")]
    public async Task MacOS_CallbackError_ClosesWindowAndExitsNonZeroWithOriginalMessage(string modeFlag)
    {
        RequireMacDesktop();

        var scriptPath = Path.Combine(_tempDir, $"boom_{modeFlag.TrimStart('-')}.old8");
        await File.WriteAllTextAsync(scriptPath, """
            import "Gui"

            func Explode() {
                throw "cb boom"
            }

            func Body() {
                return Gui.VStack([
                    Gui.Button("炸", Explode),
                    Gui.Text("ok")
                ])
            }

            Gui.Run("ErrorWindow", Body)
            """);

        var process = StartGui(_tempDir, modeFlag, scriptPath);
        string output;
        int exitCode;
        try
        {
            var result = await RunSwift(process.Id, "error");
            Assert.True(result.ExitCode == 0, result.Output);
            Assert.Contains("WINDOW_TITLE=ErrorWindow", result.Stdout);
            Assert.Contains("PRESSED=1", result.Stdout);

            await WaitForExit(process, TimeSpan.FromSeconds(10));
            exitCode = process.ExitCode;
            output = await ReadOutput(process);
        }
        finally
        {
            KillIfAlive(process);
        }

        Assert.NotEqual(0, exitCode);
        Assert.Contains("cb boom", output);
    }

    private static void RequireMacDesktop()
    {
        if (!OperatingSystem.IsMacOS())
        {
            throw new PlatformNotSupportedException(
                "真实窗口自动化验收目前只在 macOS 实机执行；Windows/Linux 需在各目标平台实机验收。");
        }

        if (!File.Exists(HelperPath))
        {
            throw new InvalidOperationException($"缺少真实窗口辅助脚本：{HelperPath}");
        }
    }

    private static string HelperPath =>
        Path.Combine(AppContext.BaseDirectory, "Gui", "macos_ax_helper.swift");

    private async Task<(int ExitCode, string Stdout, string Stderr, string Output)> RunSwift(
        int pid, string scenario, int timeoutSeconds = 30)
    {
        var psi = new ProcessStartInfo("swift")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.ArgumentList.Add(HelperPath);
        psi.ArgumentList.Add(scenario);
        psi.ArgumentList.Add(pid.ToString());

        using var process = Process.Start(psi)
            ?? throw new InvalidOperationException("无法启动 swift 真实窗口辅助脚本");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeoutSeconds * 1000))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }

            throw new TimeoutException($"swift 辅助脚本 '{scenario}' 执行超时");
        }

        var stdout = await stdoutTask;
        var stderr = await stderrTask;
        return (process.ExitCode, stdout, stderr, stdout + stderr);
    }

    private async Task<(int ExitCode, string Stdout, string Stderr)> RunApp(string workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.Environment[TemplateStore.StoreHomeEnvVar] = _templatesHome;
        psi.ArgumentList.Add(BuildArtifactLocator.AppAssemblyPath);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)!;
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(30_000))
        {
            try
            {
                process.Kill(entireProcessTree: true);
            }
            catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }

            throw new TimeoutException("Old8Lang.App 执行超时");
        }

        return (process.ExitCode, await stdoutTask, await stderrTask);
    }

    private Process StartGui(string workingDirectory, params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        psi.Environment[TemplateStore.StoreHomeEnvVar] = _templatesHome;
        psi.ArgumentList.Add(BuildArtifactLocator.AppAssemblyPath);
        foreach (var arg in args)
        {
            psi.ArgumentList.Add(arg);
        }

        return Process.Start(psi)
            ?? throw new InvalidOperationException("无法启动 GUI 测试进程");
    }

    private static async Task WaitForExit(Process process, TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        try
        {
            await process.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"GUI 进程在 {timeout.TotalSeconds} 秒内未退出");
        }
    }

    private static async Task<string> ReadOutput(Process process)
    {
        var stdout = await process.StandardOutput.ReadToEndAsync();
        var stderr = await process.StandardError.ReadToEndAsync();
        return stdout + stderr;
    }

    private static void KillIfAlive(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception caughtException) when (caughtException is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException or ObjectDisposedException) { Trace.TraceWarning("{0}", caughtException); }

        process.Dispose();
    }
}
