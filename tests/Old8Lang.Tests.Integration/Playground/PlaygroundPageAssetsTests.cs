using System.Text;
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
    public async Task Example_ProducesExactOutput(string file)
    {
        var entry = Index.EnumerateArray().Single(item => item.GetProperty("file").GetString() == file);
        var input = entry.TryGetProperty("input", out var text) ? text.GetString()! : "";
        var expected = Expected.EnumerateArray().Single(item => item.GetProperty("file").GetString() == file);
        var source = File.ReadAllText(Path.Combine(ExamplesRoot, file));
        var expectedOutput = expected.GetProperty("stdout").GetString();

        if (expected.TryGetProperty("gui", out var gui) && gui.GetBoolean())
        {
            var (result, output) = await RunGuiExampleAsync(source, input);
            Assert.Empty(result.Diagnostics);
            Assert.Equal(expectedOutput, output);
            return;
        }

        var (syncResult, syncOutput) = PlaygroundHarness.Run(source, input);

        Assert.Empty(syncResult.Diagnostics);
        Assert.Equal(expectedOutput, syncOutput);
    }

    private static async Task<(PlaygroundResult Result, string Output)> RunGuiExampleAsync(string source,
        string input)
    {
        var frames = new List<string>();
        var output = new StringBuilder();
        var runner = new PlaygroundRunner(json => frames.Add(json));
        var running = runner.RunAsync(source, input, text => output.Append(text));
        var mount = frames.Select(frame => JsonDocument.Parse(frame).RootElement).FirstOrDefault(frame =>
            frame.GetProperty("type").GetString() == "mount");
        Assert.True(mount.ValueKind == JsonValueKind.Object, "GUI 示例未发送 mount 帧");
        var windowClosed = JsonSerializer.Serialize(new { type = "windowClosed", windowId = mount.GetProperty("windowId").GetString() });
        Assert.True(runner.DeliverGuiEvent(windowClosed));
        var result = await running;
        return (result, output.ToString());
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
    public void GuiPreviewAssets_MatchWebGuiLibraryAssets()
    {
        var root = ResourceLocator.RepositoryRoot;
        foreach (var file in new[] { "o8-gui-dom.js", "o8-gui.css" })
        {
            var source = File.ReadAllText(Path.Combine(root, "libs", "Old8Lang.GuiLib.Web", "Assets", file));
            var deployed = File.ReadAllText(Path.Combine(root, "apps", "Old8Lang.Playground", "wwwroot", file));
            Assert.Equal(source, deployed);
        }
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
