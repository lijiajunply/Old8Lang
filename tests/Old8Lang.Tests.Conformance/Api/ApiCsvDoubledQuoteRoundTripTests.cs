namespace Old8Lang.Tests.Conformance.Api;

[Trait("Category", "Conformance")]
public class ApiCsvDoubledQuoteRoundTripTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-MOD-CSV-DOUBLEDQUOTE-N1", "API-MOD-133:normal", """
            import Csv
            fmt <- Csv.FormatCsvLine(["left", "a\"b", ""])
            parts <- Csv.ParseCsvLine(fmt)
            PrintLine(fmt)
            PrintLine(parts.Length)
            PrintLine("[" + parts[0] + "][" + parts[1] + "][" + parts[2] + "]")
            """, "left,\"a\"\"b\",\n3\n[left][a\"b][]\n")
            .Also("API-MOD-135:normal"),

        Contract.Ok("API-MOD-CSV-DOUBLEDQUOTE-B1", "API-MOD-133:boundary", """
            import Csv
            fmt <- Csv.FormatCsvLine(["a;b", "O'Brien", ""], 59, 39)
            parts <- Csv.ParseCsvLine(fmt, 59, 39)
            PrintLine(fmt)
            PrintLine(parts.Length)
            PrintLine("[" + parts[0] + "][" + parts[1] + "][" + parts[2] + "]")
            """, "'a;b';'O''Brien';\n3\n[a;b][O'Brien][]\n")
            .Also("API-MOD-135:boundary"),

        Contract.Ok("CMD-116-CSV-NEWLINE", "API-MOD-134:normal", """
            import Csv
            fmt <- Csv.FormatCsvLine(["a,\"b\"", "first\nsecond"])
            rows <- Csv.ParseCsvContent(fmt, false)
            PrintLine(rows.Length)
            PrintLine(rows[0][0] == "a,\"b\"")
            PrintLine(rows[0][1] == "first\nsecond")
            """, """
            1
            true
            true
            """).Also("API-MOD-133:normal")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Csv_RoundTrip_MatchesAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
