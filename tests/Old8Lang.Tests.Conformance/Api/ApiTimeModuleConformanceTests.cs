
namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Time 模块方法（API-MOD-039..063）公共行为契约，仅断言与机器时区无关的确定性输出。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiTimeModuleConformanceTests
{
    private static string[] Dims(int[] numbers, string dimension) =>
        [.. numbers.Select(n => $"API-MOD-{n:000}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-TIME001-N1",
            ApiIds = ["API-MOD-045", "API-MOD-046", "API-MOD-047", "API-MOD-048", "API-MOD-049",
                "API-MOD-050", "API-MOD-051", "API-MOD-052", "API-MOD-053", "API-MOD-054",
                "API-MOD-056", "API-MOD-057", "API-MOD-058", "API-MOD-059", "API-MOD-060",
                "API-MOD-061", "API-MOD-062"],
            ScenarioIds = Dims([45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 56, 57, 58, 59, 60, 61, 62], "normal"),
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
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TIME003-N1",
            ApiIds = [.. Enumerable.Range(39, 25).Select(n => $"API-MOD-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(39, 25)], "import_alias_and_selective"),
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Time as T
                import { Format } from Time
                PrintLine("local=" + (T.GetLocalTime().Length > 0).ToStr())
                PrintLine("utc=" + (T.GetUtcTime().Length > 0).ToStr())
                PrintLine("tz=" + (T.GetTimeInTimeZone("UTC").Length > 0).ToStr())
                PrintLine("unix=" + (T.GetUnixTimeSeconds() > 1000000000).ToStr())
                PrintLine("unixms=" + (T.GetUnixTimeMilliseconds() > 1000000000000).ToStr())
                PrintLine("fromsec=" + T.FromUnixTimeSeconds(0, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("fromms=" + T.FromUnixTimeMilliseconds(0, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("formats=" + T.GetCommonFormats().Length.ToStr())
                PrintLine("timefmt=" + T.TimeFormat().Length.ToStr())
                PrintLine("stamp=" + (T.TimeStamp().Length > 0).ToStr())
                T.StartTimer()
                T.ResetTimer()
                PrintLine("elapsed=" + (T.GetElapsedMilliseconds() >= 0.0).ToStr())
                T.TimeStart()
                PrintLine("timestop=" + (T.TimeStop() >= 0.0).ToStr())
                PrintLine("stop=" + (T.StopTimer() >= 0.0).ToStr())
                PrintLine("nowlen=" + (T.GetTimeNow("yyyy").Length == 4).ToStr())
                PrintLine("roundtrip=" + (T.UtcToLocal(T.LocalToUtc("2020-01-01 00:00:00", "yyyy-MM-dd HH:mm:ss"), "yyyy-MM-dd HH:mm:ss") == "2020-01-01 00:00:00").ToStr())
                PrintLine("convert=" + T.ConvertTimeBetweenTimeZones("2020-01-01 00:00:00", "UTC", "UTC", "yyyy-MM-dd HH:mm:ss"))
                PrintLine("format=" + T.Format("2020-01-01", "yyyy-MM-dd"))
                PrintLine("adddays=" + T.AddDays("2020-01-01", 1, "yyyy-MM-dd"))
                PrintLine("addhours=" + T.AddHours("2020-01-01 00:00:00", 2, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("addmins=" + T.AddMinutes("2020-01-01 00:00:00", 30, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("addsecs=" + T.AddSeconds("2020-01-01 00:00:00", 45, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("sel=" + Format("2020-01-01", "yyyy"))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "local=true\nutc=true\ntz=true\nunix=true\nunixms=true\n" +
                        "fromsec=1970-01-01 00:00:00\nfromms=1970-01-01 00:00:00\nformats=8\ntimefmt=8\n" +
                        "stamp=true\nelapsed=true\ntimestop=true\nstop=true\nnowlen=true\n" +
                        "roundtrip=true\nconvert=2020-01-01 00:00:00\nformat=2020-01-01\n" +
                        "adddays=2020-01-02\naddhours=2020-01-01 02:00:00\naddmins=2020-01-01 00:30:00\n" +
                        "addsecs=2020-01-01 00:00:45\nsel=2020\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TIME004-N1",
            ApiIds = ["API-MOD-039", "API-MOD-040", "API-MOD-041", "API-MOD-042", "API-MOD-043",
                "API-MOD-044", "API-MOD-045", "API-MOD-046", "API-MOD-050", "API-MOD-051", "API-MOD-055", "API-MOD-062", "API-MOD-063"],
            ScenarioIds = Dims([39, 40, 41, 42, 43, 44, 45, 46, 50, 51, 55, 62, 63], "boundary"),
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                import Time
                PrintLine("rt=" + (Time.UtcToLocal(Time.LocalToUtc("1970-01-01 00:00:00", "yyyy-MM-dd HH:mm:ss"), "yyyy-MM-dd HH:mm:ss") == "1970-01-01 00:00:00").ToStr())
                PrintLine("convert=" + Time.ConvertTimeBetweenTimeZones("1970-01-01 00:00:00", "UTC", "UTC", "yyyy-MM-dd HH:mm:ss"))
                PrintLine("format=" + Time.Format("1970-01-01", "yyyy-MM-dd"))
                PrintLine("adddays0=" + Time.AddDays("2020-01-01", 0, "yyyy-MM-dd"))
                PrintLine("addhours0=" + Time.AddHours("2020-01-01 00:00:00", 0, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("addmins0=" + Time.AddMinutes("2020-01-01 00:00:00", 0, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("addsecs0=" + Time.AddSeconds("2020-01-01 00:00:00", 0, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("fromsec0=" + Time.FromUnixTimeSeconds(0, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("fromms0=" + Time.FromUnixTimeMilliseconds(0, "yyyy-MM-dd HH:mm:ss"))
                PrintLine("nowyear=" + (Time.GetTimeNow("yyyy").Length == 4).ToStr())
                tzBoundary <- Time.GetTimeInTimeZone("UTC")
                Time.TimeStart()
                stopBoundary <- Time.TimeStop()
                PrintLine("tzBoundary=" + (tzBoundary.Length > 0).ToStr() + "|stopBoundary=" + (stopBoundary >= 0.0).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "rt=true\nconvert=1970-01-01 00:00:00\nformat=1970-01-01\n" +
                        "adddays0=2020-01-01\naddhours0=2020-01-01 00:00:00\naddmins0=2020-01-01 00:00:00\n" +
                        "addsecs0=2020-01-01 00:00:00\nfromsec0=1970-01-01 00:00:00\n" +
                        "fromms0=1970-01-01 00:00:00\nnowyear=true\ntzBoundary=true|stopBoundary=true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TIME005-N1",
            ApiIds = [.. Enumerable.Range(39, 25).Select(n => $"API-MOD-{n:000}")
                .Where(id => id is not "API-MOD-045" and not "API-MOD-046")],
            ScenarioIds = Dims([.. Enumerable.Range(39, 25).Where(n => n is not 45 and not 46)], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import Time
                n <- 0
                try { Time.LocalToUtc() } catch x { n <- n + 1 }
                try { Time.UtcToLocal() } catch x { n <- n + 1 }
                try { Time.ConvertTimeBetweenTimeZones() } catch x { n <- n + 1 }
                try { Time.Format() } catch x { n <- n + 1 }
                try { Time.AddDays() } catch x { n <- n + 1 }
                try { Time.AddHours() } catch x { n <- n + 1 }
                try { Time.GetTimeInTimeZone() } catch x { n <- n + 1 }
                try { Time.GetUnixTimeSeconds(1) } catch x { n <- n + 1 }
                try { Time.GetUnixTimeMilliseconds(1) } catch x { n <- n + 1 }
                try { Time.FromUnixTimeSeconds() } catch x { n <- n + 1 }
                try { Time.FromUnixTimeMilliseconds() } catch x { n <- n + 1 }
                try { Time.GetCommonFormats(1) } catch x { n <- n + 1 }
                try { Time.TimeFormat(1) } catch x { n <- n + 1 }
                try { Time.TimeStamp(1) } catch x { n <- n + 1 }
                try { Time.AddMinutes() } catch x { n <- n + 1 }
                try { Time.StartTimer(1) } catch x { n <- n + 1 }
                try { Time.ResetTimer(1) } catch x { n <- n + 1 }
                try { Time.GetElapsedMilliseconds(1) } catch x { n <- n + 1 }
                try { Time.TimeStart(1) } catch x { n <- n + 1 }
                try { Time.TimeStop(1) } catch x { n <- n + 1 }
                try { Time.StopTimer(1) } catch x { n <- n + 1 }
                try { Time.GetTimeNow() } catch x { n <- n + 1 }
                try { Time.AddSeconds() } catch x { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "arity=23\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-TIME006-N1",
            ApiIds = ["API-MOD-045", "API-MOD-046"],
            ScenarioIds = Dims([45, 46], "boundary"),
            ScenarioKind = ScenarioKind.Boundary,
            IncludeVmRoundTrip = true,
            // 纪元前、32 位整数两侧，以及可表示时间的首尾（0001-01-01 与 9999-12-31）。
            SourceCode = """
                import Time
                f <- "yyyy-MM-dd HH:mm:ss"
                for s in [-1, 2147483647, 2147483648, -62135596800, 253402300799] { PrintLine(Time.FromUnixTimeSeconds(s, f)) }
                g <- "yyyy-MM-dd HH:mm:ss.fff"
                for m in [-1, 999, 1000, 2147483648, -62135596800000, 253402300799999] { PrintLine(Time.FromUnixTimeMilliseconds(m, g)) }
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "1969-12-31 23:59:59\n2038-01-19 03:14:07\n2038-01-19 03:14:08\n" +
                        "0001-01-01 00:00:00\n9999-12-31 23:59:59\n" +
                        "1969-12-31 23:59:59.999\n1970-01-01 00:00:00.999\n1970-01-01 00:00:01.000\n" +
                        "1970-01-25 20:31:23.648\n0001-01-01 00:00:00.000\n9999-12-31 23:59:59.999\n")
        },
        OutOfRange("API-MOD-TIME006-E1", 46, "FromUnixTimeSeconds(253402300800)"),
        OutOfRange("API-MOD-TIME006-E2", 46, "FromUnixTimeSeconds(-62135596801)"),
        OutOfRange("API-MOD-TIME006-E3", 45, "FromUnixTimeMilliseconds(253402300800000)"),
        OutOfRange("API-MOD-TIME006-E4", 45, "FromUnixTimeMilliseconds(-62135596800001)"),
        new ConformanceCase
        {
            CaseId = "API-MOD-TIME007-N1",
            ApiIds = ["API-MOD-049", "API-MOD-054"],
            ScenarioIds = Dims([49, 54], "boundary"),
            ScenarioKind = ScenarioKind.Boundary,
            IncludeVmRoundTrip = true,
            // format 的边界：空串与 null 取默认格式，纯字面量原样输出，"%" 前缀的单字符格式生效。
            SourceCode = """
                import Time
                PrintLine((Time.GetLocalTime("").Length > 10).ToStr() + "," + (Time.GetUtcTime("").Length > 10).ToStr())
                PrintLine((Time.GetLocalTime(null).Length > 10).ToStr() + "," + (Time.GetUtcTime(null).Length > 10).ToStr())
                PrintLine(Time.GetLocalTime("'abc'") + "," + Time.GetUtcTime("'abc'"))
                PrintLine(Time.GetLocalTime("yyyyyyyy").Length.ToStr() + "," + Time.GetUtcTime("yyyyyyyy").Length.ToStr())
                PrintLine(Time.GetUtcTime("%K"))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "true,true\ntrue,true\nabc,abc\n8,8\nZ\n")
        },
        BadFormat("API-MOD-TIME007-E1", 49, "GetLocalTime"),
        BadFormat("API-MOD-TIME007-E2", 54, "GetUtcTime")
    ];

    /// <summary>不完整的格式串 "%"：三端统一报 ARGUMENT_ERROR。</summary>
    private static ConformanceCase BadFormat(string caseId, int api, string method) => new()
    {
        CaseId = caseId,
        ApiIds = [$"API-MOD-{api:000}"],
        ScenarioIds = Dims([api], "boundary"),
        ScenarioKind = ScenarioKind.Error,
        IncludeVmRoundTrip = true,
        SourceCode = $"import Time\nPrintLine(Time.{method}(\"%\"))\n",
        CommonExpectation = ModeExpectation.ExpectError(
            stage: ExecutionStage.Execute,
            errorCode: "ARGUMENT_ERROR")
    };

    /// <summary>时间戳超出可表示范围一个单位：三端统一报 ARGUMENT_ERROR。</summary>
    private static ConformanceCase OutOfRange(string caseId, int api, string call) => new()
    {
        CaseId = caseId,
        ApiIds = [$"API-MOD-{api:000}"],
        ScenarioIds = Dims([api], "boundary"),
        ScenarioKind = ScenarioKind.Error,
        IncludeVmRoundTrip = true,
        SourceCode = $"import Time\nPrintLine(Time.{call})\n",
        CommonExpectation = ModeExpectation.ExpectError(
            stage: ExecutionStage.Execute,
            errorCode: "ARGUMENT_ERROR",
            messageContains: ["Valid values are between"])
    };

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
