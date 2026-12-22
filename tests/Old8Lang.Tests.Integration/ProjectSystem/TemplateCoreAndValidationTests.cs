using System.Text;
using Old8Lang.ProjectManagement.Templates;

namespace Old8Lang.Tests.Integration.ProjectSystem;

/// <summary>
/// G2：模板清单校验、规划渲染与事务写入测试
/// </summary>
public class TemplateCoreAndValidationTests : IDisposable
{
    private readonly string _tempDir;

    public TemplateCoreAndValidationTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"old8_tpl_core_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempDir))
            {
                Directory.Delete(_tempDir, recursive: true);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略临时目录清理错误
        }
    }

    [Theory]
    [InlineData("""{"schemaVersion":2,"name":"A","shortName":"demo","description":"d","files":[]}""", "schemaVersion=2")]
    [InlineData("""{"schemaVersion":1,"name":"A","shortName":"demo","description":"d","unknown":1,"files":[]}""", "未知字段")]
    [InlineData("""{"schemaVersion":1,"name":"A","name":"B","shortName":"demo","description":"d","files":[]}""", "重复的 JSON 键")]
    [InlineData("""{"schemaVersion":1,"name":"A","shortName":"list","description":"d","files":[]}""", "保留子命令")]
    [InlineData("""{"schemaVersion":1,"name":"A","shortName":"Demo","description":"d","files":[]}""", "小写 ASCII")]
    [InlineData("""{"schemaVersion":1,"name":"A","shortName":"demo","description":"d","files":[{"source":"../a.txt","target":"a.txt"}]}""", "'..'")]
    [InlineData("""{"schemaVersion":1,"name":"A","shortName":"demo","description":"d","files":[{"source":"a.txt","target":"/abs/a.txt"}]}""", "绝对路径")]
    [InlineData("""{"schemaVersion":1,"name":"A","shortName":"demo","description":"d","files":[{"source":"a.txt","target":"a.txt","when":"unknownFlag"}]}""", "未声明的参数")]
    public void ParseAndValidateDescriptor_RejectsInvalidManifest(string json, string expectedMessagePart)
    {
        var ex = Assert.Throws<TemplateException>(() => TemplateValidator.ParseAndValidateDescriptor(json));
        Assert.Contains(expectedMessagePart, ex.Message);
    }

    [Fact]
    public void ParseAndValidateDescriptor_RejectsMissingSourceFile()
    {
        const string json = """
            {
              "schemaVersion": 1,
              "name": "Demo",
              "shortName": "demo",
              "description": "demo",
              "files": [
                { "source": "missing.txt", "target": "missing.txt" }
              ]
            }
            """;

        var provider = new InMemoryTemplateContentProvider(new Dictionary<string, string>());
        var ex = Assert.Throws<TemplateException>(() => TemplateValidator.ParseAndValidateDescriptor(json, provider));
        Assert.Contains("missing.txt", ex.Message);
    }

    [Fact]
    public void RenderTemplateText_SinglePassDoesNotRecursivelyExpandAndRejectsUnknownToken()
    {
        var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ProjectName"] = "{{Version}}",
            ["Version"] = "1.0.0"
        };

        var rendered = TemplatePlanner.RenderTemplateText("Name={{ProjectName}}, Ver={{Version}}", tokens, "test");
        Assert.Equal("Name={{Version}}, Ver=1.0.0", rendered);

        var ex = Assert.Throws<TemplateException>(() =>
            TemplatePlanner.RenderTemplateText("Bad={{UnknownToken}}", tokens, "test"));
        Assert.Contains("UnknownToken", ex.Message);
    }

    [Fact]
    public void Planner_DetectsCrossPlatformCaseAndUnicodeNormalizationCollisions()
    {
        // "e\u0301" (NFD) 与 "\u00e9" (NFC) 在跨平台规范化后冲突
        const string json = """
            {
              "schemaVersion": 1,
              "name": "Collision",
              "shortName": "collision",
              "description": "collision",
              "files": [
                { "source": "a.txt", "target": "cafe\u0301.txt" },
                { "source": "b.txt", "target": "caf\u00e9.txt" }
              ]
            }
            """;

        var provider = new InMemoryTemplateContentProvider(new Dictionary<string, string>
        {
            ["a.txt"] = "a",
            ["b.txt"] = "b"
        });
        var descriptor = TemplateValidator.ParseAndValidateDescriptor(json, provider);
        var entry = new TemplateEntry
        {
            Descriptor = descriptor,
            SourceKind = TemplateSourceKind.BuiltIn,
            PackageId = "Test",
            Version = "1.0.0",
            ContentProvider = provider
        };

        var ex = Assert.Throws<TemplateException>(() =>
            TemplatePlanner.Plan(entry, new TemplateGenerationOptions
            {
                ProjectName = "Demo",
                OutputDirectory = Path.Combine(_tempDir, "out")
            }));

        Assert.Contains("重复输出冲突", ex.Message);
    }

    [Fact]
    public void PlannerAndWriter_CopyTextAppendProjectAndEmptyDir_WorkEndToEnd()
    {
        const string manifestJson = """
            {
              "schemaVersion": 1,
              "name": "Full",
              "shortName": "full",
              "description": "full",
              "parameters": {
                "extra": { "type": "bool", "default": false, "description": "add extra" },
                "port": { "type": "int", "default": 8080, "min": 1, "max": 65535, "description": "port" }
              },
              "directories": ["empty-dir"],
              "files": [
                { "source": "o8package.json", "target": "o8package.json", "mode": "project" },
                { "source": "src/main.old8", "target": "src/main.old8", "mode": "copy" },
                { "source": ".env", "target": ".env", "mode": "text" },
                { "source": "README.md", "target": "README.md", "mode": "text" },
                { "source": "extra.md", "target": "README.md", "mode": "append", "when": "extra" }
              ],
              "scripts": [
                { "name": "extra-run", "command": "run src/main.old8", "when": "extra" }
              ]
            }
            """;

        var provider = new InMemoryTemplateContentProvider(new Dictionary<string, string>
        {
            ["o8package.json"] = """{"projectName":"p","version":"1.0.0","main":"src/main.old8","scripts":{"start":"run src/main.old8"}}""",
            ["src/main.old8"] = """PrintLine("{{RawUntouched}}")""",
            [".env"] = "PORT={{param.port}}",
            ["README.md"] = "# {{ProjectName}}",
            ["extra.md"] = "## Extra Section"
        });

        var descriptor = TemplateValidator.ParseAndValidateDescriptor(manifestJson, provider);
        var entry = new TemplateEntry
        {
            Descriptor = descriptor,
            SourceKind = TemplateSourceKind.BuiltIn,
            PackageId = "Test",
            Version = "1.0.0",
            ContentProvider = provider
        };

        var targetDir = Path.Combine(_tempDir, "full-out");
        var plan = TemplatePlanner.Plan(entry, new TemplateGenerationOptions
        {
            ProjectName = "FullDemo",
            OutputDirectory = targetDir,
            RawParameters = new Dictionary<string, string?> { ["extra"] = null, ["port"] = "9090" }
        });

        var result = TemplateWriter.Write(plan);

        Assert.True(Directory.Exists(Path.Combine(targetDir, "empty-dir")));
        Assert.Equal("PrintLine(\"{{RawUntouched}}\")", File.ReadAllText(Path.Combine(targetDir, "src/main.old8")));
        Assert.Equal("PORT=9090", File.ReadAllText(Path.Combine(targetDir, ".env")));
        var readme = File.ReadAllText(Path.Combine(targetDir, "README.md"));
        Assert.Contains("# FullDemo", readme);
        Assert.Contains("## Extra Section", readme);
        Assert.Contains("extra-run", File.ReadAllText(Path.Combine(targetDir, "o8package.json")));
        Assert.Equal(4, result.CreatedFiles.Count);
    }

    [Fact]
    public void Writer_RejectsNonEmptyDirectoryAndPreservesExistingFileDigest()
    {
        var existingDir = Path.Combine(_tempDir, "non-empty");
        Directory.CreateDirectory(existingDir);
        var existingFile = Path.Combine(existingDir, "keep.txt");
        File.WriteAllText(existingFile, "original-content", Encoding.UTF8);

        const string json = """
            {
              "schemaVersion": 1,
              "name": "Min",
              "shortName": "min",
              "description": "min",
              "files": [
                { "source": "a.txt", "target": "a.txt" }
              ]
            }
            """;

        var provider = new InMemoryTemplateContentProvider(new Dictionary<string, string> { ["a.txt"] = "hello" });
        var entry = new TemplateEntry
        {
            Descriptor = TemplateValidator.ParseAndValidateDescriptor(json, provider),
            SourceKind = TemplateSourceKind.BuiltIn,
            PackageId = "Test",
            Version = "1.0.0",
            ContentProvider = provider
        };

        var plan = TemplatePlanner.Plan(entry, new TemplateGenerationOptions
        {
            ProjectName = "KeepTest",
            OutputDirectory = existingDir
        });

        var ex = Assert.Throws<TemplateException>(() => TemplateWriter.Write(plan));
        Assert.Contains("不为空", ex.Message);
        Assert.Equal("original-content", File.ReadAllText(existingFile));
        Assert.False(File.Exists(Path.Combine(existingDir, "a.txt")));
    }

    [Fact]
    public void Writer_RejectsSymlinkTarget()
    {
        var realDir = Path.Combine(_tempDir, "real-empty");
        Directory.CreateDirectory(realDir);
        var linkDir = Path.Combine(_tempDir, "link-target");
        Directory.CreateSymbolicLink(linkDir, realDir);

        const string json = """
            {
              "schemaVersion": 1,
              "name": "Min",
              "shortName": "min",
              "description": "min",
              "files": [
                { "source": "a.txt", "target": "a.txt" }
              ]
            }
            """;

        var provider = new InMemoryTemplateContentProvider(new Dictionary<string, string> { ["a.txt"] = "hello" });
        var entry = new TemplateEntry
        {
            Descriptor = TemplateValidator.ParseAndValidateDescriptor(json, provider),
            SourceKind = TemplateSourceKind.BuiltIn,
            PackageId = "Test",
            Version = "1.0.0",
            ContentProvider = provider
        };

        var plan = TemplatePlanner.Plan(entry, new TemplateGenerationOptions
        {
            ProjectName = "LinkTest",
            OutputDirectory = linkDir
        });

        var ex = Assert.Throws<TemplateException>(() => TemplateWriter.Write(plan));
        Assert.Contains("符号链接", ex.Message);
        Assert.Empty(Directory.EnumerateFileSystemEntries(realDir));
    }
}
