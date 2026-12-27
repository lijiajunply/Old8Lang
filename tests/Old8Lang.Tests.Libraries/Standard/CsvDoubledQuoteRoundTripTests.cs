using Old8LangLib;

namespace Old8Lang.Tests.Libraries.Standard;

public class CsvDoubledQuoteRoundTripTests
{
    [Theory]
    [InlineData("a\"b", "left,\"a\"\"b\",")]
    [InlineData("\"", "left,\"\"\"\",")]
    [InlineData("\"\"", "left,\"\"\"\"\"\",")]
    [InlineData("\"abc\"", "left,\"\"\"abc\"\"\",")]
    [InlineData("a,b\"c", "left,\"a,b\"\"c\",")]
    public void FormatAndParse_DoubledQuote_RoundTrips(string value, string expected)
    {
        string[] fields = ["left", value, ""];
        Assert.Equal(expected, Csv.FormatCsvLine(fields));
        Assert.Equal(fields, Csv.ParseCsvLine(expected));
    }

    [Fact]
    public void CustomDelimiterAndQuote_RoundTrips()
    {
        string[] fields = ["a;b", "O'Brien", "", "''"];
        const string formatted = "'a;b';'O''Brien';;''''''";
        Assert.Equal(formatted, Csv.FormatCsvLine(fields, ';', '\''));
        Assert.Equal(fields, Csv.ParseCsvLine(formatted, ';', '\''));
    }

    [Fact]
    public void ExistingQuotedCommaAndLegacyEscapeBehavior_AreUnchanged()
    {
        string[] expected = ["a", "b,c", "d\"e", ""];
        Assert.Equal(expected, Csv.ParseCsvLine("a,\"b,c\",\"d\\\"e\","));
        Assert.Empty(Csv.ParseCsvLine(""));
    }
}
