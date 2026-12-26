using System.Text;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 命令行参数契约（API-CLI-001 至 004）：真实进程的退出码、标准输出、标准错误与产物。
/// 预期取自 Docs/CLI_GUIDE.md。
/// </summary>
[Trait("Category", "Conformance")]
public class ApiCliContractTests
{
    private const string TwoStreams = """
        PrintLine("out")
        Error("err")
        """;

    private const string Add = """
        func add(a:int, b:int):int { return a + b }
        PrintLine(add(2, 3))
        """;

    private const string Throws = """
        PrintLine("before")
        throw "boom"
        """;

    private const string BySymbol = """
        #if FLAG
        PrintLine("flag")
        #else
        PrintLine("none")
        #endif
        """;

    private const string Timing = "------------------\nParser Build Time";

    private static readonly Dictionary<string, string> Scripts = new()
    {
        ["streams.old8"] = TwoStreams, ["add.old8"] = Add, ["throws.old8"] = Throws, ["symbol.old8"] = BySymbol,
        ["syntax.old8"] = "x <- ", ["divide.old8"] = "x <- 0\nPrintLine(1 / x)"
    };

    private static readonly Dictionary<string, string> Package = new()
    {
        ["pkg/o8package.json"] = """
            {"name": "demo", "version": "1.0.0", "author": "tester", "description": "d", "main": "index.old8"}
            """,
        ["pkg/index.old8"] = "func one() { return 1 }",
        ["empty/readme.txt"] = "没有 o8package.json"
    };

    public static IReadOnlyList<CliContract> Cases { get; } =
    [
        new("API-CLI-001-C1",
            new CliStep(0, "-f", "streams.old8") { ExactStdout = "out\n", Stderr = "err\n" },
            new CliStep(0, "-il", "streams.old8") { Stdout = ["out\n" + Timing], Stderr = "err\n" },
            new CliStep(0, "-c", "streams.old8") { Stdout = ["out\n" + Timing], Stderr = "err\n" },
            new CliStep(0, "-vm", "streams.old8") { Stdout = ["out\n" + Timing], Stderr = "err\n" },
            // 只解析，不执行：标准错误为空。
            new CliStep(0, "-s", "streams.old8") { Stdout = ["Syntax Test Result"] })
        {
            ScenarioIds = ["API-CLI-001:stdout_stderr"],
            Files = Scripts
        },

        new("API-CLI-001-C2",
            new CliStep(0, "-f", "symbol.old8") { ExactStdout = "none\n" },
            new CliStep(0, "-f", "symbol.old8", "-D", "FLAG") { ExactStdout = "flag\n" },
            new CliStep(0, "-il", "symbol.old8", "-D", "FLAG") { Stdout = ["flag\n" + Timing] },
            new CliStep(0, "-vm", "symbol.old8", "-D", "FLAG") { Stdout = ["flag\n" + Timing] },
            new CliStep(0, "-f", "add.old8", "-d") { Stdout = ["5\n"] },
            new CliStep(0, "-il", "add.old8", "--log-level", "error") { Stdout = ["5\n" + Timing] })
        {
            ScenarioIds = ["API-CLI-001:stdout_stderr"],
            Files = Scripts
        },

        new("API-CLI-001-C3",
            new CliStep(0, "-f", "add.old8") { ExactStdout = "5\n" },
            new CliStep(1, "-f", "throws.old8") { Stdout = ["before\n", "boom"] },
            new CliStep(1, "-il", "throws.old8") { Stdout = ["before\n", "boom"] },
            new CliStep(1, "-vm", "throws.old8") { Stdout = ["before\n", "boom"] },
            new CliStep(1, "-f", "syntax.old8") { Stdout = ["[SYNTAX_ERROR]", "syntax.old8(1:"] },
            new CliStep(1, "-il", "syntax.old8") { Stdout = ["[SYNTAX_ERROR]", "syntax.old8(1:"] },
            new CliStep(1, "-vm", "syntax.old8") { Stdout = ["[SYNTAX_ERROR]", "syntax.old8(1:"] },
            new CliStep(1, "-s", "syntax.old8") { Stdout = ["syntax.old8(1:", "[O8-SYN-001]"] })
        {
            ScenarioIds = ["API-CLI-001:exit_code"],
            Files = Scripts
        },

        new("API-CLI-001-C4",
            new CliStep(1, "-f") { Stdout = ["缺少文件参数", "使用: Old8Lang.App -f"] },
            new CliStep(1, "-il") { Stdout = ["缺少文件参数", "使用: Old8Lang.App -il"] },
            new CliStep(1, "-c") { Stdout = ["缺少文件参数", "使用: Old8Lang.App -il"] },
            new CliStep(1, "-vm") { Stdout = ["缺少文件参数", "使用: Old8Lang.App -vm"] },
            new CliStep(1, "-s") { Stdout = ["缺少文件参数", "使用: Old8Lang.App -s"] },
            new CliStep(1, "-f", "add.old8", "--type-check") { Stdout = ["--type-check 缺少取值"], NotInStdout = ["5\n"] },
            new CliStep(1, "--nope") { Stdout = ["未知命令 '--nope'"] })
        {
            ScenarioIds = ["API-CLI-001:arg_validation_negative"],
            Files = Scripts
        },

        new("API-CLI-002-C1",
            new CliStep(0, "-compile", "add.old8", "add.o8c")
            {
                Stdout = ["编译成功: add.o8c", "add(a, b)"], NotInStdout = ["\n5\n"],
                Produces = new Dictionary<string, string?> { ["add.o8c"] = null }
            },
            new CliStep(0, "-execute", "add.o8c") { Stdout = ["\n5\n", "Execution Time"] },
            new CliStep(0, "-compile", "streams.old8", "streams.o8c") { Stdout = ["编译成功"] },
            new CliStep(0, "-execute", "streams.o8c") { Stdout = ["\nout\n"], Stderr = "err\n" },
            new CliStep(0, "build-dll", "streams.old8", "-o", "dist/app.dll")
            {
                Stdout = ["CLI DLL 编译成功"],
                Produces = new Dictionary<string, string?> { ["dist/app.dll"] = null, ["dist/app.pdb"] = null, ["dist/app.runtimeconfig.json"] = null }
            },
            // 产物由 dotnet 直接运行，不经过 Old8Lang.App。
            new CliStep(0) { Assembly = "dist/app.dll", ExactStdout = "out\n", Stderr = "err\n" })
        {
            ScenarioIds = ["API-CLI-002:stdout_stderr"],
            Files = Scripts
        },

        new("API-CLI-002-C2",
            new CliStep(0, "-compile", "throws.old8", "throws.o8c") { Stdout = ["编译成功"], NotInStdout = ["before"] },
            new CliStep(1, "-execute", "throws.o8c") { Stdout = ["before\n", "boom"] },
            // 从字节码执行时，错误仍指向源码第 2 行（CMD-036）
            new CliStep(0, "-compile", "divide.old8", "divide.o8c") { Stdout = ["编译成功"] },
            new CliStep(1, "-execute", "divide.o8c")
            {
                Stdout = ["[ZERO_DIVISION_ERROR]", "位置:", " 2:"], NotInStdout = [" 0:0"]
            },
            new CliStep(1, "-compile", "syntax.old8", "syntax.o8c") { Stdout = ["[SYNTAX_ERROR]"], Absent = ["syntax.o8c"] },
            new CliStep(1, "build-dll", "syntax.old8", "-o", "syntax.dll") { Stdout = ["[SYNTAX_ERROR]"], Absent = ["syntax.dll"] })
        {
            ScenarioIds = ["API-CLI-002:exit_code"],
            Files = Scripts
        },

        new("API-CLI-002-C3",
            new CliStep(1, "-compile", "add.old8") { Stdout = ["缺少参数", "使用: Old8Lang.App -compile"] },
            new CliStep(1, "-compile", "add.txt", "add.o8c") { Stdout = ["不支持的输入文件扩展名: .txt"], Absent = ["add.o8c"] },
            new CliStep(1, "-compile", "missing.old8", "add.o8c") { Stdout = ["输入文件不存在: missing.old8"], Absent = ["add.o8c"] },
            new CliStep(1, "-execute") { Stdout = ["缺少文件参数", "使用: Old8Lang.App -execute"] },
            new CliStep(1, "-execute", "missing.o8c") { Stdout = ["文件不存在: missing.o8c"] },
            new CliStep(1, "-execute", "junk.o8c") { Stdout = ["无效的字节码文件格式"] },
            new CliStep(1, "build-dll") { Stdout = ["使用: Old8Lang.App build-dll"] },
            new CliStep(1, "build-dll", "missing.old8") { Stdout = ["输入文件不存在: missing.old8"] },
            new CliStep(1, "build-dll", "add.old8", "--type") { Stdout = ["--type 缺少参数"], Absent = ["add.dll"] },
            new CliStep(1, "build-dll", "add.old8", "--type", "zip") { Stdout = ["不支持的输出类型: zip"], Absent = ["add.dll"] },
            new CliStep(1, "build-dll", "add.old8", "--nope") { Stdout = ["未知选项 '--nope'"], Absent = ["add.dll"] })
        {
            ScenarioIds = ["API-CLI-002:arg_validation_negative"],
            Files = new Dictionary<string, string>(Scripts) { ["add.txt"] = Add, ["junk.o8c"] = "junk" }
        },

        new("API-CLI-003-C1",
            new CliStep(0, "-f", "add.old8", "--perf") { Stdout = ["5\n", "Old8Lang 性能报告", "执行时间"] },
            new CliStep(0, "-f", "add.old8", "--perf", "--perf-output", "report.json")
            {
                Stdout = ["5\n", "report.json"], NotInStdout = ["执行时间"],
                Produces = new Dictionary<string, string?> { ["report.json"] = null }
            },
            new CliStep(0, "-vm", "add.old8", "--profile") { Stdout = ["5\n", "虚拟机性能分析报告", "add", "指令执行统计"] },
            // 反汇编在执行之前打印。
            new CliStep(0, "-vm", "add.old8", "--disasm") { Stdout = ["字节码反汇编", "Function: add", "Return", "\n5\n"] },
            new CliStep(0, "-il", "add.old8", "--disasm") { Stdout = ["=== IL 反汇编 ===", "PrintLine(add(2, 3))", "ret", "=== IL 反汇编结束 ===", "\n5\n"] },
            new CliStep(0, "--dap")
            {
                StandardInput = Dap("""{"seq":1,"type":"request","command":"initialize","arguments":{"adapterID":"old8"}}""") +
                                Dap("""{"seq":2,"type":"request","command":"disconnect","arguments":{}}"""),
                Stdout = ["Content-Length: ", "\"request_seq\":1,\"success\":true,\"command\":\"initialize\"", "\"request_seq\":2,\"success\":true,\"command\":\"disconnect\""]
            })
        {
            ScenarioIds = ["API-CLI-003:stdout_stderr"],
            Files = Scripts
        },

        new("API-CLI-003-C2",
            new CliStep(0, "-vm", "add.old8", "--profile") { Stdout = ["5\n"] },
            new CliStep(1, "-f", "throws.old8", "--perf") { Stdout = ["before\n", "boom"] },
            new CliStep(1, "-il", "throws.old8", "--disasm") { Stdout = ["=== IL 反汇编结束 ===", "before\n", "boom"] },
            new CliStep(1, "-vm", "throws.old8", "--profile") { Stdout = ["before\n", "boom"] })
        {
            ScenarioIds = ["API-CLI-003:exit_code"],
            Files = Scripts
        },

        new("API-CLI-003-C3",
            new CliStep(1, "--dap", "--listen", "abc") { ExactStdout = "", Stderr = "[Old8Lang DAP] 无效端口: abc\n" },
            // 绑定非回环地址必须提供令牌。
            new CliStep(1, "--dap", "--listen", "0.0.0.0:4711")
            {
                ExactStdout = "", Stderr = "[Old8Lang DAP] 安全限制：绑定非回环地址时必须使用 --auth-token 指定访问令牌。\n"
            },
            new CliStep(1, "-il", "add.old8", "--perf-output") { Stdout = ["--perf-output 需要一个报告文件路径"], NotInStdout = ["5\n"] },
            new CliStep(1, "profile") { Stdout = ["缺少子命令"] },
            new CliStep(1, "profile", "nope") { Stdout = ["未知子命令 'nope'"] },
            new CliStep(1, "profile", "start", "missing.old8") { Stdout = ["文件不存在: missing.old8"] })
        {
            ScenarioIds = ["API-CLI-003:arg_validation_negative"],
            Files = Scripts
        },

        new("API-CLI-004-C1",
            new CliStep(0, "init", "-y")
            {
                Stdout = ["项目初始化完成"],
                Produces = new Dictionary<string, string?> { ["o8package.json"] = null, ["src/main.old8"] = null, ["tests/test_main.old8"] = null }
            },
            new CliStep(0, "run", "start") { Stdout = ["运行脚本: start", "Hello, Old8Lang!\n2 + 3 = 5\n"] },
            new CliStep(0, "env", "list") { Stdout = ["可用环境:", "* development", "production", "当前环境: development"] })
        {
            ScenarioIds = ["API-CLI-004:stdout_stderr"]
        },

        new("API-CLI-004-C2",
            new CliStep(0, "pack", "pkg", "-v") { Stdout = ["包名称: demo", "包版本: 1.0.0"], Absent = ["demo.o8pkg"] },
            new CliStep(0, "pack", "pkg", "-o", "demo.o8pkg")
            {
                Stdout = ["打包完成"], Produces = new Dictionary<string, string?> { ["demo.o8pkg"] = null }
            },
            new CliStep(0, "cert", "generate", "-n", "Dev", "-o", "dev.pfx", "-p", "pw")
            {
                Stdout = ["证书生成成功", "Subject: CN=Dev"], Produces = new Dictionary<string, string?> { ["dev.pfx"] = null }
            },
            new CliStep(0, "sign", "demo.o8pkg", "-c", "dev.pfx", "-p", "pw")
            {
                Stdout = ["签名完成", "算法: RSA-SHA256", "签名者: Dev"], Produces = new Dictionary<string, string?> { ["demo.o8pkg.sig"] = null }
            },
            new CliStep(0, "verify", "demo.o8pkg") { Stdout = ["签名验证通过", "签名者: Dev"] },
            // 用另一个包的签名验证，必须失败。
            new CliStep(0, "pack", "other", "-o", "other.o8pkg") { Stdout = ["打包完成"] },
            new CliStep(1, "verify", "other.o8pkg", "-s", "demo.o8pkg.sig") { Stdout = ["签名验证失败"], NotInStdout = ["签名验证通过"] },
            new CliStep(0, "publish", "--local-only", "--no-sign") { Stdout = ["本地打包完成"] },
            // 仓库不可达时安装失败，不能返回成功。
            new CliStep(1, "install", "missing-pkg") { Stdout = ["missing-pkg", "Network error"] })
        {
            ScenarioIds = ["API-CLI-004:exit_code", "API-CLI-004:stdout_stderr"],
            Files = new Dictionary<string, string>(Package)
            {
                ["other/o8package.json"] = """{"name": "other", "version": "2.0.0", "author": "tester", "description": "d", "main": "index.old8"}""",
                ["other/index.old8"] = "func two() { return 2 }",
                ["o8package.json"] = """{"name": "root", "version": "1.0.0", "author": "tester", "description": "d", "main": "index.old8"}""",
                ["index.old8"] = "PrintLine(1)"
            }
        },

        new("API-CLI-004-C3",
            new CliStep(1, "run") { Stdout = ["缺少参数"] },
            new CliStep(1, "pack") { Stdout = ["缺少源路径参数"] },
            new CliStep(1, "pack", "missing") { Stdout = ["源路径不存在"] },
            new CliStep(1, "pack", "empty") { Stdout = ["包结构验证失败", "o8package.json"] },
            new CliStep(1, "sign") { Stdout = ["缺少包文件路径参数"] },
            new CliStep(1, "sign", "missing.o8pkg") { Stdout = ["包文件不存在"] },
            new CliStep(1, "cert", "nope") { Stdout = ["未知子命令 'nope'"] },
            new CliStep(1, "cert", "generate") { Stdout = ["必须指定证书名称"], Absent = ["certificate.pfx"] },
            new CliStep(1, "env") { Stdout = ["缺少子命令"] },
            new CliStep(1, "env", "nope") { Stdout = ["未知的子命令: nope"] },
            new CliStep(1, "env", "list") { Stdout = ["未找到项目根目录"] })
        {
            ScenarioIds = ["API-CLI-004:arg_validation_negative"],
            Files = Package
        }
    ];

    private static string Dap(string message) => $"Content-Length: {Encoding.UTF8.GetByteCount(message)}\r\n\r\n{message}";

    public static IEnumerable<object[]> CaseData() => CliContract.Rows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public async Task Cli_MatchesGuide(string caseId, CliContract contract)
    {
        Assert.Equal(caseId, contract.CaseId);
        await contract.VerifyAsync();
    }
}
