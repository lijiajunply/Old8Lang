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
    private static string[] Dims(int[] numbers, string dimension) =>
        [.. numbers.Select(n => $"API-MOD-{n:000}:{dimension}")];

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
            ScenarioIds = Dims([.. Enumerable.Range(3, 31)], "normal"),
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
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-FILE002-N1",
            ApiIds = ["API-MOD-003", "API-MOD-004", "API-MOD-005", "API-MOD-006", "API-MOD-007",
                "API-MOD-008", "API-MOD-009", "API-MOD-010", "API-MOD-011", "API-MOD-012",
                "API-MOD-013", "API-MOD-014", "API-MOD-015", "API-MOD-016", "API-MOD-017",
                "API-MOD-018", "API-MOD-019", "API-MOD-020", "API-MOD-021", "API-MOD-022",
                "API-MOD-023", "API-MOD-024", "API-MOD-025", "API-MOD-026", "API-MOD-027",
                "API-MOD-028", "API-MOD-029", "API-MOD-030", "API-MOD-031", "API-MOD-032",
                "API-MOD-033"],
            ScenarioIds = Dims([.. Enumerable.Range(3, 31)], "import_alias_and_selective"),
            ScenarioKind = ScenarioKind.Normal,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import File as F
                import { FileExists } from File
                base <- "o8conf-file-work"
                if F.DirectoryExists(base) { F.DeleteDirectory(base, true) }
                if F.FileExists(base + ".zip") { F.DeleteFile(base + ".zip") }
                F.CreateDirectory(base)
                p <- base + "/a.txt"
                F.FileWrite(p, "hello")
                F.FileAppend(p, "!")
                PrintLine("read=" + F.FileRead(p))
                PrintLine("exists=" + F.FileExists(p).ToStr())
                PrintLine("size=" + F.GetFileSize(p).ToStr())
                F.FileWriteLines(base + "/b.txt", ["x", "y"])
                PrintLine("lines=" + F.FileReadLines(base + "/b.txt").Length.ToStr())
                F.FileAppendLines(base + "/b.txt", ["z"])
                PrintLine("appendedlines=" + F.FileReadLines(base + "/b.txt").Length.ToStr())
                F.CopyFile(p, base + "/c.txt")
                PrintLine("copied=" + F.FileExists(base + "/c.txt").ToStr())
                F.RenameFile(base + "/c.txt", base + "/d.txt")
                PrintLine("renamed=" + (F.FileExists(base + "/d.txt") && !F.FileExists(base + "/c.txt")).ToStr())
                F.WriteAllBytes(base + "/e.bin", [65, 66, 67])
                PrintLine("bytes=" + F.ReadAllBytes(base + "/e.bin").Length.ToStr())
                F.AppendAllBytes(base + "/e.bin", [68])
                PrintLine("appby=" + F.ReadAllBytes(base + "/e.bin").Length.ToStr())
                PrintLine("dirinfo=" + F.GetDirectoryInfo(base).Contains("o8conf-file-work").ToStr())
                PrintLine("fileinfo=" + F.GetFileInfo(p).Contains("a.txt").ToStr())
                PrintLine("pathexists=" + F.FileExists(base).ToStr())
                PrintLine("dirs=" + F.GetDirectories(base).Length.ToStr())
                PrintLine("files=" + F.GetFiles(base).Length.ToStr())
                F.WriteXml(base + "/x.xml", "<root><a>1</a></root>")
                PrintLine("xml=" + F.ReadXml(base + "/x.xml"))
                F.WriteYaml(base + "/y.yaml", {"name": "bob"})
                PrintLine("yaml=" + F.ReadYaml(base + "/y.yaml").ToStr())
                F.CompressZip(base, base + ".zip")
                F.UnpackZip(base + ".zip", base + "/unz")
                PrintLine("zip=" + F.ZipReadAll(base + ".zip").Length.ToStr() + ":" + F.FileExists(base + "/unz/a.txt").ToStr())
                F.SetLastWriteTime(p, F.GetLastWriteTime(p))
                PrintLine("mtime-ok")
                PrintLine("sel=" + FileExists(p).ToStr())
                F.DeleteDirectory(base + "/unz", true)
                PrintLine("deleted=" + F.DirectoryExists(base + "/unz").ToStr())
                F.CreateDirectory(base + "/m1")
                F.MoveDirectory(base + "/m1", base + "/m2")
                PrintLine("moved=" + (F.DirectoryExists(base + "/m2") && !F.DirectoryExists(base + "/m1")).ToStr())
                F.DeleteFile(p)
                PrintLine("filedel=" + F.FileExists(p).ToStr())
                F.DeleteDirectory(base, true)
                F.DeleteFile(base + ".zip")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "read=hello!\nexists=true\nsize=9\nlines=2\nappendedlines=3\ncopied=true\n" +
                        "renamed=true\nbytes=3\nappby=4\ndirinfo=true\nfileinfo=true\npathexists=false\ndirs=0\nfiles=4\n" +
                        "xml=<?xml version=\"1.0\" encoding=\"utf-8\"?>\n<root>\n  <a>1</a>\n</root>\n" +
                        "yaml={\"name\": \"bob\"}\nzip=6:true\nmtime-ok\nsel=true\ndeleted=false\nmoved=true\nfiledel=false\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-FILE003-N1",
            ApiIds = ["API-MOD-003", "API-MOD-004", "API-MOD-005", "API-MOD-006", "API-MOD-007",
                "API-MOD-008", "API-MOD-009", "API-MOD-010", "API-MOD-011", "API-MOD-012",
                "API-MOD-013", "API-MOD-014", "API-MOD-015", "API-MOD-016", "API-MOD-017",
                "API-MOD-018", "API-MOD-019", "API-MOD-020", "API-MOD-021", "API-MOD-022",
                "API-MOD-023", "API-MOD-024", "API-MOD-025", "API-MOD-026", "API-MOD-027",
                "API-MOD-028", "API-MOD-029", "API-MOD-030", "API-MOD-031", "API-MOD-032",
                "API-MOD-033"],
            ScenarioIds = Dims([.. Enumerable.Range(3, 31)], "boundary"),
            ScenarioKind = ScenarioKind.Boundary,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import File
                base <- "o8conf-bnd"
                if File.DirectoryExists(base) { File.DeleteDirectory(base, true) }
                if File.FileExists(base + ".zip") { File.DeleteFile(base + ".zip") }
                File.CreateDirectory(base)
                File.FileWrite(base + "/empty.txt", "")
                PrintLine("size0=" + File.GetFileSize(base + "/empty.txt").ToStr())
                PrintLine("read0=" + File.FileRead(base + "/empty.txt").Length.ToStr())
                File.FileWriteLines(base + "/lines.txt", [])
                PrintLine("lines0=" + File.FileReadLines(base + "/lines.txt").Length.ToStr())
                PrintLine("dirs0=" + File.GetDirectories(base).Length.ToStr())
                PrintLine("files0=" + File.GetFiles(base).Length.ToStr())
                File.WriteAllBytes(base + "/b.bin", [])
                PrintLine("bytes0=" + File.ReadAllBytes(base + "/b.bin").Length.ToStr())
                File.AppendAllBytes(base + "/b.bin", [])
                PrintLine("appby0=" + File.ReadAllBytes(base + "/b.bin").Length.ToStr())
                PrintLine("missingFile=" + File.FileExists(base + "/nope").ToStr())
                PrintLine("missingDir=" + File.DirectoryExists(base + "/nope").ToStr())
                File.CreateDirectory(base + "/one")
                PrintLine("dirs1=" + File.GetDirectories(base).Length.ToStr())
                File.FileWrite(base + "/one.txt", "a")
                PrintLine("size1=" + File.GetFileSize(base + "/one.txt").ToStr())
                File.FileAppend(base + "/one.txt", "")
                PrintLine("appendEmpty=" + File.FileRead(base + "/one.txt").Length.ToStr())
                File.FileAppendLines(base + "/lines.txt", [])
                PrintLine("appendLinesEmpty=" + File.FileReadLines(base + "/lines.txt").Length.ToStr())
                File.CopyFile(base + "/empty.txt", base + "/copy.txt")
                PrintLine("copyEmpty=" + File.GetFileSize(base + "/copy.txt").ToStr())
                File.RenameFile(base + "/copy.txt", base + "/ren.txt")
                PrintLine("renamed=" + File.FileExists(base + "/ren.txt").ToStr())
                PrintLine("dirInfoSelf=" + File.GetDirectoryInfo(base).Contains("o8conf-bnd").ToStr())
                PrintLine("fileInfo=" + File.GetFileInfo(base + "/empty.txt").Contains("empty.txt").ToStr())
                File.WriteXml(base + "/x.xml", "<root/>")
                PrintLine("xmlOk=" + File.ReadXml(base + "/x.xml").Contains("<root").ToStr())
                File.WriteYaml(base + "/empty.yaml", {})
                PrintLine("yamlEmpty=" + File.ReadYaml(base + "/empty.yaml").ToStr())
                File.CompressZip(base + "/one", base + ".zip")
                PrintLine("zipEmptyDir=" + File.ZipReadAll(base + ".zip").Length.ToStr())
                File.UnpackZip(base + ".zip", base + "/unz")
                PrintLine("unpacked=" + File.DirectoryExists(base + "/unz").ToStr())
                File.SetLastWriteTime(base + "/empty.txt", File.GetLastWriteTime(base + "/empty.txt"))
                PrintLine("mtimeSelf=ok")
                File.DeleteFile(base + "/empty.txt")
                PrintLine("delEmpty=" + File.FileExists(base + "/empty.txt").ToStr())
                File.DeleteDirectory(base + "/one", false)
                PrintLine("delEmptyDir=" + File.DirectoryExists(base + "/one").ToStr())
                File.MoveDirectory(base + "/unz", base + "/moved")
                PrintLine("moveEmpty=" + File.DirectoryExists(base + "/moved").ToStr())
                File.DeleteDirectory(base, true)
                if File.FileExists(base + ".zip") { File.DeleteFile(base + ".zip") }
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "size0=3\nread0=0\nlines0=0\ndirs0=0\nfiles0=2\nbytes0=0\nappby0=0\n" +
                        "missingFile=false\nmissingDir=false\ndirs1=1\nsize1=4\nappendEmpty=1\n" +
                        "appendLinesEmpty=0\ncopyEmpty=3\nrenamed=true\ndirInfoSelf=true\nfileInfo=true\n" +
                        "xmlOk=true\nyamlEmpty=[]\nzipEmptyDir=0\nunpacked=true\nmtimeSelf=ok\n" +
                        "delEmpty=false\ndelEmptyDir=false\nmoveEmpty=true\n")
        },
        new ConformanceCase
        {
            CaseId = "API-MOD-FILE004-N1",
            ApiIds = ["API-MOD-003", "API-MOD-004", "API-MOD-005", "API-MOD-006", "API-MOD-007",
                "API-MOD-008", "API-MOD-009", "API-MOD-010", "API-MOD-011", "API-MOD-012",
                "API-MOD-013", "API-MOD-014", "API-MOD-015", "API-MOD-016", "API-MOD-017",
                "API-MOD-018", "API-MOD-019", "API-MOD-020", "API-MOD-021", "API-MOD-022",
                "API-MOD-023", "API-MOD-024", "API-MOD-025", "API-MOD-026", "API-MOD-027",
                "API-MOD-028", "API-MOD-029", "API-MOD-030", "API-MOD-031", "API-MOD-032",
                "API-MOD-033"],
            ScenarioIds = Dims([.. Enumerable.Range(3, 31)], "invalid_args_negative"),
            ScenarioKind = ScenarioKind.Error,
            EnvironmentDependencies = ["temp_filesystem"],
            SourceCode = """
                import File
                n <- 0
                try { File.AppendAllBytes() } catch (x) { n <- n + 1 }
                try { File.CompressZip() } catch (x) { n <- n + 1 }
                try { File.CopyFile() } catch (x) { n <- n + 1 }
                try { File.CreateDirectory() } catch (x) { n <- n + 1 }
                try { File.DeleteDirectory() } catch (x) { n <- n + 1 }
                try { File.DeleteFile() } catch (x) { n <- n + 1 }
                try { File.DirectoryExists() } catch (x) { n <- n + 1 }
                try { File.FileAppend() } catch (x) { n <- n + 1 }
                try { File.FileAppendLines() } catch (x) { n <- n + 1 }
                try { File.FileExists() } catch (x) { n <- n + 1 }
                try { File.FileRead() } catch (x) { n <- n + 1 }
                try { File.FileReadLines() } catch (x) { n <- n + 1 }
                try { File.FileWrite() } catch (x) { n <- n + 1 }
                try { File.FileWriteLines() } catch (x) { n <- n + 1 }
                try { File.GetDirectories() } catch (x) { n <- n + 1 }
                try { File.GetDirectoryInfo() } catch (x) { n <- n + 1 }
                try { File.GetFileInfo() } catch (x) { n <- n + 1 }
                try { File.GetFileSize() } catch (x) { n <- n + 1 }
                try { File.GetFiles() } catch (x) { n <- n + 1 }
                try { File.GetLastWriteTime() } catch (x) { n <- n + 1 }
                try { File.MoveDirectory() } catch (x) { n <- n + 1 }
                try { File.ReadAllBytes() } catch (x) { n <- n + 1 }
                try { File.ReadXml() } catch (x) { n <- n + 1 }
                try { File.ReadYaml() } catch (x) { n <- n + 1 }
                try { File.RenameFile() } catch (x) { n <- n + 1 }
                try { File.SetLastWriteTime() } catch (x) { n <- n + 1 }
                try { File.UnpackZip() } catch (x) { n <- n + 1 }
                try { File.WriteAllBytes() } catch (x) { n <- n + 1 }
                try { File.WriteXml() } catch (x) { n <- n + 1 }
                try { File.WriteYaml() } catch (x) { n <- n + 1 }
                try { File.ZipReadAll() } catch (x) { n <- n + 1 }
                PrintLine("arity=" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "arity=31\n")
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
