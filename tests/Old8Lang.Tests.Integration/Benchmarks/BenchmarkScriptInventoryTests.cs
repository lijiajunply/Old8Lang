using System.Reflection;
using BenchmarkDotNet.Attributes;
using Old8Lang.Benchmarks.Benchmarks.Parser;
using Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Integration.Benchmarks;

/// <summary>
/// 基准脚本解析门禁：从 Old8Lang.Benchmarks 的真实消费点追到全部脚本并只做解析。
/// 追不到来源、登记过期或出现孤立脚本都判失败，不执行任何脚本与基准。
/// </summary>
public class BenchmarkScriptInventoryTests(ITestOutputHelper output)
{
    /// <summary>只用于核对原规模清单，所有输入均在默认档解析。</summary>
    private const int LargeScriptLines = 20_000;

    private const string MemoryFile = "Old8Lang.Benchmarks/Benchmarks/Parser/ParserMemoryUsageBenchmark.cs::ParserMemoryUsageBenchmark.";
    private const string LargeDataFile = "Old8Lang.Benchmarks/Benchmarks/Parser/ParserLargeDataPerformanceBenchmark.cs::ParserLargeDataPerformanceBenchmark.";

    private static readonly string[] ExpectedTestData =
    [
        "closures_150.old8", "import_main.old8", "import_module.old8", "inheritance_160.old8", "large_script_5000.old8",
        "many_funcs_200.old8", "medium_project_3000.old8", "small_script_500.old8", "vm_large_10000.old8"
    ];

    /// <summary>原有大输入必须逐一存在；规模核对不能代替解析。</summary>
    private static readonly string[] DeferredScripts =
    [
        "Old8Lang.Benchmarks/Benchmarks/VM/Suites/VMNightlyPerformanceBenchmarks.cs::VMNightlyPerformanceBenchmarks.GenerateModuleStyleLargeFileCode()",
        "Old8Lang.Benchmarks/Tools/TestDataGenerator.cs::TestDataGenerator.BuildVmLargeScript(100000, 20260302)",
        "Old8Lang.Benchmarks/Tools/TestDataGenerator.cs::TestDataGenerator.BuildVmLargeScript(50000, 20260301)"
    ];

    private static readonly Lazy<BenchmarkScriptInventory> Repository = new(LoadRepository);

    [Theory]
    [InlineData(0, 6)]
    [InlineData(5, 6)]
    [InlineData(6, 6)]
    [InlineData(30, 30)]
    [InlineData(50, 50)]
    [InlineData(500, 500)]
    [InlineData(3000, 3000)]
    [InlineData(5000, 5000)]
    public void TestDataGenerator_ReportsLegacyLineCount(int requested, int legacyCurrentLine)
    {
        var body = Old8Lang.Benchmarks.Tools.TestDataGenerator.BuildTestScript(requested, "2026-01-01 00:00:00");
        Assert.Equal(legacyCurrentLine, body.Count(static c => c == '\n'));
    }

    [Fact]
    public void EveryRealScriptSource_IsTraced()
    {
        var inventory = Repository.Value;

        output.WriteLine($"消费点 {inventory.SinkCount}，来源 {inventory.Origins.Count}，" +
                         $"去重脚本 {inventory.Origins.Select(static item => BenchmarkScriptParser.Hash(item.Text)).Distinct().Count()}");
        AssertNone(inventory.Problems);
        Assert.True(inventory.SinkCount > 0 && inventory.Origins.Count > 0, "扫描没有找到任何消费点或来源。");
    }

    [Fact]
    public void EveryOriginalScript_Parses()
    {
        var inventory = Repository.Value;
        AssertNone(inventory.Problems);

        AssertNone(BenchmarkScriptParser.FindFailures(
            inventory.Origins, ScriptRegistry.Repository));
    }

    [Fact]
    public void VmLargeScript_WriteAndReadProvenance_AreBothTracked()
    {
        var inventory = Repository.Value;
        AssertNone(inventory.Problems);

        var script50k = Assert.Single(inventory.Origins, static item =>
            item.Id.StartsWith("Old8Lang.Benchmarks/Tools/TestDataGenerator.cs::TestDataGenerator.BuildVmLargeScript(50000, 20260301)@", StringComparison.Ordinal));
        var script100k = Assert.Single(inventory.Origins, static item =>
            item.Id.StartsWith("Old8Lang.Benchmarks/Tools/TestDataGenerator.cs::TestDataGenerator.BuildVmLargeScript(100000, 20260302)@", StringComparison.Ordinal));
        var fixed10k = Assert.Single(inventory.Origins, static item => item.Id == "TestData/vm_large_10000.old8");

        Assert.Contains("Old8Lang.Benchmarks/Tools/TestDataGenerator.cs:271", script50k.Consumers);
        Assert.Contains("Old8Lang.Benchmarks/Benchmarks/VM/Base/VMBenchmarkBase.cs:50", script50k.Consumers);
        Assert.Contains("Old8Lang.Benchmarks/Tools/TestDataGenerator.cs:271", script100k.Consumers);
        Assert.Contains("Old8Lang.Benchmarks/Benchmarks/VM/Base/VMBenchmarkBase.cs:50", script100k.Consumers);
        Assert.Contains("Old8Lang.Benchmarks/Benchmarks/VM/Base/VMBenchmarkBase.cs:50", fixed10k.Consumers);
    }

    [Fact]
    public void LargeScripts_AreExactlyTheRegisteredOnes()
    {
        var large = Repository.Value.Origins.Where(static item => item.LineCount > LargeScriptLines).Select(static item => item.Id.Split('@')[0]);

        Assert.Equal(DeferredScripts, large);
    }

    /// <summary>按真实行数与 seed 解析 50k/100k/60k 脚本；默认档完整解析，不放宽超时。</summary>
    [Fact]
    public void LargeScripts_ParseAtRealScale()
    {
        var large = Repository.Value.Origins.Where(static item => item.LineCount > LargeScriptLines).ToList();

        Assert.Equal(DeferredScripts.Length, large.Count);
        AssertNone(BenchmarkScriptParser.FindFailures(large, ScriptRegistry.Repository));
    }

    [Fact]
    public void ExternalCorpora_StillPointToExistingParserTests()
    {
        AssertNone(ExternalCorpusContracts.Validate(ResourceLocator.RepositoryRoot));
        foreach (var path in ScriptRegistry.Repository.ExternalCorpora.Values)
        {
            Assert.True(File.Exists(Path.Combine(ResourceLocator.RepositoryRoot, path)), $"外部语料的解析测试不存在：{path}");
        }
    }

    [Theory]
    [InlineData(MemoryFile + "Setup#GarbageCollectionCode", new[] { "i < 1000", "i < 50", "100", "3.14159", "temp_string_" })]
    [InlineData(MemoryFile + "Setup#MemoryLeakTestCode", new[] { "i < 3", "create_nested_structure(8)", "50", "traverse_recursive" })]
    [InlineData(MemoryFile + "Setup#FrequentAllocationCode", new[] { "i < 10000", "20", "i * i * i", "i * (i - 1)" })]
    [InlineData(MemoryFile + "MemoryPoolingEffect#poolingCode", new[] { "i < 1000", "max_size", "100", "test_with_pool()", "test_without_pool()" })]
    [InlineData(LargeDataFile + "Setup#ComplexAlgorithmsCode", new[] { "sieve_of_eratosthenes(1000)", "longest_common_subsequence(seq1, seq2)", "dijkstra_shortest_path(test_graph,", "999999" })]
    public void RewrittenScripts_KeepNameAndScale(string id, string[] markers)
    {
        var script = Assert.Single(Repository.Value.Origins, item => item.Id.StartsWith(id + "@", StringComparison.Ordinal));

        AssertNone([.. markers.Where(marker => !script.Text.Contains(marker, StringComparison.Ordinal))]);
    }

    [Theory]
    [InlineData(typeof(ParserMemoryUsageBenchmark),
        "Collection Types Memory|Deep Structure Memory|Frequent Allocation Memory|Garbage Collection Pressure|Large Object Memory|Memory Efficiency Optimization|Memory Pooling Effect|Object Creation Memory|Parse Memory - Large Script (5000 lines)|Parse Memory - Medium Project (3000 lines)|Parse Memory - Small Script (500 lines)|String Operations Memory|Tokenize Memory - Large Script (5000 lines)|Tokenize Memory - Medium Project (3000 lines)|Tokenize Memory - Small Script (500 lines)")]
    [InlineData(typeof(ParserLargeDataPerformanceBenchmark),
        "Collection Operations Intensive|Complex Algorithms Performance|Compute Intensive Operations|Deep Recursion Performance|Extreme Data Processing|Large Array Operations|Large Dictionary Operations|Large List Operations|Memory Allocation Performance|Memory Intensive Operations|String Processing Intensive")]
    public void RewrittenBenchmarks_KeepCases(Type benchmark, string expected)
    {
        var descriptions = benchmark.GetMethods()
            .Select(static item => item.GetCustomAttribute<BenchmarkAttribute>()?.Description)
            .OfType<string>()
            .Order(StringComparer.Ordinal);

        Assert.Equal(expected, string.Join('|', descriptions));
    }

    [Fact]
    public void Gate_ReportsInvalidConstantWithExactLocation()
    {
        var inventory = Scan($$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample
            {
                private const string Broken = @"a <- 1
            b <- )
            ";
                public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(Broken);
            }
            """);

        AssertNone(inventory.Problems);
        var failure = Assert.Single(BenchmarkScriptParser.FindFailures(inventory.Origins, new ScriptRegistry()));
        Assert.StartsWith("Sample.cs::Sample.Broken#Broken@Sample.cs:4:", failure, StringComparison.Ordinal);
        Assert.Contains(" (Sample.cs:5) 脚本 2:", failure, StringComparison.Ordinal);
        Assert.Contains("[b <- )] SyntaxError:", failure, StringComparison.Ordinal);
    }

    [Fact]
    public void Gate_TracesWrapperFieldAndLoopSources()
    {
        var inventory = Scan($$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample
            {
                private string _field = "";
                [BenchmarkDotNet.Attributes.GlobalSetup]
                public void Setup() => _field = "a <- 1";
                private static void Parse(string code) => new Old8Lang.Interpreter.LangInterpreter().Build(code);
                [BenchmarkDotNet.Attributes.Benchmark]
                public void Run()
                {
                    Parse(_field);
                    foreach (var item in new[] { "b <- 2", "c <- 3" }) Parse(item);
                }
            }
            """);

        AssertNone(inventory.Problems);
        Assert.Equal(["a <- 1", "b <- 2", "c <- 3"], inventory.Origins.Select(static item => item.Text).Order(StringComparer.Ordinal));
        Assert.Equal(3, inventory.Origins.Select(static item => item.Id).Distinct(StringComparer.Ordinal).Count());
        var sameLine = inventory.Origins.Where(static item => item.Text is "b <- 2" or "c <- 3").ToArray();
        Assert.Equal(sameLine[0].Site!.GetLocation().GetLineSpan().StartLinePosition.Line,
            sameLine[1].Site!.GetLocation().GetLineSpan().StartLinePosition.Line);
        Assert.NotEqual(sameLine[0].Site!.SpanStart, sameLine[1].Site!.SpanStart);
    }

    [Theory]
    [InlineData("""new Old8Lang.Interpreter.LangInterpreter().Build(System.Console.ReadLine()!);""", "未解析来源 Sample.cs:4")]
    [InlineData("""var code = ""; new Old8Lang.Interpreter.LangInterpreter().Build(code);""", "空脚本来源 Sample.cs:4")]
    [InlineData("""_ = "lost <- 1";""", "孤立脚本字面量 Sample.cs:4 Sample.Run")]
    [InlineData("""System.IO.File.WriteAllText(System.Console.ReadLine()!, "text");""", "未登记的写文件目标 Sample.cs:4 Sample.Run")]
    [InlineData("""new Old8Lang.Interpreter.LangInterpreter().Build(System.IO.File.ReadAllText("absent.old8"));""", "未解析来源 Sample.cs:4")]
    [InlineData("""Missing.Call();""", "基准源码无法建立语义模型")]
    public void Gate_FailsClosedOnCoverageGaps(string statement, string expected)
    {
        var inventory = Scan($$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample
            {
                public void Run() { {{statement}} }
            }
            """);

        Assert.StartsWith(expected, Assert.Single(inventory.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void Gate_RejectsGeneratorWithSideEffects()
    {
        var inventory = Scan($$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample
            {
                private static string Generate() { System.Console.WriteLine(); return "a <- " + System.Environment.TickCount; }
                public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(Generate());
            }
            """);

        Assert.Contains(inventory.Problems, static item => item.StartsWith("未解析来源 Sample.cs:5 Sample.Run", StringComparison.Ordinal));
    }

    [Fact]
    public void Gate_RejectsStaleRegistrations()
    {
        var registry = new ScriptRegistry
        {
            Samples = new Dictionary<string, GeneratorSample> { ["Gone.Build.n"] = new([1], "测试") },
            UnusedWrappers = new Dictionary<string, string> { ["Gone.Parse"] = "测试" },
            ExpectedSyntaxErrors = new Dictionary<string, SyntaxExpectation> { ["Gone.cs::"] = new("", 1, 1, "SYNTAX_ERROR", "fixture") }
        };

        var inventory = Scan("namespace Old8Lang.Benchmarks.Synthetic;", registry);

        Assert.Equal(
            ["过期登记 sample:Gone.Build.n: 扫描中未命中。", "过期登记 unused:Gone.Parse: 扫描中未命中。", "过期登记 Gone.cs::: 没有对应的非法脚本。"],
            inventory.Problems);
    }

    [Fact]
    public void Gate_RejectsMissingAndUnexpectedTestData()
    {
        var inventory = BenchmarkScriptInventory.Build(
            BenchmarkSourceModel.Create([("Sample.cs", "namespace Old8Lang.Benchmarks.Synthetic;")]),
            new ScriptRegistry(),
            Values(),
            new Dictionary<string, string> { ["extra.old8"] = "a <- 1" },
            ["wanted.old8"]);

        Assert.Equal(["缺少测试数据 TestData/wanted.old8。", "未登记的测试数据 TestData/extra.old8。"], inventory.Problems);
    }

    [Fact]
    public void Gate_RejectsExpectedFailureThatParses()
    {
        var registry = new ScriptRegistry();
        var inventory = Scan($$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample
            {
                public void Run() { var code = "a <- 1"; new Old8Lang.Interpreter.LangInterpreter().Build(code); }
            }
            """, registry);

        AssertNone(inventory.Problems);
        var origin = Assert.Single(inventory.Origins);
        registry = registry with
        {
            ExpectedSyntaxErrors = new Dictionary<string, SyntaxExpectation>
            {
                [origin.Id] = new(BenchmarkScriptParser.Hash(origin.Text), 1, 1, "SYNTAX_ERROR", "fixture")
            }
        };
        Assert.Equal(
            [$"{origin.Id}: 登记为非法脚本，但实际结果为 解析通过。"],
            BenchmarkScriptParser.FindFailures(inventory.Origins, registry));
    }

    private static BenchmarkScriptInventory Scan(string source, ScriptRegistry? registry = null) =>
        BenchmarkScriptInventory.Build(
            BenchmarkSourceModel.Create([("Sample.cs", source)]), registry ?? new ScriptRegistry(), Values());

    private static RuntimeScriptValues Values(string? testDataDirectory = null) =>
        new(typeof(ParserMemoryUsageBenchmark).Assembly, testDataDirectory);

    private static BenchmarkScriptInventory LoadRepository()
    {
        var root = ResourceLocator.RepositoryRoot;
        var directory = Path.Combine(root, "Old8Lang.Benchmarks", "TestData");
        var files = Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)
            .ToDictionary(path => Path.GetRelativePath(directory, path).Replace('\\', '/'), static path => File.ReadAllText(path), StringComparer.Ordinal);
        var contracts = ExternalCorpusContracts.Validate(root);
        if (contracts.Count > 0) return new BenchmarkScriptInventory([], contracts, 0);
        var model = BenchmarkSourceModel.LoadRepository(root);
        return BenchmarkScriptInventory.Build(
            model, ScriptRegistry.Repository, new RuntimeScriptValues(model.EmitSourceAssembly(), directory), files, ExpectedTestData);
    }

    /// <summary>一次列出全部条目，不截断数量。</summary>
    private static void AssertNone(IReadOnlyList<string> items) =>
        Assert.True(items.Count == 0, $"{items.Count} 项：{Environment.NewLine}{string.Join(Environment.NewLine, items)}");
}
