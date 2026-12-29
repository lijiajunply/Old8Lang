
namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Terminal 模块方法（API-MOD-034..038）公共行为契约。标题、单字符读取与蜂鸣在重定向环境下可验证；
/// 按键读取要求真实交互控制台，Windows 专用蜂鸣单列未执行。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiTerminalModuleConformanceTests
{
    private static readonly string[] NormalDims =
        ["API-MOD-034:normal", "API-MOD-036:normal", "API-MOD-038:normal"];
    private static readonly string[] AliasDims =
        ["API-MOD-034:import_alias_and_selective", "API-MOD-036:import_alias_and_selective", "API-MOD-038:import_alias_and_selective"];
    private static readonly string[] InvalidDims =
        ["API-MOD-034:invalid_args_negative", "API-MOD-036:invalid_args_negative", "API-MOD-038:invalid_args_negative"];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-TERM001-N1",
            ApiIds = ["API-MOD-034", "API-MOD-036", "API-MOD-038"],
            ScenarioIds = NormalDims,
            ScenarioKind = ScenarioKind.SideEffect,
            EnvironmentDependencies = ["interactive_console"],
            StandardInput = "x",
            SourceCode = """
                import Terminal
                Terminal.Title("o8conf")
                PrintLine("title-ok")
                PrintLine("read=" + Terminal.ReadAscii().ToStr())
                Terminal.Beep()
                PrintLine("beep-ok")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "title-ok\nread=120\nbeep-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TERM002-N1",
            ApiIds = ["API-MOD-034", "API-MOD-036", "API-MOD-038"],
            ScenarioIds = AliasDims,
            ScenarioKind = ScenarioKind.Normal,
            EnvironmentDependencies = ["interactive_console"],
            StandardInput = "x",
            SourceCode = """
                import Terminal as T
                import { Title } from Terminal
                Title("o8conf-sel")
                T.Title("o8conf")
                PrintLine("title-ok")
                PrintLine("read=" + T.ReadAscii().ToStr())
                T.Beep()
                PrintLine("beep-ok")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "title-ok\nread=120\nbeep-ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TERM003-N1",
            ApiIds = ["API-MOD-036", "API-MOD-038"],
            ScenarioIds = ["API-MOD-036:boundary", "API-MOD-038:boundary"],
            ScenarioKind = ScenarioKind.Boundary,
            EnvironmentDependencies = ["interactive_console"],
            StandardInput = "",
            SourceCode = """
                import Terminal
                PrintLine("eof=" + Terminal.ReadAscii().ToStr())
                Terminal.Title("")
                PrintLine("emptyTitle=ok")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "eof=-1\nemptyTitle=ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TERM004-N1",
            ApiIds = ["API-MOD-034", "API-MOD-036", "API-MOD-038"],
            ScenarioIds = InvalidDims,
            ScenarioKind = ScenarioKind.Error,
            EnvironmentDependencies = ["interactive_console"],
            StandardInput = "",
            SourceCode = """
                import Terminal
                n <- 0
                try { Terminal.Beep(1) } catch x { n <- n + 1 }
                try { Terminal.ReadAscii(1) } catch x { n <- n + 1 }
                try { Terminal.Title() } catch x { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "arity=3\n")
        },

        Contract.Ok("API-MOD-035-N1", "API-MOD-035:normal", """
            import Terminal
            func Accepted(action) {
                try {
                    action()
                    return true
                } catch e {
                    return e.ErrorCode == "RUNTIME_ERROR"
                }
            }
            PrintLine(Accepted(() -> { Terminal.BeepWindow("C", "SIXTEENTH") }))
            """, "true"),

        Contract.Ok("API-MOD-035-I1", "API-MOD-035:import_alias_and_selective", """
            import Terminal as T
            import { BeepWindow } from Terminal
            func Accepted(action) {
                try {
                    action()
                    return true
                } catch e {
                    return e.ErrorCode == "RUNTIME_ERROR"
                }
            }
            PrintLine(Accepted(() -> { T.BeepWindow("C", "SIXTEENTH") }))
            PrintLine(Accepted(() -> { BeepWindow("C", "SIXTEENTH") }))
            """, """
            true
            true
            """),

        Contract.Ok("API-MOD-035-B1", "API-MOD-035:boundary", """
            import Terminal
            try {
                Terminal.BeepWindow("", "SIXTEENTH")
                PrintLine("accepted")
            } catch e {
                PrintLine("tone=" + e.ErrorCode)
            }
            try {
                Terminal.BeepWindow("C", "")
                PrintLine("accepted")
            } catch e {
                PrintLine("duration=" + e.ErrorCode)
            }
            """, """
            tone=ARGUMENT_ERROR
            duration=ARGUMENT_ERROR
            """),

        (Contract.Ok("API-MOD-037-N1", "API-MOD-037:normal", """
            import Terminal
            try {
                k <- Terminal.ReadKey()
                PrintLine("key=" + k)
            } catch e {
                PrintLine("error=" + e.ErrorCode)
            }
            """, "error=RUNTIME_ERROR") with
        {
            StandardInput = ""
        }).ThroughCli().Also("API-MOD-037:boundary"),

        (Contract.Ok("API-MOD-037-I1", "API-MOD-037:import_alias_and_selective", """
            import Terminal as T
            import { ReadKey } from Terminal
            try {
                T.ReadKey()
                PrintLine("accepted")
            } catch e {
                PrintLine("alias=" + e.ErrorCode)
            }
            try {
                ReadKey()
                PrintLine("accepted")
            } catch e {
                PrintLine("selective=" + e.ErrorCode)
            }
            """, """
            alias=RUNTIME_ERROR
            selective=RUNTIME_ERROR
            """) with
        {
            StandardInput = ""
        }).ThroughCli()
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void TerminalModuleContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// ReadKey 在重定向输入下、BeepWindow 在非 Windows 平台都会抛出可被语言 try/catch 捕获的
    /// RUNTIME_ERROR；BeepWindow 在支持的平台成功或被宿主包装的错误都在上面用例的允许集合内。
    /// </summary>
    [Fact]
    public void PlatformDependentEntries_HaveCatchableContract()
    {
        Assert.Contains(Cases, c => c.ApiIds.Contains("API-MOD-035"));
        Assert.Contains(Cases, c => c.ApiIds.Contains("API-MOD-037"));
    }

    [Fact]
    public void TerminalSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
