using Old8Lang.Compiler;
using Old8Lang.Error;
using Old8Lang.GuiLib;
using Old8Lang.Hosting;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Modules.Abstractions;
using Old8Lang.Modules.Official;
using Old8Lang.Runtime;

namespace Old8Lang.Tests.Backends.Compiler;

[Collection("Sequential")]
public class GuiIlBackendTests
{
    private static Old8Host CreatePermissiveIlHost(IGuiDesktop? desktop)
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

    private static void RunIl(string script, IGuiDesktop? desktop, string path = "gui_il.old8")
    {
        var prevVerify = Old8Lang.Compiler.Compiler.IlVerificationEnabled;
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;
        try
        {
            var host = CreatePermissiveIlHost(desktop);
            var interpreter = host.CreateInterpreter();
            var ast = interpreter.Build(script, path);
            var compiled = Old8Lang.Compiler.Compiler.Compile(ast, path, interpreter);
            compiled();
        }
        finally
        {
            Old8Lang.Compiler.Compiler.IlVerificationEnabled = prevVerify;
        }
    }

    [Fact]
    public void CounterAndTextField_RunsWithIlVerificationAndRestoresContext()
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

        var host = CreatePermissiveIlHost(desktop);
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(script, "counter_il.old8");

        var prevVerify = Old8Lang.Compiler.Compiler.IlVerificationEnabled;
        Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;
        try
        {
            var compiled = Old8Lang.Compiler.Compiler.Compile(ast, "counter_il.old8", interpreter);
            compiled();
        }
        finally
        {
            Old8Lang.Compiler.Compiler.IlVerificationEnabled = prevVerify;
        }

        Assert.Null(NativeCallContext.Current);
        Assert.Equal("Counter", desktop.Title);
        Assert.Equal(5, frames.Count);
        Assert.Equal("点击次数 0|你好，", frames[0]);
        Assert.Equal("点击次数 1|你好，", frames[1]);
        Assert.Equal("点击次数 2|你好，", frames[2]);
        Assert.Equal("点击次数 2|你好，小明", frames[3]);
        Assert.Equal("点击次数 0|你好，小明", frames[4]);
        var afterRun = Assert.IsType<Old8Lang.AST.Expression.Value.StringLangValue>(
            interpreter.Manager.GetValue(new Old8Lang.AST.Expression.LangId("afterRun")));
        Assert.Equal("done:0:小明", afterRun.Value);
    }

    [Fact]
    public void AliasSelectiveBoundaryAndErrorContracts_MatchInterpreterInIl()
    {
        // 1. 别名 + 选择导入
        const string aliasScript = """
            import "Gui" as G
            import { Text, State } from "Gui"
            s <- State(1)
            text <- G.Text("hi").FontSize(12)
            button <- G.Button("加一", () -> { s.Set(s.Get() + 1) })
            fieldState <- G.State("小明")
            field <- G.TextField("姓名", fieldState.Bind()).Key("name")
            stack <- G.VStack([text, button, field]).Spacing(4).Padding(2)
            row <- G.HStack([stack]).Spacing(0)
            func Body() {
                return row
            }
            G.Run("Alias", Body)
            res <- "alias=" + text.Text + "|state=" + s.Get().ToStr()
            """;

        var aliasDesktop = new RecordingDesktop(d => d.Click("加一"));
        var aliasHost = CreatePermissiveIlHost(aliasDesktop);
        var aliasInterp = aliasHost.CreateInterpreter();
        Old8Lang.Compiler.Compiler.Compile(aliasInterp.Build(aliasScript, "alias.old8"), "alias.old8", aliasInterp)();
        var aliasRes = Assert.IsType<Old8Lang.AST.Expression.Value.StringLangValue>(
            aliasInterp.Manager.GetValue(new Old8Lang.AST.Expression.LangId("res")));
        Assert.Equal("alias=hi|state=2", aliasRes.Value);

        // 2. 11 项非法参数全部可 catch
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

        var invalidHost = CreatePermissiveIlHost(null);
        var invalidInterp = invalidHost.CreateInterpreter();
        Old8Lang.Compiler.Compiler.Compile(invalidInterp.Build(invalidArgs, "invalid.old8"), "invalid.old8", invalidInterp)();
        var nVal = Assert.IsType<Old8Lang.AST.Expression.Value.IntLangValue>(
            invalidInterp.Manager.GetValue(new Old8Lang.AST.Expression.LangId("n")));
        Assert.Equal(11, nVal.Value);

        // 3. 渲染期 s.Set(1) 错误码与行号
        const string renderWrite = """
            import "Gui"
            s <- Gui.State(0)
            func Body() {
                s.Set(1)
                return Gui.Text("x")
            }
            Gui.Run("BadWrite", Body)
            """;

        var exRender = Assert.ThrowsAny<Old8Exception>(() => RunIl(renderWrite, new RecordingDesktop(_ => { })));
        Assert.Equal("INVALID_OPERATION_ERROR", exRender.ErrorCode);
        Assert.Equal(4, exRender.Position.Line);

        // 4. 回调里 Gui.Text(123) 错误码与行号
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

        var exCb = Assert.ThrowsAny<Old8Exception>(() => RunIl(callbackBadArg, new RecordingDesktop(d => d.Click("炸"))));
        Assert.Equal("RUNTIME_ERROR", exCb.ErrorCode);
        Assert.Equal(4, exCb.Position.Line);
    }

    [Fact]
    public void CapturedClosureAndPreCreatedButton_WorkInIl()
    {
        const string script = """
            import "Gui"

            s <- Gui.State(10)

            func MakeIncrementer(step:int) {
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

        RunIl(script, desktop);

        Assert.Equal("v=15", afterClick);
        Assert.Null(NativeCallContext.Current);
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

        var asyncHost = CreatePermissiveIlHost(new RecordingDesktop(_ => { }));
        var asyncInterp = asyncHost.CreateInterpreter();
        var asyncAst = asyncInterp.Build(asyncScript, "async_il.old8");
        var asyncAction = Old8Lang.Compiler.Compiler.Compile(asyncAst, "async_il.old8", asyncInterp);
        var asyncError = Assert.ThrowsAny<Exception>(() => asyncAction());
        Assert.Contains("Gui.Button", asyncError.Message);
        Assert.Contains("异步", asyncError.Message);
        Assert.Null(NativeCallContext.Current);

        const string paramScript = """
            import "Gui"

            func WithParam(x:int) {
                return Gui.Text(x.ToStr())
            }

            Gui.Run("Param", WithParam)
            """;

        var paramError = Assert.ThrowsAny<Exception>(() => RunIl(paramScript, new RecordingDesktop(_ => { })));
        Assert.Contains("Gui.Run", paramError.Message);
        Assert.Contains("零参数", paramError.Message);
        Assert.Null(NativeCallContext.Current);
    }

    [Fact]
    public void CallbackExceptionAndRenderWrite_CloseSessionAndRethrowOriginalMessage()
    {
        const string callbackBoom = """
            import "Gui"

            func Explode() {
                throw "il cb boom"
            }

            func Body() {
                return Gui.Button("炸", Explode)
            }

            Gui.Run("Boom", Body)
            """;

        var desktop = new RecordingDesktop(d => d.Click("炸"));
        var ex = Assert.ThrowsAny<Exception>(() => RunIl(callbackBoom, desktop));
        Assert.Contains("il cb boom", ex.Message);
        Assert.True(desktop.Session!.IsClosed);
        Assert.Equal(1, desktop.CloseCount);
        Assert.Null(NativeCallContext.Current);

        const string renderWrite = """
            import "Gui"
            s <- Gui.State(0)
            func Body() {
                s.Set(1)
                return Gui.Text("x")
            }
            Gui.Run("BadWrite", Body)
            """;

        var desktop2 = new RecordingDesktop(_ => { });
        var ex2 = Assert.ThrowsAny<Exception>(() => RunIl(renderWrite, desktop2));
        Assert.Contains("Gui.Set", ex2.Message);
        Assert.Contains("渲染期间", ex2.Message);
        Assert.Equal(1, desktop2.CloseCount);
        Assert.Null(NativeCallContext.Current);
    }

    [Fact]
    public void TwoHosts_AreStrictlyIsolatedInIl()
    {
        const string script = """
            import "Gui"
            func Body() { return Gui.Text("ok") }
            Gui.Run("Win", Body)
            """;

        var desktopA = new RecordingDesktop(_ => { });
        var desktopB = new RecordingDesktop(_ => { });
        var hostA = CreatePermissiveIlHost(desktopA);
        var hostB = CreatePermissiveIlHost(desktopB);

        var interpA = hostA.CreateInterpreter();
        var compiledA = Old8Lang.Compiler.Compiler.Compile(interpA.Build(script, "a.old8"), "a.old8", interpA);

        var interpB = hostB.CreateInterpreter();
        var compiledB = Old8Lang.Compiler.Compiler.Compile(interpB.Build(script, "b.old8"), "b.old8", interpB);

        compiledA();
        Assert.Equal(1, desktopA.MountCount);
        Assert.Equal(0, desktopB.MountCount);

        compiledB();
        Assert.Equal(1, desktopA.MountCount);
        Assert.Equal(1, desktopB.MountCount);
        Assert.Null(NativeCallContext.Current);
    }

    [Fact]
    public void TemplateCounterCrossFileImport_RunsInIl()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8_gui_il_tpl_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var counterPath = Path.Combine(tempDir, "counter.old8");
            var mainPath = Path.Combine(tempDir, "main.old8");
            File.WriteAllText(counterPath, """
                func NextCount(value) {
                    return value + 1
                }
                """);
            File.WriteAllText(mainPath, """
                import "Gui"
                import "./counter.old8"

                count <- Gui.State(0)

                func Increment() {
                    count.Set(NextCount(count.Get()))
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
                """);

            string? finalText = null;
            var desktop = new RecordingDesktop(d =>
            {
                Assert.Equal("点击次数 0", d.Texts()[0]);
                d.Click("加一");
                d.Click("加一");
                finalText = d.Texts()[0];
            });

            RunIl(File.ReadAllText(mainPath), desktop, mainPath);
            Assert.Equal("点击次数 2", finalText);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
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
