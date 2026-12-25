using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 三种模式下的异步按钮、后台写状态与多窗口。先后关系由脚本中的开关和界面队列决定，不依赖固定等待时间。
/// 脚本抛出的错误验证两次：由脚本捕获 <c>Gui.Run</c> 重新抛出的错误，以及不捕获时宿主收到的语言错误。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class GuiAsyncAndWindowCrossModeTests
{
    private const string AsyncScript = """
        import "Gui"

        status <- Gui.State("空闲")
        count <- Gui.State(0)
        gate <- false
        runs <- 0

        async func Load() {
            runs <- runs + 1
            status.Set("加载中")
            while not gate {
                await Task.Delay(1)
            }
            status.Set("中间值")
            status.Set("完成 " + runs.ToStr())
        }

        async func FailLater() {
            while not gate {
                await Task.Delay(1)
            }
            throw "after await"
        }

        async func FailNow() {
            throw "before await"
        }

        func Body() {
            return Gui.VStack([
                Gui.Text(status.Get()),
                Gui.Text(count.Get().ToStr()),
                Gui.Button("加载", Load),
                Gui.Button("间接加载", () -> { return Load() }),
                Gui.Button("加一", () -> { count.Set(count.Get() + 1) }),
                Gui.Button("放行", () -> { gate <- true }),
                Gui.Button("稍后出错", FailLater),
                Gui.Button("立即出错", FailNow)
            ])
        }
        """;

    private const string WindowScript = """
        import "Gui"

        shared <- Gui.State(0)
        info <- Gui.State("")
        child <- null

        func Bump() {
            shared.Set(shared.Get() + 1)
        }

        func Child() {
            return Gui.VStack([
                Gui.Text("子 " + shared.Get().ToStr()),
                Gui.Button("加一", Bump),
                Gui.Button("关闭自己", () -> { child.Close() }),
                Gui.Button("出错", () -> { throw "child failed" })
            ])
        }

        func Open() {
            child <- Gui.OpenWindow("child", Child)
            info.Set("open=" + child.IsOpen.ToStr())
        }

        async func OpenLater() {
            await Task.Delay(1)
            child <- Gui.OpenWindow("child", Child)
        }

        func Report() {
            child.Close()
            child.Close()
            info.Set("open=" + child.IsOpen.ToStr())
        }

        func Body() {
            return Gui.VStack([
                Gui.Text("主 " + shared.Get().ToStr()),
                Gui.Text(info.Get()),
                Gui.Button("加一", Bump),
                Gui.Button("打开", Open),
                Gui.Button("后台打开", OpenLater),
                Gui.Button("打开错误窗口", () -> { Gui.OpenWindow("bad", () -> { return 1 }) }),
                Gui.Button("查看", Report)
            ])
        }
        """;

    private const string Run = "\nGui.Run(\"main\", Body)";
    private const string RunThenPrint = Run + "\nPrintLine(\"closed\")";
    private const string RunAndCatch = "\ntry {" + Run + "\n} catch e {\n    PrintLine(\"caught \" + e.ToStr())\n}";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        WithGui(Contract.Ok("API-MOD-GUI-ASYNC-N1", "API-MOD-311:normal", AsyncScript + RunThenPrint, "closed")
                .Also("API-MOD-316:normal"),
            KeepsResponsiveAndIgnoresRepeatedClicks,
            desktop => Assert.Null(desktop.Main.Session.Error)),

        WithGui(Contract.Ok("API-MOD-GUI-ASYNC-E1", "API-MOD-316:normal", AsyncScript + RunAndCatch, "caught before await"),
            desktop => ClickAndRelease(desktop, "立即出错"), desktop => ClosedWithError(desktop, "before await")),

        WithGui(Contract.Ok("API-MOD-GUI-ASYNC-E2", "API-MOD-316:normal", AsyncScript + RunAndCatch, "caught after await"),
            desktop => ClickAndRelease(desktop, "稍后出错"), desktop => ClosedWithError(desktop, "after await")),

        WithGui(HostError("CMD-102-GUI-NOW", "API-MOD-316:normal", AsyncScript + Run, 26, "before await")
                .KnownDefect("CMD-102", ExecutionMode.Interpreter),
            desktop => ClickAndRelease(desktop, "立即出错"), desktop => ClosedWithError(desktop, "before await")),

        WithGui(HostError("CMD-102-GUI-LATER", "API-MOD-316:normal", AsyncScript + Run, 22, "after await")
                .KnownDefect("CMD-102", ExecutionMode.Interpreter, ExecutionMode.Il),
            desktop => ClickAndRelease(desktop, "稍后出错"), desktop => ClosedWithError(desktop, "after await")),

        WithGui(Contract.Ok("API-MOD-GUI-WINDOW-N1", "API-MOD-343:normal", WindowScript + RunThenPrint, "closed")
                .Also("API-MOD-343:boundary"),
            ShareStateAndCloseIndependently, desktop => Assert.Equal(3, desktop.Windows.Count)),

        WithGui(Contract.Ok("API-MOD-GUI-WINDOW-E1", "API-MOD-343:normal", WindowScript + RunAndCatch, "caught child failed"),
            desktop =>
            {
                desktop.Main.Click("打开");
                desktop.Window("child").Click("出错");
            },
            desktop =>
            {
                Assert.Equal(2, desktop.Windows.Count);
                Assert.All(desktop.Windows, window => Assert.True(window.Session.IsClosed));
            }),

        WithGui(HostError("API-MOD-GUI-WINDOW-E2", "API-MOD-343:invalid_args_negative", WindowScript + Run, 47,
                "Gui.OpenWindow: Body 必须返回一个 Gui 视图"),
            desktop => desktop.Main.Click("打开错误窗口"), desktop => Assert.True(desktop.Main.Session.IsClosed)),

        HostError("API-MOD-GUI-WINDOW-E3", "API-MOD-343:invalid_args_negative", """
            import "Gui"
            Gui.OpenWindow("child", () -> { return Gui.Text("x") })
            """, 2, "只能在 Gui.Run 运行期间调用"),

        HostError("API-MOD-GUI-WINDOW-E4", "API-MOD-343:invalid_args_negative", """
            import "Gui"
            func Body() {
                Gui.OpenWindow("child", () -> { return Gui.Text("x") })
                return Gui.Text("x")
            }
            Gui.Run("main", Body)
            """, 3, "禁止在渲染期间打开窗口")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Gui_AsyncAndWindowContract(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>行号缺陷不得掩盖其余契约：每种执行都须抛出语言错误，保留内容，并且只关闭一次窗口。</summary>
    [Theory]
    [InlineData("CMD-102-GUI-NOW", "before await")]
    [InlineData("CMD-102-GUI-LATER", "after await")]
    public void AsyncButtonError_ReachesHostAsLanguageError(string caseId, string message)
    {
        var report = ConformanceHarness.RunCase(Cases.Single(c => c.CaseId == caseId));
        Assert.Equal(4, report.ModeResults.Count);
        Assert.All(report.ModeResults, result =>
        {
            var error = Assert.IsAssignableFrom<Old8Exception>(result.Execution.RawException);
            Assert.Contains(message, error.Message);
            Assert.Equal("RUNTIME_ERROR", error.ErrorCode);
            Assert.Null(GuiScenario.Verify(desktop => ClosedWithError(desktop, message))(result.Execution));
        });
    }

    private static void KeepsResponsiveAndIgnoresRepeatedClicks(HeadlessGuiDesktop desktop)
    {
        var main = desktop.Main;
        foreach (var (label, expected) in new[] { ("加载", "完成 1"), ("间接加载", "完成 2") })
        {
            var loading = main.Click(label);
            if (label == "加载")
            {
                desktop.WaitUntil(() => main.Texts[0] == "加载中");
                Assert.Same(loading, main.Click(label));
                main.Click("加一");
                Assert.Equal(["加载中", "1"], main.Texts);
                Assert.False(loading.IsCompleted);
                main.Click("放行");
            }

            desktop.WaitUntil(() => loading.IsCompleted);
            Assert.Equal([expected, "1"], main.Texts);
        }

        Assert.Equal([System.Environment.CurrentManagedThreadId], main.RenderThreads);
    }

    private static void ShareStateAndCloseIndependently(HeadlessGuiDesktop desktop)
    {
        var main = desktop.Main;
        main.Click("打开");
        var child = desktop.Window("child");
        Assert.Equal("open=true", main.Texts[1], ignoreCase: true);

        main.Click("加一");
        child.Click("加一");
        Assert.Equal("主 2", main.Texts[0]);
        Assert.Equal("子 2", child.Texts[0]);

        child.Click("关闭自己");
        Assert.True(child.Session.IsClosed);
        Assert.False(main.Session.IsClosed);
        main.Click("加一");
        Assert.Equal("主 3", main.Texts[0]);
        Assert.Equal("子 2", child.Texts[0]);

        main.Click("查看");
        Assert.Equal("open=false", main.Texts[1], ignoreCase: true);
        Assert.Equal(1, child.CloseCount);

        var opening = main.Click("后台打开");
        desktop.WaitUntil(() => opening.IsCompleted);
        var second = desktop.Windows[2];
        Assert.Equal(["子 3"], second.Texts);
        Assert.Equal([System.Environment.CurrentManagedThreadId], second.RenderThreads);

        main.Session.Close();
        Assert.True(second.Session.IsClosed);
    }

    private static void ClickAndRelease(HeadlessGuiDesktop desktop, string label)
    {
        var failing = desktop.Main.Click(label);
        desktop.Main.Click("放行");
        desktop.WaitUntil(() => failing.IsCompleted);
    }

    private static void ClosedWithError(HeadlessGuiDesktop desktop, string message)
    {
        Assert.Contains(message, desktop.Main.Session.Error?.Message);
        Assert.True(desktop.Main.Session.IsClosed);
        Assert.Equal(1, desktop.Main.CloseCount);
    }

    /// <summary>脚本没有捕获错误：宿主须收到带错误码、行号和原始内容的语言错误。</summary>
    private static ConformanceCase HostError(string caseId, string scenarioId, string script, int line, string message)
    {
        var caseDef = Contract.Error(caseId, scenarioId, script, "RUNTIME_ERROR", line);
        return caseDef with
        {
            CommonExpectation = caseDef.CommonExpectation with
            {
                Error = caseDef.CommonExpectation.Error! with { MessageContains = [message] }
            }
        };
    }

    private static ConformanceCase WithGui(ConformanceCase caseDef, Action<HeadlessGuiDesktop> step,
        Action<HeadlessGuiDesktop> afterRun) => caseDef with
        {
            GuiStep = step,
            CommonExpectation = caseDef.CommonExpectation with { CustomVerifier = GuiScenario.Verify(afterRun) }
        };
}
