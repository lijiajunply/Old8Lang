using Old8Lang.Error;
using Old8Lang.GuiLib;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Tests.Integration.Gui;

public class GuiBindingIntegrationTests
{
    private const string CounterScript = """
        import "Gui"

        count <- Gui.State(0)

        func Increment() {
            count.Set(count.Get() + 1)
        }

        func Body() {
            return Gui.VStack([
                Gui.Text("点击次数 " + count.Get().ToStr()).FontSize(24),
                Gui.HStack([
                    Gui.Button("加一", Increment),
                    Gui.Button("清零", () -> { count.Set(0) })
                ]).Spacing(8)
            ]).Spacing(16).Padding(24)
        }

        Gui.Run("Counter", Body)
        """;

    [Fact]
    public void CounterScript_RunsBodyHandlesClicksAndCloses()
    {
        var desktop = new FakeDesktop();
        ButtonGuiView? addButton = null;
        desktop.OnStarted = d =>
        {
            Assert.Equal("Counter", d.Title);
            Assert.Equal("点击次数 0", FirstText(d.Root));
            addButton = FindButton(d.Root, "加一");

            d.ClickButton("加一");
            Assert.Equal("点击次数 1", FirstText(d.Root));
            d.ClickButton("加一");
            Assert.Equal("点击次数 2", FirstText(d.Root));
            d.ClickButton("清零");
            Assert.Equal("点击次数 0", FirstText(d.Root));
        };

        RunScript(CounterScript, desktop);

        Assert.NotNull(desktop.Session);
        Assert.True(desktop.Session!.IsClosed);
        Assert.Equal(1, desktop.Host.MountCount);
        Assert.Equal(3, desktop.Host.UpdateCount);
        Assert.Equal(4, desktop.Session.RenderCount);
        Assert.Equal(1, desktop.Host.CloseCount);
        Assert.NotNull(addButton);

        var rendersAfterClose = desktop.Session.RenderCount;
        desktop.Session.DispatchAction(addButton!.Action);
        Assert.Equal(rendersAfterClose, desktop.Session.RenderCount);
        Assert.Equal(3, desktop.Host.UpdateCount);
    }

    [Fact]
    public void TextFieldScript_SharesStringBindingWithPreviewAndSkipsEqualWrite()
    {
        var desktop = new FakeDesktop();
        desktop.OnStarted = d =>
        {
            var field = FindTextField(d.Root);
            Assert.Equal("姓名", field.Hint);
            Assert.Equal("name", field.KeyId);
            Assert.Equal("", field.Binding.Get());
            Assert.True(FindText(d.Root, "你好，"));
            Assert.Equal(1, d.Session!.RenderCount);

            field.Binding.Set("小明");
            Assert.Equal("小明", field.Binding.Get());
            Assert.Equal(2, d.Session.RenderCount);
            Assert.True(FindText(d.Root, "你好，小明"));
            Assert.Equal("name", FindTextField(d.Root).KeyId);

            field.Binding.Set("小明");
            Assert.Equal(2, d.Session.RenderCount);
        };

        const string script = """
            import "Gui"

            name <- Gui.State("")

            func Body() {
                return Gui.VStack([
                    Gui.TextField("姓名", name.Bind()).Key("name"),
                    Gui.Text("你好，" + name.Get())
                ]).Spacing(8)
            }

            Gui.Run("Form", Body)
            """;

        RunScript(script, desktop);

        Assert.Null(desktop.Session!.Error);
        Assert.Equal(1, desktop.Host.MountCount);
        Assert.Equal(1, desktop.Host.UpdateCount);
        Assert.Equal(1, desktop.Host.CloseCount);
    }

    [Fact]
    public void DuplicateSiblingKey_ReportsErrorBeforeUpdateAndCleansHost()
    {
        const string script = """
            import "Gui"

            func Body() {
                return Gui.VStack([
                    Gui.Text("a").Key("dup"),
                    Gui.Text("b").Key("dup")
                ])
            }

            Gui.Run("Broken", Body)
            """;

        var desktop = new FakeDesktop();
        var error = Assert.Throws<Old8Exception>(() => RunScript(script, desktop));

        Assert.Contains("Gui.Key", error.Message);
        Assert.Contains("dup", error.Message);
        Assert.Equal(0, desktop.Host.MountCount);
        Assert.Equal(1, desktop.Host.CloseCount);
        Assert.NotNull(desktop.Session);
        Assert.True(desktop.Session!.IsClosed);
    }

    [Fact]
    public void RenderTimeStateWrite_IsRejectedWithSourcePosition()
    {
        const string script = """
            import "Gui"

            s <- Gui.State(0)

            func Body() {
                s.Set(1)
                return Gui.Text("x")
            }

            Gui.Run("BadWrite", Body)
            """;

        var desktop = new FakeDesktop();
        var error = Assert.Throws<InvalidOperationError>(() => RunScript(script, desktop));

        Assert.Contains("Gui.Set", error.Message);
        Assert.Contains("渲染期间", error.Message);
        Assert.Equal(1, desktop.Host.CloseCount);
    }

    [Fact]
    public void CallbackError_StopsEventsPreservesMessageAndClosesHost()
    {
        const string script = """
            import "Gui"

            count <- Gui.State(0)

            func Explode() {
                throw "cb boom"
            }

            func Body() {
                return Gui.VStack([
                    Gui.Button("炸", Explode),
                    Gui.Text(count.Get().ToStr())
                ])
            }

            Gui.Run("Error", Body)
            """;

        var desktop = new FakeDesktop();
        ButtonGuiView? button = null;
        desktop.OnStarted = d =>
        {
            button = FindButton(d.Root, "炸");
            d.ClickButton("炸");
            Assert.Equal(1, d.Session!.RenderCount);
        };

        var error = Assert.Throws<Old8Lang.Runtime.IlSupport.LangThrownException>(() => RunScript(script, desktop));

        Assert.Contains("cb boom", error.Message);
        Assert.NotNull(desktop.Session);
        Assert.Same(error, desktop.Session!.Error);
        Assert.True(desktop.Session.IsClosed);
        Assert.Equal(1, desktop.Host.CloseCount);
        Assert.Equal(0, desktop.Host.UpdateCount);

        var rendersAfterError = desktop.Session.RenderCount;
        desktop.Session.DispatchAction(button!.Action);
        Assert.Equal(rendersAfterError, desktop.Session.RenderCount);
    }

    [Fact]
    public void MissingDesktopAdapter_ProducesClearMessage()
    {
        const string script = """
            import "Gui"
            func Body() { return Gui.Text("x") }
            Gui.Run("NoDesktop", Body)
            """;

        var host = CreateHost(null);
        var interpreter = host.CreateInterpreter();
        var error = Assert.Throws<Old8Exception>(() =>
        {
            var ast = interpreter.Build(script, "missing.old8");
            ast.Run(interpreter.Manager);
        });

        Assert.Contains("未注册 Gui 桌面适配器", error.Message);
    }

    [Fact]
    public void ArgumentErrors_IncludeFunctionArgumentAndSourcePosition()
    {
        const string script = """
            import "Gui"
            x <- Gui.Text(123)
            """;

        var host = CreateHost(null);
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(script, "bad_arg.old8");
        var error = Assert.ThrowsAny<Old8Exception>(() => ast.Run(interpreter.Manager));

        Assert.Contains("Gui.Text", error.Message);
        Assert.Contains("第 1 个参数", error.Message);
        Assert.Equal(2, error.Position.Line);
        Assert.True(error.Position.Column > 0);

        const string modifierScript = """
            import "Gui"
            x <- Gui.Text("a").Spacing(1)
            """;
        var interpreter2 = CreateHost(null).CreateInterpreter();
        var ast2 = interpreter2.Build(modifierScript, "bad_modifier.old8");
        var error2 = Assert.ThrowsAny<Old8Exception>(() => ast2.Run(interpreter2.Manager));

        Assert.Contains("Spacing", error2.Message);
        Assert.Contains("VStack", error2.Message);
        Assert.Equal(2, error2.Position.Line);
        Assert.True(error2.Position.Column > 0);
    }

    [Fact]
    public void AsyncBodyAndNonZeroParameterCallbacks_AreRejected()
    {
        const string script = """
            import "Gui"

            async func Later() {
            }

            Gui.Run("Async", Later)
            """;
        var asyncError = Assert.Throws<Old8Exception>(() => RunScript(script, new FakeDesktop()));
        Assert.Contains("Gui.Run", asyncError.Message);
        Assert.Contains("第 2 个参数", asyncError.Message);
        Assert.Contains("异步", asyncError.Message);

        const string paramScript = """
            import "Gui"

            func WithParam(x) {
            }

            func Body() {
                return Gui.Text("ok")
            }

            Gui.Run("BadBody", WithParam)
            """;
        var paramError = Assert.Throws<Old8Exception>(() => RunScript(paramScript, new FakeDesktop()));
        Assert.Contains("Gui.Run", paramError.Message);
        Assert.Contains("第 2 个参数", paramError.Message);
        Assert.Contains("零参数", paramError.Message);
    }

    [Fact]
    public void InvalidChildrenAndBindings_ReportFunctionAndArgument()
    {
        const string script = """
            import "Gui"
            x <- Gui.VStack("not-array")
            """;
        var host = CreateHost(null);
        var interpreter = host.CreateInterpreter();
        var error = Assert.ThrowsAny<Old8Exception>(() =>
        {
            var ast = interpreter.Build(script, "bad_children.old8");
            ast.Run(interpreter.Manager);
        });
        Assert.Contains("Gui.VStack", error.Message);
        Assert.Contains("第 1 个参数", error.Message);

        const string bindingScript = """
            import "Gui"
            s <- Gui.State(1)
            x <- Gui.TextField("hint", s.Bind())
            """;
        var interpreter2 = CreateHost(null).CreateInterpreter();
        var error2 = Assert.ThrowsAny<Old8Exception>(() =>
        {
            var ast = interpreter2.Build(bindingScript, "bad_binding.old8");
            ast.Run(interpreter2.Manager);
        });
        Assert.Contains("Gui.TextField", error2.Message);
        Assert.Contains("字符串", error2.Message);
    }

    [Theory]
    [InlineData("interpreter")]
    [InlineData("il")]
    [InlineData("vm")]
    public void AllThreeModes_IsolateHosts_DeferDesktopCheckToRun_AndBatchStateWrites(string mode)
    {
        // 1. 无桌面适配器：纯视图构建与状态读写不报错，仅在 Gui.Run 报缺适配器
        const string headlessOnly = """
            import "Gui"
            s <- Gui.State(0)
            s.Set(1)
            t <- Gui.Text("ok " + s.Get().ToStr()).FontSize(18)
            b <- Gui.Button("b", () -> { s.Set(2) })
            v <- Gui.VStack([t, b]).Spacing(4).Padding(8)
            """;
        RunScriptInMode(headlessOnly, desktop: null, mode);

        const string runWithoutDesktop = """
            import "Gui"
            func Body() { return Gui.Text("x") }
            Gui.Run("NoDesktop", Body)
            """;
        var missingErr = Assert.Throws<Old8Exception>(() => RunScriptInMode(runWithoutDesktop, desktop: null, mode));
        Assert.Contains("未注册 Gui 桌面适配器", missingErr.Message);

        // 2. 双宿主 A/B 互不串用，且单次动作多次写入只刷新一次、同值写入不刷新
        const string batchScript = """
            import "Gui"
            a <- Gui.State(0)
            b <- Gui.State("x")

            func MultiWrite() {
                a.Set(1)
                a.Set(2)
                b.Set("y")
            }

            func SameWrite() {
                a.Set(a.Get())
            }

            func Body() {
                return Gui.VStack([
                    Gui.Text(a.Get().ToStr() + ":" + b.Get()),
                    Gui.Button("multi", MultiWrite),
                    Gui.Button("same", SameWrite)
                ])
            }

            Gui.Run("Batch", Body)
            """;

        var desktopA = new FakeDesktop();
        var desktopB = new FakeDesktop();
        desktopA.OnStarted = d =>
        {
            Assert.Equal("0:x", FirstText(d.Root));
            Assert.Equal(1, d.Session!.RenderCount);

            d.ClickButton("multi");
            Assert.Equal("2:y", FirstText(d.Root));
            Assert.Equal(2, d.Session.RenderCount);

            d.ClickButton("same");
            Assert.Equal(2, d.Session.RenderCount);
        };

        RunScriptInMode(batchScript, desktopA, mode);
        Assert.Equal(1, desktopA.Host.MountCount);
        Assert.Equal(1, desktopA.Host.UpdateCount);
        Assert.Equal(0, desktopB.Host.MountCount);

        RunScriptInMode(batchScript, desktopB, mode);
        Assert.Equal(1, desktopA.Host.MountCount);
        Assert.Equal(1, desktopB.Host.MountCount);

        // 3. Body 返回非 GuiView 时报明确错误并关窗
        const string badBodyScript = """
            import "Gui"
            func Body() { return 42 }
            Gui.Run("BadBody", Body)
            """;
        var badBodyDesktop = new FakeDesktop();
        var badBodyErr = Assert.Throws<Old8Exception>(() => RunScriptInMode(badBodyScript, badBodyDesktop, mode));
        Assert.Contains("Gui.Run", badBodyErr.Message);
        Assert.Contains("Gui 视图", badBodyErr.Message);
        Assert.Equal(1, badBodyDesktop.Host.CloseCount);
    }

    private static void RunScriptInMode(string script, FakeDesktop? desktop, string mode)
    {
        var host = CreateHost(desktop);
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(script, $"gui_{mode}.old8");
        switch (mode)
        {
            case "interpreter":
                ast.Run(interpreter.Manager);
                break;
            case "il":
            {
                var compiled = Compiler.Compiler.Compile(ast, $"gui_{mode}.old8", interpreter);
                compiled();
                break;
            }
            case "vm":
            {
                var compiler = host.CreateBytecodeCompiler();
                compiler.Interpreter = interpreter;
                var bytecode = compiler.Compile(ast);
                var vm = host.CreateVirtualMachine(bytecode);
                vm.Execute();
                break;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
        }
    }

    private static void RunScript(string script, FakeDesktop desktop)
    {
        var host = CreateHost(desktop);
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(script, "gui_script.old8");
        ast.Run(interpreter.Manager);
    }

    private static Old8Host CreateHost(IGuiDesktop? desktop)
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        if (desktop is not null)
        {
            builder.UseGuiDesktop(desktop);
        }

        return builder.Build();
    }

    private static string FirstText(GuiView view) =>
        FindFirstText(view) ?? throw new InvalidOperationException("未找到文本视图");

    private static string? FindFirstText(GuiView view) => view switch
    {
        TextGuiView text => text.Text,
        PaddingGuiView padding => FindFirstText(padding.Child),
        StackGuiView stack => stack.Children.Select(FindFirstText).FirstOrDefault(text => text is not null),
        _ => null
    };

    private static bool FindText(GuiView view, string expected) => view switch
    {
        TextGuiView text => text.Text == expected,
        PaddingGuiView padding => FindText(padding.Child, expected),
        StackGuiView stack => stack.Children.Any(child => FindText(child, expected)),
        _ => false
    };

    private static ButtonGuiView FindButton(GuiView view, string label) => view switch
    {
        ButtonGuiView button when button.Label == label => button,
        PaddingGuiView padding => FindButton(padding.Child, label),
        StackGuiView stack => stack.Children.Select(child => FindButtonOrNull(child, label)).FirstOrDefault(button => button is not null)
            ?? throw new InvalidOperationException($"未找到按钮 {label}"),
        _ => throw new InvalidOperationException($"未找到按钮 {label}")
    };

    private static ButtonGuiView? FindButtonOrNull(GuiView view, string label) => view switch
    {
        ButtonGuiView button when button.Label == label => button,
        PaddingGuiView padding => FindButtonOrNull(padding.Child, label),
        StackGuiView stack => stack.Children.Select(child => FindButtonOrNull(child, label)).FirstOrDefault(button => button is not null),
        _ => null
    };

    private static TextFieldGuiView FindTextField(GuiView view) => view switch
    {
        TextFieldGuiView field => field,
        PaddingGuiView padding => FindTextField(padding.Child),
        StackGuiView stack => stack.Children.Select(child => FindTextFieldOrNull(child)).FirstOrDefault(field => field is not null)
            ?? throw new InvalidOperationException("未找到输入框"),
        _ => throw new InvalidOperationException("未找到输入框")
    };

    private static TextFieldGuiView? FindTextFieldOrNull(GuiView view) => view switch
    {
        TextFieldGuiView field => field,
        PaddingGuiView padding => FindTextFieldOrNull(padding.Child),
        StackGuiView stack => stack.Children.Select(FindTextFieldOrNull).FirstOrDefault(field => field is not null),
        _ => null
    };

    private sealed class FakeDesktop : IGuiDesktop
    {
        public RecordingHost Host { get; } = new();
        public string? Title { get; private set; }
        public GuiSession? Session { get; private set; }
        public Action<FakeDesktop>? OnStarted { get; set; }
        public GuiView Root => Host.LastView;

        public void Run(string title, GuiSession session)
        {
            Title = title;
            Session = session;
            session.AttachHost(Host);
            session.Start();
            if (session.Error is not null)
            {
                return;
            }

            OnStarted?.Invoke(this);
            session.Close();
        }

        public void OpenWindow(string title, GuiSession session) => throw new NotSupportedException();

        public void Post(Action action) => throw new NotSupportedException();

        public void ClickButton(string label)
        {
            var button = FindButton(Root, label);
            Session!.DispatchAction(button.Action);
        }
    }

    private sealed class RecordingHost : IGuiRenderHost
    {
        public int MountCount { get; private set; }
        public int UpdateCount { get; private set; }
        public int CloseCount { get; private set; }
        public GuiView LastView { get; private set; } = null!;

        public void Mount(GuiView view)
        {
            MountCount++;
            LastView = view;
        }

        public void Update(GuiView view)
        {
            UpdateCount++;
            LastView = view;
        }

        public void Close() => CloseCount++;
    }
}
