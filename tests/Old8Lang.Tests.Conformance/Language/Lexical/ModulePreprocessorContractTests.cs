namespace Old8Lang.Tests.Conformance.Language.Lexical;

[Trait("Category", "Conformance")]
public class ModulePreprocessorContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        (Contract.Ok("CMD-115-CLI", "SYN-LEX-008:cli_define_flag", """
            import { value } from "./flags.old8"
            PrintLine(value)
            """, "enabled") with
        {
            SupportFiles = new Dictionary<string, string>
            {
                ["flags.old8"] = """
                    #if SHARED_FLAG
                    value <- "enabled"
                    #else
                    value <- "disabled"
                    #endif
                    """
            }
        }).ThroughCli("-D", "SHARED_FLAG"),

        Contract.Ok("CMD-115-MAIN", "SYN-LEX-008:normal", """
            #define MAIN_FLAG
            import { value } from "./main_flags.old8"
            PrintLine(value)
            """, "disabled") with
        {
            SupportFiles = new Dictionary<string, string>
            {
                ["main_flags.old8"] = """
                    #if MAIN_FLAG
                    value <- "enabled"
                    #else
                    value <- "disabled"
                    #endif
                    """
            }
        },

        Contract.Ok("CMD-115-ISOLATION", "SYN-LEX-008:normal", """
            import { first } from "./first.old8"
            import { second } from "./second.old8"
            PrintLine(first)
            PrintLine(second)
            """, """
            local
            isolated
            """) with
        {
            SupportFiles = new Dictionary<string, string>
            {
                ["first.old8"] = """
                    #define PRIVATE_FLAG
                    #if PRIVATE_FLAG
                    first <- "local"
                    #endif
                    """,
                ["second.old8"] = """
                    #if PRIVATE_FLAG
                    second <- "leaked"
                    #else
                    second <- "isolated"
                    #endif
                    """
            }
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ModulePreprocessing(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
