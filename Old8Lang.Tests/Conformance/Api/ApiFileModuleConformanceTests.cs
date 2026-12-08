using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// File 模块方法（API-MOD-003..033）公共行为契约，使用 CWD 下固定相对目录并自带清理。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiFileModuleConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-MOD-FILE001-N1",
            ApiIds = ["API-MOD-003", "API-MOD-004", "API-MOD-005", "API-MOD-006", "API-MOD-007",
                "API-MOD-008", "API-MOD-009", "API-MOD-010", "API-MOD-011", "API-MOD-012",
                "API-MOD-013", "API-MOD-014", "API-MOD-015", "API-MOD-016", "API-MOD-017",
                "API-MOD-018", "API-MOD-019", "API-MOD-020", "API-MOD-021", "API-MOD-022",
                "API-MOD-023", "API-MOD-024", "API-MOD-025", "API-MOD-026", "API-MOD-027",
                "API-MOD-028", "API-MOD-029", "API-MOD-030", "API-MOD-031", "API-MOD-032",
                "API-MOD-033"],
            ScenarioKind = ScenarioKind.SideEffect,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import File
                base <- "o8conf-file-work"
                if File.DirectoryExists(base) { File.DeleteDirectory(base, true) }
                if File.FileExists(base + ".zip") { File.DeleteFile(base + ".zip") }
                File.CreateDirectory(base)
                p <- base + "/a.txt"
                File.FileWrite(p, "hello")
                File.FileAppend(p, "!")
                PrintLine("read=" + File.FileRead(p))
                PrintLine("exists=" + File.FileExists(p).ToStr())
                PrintLine("size=" + File.GetFileSize(p).ToStr())
                File.FileWriteLines(base + "/b.txt", ["x", "y"])
                PrintLine("lines=" + File.FileReadLines(base + "/b.txt").Length.ToStr())
                File.FileAppendLines(base + "/b.txt", ["z"])
                PrintLine("appendedlines=" + File.FileReadLines(base + "/b.txt").Length.ToStr())
                File.CopyFile(p, base + "/c.txt")
                PrintLine("copied=" + File.FileExists(base + "/c.txt").ToStr())
                File.RenameFile(base + "/c.txt", base + "/d.txt")
                PrintLine("renamed=" + (File.FileExists(base + "/d.txt") && !File.FileExists(base + "/c.txt")).ToStr())
                File.WriteAllBytes(base + "/e.bin", [65, 66, 67])
                PrintLine("bytes=" + File.ReadAllBytes(base + "/e.bin").Length.ToStr())
                File.AppendAllBytes(base + "/e.bin", [68])
                PrintLine("appby=" + File.ReadAllBytes(base + "/e.bin").Length.ToStr())
                PrintLine("dirinfo=" + File.GetDirectoryInfo(base).Contains("o8conf-file-work").ToStr())
                PrintLine("fileinfo=" + File.GetFileInfo(p).Contains("a.txt").ToStr())
                PrintLine("pathexists=" + File.FileExists(base).ToStr())
                PrintLine("dirs=" + File.GetDirectories(base).Length.ToStr())
                PrintLine("files=" + File.GetFiles(base).Length.ToStr())
                File.WriteXml(base + "/x.xml", "<root><a>1</a></root>")
                PrintLine("xml=" + File.ReadXml(base + "/x.xml"))
                File.WriteYaml(base + "/y.yaml", {"name": "bob"})
                PrintLine("yaml=" + File.ReadYaml(base + "/y.yaml").ToStr())
                File.CompressZip(base, base + ".zip")
                File.UnpackZip(base + ".zip", base + "/unz")
                PrintLine("zip=" + File.ZipReadAll(base + ".zip").Length.ToStr() + ":" + File.FileExists(base + "/unz/a.txt").ToStr())
                File.SetLastWriteTime(p, File.GetLastWriteTime(p))
                PrintLine("mtime-ok")
                File.DeleteDirectory(base + "/unz", true)
                PrintLine("deleted=" + File.DirectoryExists(base + "/unz").ToStr())
                File.CreateDirectory(base + "/m1")
                File.MoveDirectory(base + "/m1", base + "/m2")
                PrintLine("moved=" + (File.DirectoryExists(base + "/m2") && !File.DirectoryExists(base + "/m1")).ToStr())
                File.DeleteFile(p)
                PrintLine("filedel=" + File.FileExists(p).ToStr())
                File.DeleteDirectory(base, true)
                File.DeleteFile(base + ".zip")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "read=hello!\nexists=true\nsize=9\nlines=2\nappendedlines=3\ncopied=true\n" +
                        "renamed=true\nbytes=3\nappby=4\ndirinfo=true\nfileinfo=true\npathexists=false\ndirs=0\nfiles=4\n" +
                        "xml=<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<root>\n  <a>1</a>\n</root>\n" +
                        "yaml={\"name\": \"bob\"}\nzip=6:true\nmtime-ok\ndeleted=false\nmoved=true\nfiledel=false\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void FileModuleContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void FileSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
