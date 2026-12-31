using System.Text.Json;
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

    [Fact]
    public void FileAndContentRoundTrip_PreserveQuotedNewlinesAndCommas()
    {
        string[][] rows = [["a,\"b\"", "first\r\nsecond\nthird"], ["next", "value"]];
        var file = Path.Combine(Path.GetTempPath(), $"old8-csv-{Guid.NewGuid():N}.csv");
        try
        {
            Csv.WriteCsv(file, rows, ["name", "text"]);

            var fromFile = Csv.ReadCsv(file);
            var fromContent = Csv.ParseCsvContent(File.ReadAllText(file));
            Assert.Equal(rows, fromFile);
            Assert.Equal(rows, fromContent);

            var dictionaries = Csv.ReadCsvAsDictionary(file);
            Assert.Equal(rows[0][0], dictionaries[0]["name"]);
            Assert.Equal(rows[0][1], dictionaries[0]["text"]);
            Assert.Equal(rows[1][1], dictionaries[1]["text"]);

            using var json = JsonDocument.Parse(Csv.ConvertCsvToJson(File.ReadAllText(file)));
            Assert.Equal(rows[0][1], json.RootElement[0].GetProperty("text").GetString());
            Assert.Equal(rows[1][0], json.RootElement[1].GetProperty("name").GetString());
        }
        finally
        {
            File.Delete(file);
        }
    }
}
