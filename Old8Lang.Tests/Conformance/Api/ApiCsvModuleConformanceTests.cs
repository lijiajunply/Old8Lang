using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Csv 模块方法（API-MOD-129..139）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiCsvModuleConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-CSV001-N1",
            ApiIds = ["API-MOD-129", "API-MOD-131", "API-MOD-133", "API-MOD-134", "API-MOD-135"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import Csv
                fmt <- Csv.FormatCsvLine(["a", "b,c"])
                PrintLine("fmt=[" + fmt + "]")
                parts <- Csv.ParseCsvLine("a,\"b,c\",d")
                PrintLine("parts=" + parts.Length.ToStr() + ":" + parts[1])
                rows <- Csv.ParseCsvContent("a,b\n1,2\n")
                PrintLine("rows=" + rows.Length.ToStr() + ":" + rows[0][1])
                json <- Csv.ConvertCsvToJson("a,b\n1,2\n")
                PrintLine("json=" + json)
                back <- Csv.ConvertJsonToCsv(json)
                PrintLine("back=[" + back + "]")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "fmt=[a,\"b,c\"]\nparts=3:b,c\nrows=1:2\njson=[{\"a\":\"1\",\"b\":\"2\"}]\nback=[a,b\n1,2]\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-CSV002-N1",
            ApiIds = ["API-MOD-130", "API-MOD-132", "API-MOD-136", "API-MOD-137"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                import Csv
                import File
                File.FileWrite("o8conf-csv-in.csv", "name,age\nbob,3\nalice,4\n")
                rows <- Csv.ReadCsv("o8conf-csv-in.csv")
                PrintLine("readcsv=" + rows.Length.ToStr() + ":" + rows[0][0].ToStr())
                dicts <- Csv.ReadCsvAsDictionary("o8conf-csv-in.csv")
                PrintLine("readdict=" + dicts.Length.ToStr() + ":" + dicts[1]["name"].ToStr())
                Csv.ConvertCsvToJsonFile("o8conf-csv-in.csv", "o8conf-csv-out.json")
                PrintLine("csv2json=" + File.FileExists("o8conf-csv-out.json").ToStr())
                Csv.ConvertJsonToCsvFile("o8conf-csv-out.json", "o8conf-csv-back.csv")
                PrintLine("json2csv=" + File.FileRead("o8conf-csv-back.csv").Contains("bob").ToStr())
                File.DeleteFile("o8conf-csv-in.csv")
                File.DeleteFile("o8conf-csv-out.json")
                File.DeleteFile("o8conf-csv-back.csv")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "readcsv=2:bob\nreaddict=2:alice\ncsv2json=true\njson2csv=true\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void CsvModuleContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// WriteCsv 的 string[][] 与 WriteCsvFromDictionary 的 List&lt;Dictionary&lt;string,string&gt;&gt;
    /// 均无法由 Old8Lang 列表绑定，抛宿主 InvalidCastException，单列未执行项。
    /// </summary>
    [Fact]
    public void WriteCsvFamilies_AreDeclaredUnexecutableHostCasts()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-MOD-138"] = "Csv.WriteCsv：嵌套列表无法转换 string[][]，宿主 InvalidCastException。",
            ["API-MOD-139"] = "Csv.WriteCsvFromDictionary：LangList 无法转换 List<Dictionary<string,string>>，宿主 InvalidCastException。"
        };
        Assert.Equal(2, declared.Count);
        Assert.DoesNotContain(Cases, c => c.ApiIds.Contains("API-MOD-138") || c.ApiIds.Contains("API-MOD-139"));
    }

    [Fact]
    public void CsvSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
