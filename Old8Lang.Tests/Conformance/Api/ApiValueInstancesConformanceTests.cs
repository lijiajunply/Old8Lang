using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Char / ValueType / TypeValue / LockedVariable 实例契约（API-INS-261..293、API-LCK-001..007）。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiValueInstancesConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-INS-C001-N1",
            ApiIds = ["API-INS-261", "API-INS-262", "API-INS-263", "API-INS-264", "API-INS-265",
                "API-INS-266", "API-INS-267", "API-INS-268", "API-INS-269", "API-INS-270",
                "API-INS-271", "API-INS-272", "API-INS-273", "API-INS-274"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("upper=" + 'a'.ToUpper() + "|lower=" + 'A'.ToLower())
                PrintLine("digit=" + '5'.IsDigit().ToStr() + "," + 'a'.IsDigit().ToStr())
                PrintLine("letter=" + 'a'.IsLetter().ToStr() + "," + '5'.IsLetter().ToStr())
                PrintLine("ws=" + ' '.IsWhiteSpace().ToStr())
                PrintLine("caseflags=" + 'A'.IsUpper().ToStr() + "," + 'a'.IsLower().ToStr())
                PrintLine("lodd=" + 'a'.IsLetterOrDigit().ToStr() + "," + '5'.IsLetterOrDigit().ToStr())
                PrintLine("punct=" + '!'.IsPunctuation().ToStr() + "," + 'a'.IsPunctuation().ToStr())
                PrintLine("symbol=" + '+'.IsSymbol().ToStr() + "," + 'a'.IsSymbol().ToStr())
                PrintLine("control=" + '\n'.IsControl().ToStr())
                PrintLine("int=" + 'A'.ToInt().ToStr())
                PrintLine("numeric=" + '7'.GetNumericValue().ToStr())
                PrintLine("cmp=" + 'a'.CompareTo('b').ToStr() + "," + 'b'.CompareTo('a').ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "upper=A|lower=a\ndigit=true,false\nletter=true,false\nws=true\ncaseflags=true,true\nlodd=true,true\npunct=true,false\nsymbol=true,false\ncontrol=true\nint=65\nnumeric=7\ncmp=-1,1\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-V001-N1",
            ApiIds = ["API-INS-284", "API-INS-285", "API-INS-286", "API-INS-287", "API-INS-288",
                "API-INS-289", "API-INS-290", "API-INS-291", "API-INS-292", "API-INS-293"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("int=" + (42).ToInt().ToStr() + "|double=" + (3.9).ToDouble().ToStr())
                PrintLine("bool=" + (0).ToBool().ToStr() + "," + (1).ToBool().ToStr())
                PrintLine("char=" + (65).ToChar().ToStr())
                PrintLine("str=" + (42).ToStr() + "," + (3.5).ToStr())
                PrintLine("hash=" + (42).ToHash().ToStr() + "," + (42).ToHash().ToStr())
                PrintLine("type=" + (42).ToType().ToStr())
                PrintLine("equal=" + (42).Equal(42).ToStr() + "," + (42).Equal(43).ToStr())
                PrintLine("sqrt=" + (16).Sqrt().ToStr() + "," + (2.25).Sqrt().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "int=42|double=3.9\nbool=false,true\nchar=A\nstr=42,3.5\nhash=42,42\ntype=Int\nequal=true,false\nsqrt=4,1.5\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T001-N1",
            ApiIds = ["API-INS-275", "API-INS-276", "API-INS-277", "API-INS-278", "API-INS-279",
                "API-INS-280", "API-INS-281", "API-INS-282", "API-INS-283"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Foo {
                    public x:int <- 1
                    public func bar() -> int { return this.x + 1 }
                }
                t <- TypeOf(Foo())
                PrintLine("methods=" + t.GetMethodNames().Join(","))
                PrintLine("fields=" + t.GetFieldNames().Join(","))
                PrintLine("base=" + t.GetBaseType().ToStr())
                PrintLine("interfaces=" + t.GetInterfaces().Count().ToStr())
                PrintLine("class=" + t.IsClass().ToStr())
                PrintLine("interface=" + t.IsInterface().ToStr())
                PrintLine("primitive=" + t.IsPrimitive().ToStr() + "," + TypeOf(42).IsPrimitive().ToStr())
                PrintLine("generic=" + t.IsGeneric().ToStr())
                PrintLine("assign=" + t.IsAssignableFrom(t).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "methods=bar\nfields=x\nbase=null\ninterfaces=0\nclass=true\ninterface=false\nprimitive=false,true\ngeneric=false\nassign=true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-LCK-001-N1",
            ApiIds = ["API-LCK-001", "API-LCK-002", "API-LCK-003", "API-LCK-004", "API-LCK-005",
                "API-LCK-006", "API-LCK-007"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                lv <- Lock(10)
                PrintLine("value=" + lv.Value.ToStr())
                PrintLine("get=" + lv.Get().ToStr())
                lv.Set(20)
                PrintLine("set=" + lv.Get().ToStr())
                lv.Update((x) -> x + 5)
                PrintLine("update=" + lv.Get().ToStr())
                lv.Increment()
                PrintLine("inc=" + lv.Get().ToStr())
                lv.Decrement()
                PrintLine("dec=" + lv.Get().ToStr())
                lv.Add(10)
                PrintLine("add=" + lv.Get().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "value=10\nget=10\nset=20\nupdate=25\ninc=26\ndec=25\nadd=35\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ValueInstanceContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ValueInstanceSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
