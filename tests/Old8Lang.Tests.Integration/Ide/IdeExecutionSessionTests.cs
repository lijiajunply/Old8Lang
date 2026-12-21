using Old8Lang.Ide.Core.Dap;
using Old8Lang.Ide.Core.Runner;
using Old8Lang.Ide.Core.Ui;
using Old8Lang.Ide.ViewModels;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeExecutionSessionTests
{
    [Fact]
    public void CliError_RequiresEditorMarkerAndPreservesLocation()
    {
        var file = Path.GetFullPath("项目 A (2)/入口.old8");
        Assert.Null(RunDiagnostic.Parse($"位置: {file}(4:16)"));
        Assert.Null(RunDiagnostic.Parse("[Old8Lang] unknown.old8(1:1): error"));
        var error = RunDiagnostic.Parse($"[Old8Lang] {file}(4:16): [SYNTAX_ERROR] 表达式错误");
        Assert.Equal(new RunDiagnostic(file, 4, 16, "[SYNTAX_ERROR] 表达式错误"), error);
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "old8lang-ide-p3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void ExecutionSession_PreventsDuplicateStart_StopIsIdempotent_AndFailureUnlocks()
    {
        var controller = new ExecutionSessionController();
        Assert.Equal(ExecutionSessionState.Idle, controller.Snapshot.State);
        Assert.True(controller.Snapshot.CanStart);
        Assert.False(controller.Snapshot.CanStop);

        // 启动第一个会话
        var s1 = controller.TryBeginStart("运行 (Interpreter)");
        Assert.NotNull(s1);
        Assert.Equal(ExecutionSessionState.Starting, controller.Snapshot.State);
        Assert.False(controller.Snapshot.CanStart);
        Assert.True(controller.Snapshot.CanStop);

        // Starting 期间连点运行：拒绝创建第二会话
        Assert.Null(controller.TryBeginStart("重复点击"));

        Assert.True(controller.TryMarkRunning(s1.Value));
        Assert.Equal(ExecutionSessionState.Running, controller.Snapshot.State);
        // Running 期间连点运行：拒绝
        Assert.Null(controller.TryBeginStart("重复点击"));

        // 停止请求：首次进入 Stopping，重复点击幂等返回 null
        Assert.Equal(s1.Value, controller.TryRequestStop());
        Assert.Equal(ExecutionSessionState.Stopping, controller.Snapshot.State);
        Assert.Null(controller.TryRequestStop());
        // Stopping 期间仍禁止启动新会话
        Assert.Null(controller.TryBeginStart("停止中重入"));

        // 退出后解锁，可再次启动
        Assert.True(controller.CompleteExited(s1.Value, 0));
        Assert.Equal(ExecutionSessionState.Exited, controller.Snapshot.State);
        Assert.True(controller.Snapshot.CanStart);
        Assert.False(controller.Snapshot.CanStop);

        // 启动失败同样必须解锁按钮
        var s2 = controller.TryBeginStart("运行失败场景");
        Assert.NotNull(s2);
        Assert.True(controller.CompleteFailed(s2.Value, "入口不存在"));
        Assert.Equal(ExecutionSessionState.Failed, controller.Snapshot.State);
        Assert.True(controller.Snapshot.CanStart);
        Assert.Contains("入口不存在", controller.Snapshot.StatusSummary);
    }

    [Fact]
    public void ExecutionSession_IsolatesStaleOutputAndExitCodeFromNewSession()
    {
        var controller = new ExecutionSessionController();
        var s1 = controller.TryBeginStart("会话1")!.Value;
        Assert.True(controller.TryMarkRunning(s1));
        Assert.True(controller.TryAcceptOutput(s1));
        Assert.True(controller.CompleteExited(s1, 0));

        var s2 = controller.TryBeginStart("会话2")!.Value;
        Assert.True(controller.TryMarkRunning(s2));

        // 旧会话延迟到达的输出、退出码与失败回调都必须被丢弃
        Assert.False(controller.TryAcceptOutput(s1));
        Assert.False(controller.CompleteExited(s1, 99));
        Assert.False(controller.CompleteFailed(s1, "迟到错误"));

        // 新会话状态与输出不受污染
        Assert.Equal(s2, controller.Snapshot.SessionId);
        Assert.Equal(ExecutionSessionState.Running, controller.Snapshot.State);
        Assert.True(controller.TryAcceptOutput(s2));
        Assert.True(controller.CompleteExited(s2, 42));
        Assert.Equal(42, controller.Snapshot.LastExitCode);
    }

    [Fact]
    public void DebugSession_EnforcesPausedContinuingAndSessionIsolation()
    {
        var debug = new DebugSessionController();
        Assert.True(debug.Snapshot.CanStart);
        Assert.False(debug.Snapshot.CanStep);
        Assert.False(debug.Snapshot.CanContinue);
        Assert.False(debug.Snapshot.CanEvaluate);

        var d1 = debug.TryBeginStart("DAP (vm)")!.Value;
        Assert.Null(debug.TryBeginStart("重复启动调试"));
        Assert.True(debug.TryMarkRunning(d1));
        Assert.True(debug.Snapshot.CanPause);
        Assert.False(debug.Snapshot.CanStep);
        Assert.False(debug.Snapshot.CanContinue);
        Assert.False(debug.Snapshot.CanEvaluate);

        // 暂停后才允许单步、继续和求值
        Assert.True(debug.TryMarkPaused(d1, "breakpoint"));
        Assert.False(debug.Snapshot.CanPause);
        Assert.True(debug.Snapshot.CanStep);
        Assert.True(debug.Snapshot.CanContinue);
        Assert.True(debug.Snapshot.CanEvaluate);

        // 继续后进入 Continuing，防止连点继续或单步
        Assert.True(debug.TryBeginContinue(d1));
        Assert.Equal(DebugSessionState.Continuing, debug.Snapshot.State);
        Assert.False(debug.Snapshot.CanContinue);
        Assert.False(debug.Snapshot.CanStep);
        Assert.False(debug.TryBeginContinue(d1));

        // 停止幂等
        Assert.Equal(d1, debug.TryRequestStop());
        Assert.Null(debug.TryRequestStop());
        Assert.True(debug.CompleteExited(d1));

        // 新调试会话隔离旧会话延迟事件
        var d2 = debug.TryBeginStart("DAP (interpreter)")!.Value;
        Assert.True(debug.TryMarkRunning(d2));
        Assert.False(debug.TryMarkPaused(d1, "stale stop"));
        Assert.Equal(DebugSessionState.Running, debug.Snapshot.State);
    }

    [Fact]
    public async Task MainViewModel_IlModeBlocksBreakpointsAndDebug_AndRunTargetsReflectWorkspace()
    {
        var dir = CreateTempDirectory();
        try
        {
            var mainPath = Path.Combine(dir, "main.old8");
            await File.WriteAllTextAsync(mainPath, "PrintLine(1)\n");
            var pkgPath = Path.Combine(dir, "o8package.json");
            await File.WriteAllTextAsync(pkgPath, """
            {
              "name": "demo",
              "version": "1.0.0",
              "main": "main.old8",
              "scripts": {
                "hello": "old8lang -f main.old8"
              },
              "old8lang": {
                "runtime": "interpreter",
                "environments": {
                  "dev": {
                    "scripts": {
                      "devOnly": "old8lang -f main.old8"
                    }
                  }
                }
              }
            }
            """);

            await using var vm = new MainViewModel();
            await vm.OpenFolderAsync(dir);

            Assert.Contains(vm.RunTargets, t => t.Kind == RunTargetKind.ProjectEntry && t.IsSupported);
            Assert.Contains(vm.RunTargets, t => t.Kind == RunTargetKind.CurrentFile && t.IsSupported);
            Assert.Contains(vm.RunTargets, t => t.Kind == RunTargetKind.ProjectScript && t.ScriptEntry?.Name == "hello" && t.IsSupported);
            Assert.Contains(vm.RunTargets, t => t.Kind == RunTargetKind.ProjectScript && t.ScriptEntry?.Name == "devOnly" && !t.IsSupported);

            // 切换到 IL 模式：不静默切换后端，发起源码调试时提示选择临时后端或取消
            vm.SelectedMode = ExecutionMode.Il;
            Assert.True(vm.Debug.IsIlModeBlocked);
            Assert.True(vm.CanStartDebug);
            Assert.Contains("临时调试后端", vm.DebugStartTooltip);
            var pickerCalls = 0;
            vm.ChooseDebugBackendForIlAsync = () =>
            {
                pickerCalls++;
                return Task.FromResult<string?>(null);
            };
            Assert.True(await vm.ExecuteShortcutCommandAsync(ShortcutBindingTable.DebugStartOrContinueCommandId));
            Assert.Equal(1, pickerCalls);
            Assert.False(vm.Debug.IsDebugging);
            Assert.Contains("已取消", vm.Debug.StatusText);

            await vm.ToggleBreakpointAsync(mainPath, 1);
            Assert.Single(vm.Debug.Breakpoints);

            await vm.StartDebugAsync();
            Assert.False(vm.Debug.IsDebugging);
            Assert.Contains("已取消", vm.Debug.StatusText);
            Assert.Contains("IL", vm.Debug.StatusText);

            // 切回 VM 模式：允许继续切换断点
            vm.SelectedMode = ExecutionMode.Vm;
            Assert.False(vm.Debug.IsIlModeBlocked);
            Assert.True(vm.CanStartDebug);
            await vm.ToggleBreakpointAsync(mainPath, 1);
            Assert.Empty(vm.Debug.Breakpoints);
            await vm.ToggleBreakpointAsync(mainPath, 1);
            Assert.Single(vm.Debug.Breakpoints);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MainViewModel_InvalidProjectJsonOrCancelledSaveUnlocksRunSession()
    {
        var dir = CreateTempDirectory();
        try
        {
            var mainPath = Path.Combine(dir, "main.old8");
            await File.WriteAllTextAsync(mainPath, "PrintLine(1)\n");
            var pkgPath = Path.Combine(dir, "o8package.json");
            await File.WriteAllTextAsync(pkgPath, """
            {
              "name": "demo",
              "version": "1.0.0",
              "main": "main.old8",
              "scripts": {
                "hello": "old8lang -f main.old8"
              }
            }
            """);

            await using var vm = new MainViewModel();
            await vm.OpenFolderAsync(dir);
            await vm.OpenFileAsync(pkgPath);

            var script = vm.ProjectScripts.First(s => !s.IsEnvironmentScript && s.Name == "hello");

            // 1. 损坏 JSON：中止运行并解锁按钮
            vm.ActiveTab!.Document.Text = "{ invalid json";
            vm.ActiveTab.IsDirty = true;
            await vm.RunProjectScriptAsync(script);
            Assert.True(vm.CanStartRun);
            Assert.Equal(ExecutionSessionState.Failed, vm.RunSessionState);
            Assert.Contains("语法错误", vm.StatusBarMessage);

            // 2. 合法但未保存 JSON + 用户取消保存：中止运行并解锁按钮
            vm.ActiveTab.Document.Text = """
            {
              "name": "demo",
              "version": "1.0.1",
              "main": "main.old8",
              "scripts": {
                "hello": "old8lang -f main.old8"
              }
            }
            """;
            vm.ActiveTab.IsDirty = true;
            vm.ConfirmSaveAndRunAsync = _ => Task.FromResult(false);
            await vm.RunProjectScriptAsync(script);
            Assert.True(vm.CanStartRun);
            Assert.Equal(ExecutionSessionState.Exited, vm.RunSessionState);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public async Task MainViewModel_UntitledDirtyTab_AbortsRunAndDebugWithoutCrashing()
    {
        var dir = CreateTempDirectory();
        try
        {
            var mainPath = Path.Combine(dir, "main.old8");
            await File.WriteAllTextAsync(mainPath, "PrintLine(1)\n");
            await File.WriteAllTextAsync(Path.Combine(dir, "o8package.json"), """
            {
              "name": "demo",
              "version": "1.0.0",
              "main": "main.old8"
            }
            """);

            await using var vm = new MainViewModel();
            await vm.OpenFolderAsync(dir);
            var untitled = new DocumentTabViewModel("", "draft\n") { IsDirty = true };
            vm.OpenTabs.Add(untitled);

            await vm.RunProjectEntryAsync();
            Assert.True(vm.CanStartRun);
            Assert.Equal(ExecutionSessionState.Failed, vm.RunSessionState);
            Assert.Contains("尚未保存到磁盘", vm.StatusBarMessage);
            Assert.Contains("另存", untitled.LocalStatusMessage ?? "");

            vm.Debug.DebugMode = "interpreter";
            vm.SelectedMode = ExecutionMode.Il;
            vm.ChooseDebugBackendForIlAsync = () => Task.FromResult<string?>("vm");
            var originalDebugMode = vm.Debug.DebugMode;
            await vm.StartDebugAsync();

            Assert.False(vm.Debug.IsDebugging);
            Assert.Equal(originalDebugMode, vm.Debug.DebugMode);
            Assert.Contains("尚未保存到磁盘", vm.StatusBarMessage);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
