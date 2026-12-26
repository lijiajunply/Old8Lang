using System.Diagnostics;
using Newtonsoft.Json.Linq;
using Old8Lang.Tests.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Old8Lang.Tests.LanguageServer.Services.Dsl;

/// <summary>真实语言服务器进程中的信任、合并发布、补全与进程清理</summary>
[Collection("Sequential")]
public sealed class DslLanguageServerProcessTests : IDisposable
{
    private readonly DslTestProject _project = new();
    private readonly Process _server;
    private readonly StdioLspClient _client;

    public DslLanguageServerProcessTests()
    {
        _server = Process.Start(new ProcessStartInfo("dotnet", [StdioLspClient.LocateLanguageServerDll()])
        {
            WorkingDirectory = _project.Root,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false
        })!;
        _client = new StdioLspClient(_server.StandardInput.BaseStream, _server.StandardOutput.BaseStream);
    }

    public void Dispose()
    {
        if (!_server.HasExited)
        {
            _server.Kill(entireProcessTree: true);
        }

        _server.Dispose();
        _project.Dispose();
    }

    [Fact]
    public async Task Trust_ControlsPlugin_AndProcessesAreCleanedUp()
    {
        var uri = _project.Uri();
        await StartAsync();

        // 两个 DSL 块之间有一个普通的语义错误。
        const string text = "a <- dsl edit \"\"\"\nok bad\n\"\"\"\nPrintLine(missingName)\nb <- dsl edit \"\"\"\nbad\n\"\"\"\n";
        await OpenAsync(uri, text);
        var before = await _client.WaitForDiagnosticsAsync(uri, 1);
        Assert.Equal(["O8-SEM-001"], Codes(before));
        Assert.Empty(await CompleteAsync(uri, 1, 3));
        Assert.Empty(_project.LoadedBy);

        await TrustAsync(_project.Root);
        var after = await WaitForAsync(uri, codes => codes.Contains("BAD"));
        Assert.Equal(["BAD", "BAD", "O8-SEM-001"], Codes(after).Order());
        Assert.Equal([(1, 3, 6), (5, 0, 3)], after["diagnostics"]!.Where(item => item["code"]?.ToString() == "BAD").Select(item =>
            ((int)item["range"]!["start"]!["line"]!, (int)item["range"]!["start"]!["character"]!, (int)item["range"]!["end"]!["character"]!)));

        Assert.Equal(["at-1-3"], await CompleteAsync(uri, 1, 3));
        var outside = await CompleteAsync(uri, 7, 0);
        Assert.Contains("while", outside);
        Assert.DoesNotContain(outside, label => label.StartsWith("at-", StringComparison.Ordinal));
        var hover = await _client.SendRequestAsync("textDocument/hover", At(uri, 5, 1));
        Assert.Equal("hover 1:1", hover!["contents"]!["value"]!.ToString());
        Assert.Equal([(1, 3, 3, 16), (5, 0, 3, 16)], (await SemanticTokensAsync(uri)).Where(item => item.Line is 1 or 5));

        await TrustAsync();
        Assert.Equal(["O8-SEM-001"], Codes(await WaitForAsync(uri, codes => !codes.Contains("BAD"))));
        var first = Assert.Single(_project.LoadedBy);
        Assert.True(DslTestProject.WaitForExit(first));

        // 强制结束语言服务器后，插件进程不能残留。
        await TrustAsync(_project.Root);
        await WaitForAsync(uri, codes => codes.Contains("BAD"));
        var second = _project.LoadedBy[^1];
        Assert.NotEqual(first, second);
        _server.Kill();
        Assert.True(DslTestProject.WaitForExit(second));
        Assert.False(_project.WasExecuted);
    }

    [Fact]
    public async Task RapidEdits_PublishOnlyLatestResult_AndPluginUpdateAppliesWithoutEditing()
    {
        var uri = _project.Uri();
        await StartAsync();
        await TrustAsync(_project.Root);
        await OpenAsync(uri, DslTestProject.Source("bad"));
        for (var version = 2; version <= 50; version++)
        {
            await _client.SendNotificationAsync("textDocument/didChange", new JObject
            {
                ["textDocument"] = new JObject { ["uri"] = uri, ["version"] = version },
                ["contentChanges"] = new JArray { new JObject { ["text"] = DslTestProject.Source(new string(' ', version) + "bad") } }
            });
        }

        var versions = new List<int>();
        JToken latest;
        do
        {
            latest = await _client.WaitForDiagnosticsAsync(uri);
            versions.Add((int)latest["version"]!);
        } while (versions[^1] != 50 || !Codes(latest).Contains("BAD"));

        Assert.Equal(versions.Order(), versions);
        Assert.Equal(50, (int)Assert.Single(latest["diagnostics"]!)["range"]!["start"]!["character"]!);

        _project.UpdatePlugin("v2");
        var updated = await WaitForAsync(uri, codes => codes.Contains("BAD"));
        Assert.StartsWith("v2", Assert.Single(updated["diagnostics"]!)["message"]!.ToString());

        await _client.SendRequestAsync("shutdown", null);
        await _client.SendNotificationAsync("exit", null);
        Assert.All(_project.LoadedBy, id => Assert.True(DslTestProject.WaitForExit(id)));
    }

    [Fact]
    public async Task ConfigurationProblem_IsShownInManifest_AndClearedAfterInstall()
    {
        using var project = new DslTestProject(install: false);
        await StartAsync();
        await OpenAsync(project.Uri(), DslTestProject.Source("bad"));

        var problem = Assert.Single((await _client.WaitForDiagnosticsAsync(project.ManifestUri))["diagnostics"]!);
        Assert.Contains("请先运行包还原/安装", problem["message"]!.ToString());
        Assert.Equal(4, (int)problem["range"]!["start"]!["line"]!);

        project.Install();
        Assert.Empty((await _client.WaitForDiagnosticsAsync(project.ManifestUri))["diagnostics"]!);
        Assert.Empty(project.LoadedBy);
    }

    private async Task StartAsync()
    {
        await _client.SendRequestAsync("initialize", new JObject
        {
            ["processId"] = Environment.ProcessId,
            ["rootUri"] = DocumentUri.FromFileSystemPath(_project.Root).ToString(),
            ["capabilities"] = new JObject()
        });
        await _client.SendNotificationAsync("initialized", new JObject());
    }

    private Task OpenAsync(string uri, string text) => _client.SendNotificationAsync("textDocument/didOpen", new JObject
    {
        ["textDocument"] = new JObject { ["uri"] = uri, ["languageId"] = "old8lang", ["version"] = 1, ["text"] = text }
    });

    private Task TrustAsync(params string[] roots) => _client.SendNotificationAsync(
        "old8lang/workspaceTrust", new JObject { ["trustedRoots"] = new JArray(roots.Cast<object>().ToArray()) });

    private async Task<string[]> CompleteAsync(string uri, int line, int character)
    {
        var result = await _client.SendRequestAsync("textDocument/completion", At(uri, line, character));
        var items = result as JArray ?? result!["items"]!;
        return [.. items.Select(item => item["label"]!.ToString())];
    }

    private async Task<List<(int Line, int Column, int Length, int Kind)>> SemanticTokensAsync(string uri)
    {
        var result = await _client.SendRequestAsync("textDocument/semanticTokens/full", new JObject
        {
            ["textDocument"] = new JObject { ["uri"] = uri }
        });
        var tokens = new List<(int, int, int, int)>();
        var (line, column) = (0, 0);
        foreach (var item in result!["data"]!.Select(value => (int)value).Chunk(5))
        {
            column = item[0] == 0 ? column + item[1] : item[1];
            line += item[0];
            tokens.Add((line, column, item[2], item[3]));
        }

        return tokens;
    }

    private async Task<JToken> WaitForAsync(string uri, Func<string[], bool> matches)
    {
        while (true)
        {
            var published = await _client.WaitForDiagnosticsAsync(uri, timeoutMs: 30_000);
            if (matches(Codes(published)))
            {
                return published;
            }
        }
    }

    private static string[] Codes(JToken published) =>
        [.. published["diagnostics"]!.Select(item => item["code"]?.ToString() ?? "")];

    private static JObject At(string uri, int line, int character) => new()
    {
        ["textDocument"] = new JObject { ["uri"] = uri },
        ["position"] = new JObject { ["line"] = line, ["character"] = character }
    };
}
