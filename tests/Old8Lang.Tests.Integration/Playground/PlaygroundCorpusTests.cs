using System.Text.Json;
using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Playground;

/// <summary>
/// 用 Conformance 共享语料验证 Playground。每个入选语料必须被归为“可运行”或“应拒绝”之一，
/// 新增语料若用到 async 或线程，需要登记到 <c>tests/Catalog/playground-corpus.json</c>。
/// </summary>
public class PlaygroundCorpusTests
{
    private static readonly JsonElement Catalog = LoadCatalog();

    private static readonly HashSet<string> RejectedFiles =
        [.. Catalog.GetProperty("rejected").EnumerateArray().Select(item => item.GetString()!)];

    private static readonly string SuiteRoot = ResourceLocator.ResolveTestFile("Conformance");

    public static TheoryData<string> Runnable() => [.. Entries().Select(entry => entry.File).Where(file => !RejectedFiles.Contains(file))];

    public static TheoryData<string> Rejected() => [.. RejectedFiles];

    [Theory]
    [MemberData(nameof(Runnable))]
    public void SynchronousCorpus_ProducesExactOutput(string file)
    {
        var expected = Entries().Single(entry => entry.File == file).Stdout;

        var (result, output) = PlaygroundHarness.Run(File.ReadAllText(Path.Combine(SuiteRoot, file)));

        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == PlaygroundSeverity.Error);
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal(expected, output);
    }

    [Theory]
    [MemberData(nameof(Rejected))]
    public void ConcurrentCorpus_IsRejectedWithLineNumbers(string file)
    {
        var (result, output) = PlaygroundHarness.Run(File.ReadAllText(Path.Combine(SuiteRoot, file)));

        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Equal(string.Empty, output);
        Assert.NotEmpty(result.Diagnostics);
        Assert.All(result.Diagnostics, diagnostic =>
        {
            Assert.Equal(PlaygroundErrorCodes.Unsupported, diagnostic.Code);
            Assert.InRange(diagnostic.Line, 1, int.MaxValue);
        });
    }

    [Fact]
    public void ModuleSamples_CoverEveryOpenModule()
    {
        Assert.Equal(PlaygroundModules.Names,
            Catalog.GetProperty("modules").EnumerateArray().Select(sample => sample.GetProperty("name").GetString()!));
    }

    public static TheoryData<string> Modules() => [.. PlaygroundModules.Names];

    [Theory]
    [MemberData(nameof(Modules))]
    public void ModuleSample_ProducesExactOutput(string module)
    {
        var sample = Catalog.GetProperty("modules").EnumerateArray().Single(item => item.GetProperty("name").GetString() == module);

        var (result, output) = PlaygroundHarness.Run(sample.GetProperty("source").GetString()!);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(ExpectedModuleOutput(module, sample.GetProperty("stdout").GetString()!), output);
    }

    [Fact]
    public void RejectedFiles_AreAllSelectedCorpusEntries()
    {
        Assert.Empty(RejectedFiles.Except(Entries().Select(entry => entry.File), StringComparer.Ordinal));
    }

    /// <summary>
    /// ConvertJsonToCsv 以平台换行分隔各行，PrintLine 的行尾固定为 LF；只换算 Csv 样例末段的这一处行分隔。
    /// </summary>
    private static string ExpectedModuleOutput(string module, string golden)
    {
        if (module != "Csv") return golden;

        const string csvText = "a,b\n1,\"x,y\"\n";
        Assert.EndsWith(csvText, golden, StringComparison.Ordinal);
        return golden[..^csvText.Length] + "a,b" + Environment.NewLine + "1,\"x,y\"\n";
    }

    /// <summary>支持 VM、期望成功、不依赖文件或环境、与 GUI/WebAPI 无关的语料。</summary>
    private static IEnumerable<(string File, string Stdout)> Entries()
    {
        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(SuiteRoot, "manifest.json")));
        List<(string, string)> selected = [];
        foreach (var entry in manifest.RootElement.GetProperty("entries").EnumerateArray())
        {
            var file = entry.GetProperty("file").GetString()!;
            var expectation = entry.GetProperty("expectation");
            if (expectation.GetProperty("kind").GetString() != "success" ||
                !entry.GetProperty("modes").EnumerateArray().Any(mode => mode.GetString() == "Vm") ||
                HasItems(entry, "resources") || HasItems(entry, "environmentDependencies") ||
                file.StartsWith("gui/", StringComparison.Ordinal) || file.StartsWith("webapi/", StringComparison.Ordinal))
            {
                continue;
            }

            selected.Add((file, expectation.GetProperty("stdout").GetString()!));
        }

        return selected;
    }

    private static JsonElement LoadCatalog()
    {
        var path = Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "playground-corpus.json");
        using var catalog = JsonDocument.Parse(File.ReadAllText(path));
        return catalog.RootElement.Clone();
    }

    private static bool HasItems(JsonElement entry, string property) =>
        entry.TryGetProperty(property, out var items) && items.GetArrayLength() > 0;
}
