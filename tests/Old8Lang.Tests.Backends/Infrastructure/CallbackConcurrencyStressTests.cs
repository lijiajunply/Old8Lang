using Old8Lang.Bytecode;
using Old8Lang.GuiLib;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;

namespace Old8Lang.Tests.Backends.Infrastructure;

/// <summary>
/// 宿主反复同步回调脚本，同时脚本的异步函数在线程池并行执行。
/// 每次回调的结果都能独立算出，作用域、闭包、对象或求值栈串用时会立刻不一致。
/// </summary>
/// <remarks>
/// 异步回调与后台写状态依赖这一前提；改动虚拟机执行循环、JIT 或 IL 调用方式后应重新运行。
/// </remarks>
[Collection("Sequential")]
[Trait("Category", "Performance")]
public class CallbackConcurrencyStressTests
{
    private const string Script = """
        import "Gui"

        class Box {
            public V:int <- 0
            public func Add(n:int):int {
                this.V <- this.V + n
                return this.V
            }
        }

        factor <- 3
        tick <- Gui.State(0)
        summary <- Gui.State("")
        tasks <- {}

        func Fib(n:int):int {
            if n < 2 {
                return n
            }
            return Fib(n - 1) + Fib(n - 2)
        }

        func Risky(n:int):int {
            try {
                if n % 2 == 0 {
                    throw "even"
                }
                return 1
            } catch e {
                return 2
            }
        }

        func Work(seed:int):int {
            box <- Box()
            total <- 0
            add <- (n:int):int -> {
                total <- total + n
                return total
            }
            for i in [1, 2, 3, 4, 5] {
                box.Add(i * seed)
                add(i * factor + Risky(i))
            }
            items <- {"k": seed, "list": {seed, seed + 1}}
            return box.V * 1000 + total + items["list"][1] + Fib(7)
        }

        async func Load(seed:int):int {
            sum <- 0
            for round in [1~400] {
                sum <- sum + Work(seed)
                await Task.Delay(0)
            }
            return sum
        }

        func Start() {
            for seed in [1~8] {
                tasks.Add(Load(seed))
            }
        }

        func Probe() {
            running <- 0
            for task in tasks {
                if not task.IsCompleted {
                    running <- running + 1
                }
            }
            summary.Set("running=" + running.ToStr())
        }

        func Finish() {
            text <- ""
            for task in tasks {
                text <- text + task.Result.ToStr() + ";"
            }
            summary.Set(text)
        }

        func Body() {
            return Gui.VStack([
                Gui.Text(tick.Get().ToStr() + ":" + Work(2).ToStr()),
                Gui.Text(summary.Get()),
                Gui.Button("start", Start),
                Gui.Button("tick", () -> { tick.Set(tick.Get() + 1) }),
                Gui.Button("probe", Probe),
                Gui.Button("finish", Finish)
            ])
        }

        Gui.Run("stress", Body)
        """;

    [Theory]
    [InlineData("interpreter")]
    [InlineData("il")]
    [InlineData("vm")]
    public void SyncCallbacks_StayCorrect_WhileAsyncFunctionsRunInParallel(string mode)
    {
        for (var repeat = 0; repeat < 3; repeat++)
        {
            var desktop = new LoopingDesktop();
            Run(mode, desktop);

            // Work(seed) = 15 * seed * 1000 + (45 + 1+2+1+2+1) + (seed + 1) + Fib(7)
            static int Expected(int seed) => 15_000 * seed + 52 + seed + 1 + 13;
            Assert.Equal(LoopingDesktop.Ticks + 1, desktop.Frames.Count);
            Assert.All(desktop.Frames.Index(), frame => Assert.Equal($"{frame.Index}:{Expected(2)}", frame.Item));
            Assert.NotEqual("running=0", desktop.Probe);
            Assert.Equal(string.Concat(Enumerable.Range(1, 8).Select(seed => $"{400 * Expected(seed)};")), desktop.Summary);
        }
    }

    private static void Run(string mode, IGuiDesktop desktop)
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        builder.UseGuiDesktop(desktop);
        var host = builder.Build();
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(Script, "stress.old8");
        switch (mode)
        {
            case "interpreter":
                ast.Run(interpreter.Manager);
                break;
            case "il":
                Old8Lang.Compiler.Compiler.Compile(ast, "stress.old8", interpreter)();
                break;
            default:
                host.CreateVirtualMachine(host.CreateBytecodeCompiler().Compile(ast)).Execute();
                break;
        }
    }

    private sealed class LoopingDesktop : IGuiDesktop, IGuiRenderHost
    {
        public const int Ticks = 400;

        private GuiView? _view;

        public List<string> Frames { get; } = [];

        public string Summary { get; private set; } = "";

        /// <summary>同步回调进行到一半时仍在运行的异步函数数量，用来确认两者确实重叠</summary>
        public string Probe { get; private set; } = "";

        public void Run(string title, GuiSession session)
        {
            session.AttachHost(this);
            session.Start();
            Frames.Add(Text(0));
            Click(session, "start");
            for (var i = 0; i < Ticks; i++)
            {
                Click(session, "tick");
                Frames.Add(Text(0));
                if (i == Ticks / 4)
                {
                    Click(session, "probe");
                    Probe = Text(1);
                }
            }

            Click(session, "finish");
            Summary = Text(1);
            session.Close();
        }

        public void OpenWindow(string title, GuiSession session) => throw new NotSupportedException();

        public void Post(Action action) => throw new NotSupportedException();

        public void Mount(GuiView view) => _view = view;

        public void Update(GuiView view) => _view = view;

        public void Close()
        {
        }

        private string Text(int index) => _view!.ChildViews.OfType<TextGuiView>().ElementAt(index).Text;

        private void Click(GuiSession session, string label)
        {
            session.DispatchAction(_view!.ChildViews.OfType<ButtonGuiView>().Single(button => button.Label == label).Action);
            Assert.Null(session.Error);
        }
    }
}
