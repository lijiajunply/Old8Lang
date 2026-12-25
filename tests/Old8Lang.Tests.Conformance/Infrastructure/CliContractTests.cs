namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>命令行契约的自测：不足以证明场景的写法、不符的输出和文件都必须被发现。</summary>
[Trait("Category", "Conformance")]
public class CliContractTests
{
    private static readonly CliStep Ok = new(0, "-f", "a.old8") { ExactStdout = "1\n" };
    private static readonly CliStep Rejected = new(1, "-f") { Stdout = ["缺少文件参数"] };

    [Fact]
    public void Validate_RejectsUnprovenScenarios()
    {
        Assert.Equal([], new CliContract("A", Ok, Rejected) { ScenarioIds = ["API-CLI-001:exit_code"] }.Validate());

        (CliContract Contract, string Problem)[] invalid =
        [
            (new CliContract("A", Ok) { ScenarioIds = ["API-CLI-001:exit_code"] }, "同时验证成功和失败"),
            (new CliContract("A", Rejected) { ScenarioIds = ["API-CLI-001:exit_code"] }, "同时验证成功和失败"),
            (new CliContract("A", Ok) { ScenarioIds = ["API-CLI-001:arg_validation_negative"] }, "非零退出码"),
            (new CliContract("A", new CliStep(0, "-f", "a.old8")) { ScenarioIds = ["API-CLI-001:stdout_stderr"] }, "不能只看退出码"),
            (new CliContract("A") { ScenarioIds = ["API-CLI-001:stdout_stderr"] }, "每一步都须断言"),
            (new CliContract("A", Ok) { ScenarioIds = [] }, "场景须为"),
            // 执行模式的行为不能改用单一命令行证据覆盖。
            (new CliContract("A", Ok) { ScenarioIds = ["SYN-FN-007:normal"] }, "场景须为"),
            (new CliContract("A", Ok) { ScenarioIds = ["API-GLB-001:invalid_args_negative"] }, "场景须为")
        ];
        foreach (var (contract, problem) in invalid)
        {
            Assert.Contains(problem, Assert.Single(contract.Validate()));
        }
    }

    [Fact]
    public void Stdout_IsComparedInOrder()
    {
        var step = new CliStep(0) { Stdout = ["a", "b"], NotInStdout = ["c"] };
        Assert.Null(step.StdoutProblem("a-b"));
        Assert.Contains("缺少“b”", step.StdoutProblem("b-a"));
        Assert.Contains("不应出现“c”", step.StdoutProblem("a-b-c"));
        Assert.Equal("标准输出不符", Ok.StdoutProblem("1\n2\n"));
    }

    [Fact]
    public void Files_AreCompared()
    {
        var directory = Directory.CreateTempSubdirectory("old8-cli-selftest-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(directory, "a.json"), """{ "x": 1 }""");
            File.WriteAllText(Path.Combine(directory, "empty"), "");
            Assert.Equal([], new CliStep(0) { Produces = Expect("a.json", """{"x":1}"""), Absent = ["b"] }.FileProblems(directory));
            Assert.Contains("内容不符", Assert.Single(new CliStep(0) { Produces = Expect("a.json", """{"x":2}""") }.FileProblems(directory)));
            Assert.Contains("不存在或为空", Assert.Single(new CliStep(0) { Produces = Expect("empty", null) }.FileProblems(directory)));
            Assert.Contains("不存在或为空", Assert.Single(new CliStep(0) { Produces = Expect("b", null) }.FileProblems(directory)));
            Assert.Contains("不应存在", Assert.Single(new CliStep(0) { Absent = ["a.json"] }.FileProblems(directory)));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task RealProcess_ReportsEveryMismatch()
    {
        var directory = Directory.CreateTempSubdirectory("old8-cli-selftest-").FullName;
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "a.old8"), "PrintLine(1)\nError(2)\n");
            var step = new CliStep(1, "-f", "a.old8") { ExactStdout = "2\n", Absent = ["a.old8"] };
            var results = await step.RunAsync(directory, "step1");
            Assert.Equal(["step1.exit_code", "step1.stdout", "step1.stderr", "step1.files"],
                results.Where(r => r.Status == AssertionStatus.Failed).Select(r => r.AssertionId));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static Dictionary<string, string?> Expect(string name, string? content) => new() { [name] = content };
}
