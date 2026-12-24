namespace Old8Lang.Tests.Conformance.Language.AsyncGenerators;

/// <summary>
/// 嵌套 using 的释放顺序：正常结束、提前返回、异常和跳出循环时都由内向外，各释放一次。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class UsingReleaseOrderConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-ERR-002-LIFO-N1",
            FeatureIds = ["SYN-ERR-002"],
            ScenarioIds = ["SYN-ERR-002:nested_lifo_order"],
            ScenarioKind = ScenarioKind.SideEffect,
            IncludeVmRoundTrip = true,
            SourceCode = """
                class Res {
                    private name:string <- ""
                    func init(n:string) { this.name <- n }
                    func dispose() { PrintLine("-" + this.name) }
                }
                using a <- Res("a") { using b <- Res("b") { using c <- Res("c") { PrintLine("body") } } }
                func early():int {
                    using a <- Res("a") { using b <- Res("b") { return 5 } }
                    return 0
                }
                result <- early()
                PrintLine("returned " + result.ToStr())
                try { using a <- Res("a") { using b <- Res("b") { throw "x" } } } catch e { PrintLine("caught") }
                for i in [1, 2, 3] { using a <- Res("a") { using b <- Res("b") { if i == 2 { break } } } }
                PrintLine("end")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "body\n-c\n-b\n-a\n-b\n-a\nreturned 5\n-b\n-a\ncaught\n-b\n-a\n-b\n-a\nend\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void UsingReleaseOrder_PassesAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void UsingReleaseOrderSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
