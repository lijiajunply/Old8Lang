using System.Text.RegularExpressions;
using Old8Lang.Bytecode.Core;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;
using Old8Lang.Testing.Coverage;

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
