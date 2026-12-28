using System.Text.Json;
using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Playground;

/// <summary>页面内置示例与高亮关键字。</summary>
public class PlaygroundPageAssetsTests
{
    private static readonly string ExamplesRoot = Path.Combine(
        ResourceLocator.RepositoryRoot, "apps", "Old8Lang.Playground", "wwwroot", "examples");

    private static readonly JsonElement Index = Load(Path.Combine(ExamplesRoot, "index.json"));

    private static readonly JsonElement Expected = Load(Path.Combine(
        ResourceLocator.RepositoryRoot, "tests", "Catalog", "playground-corpus.json")).GetProperty("examples");

    public static TheoryData<string> Examples() => [.. Files(Index)];

    [Theory]
    [MemberData(nameof(Examples))]
    public void Example_ProducesExactOutput(string file)
    {
        var entry = Index.EnumerateArray().Single(item => item.GetProperty("file").GetString() == file);
        var input = entry.TryGetProperty("input", out var text) ? text.GetString()! : "";
        var expected = Expected.EnumerateArray().Single(item => item.GetProperty("file").GetString() == file);

        var (result, output) = PlaygroundHarness.Run(File.ReadAllText(Path.Combine(ExamplesRoot, file)), input);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(expected.GetProperty("stdout").GetString(), output);
    }

    [Fact]
    public void Index_ListsEveryExampleFile_InExpectedOrder()
    {
        Assert.Equal(Files(Expected), Files(Index));
        Assert.Equal(
            Directory.GetFiles(ExamplesRoot, "*.old8").Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal),
            Files(Index).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Keywords_ComeFromLexerRegistrations()
    {
        var expectedReserved = Enum.GetNames<Old8Lang.LangParser.KeywordType>()
            .Count(name => name != nameof(Old8Lang.LangParser.KeywordType.IsNot));
        Assert.Equal(expectedReserved, PlaygroundKeywords.Current.Reserved.Count);
        Assert.Contains("record", PlaygroundKeywords.Current.Reserved);
        Assert.Contains("is", PlaygroundKeywords.Current.Reserved);
        Assert.Contains("not", PlaygroundKeywords.Current.Reserved);
        Assert.DoesNotContain("isnot", PlaygroundKeywords.Current.Reserved);
        Assert.Contains("union", PlaygroundKeywords.Current.Contextual);
        Assert.Empty(PlaygroundKeywords.Current.Reserved.Intersect(PlaygroundKeywords.Current.Contextual));
    }

    private static IEnumerable<string> Files(JsonElement items) =>
        items.EnumerateArray().Select(item => item.GetProperty("file").GetString()!);

    private static JsonElement Load(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }
}
