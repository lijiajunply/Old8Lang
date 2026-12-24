using Old8Lang.Error;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;
using Old8Lang.Tests.Conformance.Infrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 三种模式下的异步按钮、后台写状态与多窗口。先后关系由脚本中的开关和界面队列决定，不依赖固定等待时间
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

        Gui.Run("main", Body)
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

        Gui.Run("main", Body)
        """;

    public static TheoryData<string> Modes => ["interpreter", "il", "vm"];

    [Theory]
    [MemberData(nameof(Modes))]
    public void AsyncButton_KeepsWindowResponsive_AndIgnoresRepeatedClicks(string mode)
    {
        Run(mode, AsyncScript, desktop =>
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
            Assert.Null(main.Session.Error);
        });
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void AsyncButtonError_ClosesWindow_AndIsRethrownByRun(string mode)
    {
        foreach (var (label, message) in new[] { ("立即出错", "before await"), ("稍后出错", "after await") })
        {
            HeadlessGuiDesktop? used = null;
            var error = Assert.ThrowsAny<Old8Exception>(() => Run(mode, AsyncScript, desktop =>
            {
                used = desktop;
                var failing = desktop.Main.Click(label);
                desktop.Main.Click("放行");
                desktop.WaitUntil(() => failing.IsCompleted);
            }));

            Assert.Contains(message, error.Message);
            Assert.True(used!.Main.Session.IsClosed);
            Assert.Equal(1, used.Main.CloseCount);
        }
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void Windows_ShareState_AndCloseIndependently(string mode)
    {
        Run(mode, WindowScript, desktop =>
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
        });
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void ChildWindowError_ClosesAllWindows_AndIsRethrownByRun(string mode)
    {
        HeadlessGuiDesktop? used = null;
        // 脚本直接抛出字符串：各后端的异常类型不同，只要求原始内容不变。
        var error = Record.Exception(() => Run(mode, WindowScript, desktop =>
        {
            used = desktop;
            desktop.Main.Click("打开");
            desktop.Window("child").Click("出错");
        }));
        Assert.Contains("child failed", error?.Message);
        Assert.All(used!.Windows, window => Assert.True(window.Session.IsClosed));

        var bodyError = Assert.ThrowsAny<Old8Exception>(() =>
            Run(mode, WindowScript, desktop => desktop.Main.Click("打开错误窗口")));
        Assert.Contains("Gui.OpenWindow: Body 必须返回一个 Gui 视图", bodyError.Message);
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void OpenWindow_OutsideRunOrWhileRendering_IsRejected(string mode)
    {
        const string before = """
            import "Gui"
            Gui.OpenWindow("child", () -> { return Gui.Text("x") })
            """;
        const string rendering = """
            import "Gui"
            func Body() {
                Gui.OpenWindow("child", () -> { return Gui.Text("x") })
                return Gui.Text("x")
            }
            Gui.Run("main", Body)
            """;

        Assert.Contains("只能在 Gui.Run 运行期间调用", Assert.ThrowsAny<Old8Exception>(() => Run(mode, before, _ => { })).Message);
        Assert.Contains("禁止在渲染期间打开窗口", Assert.ThrowsAny<Old8Exception>(() => Run(mode, rendering, _ => { })).Message);
    }

    private static void Run(string mode, string script, Action<HeadlessGuiDesktop> step)
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        builder.UseGuiDesktop(new HeadlessGuiDesktop().AddStep(step));
        var host = builder.Build();
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(script, "gui_async.old8");
        switch (mode)
        {
            case "interpreter":
                ast.Run(interpreter.Manager);
                break;
            case "il":
                Old8Lang.Compiler.Compiler.Compile(ast, "gui_async.old8", interpreter)();
                break;
            default:
                host.CreateVirtualMachine(host.CreateBytecodeCompiler().Compile(ast)).Execute();
                break;
        }
    }
}
