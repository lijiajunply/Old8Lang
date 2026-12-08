using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Time 模块方法（API-MOD-039..063）公共行为契约，仅断言与机器时区无关的确定性输出。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiTimeModuleConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-TIME001-N1",
            ApiIds = ["API-MOD-045", "API-MOD-046", "API-MOD-047", "API-MOD-048", "API-MOD-049",
                "API-MOD-050", "API-MOD-051", "API-MOD-052", "API-MOD-053", "API-MOD-054",
                "API-MOD-056", "API-MOD-057", "API-MOD-058", "API-MOD-059", "API-MOD-060",
                "API-MOD-061", "API-MOD-062"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                import Time
                PrintLine("local=" + (Time.GetLocalTime().Length > 0).ToStr())
                PrintLine("utc=" + (Time.GetUtcTime().Length > 0).ToStr())
                PrintLine("tz=" + (Time.GetTimeInTimeZone("UTC").Length > 0).ToStr())
                PrintLine("unix=" + (Time.GetUnixTimeSeconds() > 1000000000).ToStr())
                PrintLine("unixms=" + (Time.GetUnixTimeMilliseconds() > 1000000000000).ToStr())
                PrintLine("fromsec=" + Time.FromUnixTimeSeconds(0, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("fromms=" + Time.FromUnixTimeMilliseconds(0, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("formats=" + Time.GetCommonFormats().Length.ToStr())
                PrintLine("timefmt=" + Time.TimeFormat().Length.ToStr())
                PrintLine("stamp=" + (Time.TimeStamp().Length > 0).ToStr())
                Time.StartTimer()
                Time.ResetTimer()
                PrintLine("elapsed=" + (Time.GetElapsedMilliseconds() >= 0.0).ToStr())
                Time.TimeStart()
                PrintLine("timestop=" + (Time.TimeStop() >= 0.0).ToStr())
                PrintLine("stop=" + (Time.StopTimer() >= 0.0).ToStr())
                PrintLine("nowlen=" + (Time.GetTimeNow("yyyy").Length == 4).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "local=true\nutc=true\ntz=true\nunix=true\nunixms=true\n" +
                        "fromsec=1970-01-01 00:00:00\nfromms=1970-01-01 00:00:00\nformats=8\ntimefmt=8\n" +
                        "stamp=true\nelapsed=true\ntimestop=true\nstop=true\nnowlen=true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TIME002-N1",
            ApiIds = ["API-MOD-039", "API-MOD-040", "API-MOD-041", "API-MOD-042", "API-MOD-043",
                "API-MOD-044", "API-MOD-055", "API-MOD-063"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Time
                PrintLine("roundtrip=" + (Time.UtcToLocal(Time.LocalToUtc("2020-01-01 00:00:00", "yyyy-MM-dd HH:mm:ss"), "yyyy-MM-dd HH:mm:ss") == "2020-01-01 00:00:00").ToStr())
                PrintLine("convert=" + Time.ConvertTimeBetweenTimeZones("2020-01-01 00:00:00", "UTC", "UTC", "yyyy-MM-dd HH:mm:ss"))
                PrintLine("format=" + Time.Format("2020-01-01", "yyyy-MM-dd"))
                PrintLine("adddays=" + Time.AddDays("2020-01-01", 1, "yyyy-MM-dd"))
                PrintLine("addhours=" + Time.AddHours("2020-01-01 00:00:00", 2, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("addmins=" + Time.AddMinutes("2020-01-01 00:00:00", 30, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("addsecs=" + Time.AddSeconds("2020-01-01 00:00:00", 45, "yyyy-MM-dd HH:mm:ss"))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "roundtrip=true\nconvert=2020-01-01 00:00:00\nformat=2020-01-01\n" +
                        "adddays=2020-01-02\naddhours=2020-01-01 02:00:00\naddmins=2020-01-01 00:30:00\n" +
                        "addsecs=2020-01-01 00:00:45\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void TimeModuleContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void TimeSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
