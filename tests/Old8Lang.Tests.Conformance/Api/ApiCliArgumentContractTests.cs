namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 命令行参数的健壮性契约：文件不存在、选项取值缺失或无效、publish 的包名。
/// 每条负例都配有相邻的合法写法，预期取自 Docs/CLI_GUIDE.md。
/// </summary>
[Trait("Category", "Conformance")]
public class ApiCliArgumentContractTests
{
    private const string LogLevels = "（可选: error / warning / info / debug）\n";
    private const string Modes = "（可选: f / il / vm / s）\n";
    private const string Lines = "（可选: 从 1 开始的行号）\n";
    private const string ReportNeeded = "错误: --perf-output 需要一个报告文件路径\n";

    private static readonly Dictionary<string, string> Scripts = new()
    {
        ["add.old8"] = """
            func add(a:int, b:int):int { return a + b }
            PrintLine(add(2, 3))
            """,
        ["my file (1).old8"] = "PrintLine(8)",
        ["noext"] = "PrintLine(7)"
    };

    public static IReadOnlyList<CliContract> Cases { get; } =
    [
        new("API-CLI-001-C5",
            Fails("错误: 文件不存在: missing.old8\n", "-f", "missing.old8"),
            Fails("错误: 文件不存在: missing.old8\n", "-il", "missing.old8"),
            Fails("错误: 文件不存在: missing.old8\n", "-c", "missing.old8"),
            Fails("错误: 文件不存在: missing.old8\n", "-vm", "missing.old8"),
            Fails("错误: 文件不存在: missing.old8\n", "-s", "missing.old8"),
            Fails("错误: 文件不存在: no dir/my (2).ol\n", "-f", "no dir/my (2).ol"),
            Fails("错误: 文件不存在: no dir/my (2).ol\n", "-vm", "no dir/my (2).ol"),
            Fails("错误: 文件不存在: ./missing\n", "-f", "./missing"),
            Fails("错误: 文件不存在: missing.txt\n", "-f", "missing.txt"))
        {
            ScenarioIds = ["API-CLI-001:arg_validation_negative"],
            Files = Scripts
        },

        // -f 的参数也可以是源码文本；路径带空格、括号或没有扩展名时仍按文件读取。
        new("API-CLI-001-C6",
            new CliStep(0, "-f", "PrintLine(1 + 2)") { ExactStdout = "3\n" },
            new CliStep(0, "-f", "x <- 5\nPrintLine(x)") { ExactStdout = "5\n" },
            new CliStep(0, "-f", "PrintLine(1) // a.old8") { ExactStdout = "1\n" },
            new CliStep(0, "-f", "my file (1).old8") { ExactStdout = "8\n" },
            new CliStep(0, "-il", "my file (1).old8") { Stdout = ["8\n"] },
            new CliStep(0, "-vm", "my file (1).old8") { Stdout = ["8\n"] },
            new CliStep(0, "-s", "my file (1).old8") { Stdout = ["Syntax Test Result"] },
            new CliStep(0, "-f", "noext") { ExactStdout = "7\n" })
        {
            ScenarioIds = ["API-CLI-001:stdout_stderr"],
            Files = Scripts
        },

        new("API-CLI-001-C7",
            Fails("错误: --log-level 取值无效: nope" + LogLevels, "-f", "add.old8", "--log-level", "nope"),
            Fails("错误: --log-level 取值无效: nope" + LogLevels, "--log-level", "nope", "-il", "add.old8"),
            Fails("错误: -l 取值无效: nope" + LogLevels, "-vm", "add.old8", "-l", "nope"),
            Fails("错误: --log-level 取值无效: nope" + LogLevels, "--log-level", "nope", "new", "list"),
            Fails("错误: --log-level 需要一个日志级别（error / warning / info / debug）\n", "-s", "add.old8", "--log-level"),
            Fails("错误: -l 需要一个日志级别（error / warning / info / debug）\n", "-l", "--perf", "-f", "add.old8"),
            new CliStep(0, "-f", "add.old8", "--log-level", "ERROR") { ExactStdout = "5\n" },
            new CliStep(0, "-l", "warning", "-f", "add.old8") { ExactStdout = "5\n" },
            new CliStep(0, "-f", "-l", "info", "add.old8") { ExactStdout = "5\n" },
            new CliStep(0, "-f", "add.old8", "--log-level", "debug") { Stdout = ["5\n"] })
        {
            ScenarioIds = ["API-CLI-001:arg_validation_negative", "API-CLI-001:exit_code"],
            Files = Scripts
        },

        new("API-CLI-003-C4",
            Fails(ReportNeeded, "-f", "add.old8", "--perf-output"),
            Fails(ReportNeeded, "-il", "add.old8", "--perf-output"),
            Fails(ReportNeeded, "-vm", "add.old8", "--perf-output"),
            Fails(ReportNeeded, "-f", "add.old8", "--perf-output", "--perf") with { Absent = ["--perf"] },
            Fails(ReportNeeded, "-vm", "add.old8", "--perf-output", "-D", "X") with { Absent = ["-D"] },
            Fails("错误: --disasm-filter 需要一个方法名\n", "-il", "add.old8", "--disasm-filter"),
            Fails("错误: --disasm-filter 需要一个方法名\n", "-il", "add.old8", "--disasm-filter", "--disasm"),
            Fails("错误: --break 取值无效: x" + Lines, "-vm", "add.old8", "--break", "x"),
            Fails("错误: --break 取值无效: 0" + Lines, "-vm", "add.old8", "--debug-session", "--break", "0"),
            Fails("错误: --break 需要一个行号\n", "-vm", "add.old8", "--break", "--debug-session"))
        {
            ScenarioIds = ["API-CLI-003:arg_validation_negative"],
            Files = Scripts
        },

        new("API-CLI-003-C5",
            Report("f.json", "-f", "add.old8", "--perf-output", "f.json", "--perf"),
            Report("il.json", "-il", "add.old8", "--perf-output", "il.json", "-D", "X"),
            Report("vm.json", "-vm", "add.old8", "-D", "X", "--perf-output", "vm.json"),
            new CliStep(0, "-il", "add.old8", "--disasm-filter", "add") { Stdout = ["=== IL 反汇编 ===", "个方法", "\n5\n"] },
            new CliStep(0, "-vm", "add.old8", "--break", "2") { Stdout = ["--break 需要同时传入 --debug-session", "5\n"] },
            new CliStep(0, "-vm", "add.old8", "--debug-session", "--break", "2") { StandardInput = "c\n", Stdout = ["[调试] 暂停于", "行 2", "5\n"] })
        {
            ScenarioIds = ["API-CLI-003:stdout_stderr"],
            Files = Scripts
        },

        new("API-CLI-004-C4",
            Fails("错误: --mode 取值无效: zzz" + Modes, "run", "--mode", "zzz", "add.old8"),
            Fails("错误: --mode 取值无效: -il" + Modes, "run", "--mode", "-il", "add.old8"),
            Fails("错误: --mode 需要一个运行模式（f / il / vm / s）\n", "run", "--mode"),
            new CliStep(1, "run", "--mode", "il") { Stdout = ["错误: 缺少文件参数\n"] },
            Fails("错误: 文件 'missing.old8' 不存在\n", "run", "--mode", "il", "missing.old8"),
            new CliStep(0, "run", "--mode", "f", "add.old8") { ExactStdout = "5\n" },
            new CliStep(0, "run", "--mode", "interpreter", "add.old8") { ExactStdout = "5\n" },
            new CliStep(0, "run", "--mode", "IL", "add.old8") { Stdout = ["5\n", "IL Compile Time"] },
            new CliStep(0, "run", "--mode", "vm", "add.old8") { Stdout = ["5\n", "Bytecode Compile Time"] },
            new CliStep(0, "run", "--mode", "s", "add.old8") { Stdout = ["Syntax Test Result"], NotInStdout = ["\n5\n"] },
            new CliStep(0, "run", "add.old8") { ExactStdout = "5\n" })
        {
            ScenarioIds = ["API-CLI-004:arg_validation_negative", "API-CLI-004:exit_code"],
            Files = Scripts
        },

        Publish("API-CLI-004-C5", """{"name": "demo", "version": "1.2.0", "main": "index.old8"}""", "demo"),
        Publish("API-CLI-004-C6", """{"ProjectName": "legacy", "Version": "1.2.0", "main": "index.old8"}""", "legacy"),
        // 与 pack 相同：ProjectName 优先于 name。
        Publish("API-CLI-004-C7", """{"name": "other", "ProjectName": "first", "version": "1.2.0", "main": "index.old8"}""", "first"),
        PublishRejected("API-CLI-004-C8", """{"version": "1.2.0", "main": "index.old8"}""", "Package Id (or projectName) is required"),
        PublishRejected("API-CLI-004-C9", """{"name": 5, "version": "1.2.0", "main": "index.old8"}""", "Package Id (or projectName) is required"),

        // 包名不能把产物带到输出目录之外。
        new("API-CLI-004-C10",
            new CliStep(1, "publish", "--local-only", "--no-sign") { Stdout = ["包名无效: ../demo"], Absent = ["demo.1.2.0.o8pkg"] })
        {
            ScenarioIds = ["API-CLI-004:arg_validation_negative"],
            Files = new Dictionary<string, string>
            {
                ["o8package.json"] = """{"name": "../demo", "version": "1.2.0", "main": "index.old8"}""", ["index.old8"] = "PrintLine(1)"
            }
        }
    ];

    /// <summary>失败时只打印诊断，不执行脚本，也不写标准错误。</summary>
    private static CliStep Fails(string stdout, params string[] arguments) => new(1, arguments) { ExactStdout = stdout };

    private static CliStep Report(string file, params string[] arguments) => new(0, arguments)
    {
        Stdout = ["5\n", file],
        Produces = new Dictionary<string, string?> { [file] = null }
    };

    /// <summary>publish 与 pack 使用同一个包名，产物中的清单与源文件一致。</summary>
    private static CliContract Publish(string caseId, string manifest, string name) => new(caseId,
        new CliStep(0, "pack", ".", "-v") { Stdout = [$"包名称: {name}\n", "包版本: 1.2.0\n"] },
        new CliStep(0, "publish", "--local-only", "--no-sign")
        {
            Stdout = [$"包名称: {name}\n", $"包文件: {name}.1.2.0.o8pkg\n", "本地打包完成"],
            Produces = new Dictionary<string, string?> { [$"dist/{name}.1.2.0.o8pkg"] = null },
            Absent = ["dist/.1.2.0.o8pkg"]
        },
        new CliStep(0, "unpack", $"dist/{name}.1.2.0.o8pkg", "-o", "unpacked")
        {
            Stdout = ["解包"],
            Produces = new Dictionary<string, string?> { ["unpacked/o8package.json"] = manifest, ["unpacked/index.old8"] = "PrintLine(1)" }
        })
    {
        ScenarioIds = ["API-CLI-004:stdout_stderr"],
        Files = new Dictionary<string, string> { ["o8package.json"] = manifest, ["index.old8"] = "PrintLine(1)" }
    };

    private static CliContract PublishRejected(string caseId, string manifest, string message) => new(caseId,
        new CliStep(1, "pack", ".", "-v") { Stdout = [message] },
        new CliStep(1, "publish", "--local-only", "--no-sign") { Stdout = [message], Absent = ["dist/.1.2.0.o8pkg"] },
        new CliStep(1, "publish", "--local-only", "--no-sign", "--skip-validation") { Stdout = [message], Absent = ["dist/.1.2.0.o8pkg"] })
    {
        ScenarioIds = ["API-CLI-004:arg_validation_negative"],
        Files = new Dictionary<string, string> { ["o8package.json"] = manifest, ["index.old8"] = "PrintLine(1)" }
    };

    public static IEnumerable<object[]> CaseData() => CliContract.Rows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public async Task Cli_RejectsInvalidArguments(string caseId, CliContract contract)
    {
        Assert.Equal(caseId, contract.CaseId);
        await contract.VerifyAsync();
    }
}
