using Old8Lang.Testing;

namespace Old8Lang.Tests.Parser.Infrastructure;

public class TestDiscoveryTests
{
    private const string Source = """
                            TestRunner.Clear()

                            TestRunner.Describe("calculator", () -> {
                                TestRunner.It("adds", () -> {
                                    Assert.Equal(5, 2 + 3)
                                })
                                TestRunner.Test("subtracts", () -> {
                                    Assert.Equal(1, 3 - 2)
                                })
                            })

                            TestRunner.Describe("duplicate", () -> {
                                TestRunner.It("same", () -> { })
                                TestRunner.It("same", () -> { })
                            })
                            """;

    [Fact]
    public void Discover_RecognizesLiteralDescribeItAndTestAlias()
    {
        var cases = TestDiscovery.Discover(Source, "tests/test_main.old8");

        Assert.Equal(4, cases.Count);
        Assert.Equal(("calculator", "adds"), (cases[0].SuiteName, cases[0].CaseName));
        Assert.Equal(("calculator", "subtracts"), (cases[1].SuiteName, cases[1].CaseName));
        Assert.Equal(("duplicate", "same"), (cases[2].SuiteName, cases[2].CaseName));
        Assert.Equal(("duplicate", "same"), (cases[3].SuiteName, cases[3].CaseName));
        Assert.True(cases[2].CasePosition.Line < cases[3].CasePosition.Line);
        Assert.Equal(cases[0].SuitePosition, cases[1].SuitePosition);
        Assert.NotEqual(cases[0].SuitePosition, cases[2].SuitePosition);
    }

    [Fact]
    public void BuildCaseId_DistinguishesDuplicateNamesByPosition()
    {
        var cases = TestDiscovery.Discover(Source, "tests/test_main.old8");

        var first = TestDiscovery.BuildCaseId("tests/test_main.old8", cases[2]);
        var second = TestDiscovery.BuildCaseId("tests/test_main.old8", cases[3]);
        Assert.NotEqual(first, second);
        Assert.StartsWith("tests/test_main.old8:", first);
        Assert.EndsWith(":duplicate/same", first);
    }

    [Fact]
    public void Discover_RecognizesEachAsSingleParameterizedDeclaration()
    {
        var cases = TestDiscovery.Discover("""
                                           TestRunner.Describe("math", () -> {
                                               TestRunner.Each("adds", [[1, 2, 3], [2, 2, 4]], (a, b, sum) -> {
                                                   Assert.Equal(sum, a + b)
                                               })
                                               TestRunner.It("adds", () -> { })
                                               TestRunner.Each("adds" + "!", [1], (a) -> { })
                                               TestRunner.Each(name, [1], (a) -> { })
                                           })
                                           """);

        Assert.Equal(["adds", "adds", "adds"], cases.Select(item => item.CaseName));
        Assert.Equal([true, false, true], cases.Select(item => item.IsParameterized));
        var id = TestDiscovery.BuildCaseId("tests/a.old8", cases[0]);
        Assert.Equal("tests/a.old8:2:20:math/adds", id);
        Assert.Equal("tests/a.old8:2:20:math/adds#2", TestDiscovery.BuildDataCaseId(id, 2));
    }

    [Fact]
    public void Discover_IgnoresDynamicRegistrationsAndTopLevelIt()
    {
        var code = """
                   TestRunner.It("outside suite", () -> { })
                   name <- "dynamic suite"
                   TestRunner.Describe(name, () -> {
                       TestRunner.It("inside dynamic suite", () -> { })
                   })
                   caseName <- "dynamic case"
                   TestRunner.Describe("static suite", () -> {
                       TestRunner.It(caseName, () -> { })
                       TestRunner.It("literal case", () -> { })
                   })
                   """;

        var cases = TestDiscovery.Discover(code);

        var only = Assert.Single(cases);
        Assert.Equal(("static suite", "literal case"), (only.SuiteName, only.CaseName));
    }

    [Fact]
    public void Discover_HandlesNestedSuiteBraceRanges()
    {
        var code = """
                   TestRunner.Describe("outer", () -> {
                       if (true) {
                           x <- 1
                       }
                       TestRunner.Describe("inner", () -> {
                           TestRunner.It("nested", () -> {
                               y <- 2
                           })
                       })
                       TestRunner.It("outer case", () -> { })
                   })
                   """;

        var cases = TestDiscovery.Discover(code);

        Assert.Equal(2, cases.Count);
        Assert.Equal(("inner", "nested"), (cases[0].SuiteName, cases[0].CaseName));
        Assert.Equal(("outer", "outer case"), (cases[1].SuiteName, cases[1].CaseName));
    }
}
