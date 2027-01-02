namespace Old8Lang.Tests.Conformance.Api;

/// <summary>W6 测试体验：test 子命令、@test 装饰器与脚本运行期参数契约。</summary>
[Trait("Category", "Conformance")]
public class ApiCliW6ContractTests
{
    private static readonly Dictionary<string, string> TestFiles = new()
    {
        ["math_test.old8"] = """
            state <- {}
            @beforeEach func setup() { state.Add("before") }
            @afterEach func cleanup() { state.Clear() }
            @test func test_add() {
                state.Add("test")
                Assert.AssertEqual(2, state.Count)
                Assert.AssertEqual(5, 2 + 3)
            }
            @test func test_sub() {
                state.Add("test")
                Assert.AssertEqual(2, state.Count)
                Assert.AssertEqual(-1, 2 - 3)
            }
            """,
        ["sub/async.test.old8"] = """
            @test async func test_async() {
                await Task.Delay(5)
                Assert.AssertEqual("ok", "ok")
            }
            """,
        ["fail_case.old8"] = """
            @test func test_bad() {
                Assert.AssertEqual(1, 2)
            }
            """
    };

    private static readonly string[] AllModesOutput =
    [
        "测试文件: math_test.old8",
        "✓ 通过 | math_test.old8 > test_add",
        "✓ 通过 | math_test.old8 > test_sub",
        "测试文件: sub",
        "async.test.old8 > test_async",
        "测试汇总: 文件 2，用例 3，通过 3，失败 0"
    ];

    public static IReadOnlyList<CliContract> Cases { get; } =
    [
        new("API-CLI-005-C1",
            new CliStep(0, "test", "--mode", "f", ".") { Stdout = AllModesOutput },
            new CliStep(0, "test", "--mode", "il", ".") { Stdout = AllModesOutput },
            new CliStep(0, "test", "--mode", "vm", ".") { Stdout = AllModesOutput },
            new CliStep(0, "test", "--mode", "f", "--filter", "test_add", "math_test.old8")
            {
                Stdout =
                [
                    "测试文件: math_test.old8",
                    "✓ 通过 | math_test.old8 > test_add",
                    "测试汇总: 文件 1，用例 1，通过 1，失败 0"
                ],
                NotInStdout = ["test_sub"]
            },
            new CliStep(1, "test", "--mode", "vm", "fail_case.old8")
            {
                Stdout = ["测试文件: fail_case.old8", "✗ 失败", "[ASSERTION_ERROR]", "测试汇总: 文件 1，用例 1，通过 0，失败 1"]
            })
        {
            ScenarioIds =
            [
                "API-CLI-005:stdout_stderr",
                "API-CLI-005:exit_code"
            ],
            Files = TestFiles
        },

        new("API-CLI-005-C2",
            new CliStep(1, "test", "--mode", "zzz", ".") { Stdout = ["错误: --mode 取值无效: zzz"] },
            new CliStep(1, "test", "nope.old8") { Stdout = ["错误: 路径不存在: nope.old8"] },
            new CliStep(1, "test", "--filter") { Stdout = ["错误: --filter 需要一个关键字"] })
        {
            ScenarioIds = ["API-CLI-005:arg_validation_negative"],
            Files = TestFiles
        },

        new("API-CLI-006-C1",
            new CliStep(0, "-f", "args_cli.old8", "--", "--verbose", "--output=custom.txt", "target.txt")
            {
                ExactStdout = "3\ntrue:false\ncustom.txt\ntarget.txt\n"
            },
            new CliStep(0, "-il", "args_cli.old8", "--", "--debug", "--output", "o2.txt", "in2")
            {
                Stdout = ["4\n", "false:true\n", "o2.txt\n", "in2\n"]
            },
            new CliStep(0, "-vm", "args_cli.old8", "--", "--debug", "--output", "o3.txt", "in3")
            {
                Stdout = ["4\n", "false:true\n", "o3.txt\n", "in3\n"]
            })
        {
            ScenarioIds = ["API-CLI-006:stdout_stderr"],
            Files = new Dictionary<string, string>
            {
                ["args_cli.old8"] = """
                    import Args
                    r <- Args.Parse(null, ["verbose|v", "debug|d"], ["output|o=out.txt"], ["input"])
                    PrintLine(Args.GetArgs().Length.ToStr())
                    PrintLine(r["verbose"].ToStr() + ":" + r["debug"].ToStr())
                    PrintLine(r["output"])
                    PrintLine(r["input"])
                    """
            }
        },

        new("API-CLI-006-C2",
            new CliStep(0, "-f", "args_exit.old8", "--", "ok", "extra") { ExactStdout = "2\n" },
            new CliStep(1, "-f", "args_exit.old8", "--", "fail") { Stdout = ["args-fail"] })
        {
            ScenarioIds = ["API-CLI-006:exit_code"],
            Files = new Dictionary<string, string>
            {
                ["args_exit.old8"] = """
                    import Args
                    a <- Args.GetArgs()
                    if a.Length > 0 and a[0] == "fail" {
                        throw "args-fail"
                    }
                    PrintLine(a.Length.ToStr())
                    """
            }
        },

        new("API-CLI-006-C3",
            new CliStep(1, "-f", "args_exit.old8", "--type-check") { Stdout = ["--type-check 缺少取值"] },
            new CliStep(1, "-f", "args_exit.old8", "--target", "bogus") { Stdout = ["--target 取值无效"] })
        {
            ScenarioIds = ["API-CLI-006:arg_validation_negative"],
            Files = new Dictionary<string, string>
            {
                ["args_exit.old8"] = "import Args\nPrintLine(Args.GetArgs().Length.ToStr())\n"
            }
        },

        new("API-CLI-005-C3",
            new CliStep(0, "test", "--mode", "f", "log_test.old8")
            {
                Stdout = ["测试文件: log_test.old8", "✓ 通过", "测试汇总: 文件 1，用例 1，通过 1，失败 0"]
            },
            new CliStep(0, "test", "--mode", "il", "log_test.old8")
            {
                Stdout = ["测试文件: log_test.old8", "✓ 通过", "测试汇总: 文件 1，用例 1，通过 1，失败 0"]
            },
            new CliStep(0, "test", "--mode", "vm", "log_test.old8")
            {
                Stdout = ["测试文件: log_test.old8", "✓ 通过", "测试汇总: 文件 1，用例 1，通过 1，失败 0"]
            })
        {
            ScenarioIds = ["API-CLI-005:stdout_stderr"],
            Files = new Dictionary<string, string>
            {
                ["log_test.old8"] = """
                    import Log
                    Log.SetLevel("debug")
                    Log.SetFormat("json")
                    @test func t1() {
                        Assert.AssertEqual("debug", Log.GetLevel())
                        Assert.AssertEqual("json", Log.GetFormat())
                    }
                    """
            }
        }
    ];

    public static IEnumerable<object[]> CaseData() => CliContract.Rows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public async Task Cli_W6TestExperience(string caseId, CliContract contract)
    {
        Assert.Equal(caseId, contract.CaseId);
        await contract.VerifyAsync();
    }
}
