using System.Text.RegularExpressions;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.VM;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;
using Old8Lang.Testing.Coverage;
using Old8Lang.Tests.Backends.VirtualMachine.Optimization;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.Infrastructure;

/// <summary>
/// IL 与虚拟机的覆盖计数：不开启时生成的代码不变，开启时次数准确，包括热点函数和并行的异步函数
/// </summary>
public partial class CompiledCoverageTests
{
    private const string Script = """
        func Hot(n:int):int {
            total <- 0
            for i in [1~n] {
                total <- total + i
            }
            return total
        }
        async func Load(seed:int):int {
            sum <- 0
            for i in [1~50] {
                sum <- sum + Hot(seed)
                await Task.Delay(0)
            }
            return sum
        }
        for warm in [1~300] {
            Hot(3)
        }
        tasks <- {}
        for seed in [1~6] {
            tasks.Add(Load(seed))
        }
        for task in tasks {
            done <- task.Result
        }
        add <- (a:int):int -> a + 1
        add(1)
        """;

    [Fact]
    public void GeneratedCSharp_DiffersOnlyByCounters()
    {
        var (_, plain) = Generate(null);
        var (collector, instrumented) = Generate(new CoverageCollector("/coverage"));

        Assert.DoesNotContain("IlCoverage", plain);
        Assert.NotEmpty(Counter().Matches(instrumented));
        Assert.Single(collector!.GetFiles());

        // 开启时简单 lambda 不走直接发射，因此用没有 lambda 的脚本比较其余代码。
        Assert.Equal(plain, Counter().Replace(instrumented, ""));

        static (CoverageCollector?, string) Generate(CoverageCollector? collector)
        {
            using var scope = collector?.Activate();
            var interpreter = CreateHost().CreateInterpreter();
            var source = Script[..Script.IndexOf("add <-", StringComparison.Ordinal)];
            return (collector, RoslynIlCompiler.GenerateSource(interpreter.Build(source, "/coverage/main.old8"), "/coverage/main.old8", interpreter));
        }
    }

    [Fact]
    public void Bytecode_ContainsCounters_OnlyWhileCollecting()
    {
        Assert.Equal(0, CountHits(null));
        Assert.True(CountHits(new CoverageCollector("/coverage")) > 10);

        static int CountHits(CoverageCollector? collector)
        {
            using var scope = collector?.Activate();
            var host = CreateHost();
            var file = host.CreateBytecodeCompiler().Compile(host.CreateInterpreter().Build(Script, "/coverage/main.old8"), "/coverage/main.old8");
            return file.Functions.Sum(function => function.Instructions.Count(item => item.OpCode == OpCode.CoverageHit));
        }
    }

    [Theory]
    [InlineData("il")]
    [InlineData("vm")]
    public void Counts_AreExact_ForHotAndParallelFunctions(string mode)
    {
        var collector = new CoverageCollector("/coverage");
        using (collector.Activate())
        {
            Run(mode);
        }

        Assert.Null(CoverageCollector.Current);
        var file = Assert.Single(collector.GetFiles());
        Assert.Equal("main.old8", file.Path);
        var hits = file.Lines.ToDictionary(line => line.Number, line => line.Hits);

        // Hot 共调用 300 + 6 * 50 次；循环体执行 300 * 3 + (1 + 2 + … + 6) * 50 次
        Assert.Equal((600, 1950, 600), (hits[2], hits[4], hits[6]));
        Assert.Equal((6, 300, 300, 6), (hits[9], hits[11], hits[12], hits[14]));
        Assert.Equal((300, 1, 6, 6), (hits[17], hits[19], hits[21], hits[24]));
        Assert.DoesNotContain(1, hits.Keys);
        Assert.DoesNotContain(8, hits.Keys);
    }

    /// <summary>主机编译器的强类型语句降级与普通降级应记录完全相同的行与次数</summary>
    [Fact]
    public void IlTypedLowering_RecordsSameCoverageAsDynamic()
    {
        var typed = RunIlWithCoverage(typedLowering: true);
        var dynamic = RunIlWithCoverage(typedLowering: false);

        Assert.Equal(Describe(dynamic), Describe(typed));
        Assert.True(typed.Count > 10);
        Assert.Contains(typed, line => line.Value > 1);

        static string Describe(IReadOnlyDictionary<int, int> hits) =>
            string.Join("\n", hits.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}={pair.Value}"));
    }

    private static Dictionary<int, int> RunIlWithCoverage(bool typedLowering)
    {
        var collector = new CoverageCollector("/coverage");
        using (collector.Activate())
        {
            var host = CreateHost();
            var interpreter = host.CreateInterpreter();
            var ast = interpreter.Build(TypedLoweringScript, "/coverage/main.old8");
            Old8Lang.Compiler.Compiler.Compile(ast, "/coverage/main.old8", interpreter,
                new Old8Lang.Compiler.CompilationOptions(UseCache: false, UseDiskCache: false,
                    EnableTypedLowering: typedLowering))();
        }

        Assert.Null(CoverageCollector.Current);
        var file = Assert.Single(collector.GetFiles());
        Assert.Equal("main.old8", file.Path);
        return file.Lines.ToDictionary(line => line.Number, line => line.Hits);
    }

    /// <summary>分层编译与循环替换遇到 CoverageHit 时放弃编译，计数仍由字节码准确记录</summary>
    [Fact]
    public void VmJit_RejectsCoverageHit_WithoutLosingCounts()
    {
        var collector = new CoverageCollector("/coverage");
        VmJitSnapshot snapshot;
        using (collector.Activate())
        {
            var host = CreateHost();
            var interpreter = host.CreateInterpreter();
            var ast = interpreter.Build(VmJitScript, "/coverage/main.old8");
            var bytecode = host.CreateBytecodeCompiler().Compile(ast, "/coverage/main.old8");
            var vm = VM.Create(bytecode, VmJitPolicy.Adaptive with
            {
                EntryThreshold = int.MaxValue,
                BackEdgeThreshold = 1,
                ReplaceLoops = true
            });
            vm.Output = TextWriter.Null;
            vm.Execute();
            snapshot = vm.GetJitSnapshot();
        }

        Assert.Null(CoverageCollector.Current);
        Assert.Equal(0, snapshot.CompileSuccesses);
        Assert.Equal(0, snapshot.DelegateExecutions);
        Assert.Equal(0, snapshot.LoopEntries);
        Assert.True(snapshot.CompileAttempts > 0);
        var spin = Assert.IsType<FunctionTierSnapshot>(snapshot.Find("Spin"));
        Assert.Equal(FunctionTier.Rejected, spin.Tier);
        Assert.Equal(VmJitRejection.UnsupportedFunction, spin.Rejection);

        var file = Assert.Single(collector.GetFiles());
        var hits = file.Lines.ToDictionary(line => line.Number, line => line.Hits);
        Assert.Equal((15, 3, 15, 3, 3), (hits[1], hits[3], hits[5], hits[7], hits[11]));
    }

    /// <summary>调用方可以编译，但含 CoverageHit 的被调方不能被内联，仍按字节码进入并计数</summary>
    [Fact]
    public void VmJit_DoesNotInlineCalleeContainingCoverageHit()
    {
        var file = VmTieringHarness.Compile("""
            func Leaf(x:int):int { return x + 1 }
            func Run(n:int):int { return Leaf(n) + Leaf(n) }
            result <- Run(5)
            """);
        file.Function("Leaf").Instructions.Insert(0, new Instruction(OpCode.CoverageHit, new CoverageLine(1)));
        var vm = VmTieringHarness.Start(file, VmTieringHarness.Adaptive(1));
        Assert.Equal(12, vm.Call(file, "Run", 5));
        Assert.Equal(12, vm.Call(file, "Run", 5));

        var snapshot = vm.GetJitSnapshot();
        Assert.Equal(FunctionTier.Tier1, snapshot.Find("Run")!.Tier);
        var leaf = snapshot.Find("Leaf")!;
        Assert.Equal(FunctionTier.Rejected, leaf.Tier);
        Assert.Equal(VmJitRejection.UnsupportedFunction, leaf.Rejection);
        Assert.Equal(6, leaf.Entries);
    }

    private const string VmJitScript = """
        func Leaf(x:int):int { return x + 1 }
        func Spin(n:int):int {
            total:int <- 0
            for i in [1~n] {
                total <- total + Leaf(i)
            }
            return total
        }
        acc <- 0
        for round in [1~3] {
            acc <- acc + Spin(5)
        }
        """;

    private const string TypedLoweringScript = """
        func Twice(x:int):int {
            return x * 2
        }
        class Box {
            public Value:int <- 0
            public Doubled:int { get { return Value * 2 } }
            public func init(v:int) {
                this.Value <- v
            }
            public func Read():int {
                return Value
            }
        }
        func Sum(n:int):int {
            box <- Box(n)
            total:int <- 0
            for i in [1~n] {
                if i % 2 == 0 {
                    total <- total + Twice(i)
                } else {
                    total <- total + box.Read() + box.Doubled
                }
            }
            return total
        }
        f <- (a:int):int -> a + 1
        acc:int <- 0
        i:int <- 0
        while i < 4 {
            i <- i + 1
            acc <- acc + f(Sum(i))
        }
        result <- acc
        """;

    private static void Run(string mode)
    {
        var host = CreateHost();
        var interpreter = host.CreateInterpreter();
        var ast = interpreter.Build(Script, "/coverage/main.old8");
        if (mode == "il")
        {
            Old8Lang.Compiler.Compiler.Compile(ast, "/coverage/main.old8", interpreter)();
        }
        else
        {
            host.CreateVirtualMachine(host.CreateBytecodeCompiler().Compile(ast, "/coverage/main.old8")).Execute();
        }
    }

    private static Old8Host CreateHost()
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        return builder.Build();
    }

    [GeneratedRegex(@"^\s*global::Old8Lang\.Runtime\.IlSupport\.IlCoverage\.Hit\(\d+\);\n", RegexOptions.Multiline)]
    private static partial Regex Counter();
}
