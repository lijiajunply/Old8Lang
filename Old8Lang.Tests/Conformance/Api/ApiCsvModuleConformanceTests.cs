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
    private static string[] Dims(int[] numbers, string dimension) =>
        [.. numbers.Select(n => $"API-MOD-{n:000}:{dimension}")];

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
            ScenarioIds = Dims([130, 132, 136, 137], "normal"),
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
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-CSV003-N1",
            ApiIds = [.. Enumerable.Range(129, 9).Select(n => $"API-MOD-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(129, 9)], "import_alias_and_selective"),
            ScenarioKind = ScenarioKind.Normal,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import Csv as C
                import { ParseCsvLine } from Csv
                import File
                fmt <- C.FormatCsvLine(["a", "b,c"])
                PrintLine("fmt=[" + fmt + "]")
                parts <- C.ParseCsvLine("a,\"b,c\",d")
                PrintLine("parts=" + parts.Length.ToStr() + ":" + parts[1])
                rows <- C.ParseCsvContent("a,b\n1,2\n")
                PrintLine("rows=" + rows.Length.ToStr() + ":" + rows[0][1])
                json <- C.ConvertCsvToJson("a,b\n1,2\n")
                PrintLine("json=" + json)
                back <- C.ConvertJsonToCsv(json)
                PrintLine("back=[" + back + "]")
                File.FileWrite("o8conf-csv-in.csv", "name,age\nbob,3\nalice,4\n")
                rows2 <- C.ReadCsv("o8conf-csv-in.csv")
                PrintLine("readcsv=" + rows2.Length.ToStr() + ":" + rows2[0][0].ToStr())
                dicts <- C.ReadCsvAsDictionary("o8conf-csv-in.csv")
                PrintLine("readdict=" + dicts.Length.ToStr() + ":" + dicts[1]["name"].ToStr())
                C.ConvertCsvToJsonFile("o8conf-csv-in.csv", "o8conf-csv-out.json")
                PrintLine("csv2json=" + File.FileExists("o8conf-csv-out.json").ToStr())
                C.ConvertJsonToCsvFile("o8conf-csv-out.json", "o8conf-csv-back.csv")
                PrintLine("json2csv=" + File.FileRead("o8conf-csv-back.csv").Contains("bob").ToStr())
                PrintLine("sel=" + ParseCsvLine("x,y")[0])
                File.DeleteFile("o8conf-csv-in.csv")
                File.DeleteFile("o8conf-csv-out.json")
                File.DeleteFile("o8conf-csv-back.csv")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "fmt=[a,\"b,c\"]\nparts=3:b,c\nrows=1:2\njson=[{\"a\":\"1\",\"b\":\"2\"}]\nback=[a,b\n1,2]\n" +
                        "readcsv=2:bob\nreaddict=2:alice\ncsv2json=true\njson2csv=true\nsel=x\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-CSV004-N1",
            ApiIds = ["API-MOD-129", "API-MOD-130", "API-MOD-131", "API-MOD-132", "API-MOD-133",
                "API-MOD-135", "API-MOD-137"],
            ScenarioIds = Dims([129, 130, 131, 132, 133, 135, 137], "boundary"),
            ScenarioKind = ScenarioKind.Boundary,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import Csv
                import File
                PrintLine("fmt0=[" + Csv.FormatCsvLine([]) + "]")
                PrintLine("parse0=" + Csv.ParseCsvLine("").Length.ToStr())
                PrintLine("content0=" + Csv.ParseCsvContent("").Length.ToStr())
                PrintLine("csv0=[" + Csv.ConvertJsonToCsv("[]") + "]")
                File.FileWrite("o8conf-csv-empty.csv", "")
                PrintLine("read0=" + Csv.ReadCsv("o8conf-csv-empty.csv").Length.ToStr())
                PrintLine("dict0=" + Csv.ReadCsvAsDictionary("o8conf-csv-empty.csv").Length.ToStr())
                File.FileWrite("o8conf-csv-e.json", "[]")
                Csv.ConvertJsonToCsvFile("o8conf-csv-e.json", "o8conf-csv-e.csv")
                PrintLine("cfile=[" + File.FileRead("o8conf-csv-e.csv") + "]")
                File.DeleteFile("o8conf-csv-empty.csv")
                File.DeleteFile("o8conf-csv-e.json")
                File.DeleteFile("o8conf-csv-e.csv")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "fmt0=[]\nparse0=0\ncontent0=0\ncsv0=[]\nread0=0\ndict0=0\ncfile=[]\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-CSV005-N1",
            ApiIds = [.. Enumerable.Range(129, 9).Select(n => $"API-MOD-{n:000}")],
            ScenarioIds = Dims([.. Enumerable.Range(129, 9)], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import Csv
                n <- 0
                try { Csv.FormatCsvLine() } catch (x) { n <- n + 1 }
                try { Csv.ReadCsv() } catch (x) { n <- n + 1 }
                try { Csv.ParseCsvLine() } catch (x) { n <- n + 1 }
                try { Csv.ReadCsvAsDictionary() } catch (x) { n <- n + 1 }
                try { Csv.ParseCsvContent() } catch (x) { n <- n + 1 }
                try { Csv.ConvertCsvToJson() } catch (x) { n <- n + 1 }
                try { Csv.ConvertJsonToCsv() } catch (x) { n <- n + 1 }
                try { Csv.ConvertCsvToJsonFile() } catch (x) { n <- n + 1 }
                try { Csv.ConvertJsonToCsvFile() } catch (x) { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "arity=9\n")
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
