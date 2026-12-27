using System.Diagnostics;
using Newtonsoft.Json.Linq;
using Old8Lang.Tests.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol;
using Xunit.Abstractions;

namespace Old8Lang.Tests.LanguageServer.Services.Dsl;

/// <summary>真实语言服务器进程中的信任、合并发布、补全与进程清理</summary>
[Collection("Sequential")]
public sealed class DslLanguageServerProcessTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly DslTestProject _project = new();
    private readonly Process _server;
    private readonly StdioLspClient _client;

    public DslLanguageServerProcessTests(ITestOutputHelper output)
    {
        _output = output;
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
    public async Task ShutdownAndExit_EndServerWithCodeZero_AndPlugin()
    {
        using var plugin = await StartPluginAsync();
        await _client.SendRequestAsync("shutdown", null);
        await _client.SendNotificationAsync("exit", null);
        AssertBothExit(plugin);
        Assert.Equal(0, _server.ExitCode);
    }

    [Fact]
    public async Task InputClosedWithoutExit_EndsServerAndPlugin()
    {
        using var plugin = await StartPluginAsync();
        _server.StandardInput.Close();
        AssertBothExit(plugin);
    }

    [Fact]
    public void InputClosedBeforeInitialize_EndsServer()
    {
        _server.StandardInput.Close();
        Assert.True(_server.WaitForExit(15_000));
        _output.WriteLine($"server pid={_server.Id} exitCode={_server.ExitCode}");
    }

    [Fact]
    public async Task InitializeRequest_HalfClosedBeforeReadingReply_PreservesResponseAndExits()
    {
        using var halfClose = new HalfCloseOnFlushStream(_server.StandardInput.BaseStream);
        var client = new StdioLspClient(halfClose, _server.StandardOutput.BaseStream);
        var response = await client.SendRequestAsync("initialize", new JObject
        {
            ["processId"] = Environment.ProcessId,
            ["rootUri"] = DocumentUri.FromFileSystemPath(_project.Root).ToString(),
            ["capabilities"] = new JObject()
        });

        Assert.IsType<JObject>(response!["capabilities"]);
        Assert.True(_server.WaitForExit(15_000));
        Assert.Equal(0, _server.ExitCode);
        Assert.Empty(_project.LoadedBy);
    }

    [Fact]
    public async Task ShutdownRequest_HalfClosedBeforeReadingReply_PreservesResponseAndCleansPlugin()
    {
        using var plugin = await StartPluginAsync();
        using var halfClose = new HalfCloseOnFlushStream(_server.StandardInput.BaseStream);
        var client = new StdioLspClient(halfClose, _server.StandardOutput.BaseStream);
        var response = await client.SendRequestAsync("shutdown", null);

        Assert.Equal(JTokenType.Null, response!.Type);
        AssertBothExit(plugin);
        Assert.Equal(0, _server.ExitCode);
        Assert.Equal([plugin.Id], _project.LoadedBy);
    }

    [Fact]
    public async Task KillingServer_DuringPluginLoop_EndsPlugin()
    {
        var uri = _project.Uri();
        await StartAsync();
        await TrustAsync(_project.Root);
        await OpenAsync(uri, DslTestProject.Source("loop"));
        using var plugin = await _project.WaitForEnteredAsync();
        Assert.False(plugin.HasExited);

        _server.Kill();
        AssertBothExit(plugin);
        Assert.Equal([plugin.Id], _project.LoadedBy);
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

    /// <summary>启动语言服务器，并让插件完成一次检查后保持空闲</summary>
    private async Task<ObservedProcess> StartPluginAsync()
    {
        var uri = _project.Uri();
        await StartAsync();
        await TrustAsync(_project.Root);
        await OpenAsync(uri, DslTestProject.Source("bad"));
        await WaitForAsync(uri, codes => codes.Contains("BAD"));
        var plugin = ObservedProcess.Attach(Assert.Single(_project.LoadedBy));
        Assert.False(plugin.HasExited);
        return plugin;
    }

    /// <summary>两个进程都必须自行结束；失败时也记录它们的状态</summary>
    private void AssertBothExit(ObservedProcess plugin)
    {
        var created = _server.StartTime.ToUniversalTime();
        var serverExited = _server.WaitForExit(15_000);
        var pluginExited = plugin.WaitForExit();
        _output.WriteLine($"server pid={_server.Id} created={created:O} exited={serverExited}" +
                          (serverExited ? $" exitCode={_server.ExitCode}" : ""));
        _output.WriteLine($"plugin {plugin}");
        Assert.Equal((true, true), (serverExited, pluginExited));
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

    /// <summary>完整帧 flush 后立刻半关闭；客户端尚未开始读取任何回复。</summary>
    private sealed class HalfCloseOnFlushStream(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
            inner.Flush();
            inner.Close();
        }

        public override async Task FlushAsync(CancellationToken cancellationToken)
        {
            await inner.FlushAsync(cancellationToken);
            inner.Close();
        }

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            inner.WriteAsync(buffer, cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
