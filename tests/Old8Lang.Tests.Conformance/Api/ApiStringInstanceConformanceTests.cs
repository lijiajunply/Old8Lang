using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// String 实例方法（API-INS-094..114）公共行为契约：正常、边界、空串、非法输入与返回值/副作用。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiStringInstanceConformanceTests
{
    private const string ErrorAnchor = "Docs/MODE_SUPPORT.md#已知限制";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-INS-S001-N1",
            ApiIds = ["API-INS-094", "API-INS-095", "API-INS-096", "API-INS-097", "API-INS-098",
                "API-INS-099", "API-INS-100"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                s <- "Hello World"
                PrintLine("count=" + s.Count().ToStr())
                PrintLine("sub=" + s.Substring(1, 4) + "|sub2=" + s.Substring(6))
                PrintLine("replace=" + s.Replace("World", "O8"))
                sp <- "a,b,c".Split(",")
                PrintLine("split=" + sp.Count().ToStr() + ":" + sp[0] + sp[2])
                PrintLine("case=" + s.ToUpper() + "," + s.ToLower())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "count=11\nsub=ello|sub2=World\nreplace=Hello O8\nsplit=3:ac\ncase=HELLO WORLD,hello world\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-S002-N1",
            ApiIds = ["API-INS-101", "API-INS-102", "API-INS-103", "API-INS-104", "API-INS-105",
                "API-INS-106", "API-INS-107", "API-INS-108", "API-INS-109", "API-INS-110",
                "API-INS-111", "API-INS-112", "API-INS-113", "API-INS-114"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                s <- "Hello World"
                PrintLine("trim=" + "  x  ".Trim() + "|ts=" + "  x  ".TrimStart() + "|te=" + "  x  ".TrimEnd())
                PrintLine("contains=" + s.Contains("lo").ToStr() + "," + s.Contains("zz").ToStr())
                PrintLine("index=" + s.IndexOf("o").ToStr())
                PrintLine("startend=" + s.StartsWith("He").ToStr() + "," + s.EndsWith("ld").ToStr())
                PrintLine("pad=" + "x".PadLeft(3) + "|" + "x".PadRight(3, "*") + "|")
                PrintLine("reverse=" + "abc".Reverse())
                ca <- "ab".ToCharArray()
                PrintLine("chars=" + ca.Count().ToStr() + ":" + ca[0].ToStr() + ca[1].ToStr())
                PrintLine("repeat=" + "ab".Repeat(3))
                PrintLine("b64=" + "hi".ToBase64() + "|from=" + "aGk=".FromBase64())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "trim=x|ts=x  |te=  x\ncontains=true,false\nindex=4\nstartend=true,true\npad=  x|x**|\nreverse=cba\nchars=2:ab\nrepeat=ababab\nb64=aGk=|from=hi\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-S003-N1",
            ApiIds = ["API-INS-094", "API-INS-095", "API-INS-096", "API-INS-097", "API-INS-098",
                "API-INS-099", "API-INS-100", "API-INS-101", "API-INS-102", "API-INS-103",
                "API-INS-104", "API-INS-105", "API-INS-106", "API-INS-107", "API-INS-108",
                "API-INS-109", "API-INS-110", "API-INS-111", "API-INS-112", "API-INS-113",
                "API-INS-114"],
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                s <- "abc"
                PrintLine("sub0=" + s.Substring(0))
                PrintLine("sub3=[" + s.Substring(3) + "]")
                PrintLine("sub12=" + s.Substring(1, 2))
                PrintLine("subFull=" + s.Substring(0, 3))
                PrintLine("subLen0=[" + s.Substring(0, 0) + "]")
                PrintLine("countOne=" + "x".Count().ToStr() + "|charsOne=" + "x".ToCharArray().Count().ToStr())
                PrintLine("lowerOne=" + "A".ToLower() + "|upperOne=" + "a".ToUpper())
                PrintLine("trimAll=[" + "   ".Trim() + "]|tsAll=[" + "   ".TrimStart() + "]|teAll=[" + "   ".TrimEnd() + "]")
                PrintLine("containsWhole=" + s.Contains("abc").ToStr() + "|startsWhole=" + s.StartsWith("abc").ToStr() + "|endsWhole=" + s.EndsWith("abc").ToStr())
                PrintLine("indexFirst=" + s.IndexOf("a").ToStr() + "|indexLast=" + s.IndexOf("c").ToStr() + "|indexNone=" + s.IndexOf("z").ToStr())
                PrintLine("pad0=[" + "x".PadLeft(0) + "]|padEq=[" + "ab".PadLeft(2) + "][" + "ab".PadRight(2, "*") + "]")
                PrintLine("reverseOne=" + "q".Reverse() + "|repeat0=[" + "ab".Repeat(0) + "]|repeatOne=" + "ab".Repeat(1))
                PrintLine("replaceEmpty=" + "aaa".Replace("a", ""))
                PrintLine("splitEmpty=" + "abc".Split("").Count().ToStr())
                PrintLine("b64One=" + "a".ToBase64() + "|fromOne=" + "YQ==".FromBase64())
                PrintLine("unicodeUpper=" + "héllo wörld".ToUpper())
                PrintLine("emojiCount=" + "😀a".Count().ToStr())
                PrintLine("cnSub=" + "你好世界".Substring(1, 2))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "sub0=abc\nsub3=[]\nsub12=bc\nsubFull=abc\nsubLen0=[]\ncountOne=1|charsOne=1\nlowerOne=a|upperOne=A\ntrimAll=[]|tsAll=[]|teAll=[]\ncontainsWhole=true|startsWhole=true|endsWhole=true\nindexFirst=0|indexLast=2|indexNone=-1\npad0=[x]|padEq=[ab][ab]\nreverseOne=q|repeat0=[]|repeatOne=ab\nreplaceEmpty=\nsplitEmpty=1\nb64One=YQ==|fromOne=a\nunicodeUpper=HÉLLO WÖRLD\nemojiCount=3\ncnSub=好世\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-S004-N1",
            ApiIds = ["API-INS-094", "API-INS-095", "API-INS-096", "API-INS-097", "API-INS-098", "API-INS-099",
                "API-INS-100", "API-INS-101", "API-INS-102", "API-INS-103", "API-INS-104",
                "API-INS-105", "API-INS-106", "API-INS-107", "API-INS-108", "API-INS-109",
                "API-INS-110", "API-INS-111", "API-INS-112", "API-INS-113", "API-INS-114"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds =
            [
                "API-INS-094:empty_or_null_negative", "API-INS-095:empty_or_null_negative",
                "API-INS-096:empty_or_null_negative",
                "API-INS-097:empty_or_null_negative", "API-INS-098:empty_or_null_negative",
                "API-INS-099:empty_or_null_negative", "API-INS-100:empty_or_null_negative",
                "API-INS-101:empty_or_null_negative", "API-INS-102:empty_or_null_negative",
                "API-INS-103:empty_or_null_negative", "API-INS-104:empty_or_null_negative",
                "API-INS-105:empty_or_null_negative", "API-INS-106:empty_or_null_negative",
                "API-INS-107:empty_or_null_negative", "API-INS-108:empty_or_null_negative",
                "API-INS-109:empty_or_null_negative", "API-INS-110:empty_or_null_negative",
                "API-INS-111:empty_or_null_negative", "API-INS-112:empty_or_null_negative",
                "API-INS-113:empty_or_null_negative", "API-INS-114:empty_or_null_negative"
            ],
            SourceCode = """
                s <- ""
                PrintLine("count=" + s.Count().ToStr())
                PrintLine("trim=[" + s.Trim() + "]")
                PrintLine("ts=[" + s.TrimStart() + "]|te=[" + s.TrimEnd() + "]")
                PrintLine("contains=" + s.Contains("a").ToStr() + "," + s.Contains("").ToStr())
                PrintLine("startend=" + s.StartsWith("").ToStr() + "," + s.EndsWith("").ToStr())
                PrintLine("index=" + s.IndexOf("a").ToStr() + "," + s.IndexOf("").ToStr())
                PrintLine("split=" + s.Split(",").Count().ToStr())
                PrintLine("sub0=[" + s.Substring(0) + "]")
                PrintLine("subLen0=[" + s.Substring(0, 0) + "]")
                PrintLine("replace=[" + s.Replace("a", "b") + "]")
                PrintLine("case=[" + s.ToUpper() + s.ToLower() + "]")
                PrintLine("pad=[" + s.PadLeft(2) + "][" + s.PadRight(2, "*") + "]")
                PrintLine("reverse=[" + s.Reverse() + "]")
                PrintLine("chars=" + s.ToCharArray().Count().ToStr())
                PrintLine("repeat=" + s.Repeat(3).Count().ToStr())
                PrintLine("b64=[" + s.ToBase64() + "][" + "".FromBase64() + "]")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "count=0\ntrim=[]\nts=[]|te=[]\ncontains=false,true\nstartend=true,true\nindex=-1,0\nsplit=1\nsub0=[]\nsubLen0=[]\nreplace=[]\ncase=[]\npad=[  ][**]\nreverse=[]\nchars=0\nrepeat=0\nb64=[][]\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-S005-N1",
            ApiIds = ["API-INS-095", "API-INS-096"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-INS-095:empty_or_null_negative", "API-INS-096:empty_or_null_negative"],
            KnownDefectLink = "changes/Todo.md",
            SourceCode = """
                s <- "abc"
                PrintLine(s.Substring(5))
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ARGUMENT_ERROR",
                exceptionTypeName: "ArgumentError",
                messageContains: ["超出范围"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // IL 把原生调用的越界异常统一包装为 RUNTIME_ERROR/Old8Exception，消息保留 .NET 原文。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "RUNTIME_ERROR",
                    exceptionTypeName: "Old8Exception",
                    messageContains: ["startIndex"],
                    differenceDocAnchor: ErrorAnchor)
            }
        },
        new ConformanceCase
        {
            CaseId = "API-INS-S006-N1",
            ApiIds = ["API-INS-094", "API-INS-095", "API-INS-096", "API-INS-097", "API-INS-098", "API-INS-099",
                "API-INS-100", "API-INS-101", "API-INS-102", "API-INS-103", "API-INS-104",
                "API-INS-105", "API-INS-106", "API-INS-107", "API-INS-108", "API-INS-109",
                "API-INS-110", "API-INS-111", "API-INS-112", "API-INS-113", "API-INS-114"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                s <- " abc "
                t <- s.Trim()
                u <- s.ToUpper()
                r <- s.Replace("a", "z")
                parts <- s.Split("b")
                PrintLine("orig=[" + s + "]|t=[" + t + "]|u=[" + u + "]|r=[" + r + "]|parts=" + parts.Count().ToStr())
                PrintLine("types=" + (s.Count() + 1).ToStr() + "," + s.Contains("a").ToStr() + "," + s.Substring(1, 2) + "," + s.ToCharArray().Count().ToStr())
                PrintLine("concat=" + (t + "!") + "|repeat=" + "ab".Repeat(2) + "|b64=" + "hi".ToBase64() + "|round=" + "aGk=".FromBase64())
                PrintLine("sub1=[" + s.Substring(1) + "]|lower=[" + s.ToLower() + "]|idx=" + s.IndexOf("b").ToStr())
                PrintLine("swe=" + s.StartsWith(" ").ToStr() + "," + s.EndsWith(" ").ToStr())
                PrintLine("pad=[" + s.PadLeft(7) + "][" + s.PadRight(7, "*") + "]")
                PrintLine("trimmed=[" + s.TrimStart() + "][" + s.TrimEnd() + "]")
                PrintLine("rev=[" + s.Reverse() + "]")
                """,
            ObservedGlobals = ["s", "t", "u", "r"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "orig=[ abc ]|t=[abc]|u=[ ABC ]|r=[ zbc ]|parts=2\ntypes=6,true,ab,5\nconcat=abc!|repeat=abab|b64=aGk=|round=hi\nsub1=[abc ]|lower=[ abc ]|idx=2\nswe=true,true\npad=[   abc ][ abc **]\ntrimmed=[abc ][ abc]\nrev=[ cba ]\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["s"] = ObservedValue.String(" abc "),
                    ["t"] = ObservedValue.String("abc"),
                    ["u"] = ObservedValue.String(" ABC "),
                    ["r"] = ObservedValue.String(" zbc ")
                })
        },
        new ConformanceCase
        {
            CaseId = "API-INS-S002-B1",
            ApiIds = ["API-INS-103"],
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                s <- "Hello World"
                PrintLine("nf=" + s.IndexOf("xyz").ToStr() + "|hit=" + s.IndexOf("World").ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "nf=-1|hit=6\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void StringInstanceContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void StringSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
