using System.Globalization;

namespace Old8Lang.Tests.Conformance.Combinatorial.Random;

/// <summary>随机程序对比。自测随默认档运行；真实后端的随机运行只在 extended 档进行。</summary>
[Trait("Category", "Conformance")]
public class RandomDifferentialTests
{
    private static int Setting(string name, int fallback) =>
        int.TryParse(System.Environment.GetEnvironmentVariable(name), CultureInfo.InvariantCulture, out var value) ? value : fallback;

    [Fact]
    public void Generator_IsDeterministicAndCoversEveryConstruct()
    {
        var sources = Enumerable.Range(0, 200).Select(seed => ProgramGenerator.Generate(seed).Render()).ToArray();

        Assert.Equal(sources, Enumerable.Range(0, 200).Select(seed => ProgramGenerator.Generate(seed).Render()));
        Assert.Equal(sources.Length, sources.Distinct().Count());
        var all = string.Join('\n', sources);
        foreach (var construct in (string[])[" + ", " * ", " / ", " % ", " and ", " or ", "not ", " ? ", "if ", "for ", "try ", "() -> {", "[", ".Length()", ".Count()", ".ToStr()", "2147483647"])
        {
            Assert.Contains(construct, all);
        }

        var hazards = Enumerable.Range(0, 200)
            .SelectMany(seed => ProgramEvaluator.Evaluate(ProgramGenerator.Generate(seed))!.Hazards).ToHashSet();
        Assert.Equal([ProgramEvaluator.Overflow, ProgramEvaluator.LogicPrecedence, ProgramEvaluator.LiteralIndex],
            hazards.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Evaluator_FollowsLanguageRules()
    {
        static string? Output(params Statement[] body) => ProgramEvaluator.Evaluate(new RandomProgram([], [.. body]))?.Output;
        static Operation Op(string name, params Expr[] operands) => new(name, "", ValueType.Int, [.. operands]);

        Assert.Equal("-3\n-1\n", Output(new Print(Op("divide", new IntLiteral(-7), new IntLiteral(2))),
            new Print(Op("remainder", new IntLiteral(-7), new IntLiteral(2)))));
        Assert.Equal("OVERFLOW_ERROR\n", Output(new Guard([new Print(Op("add", new IntLiteral(int.MaxValue), new IntLiteral(1)))])));
        Assert.Equal("OVERFLOW_ERROR\n", Output(new Guard([new Print(Op("divide", new IntLiteral(int.MinValue), new IntLiteral(-1)))])));
        Assert.Equal("ZERO_DIVISION_ERROR\n", Output(new Guard([new Print(Op("divide", new IntLiteral(1), new IntLiteral(0)))])));
        Assert.Equal("true\n", Output(new Print(new Operation("or_and", "", ValueType.Bool,
            [new BoolLiteral(true), new BoolLiteral(false), new BoolLiteral(false)]))));
        // 负索引按语言语义指向尾部元素，越界才报 INDEX_ERROR。
        Assert.Equal("2\n", Output(new Print(Op("index",
            new ListLiteral([new IntLiteral(1), new IntLiteral(2)]), new IntLiteral(-1)))));
        Assert.Equal("INDEX_ERROR\n", Output(new Guard([new Print(Op("index",
            new ListLiteral([new IntLiteral(1)]), new IntLiteral(-2)))])));
        // 块内声明的变量在块外不可见；未捕获的错误使程序无效。
        Assert.Null(Output(new Guard([new Assign("v", new IntLiteral(1), false)]), new Print(new Variable("v", ValueType.Int))));
        Assert.Null(Output(new Print(Op("divide", new IntLiteral(1), new IntLiteral(0)))));
    }

    /// <summary>验收条件 A7：注入错误后，失败能按种子重现，并缩小到只剩出错的结构。</summary>
    [Fact]
    public void InjectedBug_IsReproducedBySeedAndShrunk()
    {
        // 假设某个后端遇到取余就输出错误结果，其余行为正确。
        static bool HasBug(RandomProgram program) => program.Render().Contains(" % ", StringComparison.Ordinal);
        var seed = Enumerable.Range(0, 200).First(s =>
            HasBug(ProgramGenerator.Generate(s)) && ProgramEvaluator.Evaluate(ProgramGenerator.Generate(s))!.Hazards.Count == 0);
        var differential = new RandomDifferential([ExecutionMode.Il],
            (program, _) => HasBug(program) ? "wrong" : ProgramEvaluator.Evaluate(program)!.Output);

        var first = Assert.Single(differential.Run(seed));
        var second = Assert.Single(differential.Run(seed));

        Assert.Empty(first.KnownDefects);
        Assert.Equal(first.Program.Render(), second.Program.Render());
        Assert.Contains(" % ", first.Program.Render());
        Assert.InRange(first.Program.Render().Split('\n').Length, 1, 6);
        Assert.True(first.Program.Render().Length * 5 < ProgramGenerator.Generate(seed).Render().Length);

        var directory = Path.Combine(Path.GetTempPath(), "o8-random-" + Guid.NewGuid().ToString("N"));
        try
        {
            var text = File.ReadAllText(RandomDifferential.WriteArtifact(first, directory));
            Assert.Contains($"O8_RANDOM_SEED={seed}", text);
            Assert.Contains("模式：Il", text);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void KnownDefect_IsClassifiedOnlyInViolatingModes()
    {
        var seed = Enumerable.Range(0, 500).First(s =>
            ProgramEvaluator.Evaluate(ProgramGenerator.Generate(s))!.Hazards.SetEquals([ProgramEvaluator.Overflow]));
        var interpreterOnly = new Dictionary<string, ExecutionMode[]>
        {
            [ProgramEvaluator.Overflow] = [ExecutionMode.Interpreter]
        };
        var failures = new RandomDifferential([ExecutionMode.Interpreter, ExecutionMode.Il], (_, _) => "wrong", interpreterOnly)
            .Run(seed);

        Assert.Equal([ProgramEvaluator.Overflow],
            failures.Single(f => f.Mode == ExecutionMode.Interpreter).KnownDefects);
        Assert.Empty(failures.Single(f => f.Mode == ExecutionMode.Il).KnownDefects);
    }

    [Fact]
    public void FixedOverflow_IsNoLongerTreatedAsKnownDefect()
    {
        var seed = Enumerable.Range(0, 500).First(s =>
            ProgramEvaluator.Evaluate(ProgramGenerator.Generate(s))!.Hazards.SetEquals([ProgramEvaluator.Overflow]));
        var failures = new RandomDifferential([ExecutionMode.Interpreter, ExecutionMode.Il], (_, _) => "wrong").Run(seed);

        Assert.Empty(failures.Single(f => f.Mode == ExecutionMode.Interpreter).KnownDefects);
        Assert.Empty(failures.Single(f => f.Mode == ExecutionMode.Il).KnownDefects);
    }

    /// <summary>真实后端的随机对比。<c>O8_RANDOM_SEED</c> 指定起始种子，<c>O8_RANDOM_COUNT</c> 指定程序数。</summary>
    [Fact]
    [Trait("Category", "Nightly")]
    public void RandomPrograms_MatchLanguageDesign()
    {
        var start = Setting("O8_RANDOM_SEED", DateTime.UtcNow.DayOfYear * 100_000);
        var count = Setting("O8_RANDOM_COUNT", 300);
        var differential = RandomDifferential.ForBackends(ConformanceRunner.CreateDefaultAdapters());
        var directory = Path.Combine(ResourceLocator.RepositoryRoot, "tests", "artifacts", "random");

        var failures = Enumerable.Range(start, count).SelectMany(differential.Run).ToArray();

        var known = failures.SelectMany(f => f.KnownDefects).CountBy(id => id).OrderBy(p => p.Key).Select(p => $"{p.Key}: {p.Value}");
        var unknown = failures.Where(f => f.KnownDefects.Count == 0)
            .Select(f => $"seed={f.Seed} {f.Mode}: {RandomDifferential.WriteArtifact(f, directory)}").ToArray();
        Assert.True(unknown.Length == 0,
            $"种子 {start} 起共 {count} 个程序，新问题 {unknown.Length} 个；已登记缺陷 {string.Join("，", known)}\n{string.Join('\n', unknown)}");
    }
}
