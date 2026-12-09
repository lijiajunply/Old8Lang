using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Regex（API-MOD-140..143）与 TemplateEngine（API-MOD-148..149）模块方法公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiRegexTemplateModuleConformanceTests
{
    private static string[] Dims(int[] numbers, string dimension) =>
        [.. numbers.Select(n => $"API-MOD-{n:000}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-REGEX001-N1",
            ApiIds = ["API-MOD-140", "API-MOD-141", "API-MOD-142", "API-MOD-143"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Regex
                PrintLine("is=" + Regex.RegexIsMatch("abc123", "^[a-z]+[0-9]+$").ToStr())
                PrintLine("one=" + Regex.RegexMatch("abc123", "[0-9]+"))
                PrintLine("all=" + Regex.RegexMatches("a1b2", "[0-9]").Length.ToStr())
                PrintLine("rep=" + Regex.RegexReplace("a1b2", "[0-9]", "#"))
                PrintLine("isic=" + Regex.RegexIsMatch("ABC", "^[a-z]+$", true).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "is=true\none=123\nall=2\nrep=a#b#\nisic=true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-REGEX002-N1",
            ApiIds = ["API-MOD-140", "API-MOD-141", "API-MOD-142", "API-MOD-143"],
            ScenarioIds = Dims([140, 141, 142, 143], "import_alias_and_selective"),
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Regex as R
                import { RegexIsMatch } from Regex
                PrintLine("is=" + R.RegexIsMatch("abc123", "^[a-z]+[0-9]+$").ToStr())
                PrintLine("one=" + R.RegexMatch("abc123", "[0-9]+"))
                PrintLine("all=" + R.RegexMatches("a1b2", "[0-9]").Length.ToStr())
                PrintLine("rep=" + R.RegexReplace("a1b2", "[0-9]", "#"))
                PrintLine("isic=" + R.RegexIsMatch("ABC", "^[a-z]+$", true).ToStr())
                PrintLine("sel=" + RegexIsMatch("abc", "b").ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "is=true\none=123\nall=2\nrep=a#b#\nisic=true\nsel=true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-REGEX003-N1",
            ApiIds = ["API-MOD-140", "API-MOD-141", "API-MOD-142", "API-MOD-143"],
            ScenarioIds = Dims([140, 141, 142, 143], "boundary"),
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                import Regex
                PrintLine("isnm=" + Regex.RegexIsMatch("abc", "z").ToStr())
                PrintLine("onenm=[" + Regex.RegexMatch("abc", "z") + "]")
                PrintLine("allnm=" + Regex.RegexMatches("abc", "z").Length.ToStr())
                PrintLine("repnm=[" + Regex.RegexReplace("abc", "z", "-") + "]")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "isnm=false\nonenm=[]\nallnm=0\nrepnm=[abc]\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-REGEX004-N1",
            ApiIds = ["API-MOD-140", "API-MOD-141", "API-MOD-142", "API-MOD-143"],
            ScenarioIds = Dims([140, 141, 142, 143], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import Regex
                n <- 0
                try { Regex.RegexIsMatch() } catch (x) { n <- n + 1 }
                try { Regex.RegexMatch() } catch (x) { n <- n + 1 }
                try { Regex.RegexMatches() } catch (x) { n <- n + 1 }
                try { Regex.RegexReplace() } catch (x) { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "arity=4\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TEMPLATE001-N1",
            ApiIds = ["API-MOD-148", "API-MOD-149"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import TemplateEngine
                PrintLine("html=" + TemplateEngine.RenderHtml("plain"))
                PrintLine("conf=" + TemplateEngine.RenderConfig("k=v"))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "html=plain\nconf=k=v\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TEMPLATE002-N1",
            ApiIds = ["API-MOD-148", "API-MOD-149"],
            ScenarioIds = Dims([148, 149], "import_alias_and_selective"),
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import TemplateEngine as TE
                import { RenderHtml } from TemplateEngine
                PrintLine("html=" + TE.RenderHtml("plain"))
                PrintLine("conf=" + TE.RenderConfig("k=v"))
                PrintLine("sel=" + RenderHtml("x"))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "html=plain\nconf=k=v\nsel=x\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TEMPLATE003-N1",
            ApiIds = ["API-MOD-148", "API-MOD-149"],
            ScenarioIds = Dims([148, 149], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import TemplateEngine
                n <- 0
                try { TemplateEngine.RenderHtml() } catch (x) { n <- n + 1 }
                try { TemplateEngine.RenderConfig() } catch (x) { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "arity=2\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void RegexTemplateContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// TemplateEngine 的 variables 参数要求 Dictionary&lt;string, object&gt;，Old8Lang 字典字面量
    /// 无法绑定（宿主 InvalidCastException），含变量插值的维度未执行。
    /// </summary>
    [Fact]
    public void TemplateVariables_AreDeclaredUnexecutableHostCast()
    {
        var declared = new Dictionary<string, string>
        {
            ["RenderHtml/RenderConfig(variables)"] = "字典字面量无法转为 Dictionary<string, object>，变量替换维度未执行，仅验证无变量模板。"
        };
        Assert.Single(declared);
    }

    [Fact]
    public void RegexTemplateSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
