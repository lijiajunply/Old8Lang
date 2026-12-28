using Microsoft.CodeAnalysis;
using Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;

namespace Old8Lang.Tests.Integration.Benchmarks;

/// <summary>Independent source counterexamples; no product workloads or script execution.</summary>
public class BenchmarkScriptInventorySourceFixtureTests
{
    [Fact]
    public void CatalogReceivers_DoNotAcquireOtherCatalogSources()
    {
        const string source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public sealed record Scenario(string Name, string SourceCode);
            public static class Catalog
            {
                public static Scenario[] Left() => [new("Left", "left <- 1")];
                public static Scenario[] Right() => [new("Right", "right <- 2")];
            }
            public class Sample
            {
                public void RunLeft() { foreach (var scenario in Catalog.Left()) new Old8Lang.Interpreter.LangInterpreter().Build(scenario.SourceCode); }
                public void RunRight() { foreach (var scenario in Catalog.Right()) new Old8Lang.Interpreter.LangInterpreter().Build(scenario.SourceCode); }
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        var inventory = BenchmarkScriptInventory.Build(model,
            new ScriptRegistry { Providers = [new("Scenario", ["Catalog.Left", "Catalog.Right"])] },
            new RuntimeScriptValues(model.EmitSourceAssembly(), null));
        Assert.Equal([], inventory.Problems);
        var left = Assert.Single(inventory.Origins, static item => item.Text == "left <- 1");
        var right = Assert.Single(inventory.Origins, static item => item.Text == "right <- 2");
        Assert.Equal("Fixture.cs:10", Assert.Single(left.Consumers));
        Assert.Equal("Fixture.cs:11", Assert.Single(right.Consumers));
        Assert.NotEqual(left.Site!.SpanStart, right.Site!.SpanStart);
    }

    [Fact]
    public void FilteredCatalogReceiver_MapsOnlyTheReturnedElement()
    {
        const string source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public sealed record Scenario(string Name, string SourceCode);
            public static class Catalog
            {
                public static Scenario[] All() => [new("Left", "left <- 1"), new("Right", "right <- 2")];
            }
            public class Sample
            {
                public void Left() { foreach (var scenario in Catalog.All().Where(s => s.Name == "Left")) new Old8Lang.Interpreter.LangInterpreter().Build(scenario.SourceCode); }
                public void Right() { foreach (var scenario in Catalog.All().Where(s => s.Name == "Right")) new Old8Lang.Interpreter.LangInterpreter().Build(scenario.SourceCode); }
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        var inventory = BenchmarkScriptInventory.Build(model,
            new ScriptRegistry { Providers = [new("Scenario", ["Catalog.All"])] },
            new RuntimeScriptValues(model.EmitSourceAssembly(), null));
        Assert.Equal([], inventory.Problems);
        var left = Assert.Single(inventory.Origins, static item => item.Text == "left <- 1");
        var right = Assert.Single(inventory.Origins, static item => item.Text == "right <- 2");
        Assert.Equal("Fixture.cs:9", Assert.Single(left.Consumers));
        Assert.Equal("Fixture.cs:10", Assert.Single(right.Consumers));
    }

    [Fact]
    public void PatternFilteredCatalogReceiver_AndSelectLambda_MapOnlyMatchingElements()
    {
        const string source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public sealed record Scenario(string Name, string SourceCode);
            public static class Catalog
            {
                public static Scenario[] All() => [new("A", "a <- 1"), new("B", "b <- 2"), new("C", "c <- 3")];
            }
            public class Sample
            {
                public void Run()
                {
                    Scenario[] picked = [.. Catalog.All().Where(static s => s.Name is "A" or "C")];
                    _ = picked.Select(s => new Old8Lang.Interpreter.LangInterpreter().Build(s.SourceCode)).ToArray();
                    var remaining = Catalog.All().Single(s => s.Name == "B");
                    new Old8Lang.Interpreter.LangInterpreter().Build(remaining.SourceCode);
                }
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        var inventory = BenchmarkScriptInventory.Build(model,
            new ScriptRegistry { Providers = [new("Scenario", ["Catalog.All"])] },
            new RuntimeScriptValues(model.EmitSourceAssembly(), null));
        Assert.Equal([], inventory.Problems);
        Assert.Equal("Fixture.cs:12", Assert.Single(Assert.Single(inventory.Origins, static item => item.Text == "a <- 1").Consumers));
        Assert.Equal("Fixture.cs:12", Assert.Single(Assert.Single(inventory.Origins, static item => item.Text == "c <- 3").Consumers));
        Assert.Equal("Fixture.cs:14", Assert.Single(Assert.Single(inventory.Origins, static item => item.Text == "b <- 2").Consumers));
    }

    [Fact]
    public void CoalescedRecordCatalogReceiver_MapsOnlyCallerProvidedBranches()
    {
        const string source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public sealed record Scenario(string Name, string SourceCode);
            public sealed record Options(string? Filter = null, Scenario[]? Scenarios = null);
            public static class Catalog
            {
                public static Scenario[] Core() => [new("Core", "core <- 1")];
                public static Scenario[] Extra() => [new("Extra", "extra <- 2")];
            }
            public class Sample
            {
                public void DefaultRun() => Run(new Options(Scenarios: null));
                public void ExtraRun() => Run(new Options(Scenarios: Catalog.Extra()));
                private static void Run(Options options)
                {
                    var items = (options.Scenarios ?? Catalog.Core())
                        .Where(s => string.IsNullOrWhiteSpace(options.Filter) || s.Name.Contains(options.Filter))
                        .ToArray();
                    foreach (var item in items) new Old8Lang.Interpreter.LangInterpreter().Build(item.SourceCode);
                }
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        var inventory = BenchmarkScriptInventory.Build(model,
            new ScriptRegistry { Providers = [new("Scenario", ["Catalog.Core", "Catalog.Extra"])] },
            new RuntimeScriptValues(model.EmitSourceAssembly(), null));
        Assert.Equal([], inventory.Problems);
        Assert.Equal(2, inventory.Origins.Count);
        Assert.Equal("Fixture.cs:18", Assert.Single(Assert.Single(inventory.Origins, static item => item.Text == "core <- 1").Consumers));
        Assert.Equal("Fixture.cs:18", Assert.Single(Assert.Single(inventory.Origins, static item => item.Text == "extra <- 2").Consumers));
    }

    [Theory]
    [InlineData("Single")]
    [InlineData("First")]
    public void SelectedCatalogAlias_MapsOnlyTheReturnedElement(string operation)
    {
        var source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public sealed record Scenario(string Name, string SourceCode);
            public static class Catalog
            {
                public static Scenario[] All() => [new("Left", "left <- 1"), new("Right", "right <- 2")];
            }
            public class Sample
            {
                public void Left() { var selected = Catalog.All().{{operation}}(s => s.Name == "Left"); var alias = selected; new Old8Lang.Interpreter.LangInterpreter().Build(alias.SourceCode); }
                public void Right() { var selected = Catalog.All().{{operation}}(s => s.Name == "Right"); var alias = selected; new Old8Lang.Interpreter.LangInterpreter().Build(alias.SourceCode); }
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        var inventory = BenchmarkScriptInventory.Build(model,
            new ScriptRegistry { Providers = [new("Scenario", ["Catalog.All"])] },
            new RuntimeScriptValues(model.EmitSourceAssembly(), null));
        Assert.Equal([], inventory.Problems);
        Assert.Equal("Fixture.cs:9", Assert.Single(Assert.Single(inventory.Origins, static item => item.Text == "left <- 1").Consumers));
        Assert.Equal("Fixture.cs:10", Assert.Single(Assert.Single(inventory.Origins, static item => item.Text == "right <- 2").Consumers));
    }

    [Theory]
    [InlineData("Single(s => true)")]
    [InlineData("Where(s => Unknown(s.Name))")]
    public void AmbiguousOrUnknownCatalogSelection_FailsClosed(string selection)
    {
        var source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public sealed record Scenario(string Name, string SourceCode);
            public static class Catalog
            {
                public static Scenario[] All() => [new("Left", "left <- 1"), new("Right", "right <- 2")];
            }
            public class Sample
            {
                private static bool Unknown(string name) => name.Length > 0;
                public void Consume() { var selected = Catalog.All().{{selection}}; new Old8Lang.Interpreter.LangInterpreter().Build(selected.SourceCode); }
            }
            """;
        // Where produces a sequence; consume it through foreach instead of pretending it is one record.
        if (selection.StartsWith("Where", StringComparison.Ordinal))
            source = source.Replace("var selected = Catalog.All()." + selection + ";", "foreach (var selected in Catalog.All()." + selection + ")", StringComparison.Ordinal);
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        Assert.Equal([], model.CompilationErrors);
        var inventory = BenchmarkScriptInventory.Build(model,
            new ScriptRegistry { Providers = [new("Scenario", ["Catalog.All"])] },
            new RuntimeScriptValues(model.EmitSourceAssembly(), null));
        Assert.Empty(inventory.Origins);
        Assert.Contains(inventory.Problems, static problem => problem.StartsWith("未解析来源", StringComparison.Ordinal));
        Assert.Contains(inventory.Problems, static problem => problem.StartsWith("孤立脚本字面量", StringComparison.Ordinal));
    }

    [Fact]
    public void RecordReceivers_DoNotAcquireUnrelatedConstructions()
    {
        const string source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public sealed record Row(string Code);
            public class Sample
            {
                public void Left() { foreach (var row in new[] { new Row("left <- 1") }) new Old8Lang.Interpreter.LangInterpreter().Build(row.Code); }
                public void Right() { foreach (var row in new[] { new Row("right <- 2") }) new Old8Lang.Interpreter.LangInterpreter().Build(row.Code); }
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        var inventory = BenchmarkScriptInventory.Build(model, new ScriptRegistry(), new FixtureValues());
        Assert.Equal([], inventory.Problems);
        var left = Assert.Single(inventory.Origins, static item => item.Text == "left <- 1");
        var right = Assert.Single(inventory.Origins, static item => item.Text == "right <- 2");
        Assert.Equal("Fixture.cs:5", Assert.Single(left.Consumers));
        Assert.Equal("Fixture.cs:6", Assert.Single(right.Consumers));
    }

    [Fact]
    public void UnreturnedGeneratorLiteral_RemainsAnOrphan()
    {
        const string source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample
            {
                private static string Generate() { _ = "lost <- 1"; return "used <- 2"; }
                public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(Generate());
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        var inventory = BenchmarkScriptInventory.Build(model, new ScriptRegistry(), new RuntimeScriptValues(model.EmitSourceAssembly(), null));
        Assert.Equal("used <- 2", Assert.Single(inventory.Origins).Text);
        Assert.StartsWith("孤立脚本字面量 Fixture.cs:4 Sample.Generate", Assert.Single(inventory.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void ReturnedBuilder_TracksItsFragments_AndLeavesDeadLiteralUncovered()
    {
        const string source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample
            {
                private static string Generate()
                {
                    var builder = new System.Text.StringBuilder();
                    builder.AppendLine("used <- 1");
                    _ = "lost <- 2";
                    return builder.ToString();
                }
                public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(Generate());
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        var inventory = BenchmarkScriptInventory.Build(model, new ScriptRegistry(), new RuntimeScriptValues(model.EmitSourceAssembly(), null));
        Assert.Equal("used <- 1" + Environment.NewLine, Assert.Single(inventory.Origins).Text);
        Assert.StartsWith("孤立脚本字面量 Fixture.cs:8 Sample.Generate", Assert.Single(inventory.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void ReturnedBuilderWithReadOnlyToStringAndChainedAppend_AndListJoin_LeaveDeadLiteralUncovered()
    {
        const string source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample
            {
                private static string BuildViaBuilder()
                {
                    var sb = new System.Text.StringBuilder();
                    sb.Append("a <- ").AppendLine("1");
                    _ = sb.ToString().Length;
                    _ = "dead_builder <- 9";
                    return sb.ToString();
                }
                private static string BuildViaList()
                {
                    var lines = new System.Collections.Generic.List<string> { "b <- 2" };
                    lines.Add("c <- 3");
                    _ = "dead_list <- 8";
                    return string.Join("\n", lines);
                }
                public void Run()
                {
                    new Old8Lang.Interpreter.LangInterpreter().Build(BuildViaBuilder());
                    new Old8Lang.Interpreter.LangInterpreter().Build(BuildViaList());
                }
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        var inventory = BenchmarkScriptInventory.Build(model, new ScriptRegistry(), new RuntimeScriptValues(model.EmitSourceAssembly(), null));
        Assert.Equal(2, inventory.Origins.Count);
        Assert.Equal(2, inventory.Problems.Count);
        Assert.Contains(inventory.Problems, static problem => problem.StartsWith("孤立脚本字面量 Fixture.cs:9 Sample.BuildViaBuilder", StringComparison.Ordinal));
        Assert.Contains(inventory.Problems, static problem => problem.StartsWith("孤立脚本字面量 Fixture.cs:16 Sample.BuildViaList", StringComparison.Ordinal));
    }

    [Fact]
    public void DynamicCatalogEntry_LeavesDeadLiteralUncovered()
    {
        const string source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public sealed record Scenario(string Name, string SourceCode);
            public static class Catalog
            {
                public static Scenario[] All()
                {
                    _ = "dead_catalog <- 9";
                    var n = 10;
                    return [new("Dyn", $"x <- {n}")];
                }
            }
            public class Sample
            {
                public void Run() { foreach (var s in Catalog.All()) new Old8Lang.Interpreter.LangInterpreter().Build(s.SourceCode); }
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        var inventory = BenchmarkScriptInventory.Build(model,
            new ScriptRegistry { Providers = [new("Scenario", ["Catalog.All"])] },
            new RuntimeScriptValues(model.EmitSourceAssembly(), null));
        Assert.Equal("x <- 10", Assert.Single(inventory.Origins).Text);
        Assert.StartsWith("孤立脚本字面量 Fixture.cs:7 Catalog.All", Assert.Single(inventory.Problems), StringComparison.Ordinal);
    }

    [Fact]
    public void ThrowingGenerator_IsAnUnresolvedSource_NotAnAcceptedScriptFailure()
    {
        const string source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample
            {
                private static string Generate() => throw new System.InvalidOperationException("synthetic");
                public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(Generate());
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        var inventory = BenchmarkScriptInventory.Build(model, new ScriptRegistry(), new RuntimeScriptValues(model.EmitSourceAssembly(), null));
        var problem = Assert.Single(inventory.Problems);
        Assert.StartsWith("未解析来源", problem, StringComparison.Ordinal);
        Assert.Contains("threw InvalidOperationException", problem, StringComparison.Ordinal);
        Assert.Empty(inventory.Origins);
    }

    [Theory]
    [InlineData("other/known.old8")]
    [InlineData("/other/known.old8")]
    [InlineData("C:/other/known.old8")]
    [InlineData("TestData/../other/known.old8")]
    public void SameBasenameInOtherDirectories_IsNotTestData(string path)
    {
        var source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample { public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(System.IO.File.ReadAllText("{{path}}")); }
            """;
        var values = new FixtureValues();
        var inventory = BenchmarkScriptInventory.Build(BenchmarkSourceModel.Create([("Fixture.cs", source)]), new ScriptRegistry(), values);
        Assert.StartsWith("未解析来源", Assert.Single(inventory.Problems), StringComparison.Ordinal);
        Assert.Equal(0, values.Reads);
        Assert.Empty(inventory.Origins);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("// comment only")]
    public void EmptyAndCommentOnlyScripts_CannotPass(string text)
    {
        var failures = BenchmarkScriptParser.FindFailures([new ScriptOrigin("fixture", text, null, false, [])], new ScriptRegistry());
        Assert.Contains("Empty script has no statements", Assert.Single(failures), StringComparison.Ordinal);
    }

    [Fact]
    public void UnreferencedEmptyTestData_IsRejected()
    {
        var inventory = BenchmarkScriptInventory.Build(
            BenchmarkSourceModel.Create([("Fixture.cs", "namespace Old8Lang.Benchmarks.Synthetic;")]),
            new ScriptRegistry(), new FixtureValues(), new Dictionary<string, string> { ["empty.old8"] = " " }, ["empty.old8"]);
        Assert.Equal(["空脚本来源 TestData/empty.old8。"], inventory.Problems);
        Assert.Empty(inventory.Origins);
    }

    [Theory]
    [InlineData("static Sample() { System.Console.WriteLine(); }", "return \"used <- 1\";")]
    [InlineData("private static readonly System.Collections.Generic.List<string> Shared = [];", "Shared.Add(\"used <- 1\"); return Shared[0];")]
    public void StaticInitializationAndSharedMutation_AreNotPure(string member, string body)
    {
        var source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample
            {
                {{member}}
                private static string Generate() { {{body}} }
                public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(Generate());
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        Assert.Equal([], model.CompilationErrors);
        var symbol = model.Nodes<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()
            .Where(static method => method.Identifier.ValueText == "Generate").Select(model.DeclaredSymbolOf).Single()!;
        var violations = new PureMemberVerifier(model).Verify(symbol).Violations;
        Assert.Contains(violations, static problem => problem.Contains("未获准", StringComparison.Ordinal) ||
            problem.Contains("Mutates shared static receiver", StringComparison.Ordinal));
    }

    [Fact]
    public void EmptyAlternative_IsNotDroppedBesideARealSource()
    {
        const string source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample
            {
                public void Run()
                {
                    foreach (var text in new[] { "", "used <- 1" }) new Old8Lang.Interpreter.LangInterpreter().Build(text);
                }
            }
            """;
        var inventory = BenchmarkScriptInventory.Build(BenchmarkSourceModel.Create([("Fixture.cs", source)]), new ScriptRegistry(), new FixtureValues());
        Assert.StartsWith("空脚本来源", Assert.Single(inventory.Problems), StringComparison.Ordinal);
        Assert.Equal("used <- 1", Assert.Single(inventory.Origins).Text);
    }

    [Fact]
    public void CorpusClassName_DoesNotExemptUnknownReadSites()
    {
        const string source = $$"""
            {{"namespace Old8Lang.Benchmarks.Benchmarks.Parser;"}}
            public class ParserBenchmarkCorpus
            {
                public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(System.IO.File.ReadAllText("outside/known.old8"));
            }
            """;
        var values = new FixtureValues();
        var registry = new ScriptRegistry
        {
            ExternalCorpora = new Dictionary<string, string> { ["ParserBenchmarkCorpus.Run"] = "fixture-contract" }
        };
        var inventory = BenchmarkScriptInventory.Build(BenchmarkSourceModel.Create([("Fixture.cs", source)]), registry, values);
        Assert.Contains(inventory.Problems, static problem => problem.StartsWith("未解析来源", StringComparison.Ordinal));
        Assert.Contains(inventory.Problems, static problem => problem.StartsWith("过期登记 external:", StringComparison.Ordinal));
        Assert.Equal(0, values.Reads);
        Assert.Empty(inventory.Origins);
    }

    [Fact]
    public void ExactOracle_DoesNotAcceptPositionOrHashDrift()
    {
        const string text = "broken <- )";
        var registry = new ScriptRegistry
        {
            ExpectedSyntaxErrors = new Dictionary<string, SyntaxExpectation>
            {
                ["fixture"] = new(BenchmarkScriptParser.Hash(text), 999, 999, "SYNTAX_ERROR", "fixture")
            }
        };
        var failure = Assert.Single(BenchmarkScriptParser.FindFailures([new ScriptOrigin("fixture", text, null, false, [])], registry));
        Assert.Contains("Exact syntax oracle mismatch", failure, StringComparison.Ordinal);
    }

    [Fact]
    public void GeneratedWriteAndGlobalSetupFieldPlaceholders_TraceFullWriteAndReadProvenance()
    {
        const string source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public static class Writer
            {
                public static void Generate(int count, string outputPath)
                {
                    var code = Build(count);
                    System.IO.File.WriteAllText(outputPath, code);
                }
                internal static string Build(int count)
                {
                    var sb = new System.Text.StringBuilder();
                    sb.AppendLine($"x <- {count}");
                    return sb.ToString();
                }
            }
            public class Holder { public string Code = string.Empty; }
            public class Sample
            {
                private string _path = string.Empty;
                private string _code = string.Empty;
                private static void Compile(string code) => new Old8Lang.Interpreter.LangInterpreter().Build(code);
                [BenchmarkDotNet.Attributes.GlobalSetup]
                public void Setup()
                {
                    _path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gen.old8");
                    Writer.Generate(5, _path);
                    _code = System.IO.File.ReadAllText(_path);
                    Compile(_code);
                }
                [BenchmarkDotNet.Attributes.Benchmark]
                public void Run()
                {
                    Compile(_code);
                    var holder = new Holder();
                    holder.Code = "y <- 2";
                    Compile(holder.Code);
                }
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        var inventory = BenchmarkScriptInventory.Build(
            model, new ScriptRegistry(), new RuntimeScriptValues(model.EmitSourceAssembly(), null));
        Assert.Equal([], inventory.Problems);
        var generated = Assert.Single(inventory.Origins, static item => item.Text.Trim() == "x <- 5");
        Assert.Contains("Fixture.cs:7", generated.Consumers);
        Assert.Contains("Fixture.cs:21", generated.Consumers);
        Assert.Single(inventory.Origins, static item => item.Text == "y <- 2");
    }

    [Theory]
    [InlineData("private string _code = string.Empty; [BenchmarkDotNet.Attributes.Benchmark] public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(string.Empty);", "空脚本来源")]
    [InlineData("private string _code = string.Empty; [BenchmarkDotNet.Attributes.Benchmark] public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(_code);", "空脚本来源")]
    [InlineData("private string _code = string.Empty; public bool Flag; [BenchmarkDotNet.Attributes.GlobalSetup] public void Setup() { if (Flag) _code = \"a <- 1\"; } [BenchmarkDotNet.Attributes.Benchmark] public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(_code);", "空脚本来源")]
    [InlineData("private string _code = string.Empty; public bool Flag; [BenchmarkDotNet.Attributes.GlobalSetup] public void Setup() { if (Flag) return; _code = \"a <- 1\"; } [BenchmarkDotNet.Attributes.Benchmark] public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(_code);", "空脚本来源")]
    [InlineData("private string _code = string.Empty; [BenchmarkDotNet.Attributes.GlobalSetup] public void Setup() { var other = new Sample(); other._code = \"a <- 1\"; } [BenchmarkDotNet.Attributes.Benchmark] public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(_code);", "空脚本来源")]
    [InlineData("private string _code = string.Empty; public void Helper() => _code = \"a <- 1\"; [BenchmarkDotNet.Attributes.Benchmark] public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(_code);", "空脚本来源")]
    [InlineData("private string _code = string.Empty; [BenchmarkDotNet.Attributes.GlobalSetup] public void Setup() { new Old8Lang.Interpreter.LangInterpreter().Build(_code); _code = \"a <- 1\"; }", "空脚本来源")]
    [InlineData("private string _code = string.Empty; [BenchmarkDotNet.Attributes.GlobalSetup] public void Setup() => _code = System.Console.ReadLine()!; [BenchmarkDotNet.Attributes.Benchmark] public void Run() => new Old8Lang.Interpreter.LangInterpreter().Build(_code);", "未解析来源")]
    public void FieldPlaceholder_WithoutProvenSameReceiverInitialization_FailsClosed(string members, string expectedPrefix)
    {
        var source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample
            {
                {{members}}
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        Assert.Equal([], model.CompilationErrors);
        var inventory = BenchmarkScriptInventory.Build(model, new ScriptRegistry(), new FixtureValues());
        Assert.Contains(inventory.Problems, problem => problem.StartsWith(expectedPrefix, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("System.Console.ReadLine()!")]
    [InlineData("_uninitializedPath")]
    public void WriteHelper_WithUnknownOrUninitializedTargetBesideValidScriptTarget_FailsClosed(string badTarget)
    {
        var source = $$"""
            {{"namespace Old8Lang.Benchmarks.Synthetic;"}}
            public class Sample
            {
                private string _uninitializedPath = string.Empty;
                private static void WriteScript(string path) => System.IO.File.WriteAllText(path, "a <- 1");
                public void Run()
                {
                    WriteScript("known.old8");
                    WriteScript({{badTarget}});
                }
            }
            """;
        var model = BenchmarkSourceModel.Create([("Fixture.cs", source)]);
        Assert.Equal([], model.CompilationErrors);
        var inventory = BenchmarkScriptInventory.Build(model, new ScriptRegistry(), new FixtureValues());
        Assert.Contains(inventory.Problems, static problem => problem.StartsWith("未登记的写文件目标 Fixture.cs:5 Sample.WriteScript", StringComparison.Ordinal));
    }

    private sealed class FixtureValues : IScriptValueSource
    {
        public int Reads { get; private set; }
        public string Generate(IMethodSymbol method, IReadOnlyList<object?> arguments, SyntaxNode use) =>
            throw new InvalidOperationException("Unexpected generator.");
        public string? ReadTestData(string fileName) { Reads++; return "known <- 1"; }
        public IReadOnlyList<(string Name, string Text)> ReadProvider(ISymbol entry, string property) =>
            throw new InvalidOperationException("Unexpected provider.");
    }
}
