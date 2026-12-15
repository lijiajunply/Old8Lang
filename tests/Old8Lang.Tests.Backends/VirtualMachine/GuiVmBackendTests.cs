using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.GuiLib;
using Old8Lang.Hosting;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Modules.Abstractions;
using Old8Lang.Modules.Official;
using Old8Lang.Runtime;

namespace Old8Lang.Tests.Backends.VirtualMachine;

[Collection("Sequential")]
public class GuiVmBackendTests
{
    private static Old8Host CreatePermissiveVmHost(IGuiDesktop? desktop)
    {
        var builder = new Old8HostBuilder();
        builder.Register(new StandardLibraryModuleDescriptor("Gui", "Old8Lang.Modules.Official",
            [StandardLibraryTypeExport.StaticClass(typeof(Gui))], InterpreterOnly: false));
        if (desktop is not null)
        {
            builder.UseGuiDesktop(desktop);
        }

        return builder.Build();
    }

    private static Old8Lang.Bytecode.VM.VirtualMachine RunVm(string script, IGuiDesktop? desktop,
        string path = "gui_vm.old8", bool roundTrip = false)
    {
        var host = CreatePermissiveVmHost(desktop);
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(script, path);
        var compiler = host.CreateBytecodeCompiler();
        compiler.Interpreter = interpreter;
        var bytecode = compiler.Compile(ast);

        if (roundTrip)
        {
            var tempFile = Path.Combine(Path.GetTempPath(), $"old8_gui_vm_{Guid.NewGuid():N}.o8c");
            try
            {
                bytecode.SaveToFile(tempFile);
                bytecode = BytecodeFile.LoadFromFile(tempFile);
            }
            finally
            {
                if (File.Exists(tempFile))
                {
                    File.Delete(tempFile);
                }
            }
        }

        var baseDir = Path.GetDirectoryName(Path.GetFullPath(path));
        var vm = host.CreateVirtualMachine(bytecode, baseDir);
        vm.Execute();
        return vm;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CounterAndTextField_RunsDirectlyAndAfterBytecodeRoundTrip(bool roundTrip)
    {
        const string script = """
            import "Gui"

            count <- Gui.State(0)
            name <- Gui.State("")
            afterRun <- ""

            func Increment() {
                count.Set(count.Get() + 1)
            }

            func Body() {
                return Gui.VStack([
                    Gui.Text("点击次数 " + count.Get().ToStr()).FontSize(24),
                    Gui.TextField("姓名", name.Bind()).Key("name"),
                    Gui.Text("你好，" + name.Get()),
                    Gui.HStack([
                        Gui.Button("加一", Increment),
                        Gui.Button("清零", () -> { count.Set(0) })
                    ]).Spacing(8)
                ]).Spacing(16).Padding(24)
            }

            Gui.Run("Counter", Body)
            afterRun <- "done:" + count.Get().ToStr() + ":" + name.Get()
            """;

        var frames = new List<string>();
        var desktop = new RecordingDesktop(d =>
        {
            frames.Add(string.Join("|", d.Texts()));
            d.Click("加一");
            frames.Add(string.Join("|", d.Texts()));
            d.Click("加一");
            frames.Add(string.Join("|", d.Texts()));
            d.SetInput("小明", "name");
            frames.Add(string.Join("|", d.Texts()));
            d.Click("清零");
            frames.Add(string.Join("|", d.Texts()));
        });

        var vm = RunVm(script, desktop, roundTrip: roundTrip);

        Assert.Null(NativeCallContext.Current);
        Assert.Equal("Counter", desktop.Title);
        Assert.Equal(5, frames.Count);
        Assert.Equal("点击次数 0|你好，", frames[0]);
        Assert.Equal("点击次数 1|你好，", frames[1]);
        Assert.Equal("点击次数 2|你好，", frames[2]);
        Assert.Equal("点击次数 2|你好，小明", frames[3]);
        Assert.Equal("点击次数 0|你好，小明", frames[4]);
        Assert.Equal("done:0:小明", vm.GetGlobalVariable("afterRun"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CapturedClosureAndPreCreatedButton_WorkInVm(bool roundTrip)
    {
        const string script = """
            import "Gui"

            s <- Gui.State(10)

            func MakeIncrementer(step) {
                delta <- step
                return () -> {
                    s.Set(s.Get() + delta)
                }
            }

            preButton <- Gui.Button("加五", MakeIncrementer(5))

            func Body() {
                return Gui.VStack([
                    Gui.Text("v=" + s.Get().ToStr()),
                    preButton
                ])
            }

            Gui.Run("Closure", Body)
            """;

        string? afterClick = null;
        var desktop = new RecordingDesktop(d =>
        {
            Assert.Equal("v=10", d.Texts()[0]);
            d.Click("加五");
            afterClick = d.Texts()[0];
        });

        RunVm(script, desktop, roundTrip: roundTrip);

        Assert.Equal("v=15", afterClick);
        Assert.Null(NativeCallContext.Current);
    }

    [Fact]
    public void AliasSelectiveAndErrorContracts_MatchInterpreterInVm()
    {
        const string aliasScript = """
            import "Gui" as G
            import { Text, State, Button, Run } from "Gui"
            s <- State(1)
            text <- Text("hi").FontSize(12)
            button <- Button("加一", () -> { s.Set(s.Get() + 1) })
            fieldState <- G.State("小明")
            field <- G.TextField("姓名", fieldState.Bind()).Key("name")
            stack <- G.VStack([text, button, field]).Spacing(4).Padding(2)
            row <- G.HStack([stack]).Spacing(0)
            func Body() {
                return row
            }
            Run("Alias", Body)
            res <- "alias=" + text.Text + "|state=" + s.Get().ToStr()
            """;

        var vmAlias = RunVm(aliasScript, new RecordingDesktop(d => d.Click("加一")));
        Assert.Equal("alias=hi|state=2", vmAlias.GetGlobalVariable("res"));

        const string invalidArgs = """
            import "Gui"
            n <- 0
            try { Gui.Text(123) } catch (e) { n <- n + 1 }
            try { Gui.Button("x", 1) } catch (e) { n <- n + 1 }
            try { Gui.VStack("bad") } catch (e) { n <- n + 1 }
            try { Gui.HStack("bad") } catch (e) { n <- n + 1 }
            try { Gui.State(true).Set(1) } catch (e) { n <- n + 1 }
            try { Gui.TextField("h", 1) } catch (e) { n <- n + 1 }
            try { Gui.Run(1, () -> {}) } catch (e) { n <- n + 1 }
            try { Gui.Text("a").Spacing(1) } catch (e) { n <- n + 1 }
            try { Gui.VStack([]).FontSize(1) } catch (e) { n <- n + 1 }
            try { Gui.VStack([1]) } catch (e) { n <- n + 1 }
            try { Gui.State(1).Bind() } catch (e) { n <- n + 1 }
            """;

        var vmInvalid = RunVm(invalidArgs, null);
        Assert.Equal(11, vmInvalid.GetGlobalVariable("n"));

        const string renderWrite = """
            import "Gui"
            s <- Gui.State(0)
            func Body() {
                s.Set(1)
                return Gui.Text("x")
            }
            Gui.Run("BadWrite", Body)
            """;

        var exRender = Assert.ThrowsAny<Old8Exception>(() => RunVm(renderWrite, new RecordingDesktop(_ => { })));
        Assert.Equal("INVALID_OPERATION_ERROR", exRender.ErrorCode);
        Assert.Equal(4, exRender.Position.Line);

        const string callbackBadArg = """
            import "Gui"

            func Explode() {
                Gui.Text(123)
            }

            func Body() {
                return Gui.Button("炸", Explode)
            }

            Gui.Run("Error", Body)
            """;

        var exCb = Assert.ThrowsAny<Old8Exception>(() => RunVm(callbackBadArg, new RecordingDesktop(d => d.Click("炸"))));
        Assert.Equal("RUNTIME_ERROR", exCb.ErrorCode);
        Assert.Equal(4, exCb.Position.Line);
    }

    [Fact]
    public void AsyncAndParameterizedCallbacks_AreRejectedWithoutExecutingBody()
    {
        const string asyncScript = """
            import "Gui"

            ran <- 0
            async func Later() {
                ran <- 1
            }

            func Body() {
                return Gui.Button("异步", Later)
            }

            Gui.Run("Async", Body)
            """;

        var asyncEx = Assert.ThrowsAny<Exception>(() => RunVm(asyncScript, new RecordingDesktop(_ => { })));
        Assert.Contains("Gui.Button", asyncEx.Message);
        Assert.Contains("异步", asyncEx.Message);
        Assert.Null(NativeCallContext.Current);

        const string paramScript = """
            import "Gui"

            func WithParam(x) {
                return Gui.Text(x.ToStr())
            }

            Gui.Run("Param", WithParam)
            """;

        var paramEx = Assert.ThrowsAny<Exception>(() => RunVm(paramScript, new RecordingDesktop(_ => { })));
        Assert.Contains("Gui.Run", paramEx.Message);
        Assert.Contains("零参数", paramEx.Message);
        Assert.Null(NativeCallContext.Current);
    }

    [Fact]
    public void CallbackException_ClosesSessionBeforeOuterCatchAndPreservesStackSentinel()
    {
        const string script = """
            import "Gui"

            caught <- ""
            afterMath <- 0

            func Explode() {
                // 在表达式求值中途抛错，验证求值栈上的中间操作数被安全清理
                tmp <- (10 + 20) + (1 / 0)
                return tmp
            }

            func Body() {
                return Gui.Button("炸", Explode)
            }

            func Outer(a, b) {
                try {
                    Gui.Run("Boom", Body)
                } catch (e) {
                    caught <- "caught"
                }
                return a + b * 2
            }

            afterMath <- Outer(7, 11)
            """;

        var desktop = new RecordingDesktop(d =>
        {
            d.Click("炸");
            Assert.True(d.Session!.IsClosed);
        });

        var vm = RunVm(script, desktop);

        Assert.True(desktop.Session!.IsClosed);
        Assert.Equal(1, desktop.CloseCount);
        Assert.Equal("caught", vm.GetGlobalVariable("caught"));
        Assert.Equal(29, vm.GetGlobalVariable("afterMath"));
        Assert.Null(NativeCallContext.Current);
    }

    [Fact]
    public void BytecodeCompiledOnHostA_LoadedOnHostB_UsesOnlyHostBDesktop()
    {
        const string script = """
            import "Gui"
            count <- Gui.State(0)
            func Body() {
                return Gui.VStack([
                    Gui.Text("c=" + count.Get().ToStr()),
                    Gui.Button("inc", () -> { count.Set(count.Get() + 1) })
                ])
            }
            Gui.Run("CrossHost", Body)
            """;

        var desktopA = new RecordingDesktop(_ => { });
        var desktopB = new RecordingDesktop(d => d.Click("inc"));

        var hostA = CreatePermissiveVmHost(desktopA);
        var hostB = CreatePermissiveVmHost(desktopB);

        var interpA = hostA.CreateInterpreter();
        var compilerA = hostA.CreateBytecodeCompiler();
        compilerA.Interpreter = interpA;
        var bytecode = compilerA.Compile(interpA.Build(script, "cross_host.old8"));

        var tempFile = Path.Combine(Path.GetTempPath(), $"old8_gui_cross_{Guid.NewGuid():N}.o8c");
        try
        {
            bytecode.SaveToFile(tempFile);
            var loaded = BytecodeFile.LoadFromFile(tempFile);
            var vmB = hostB.CreateVirtualMachine(loaded);
            vmB.Execute();
        }
        finally
        {
            if (File.Exists(tempFile))
            {
                File.Delete(tempFile);
            }
        }

        Assert.Equal(0, desktopA.MountCount);
        Assert.Equal(1, desktopB.MountCount);
        Assert.Equal(1, desktopB.UpdateCount);
        Assert.Equal("c=1", desktopB.Texts()[0]);
        Assert.Null(NativeCallContext.Current);
    }

    private sealed class RecordingDesktop(Action<RecordingDesktop> onStarted) : IGuiDesktop, IGuiRenderHost
    {
        public string? Title { get; private set; }
        public GuiSession? Session { get; private set; }
        public GuiView? Root { get; private set; }
        public int MountCount { get; private set; }
        public int UpdateCount { get; private set; }
        public int CloseCount { get; private set; }

        public void Run(string title, GuiSession session)
        {
            Title = title;
            Session = session;
            session.AttachHost(this);
            session.Start();
            if (session.Error is null && !session.IsClosed)
            {
                onStarted(this);
            }

            session.Close();
        }

        public void Mount(GuiView view)
        {
            MountCount++;
            Root = view;
        }

        public void Update(GuiView view)
        {
            UpdateCount++;
            Root = view;
        }

        public void Close() => CloseCount++;

        public List<string> Texts()
        {
            var result = new List<string>();
            CollectTexts(Root, result);
            return result;
        }

        public void Click(string label)
        {
            var button = FindButton(Root, label) ?? throw new InvalidOperationException($"未找到按钮 {label}");
            Session!.DispatchAction(button.Action);
        }

        public void SetInput(string value, string key)
        {
            var field = FindField(Root, key) ?? throw new InvalidOperationException($"未找到输入框 {key}");
            field.Binding.Set(value);
        }

        private static void CollectTexts(GuiView? view, List<string> list)
        {
            switch (view)
            {
                case TextGuiView t: list.Add(t.Text); break;
                case StackGuiView s:
                    foreach (var c in s.Children) CollectTexts(c, list);
                    break;
                case PaddingGuiView p: CollectTexts(p.Child, list); break;
            }
        }

        private static ButtonGuiView? FindButton(GuiView? view, string label) => view switch
        {
            ButtonGuiView b when b.Label == label => b,
            StackGuiView s => s.Children.Select(c => FindButton(c, label)).FirstOrDefault(b => b is not null),
            PaddingGuiView p => FindButton(p.Child, label),
            _ => null
        };

        private static TextFieldGuiView? FindField(GuiView? view, string key) => view switch
        {
            TextFieldGuiView f when f.KeyId == key => f,
            StackGuiView s => s.Children.Select(c => FindField(c, key)).FirstOrDefault(f => f is not null),
            PaddingGuiView p => FindField(p.Child, key),
            _ => null
        };
    }
}
