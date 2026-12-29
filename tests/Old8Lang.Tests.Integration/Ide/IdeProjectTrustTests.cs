using Old8Lang.Ide.Core;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Workspace;
using Old8Lang.Ide.Services;
using Old8Lang.Tests.Shared.Dsl;

namespace Old8Lang.Tests.Integration.Ide;

/// <summary>桌面 IDE 的项目信任：询问一次、保存在用户目录、授予与撤销后语言服务器立即响应</summary>
[Collection("Sequential")]
public sealed class IdeProjectTrustTests : IDisposable
{
    private readonly TemporaryDirectory _project = new("o8-ide-trust");
    private readonly TemporaryDirectory _user = new("o8-ide-trust-user");

    public void Dispose()
    {
        _project.Dispose();
        _user.Dispose();
    }

    private string SettingsPath => _user.Combine("config", "settings.json");

    private string TrustPath => _user.Combine("config", "trusted-projects.json");

    [Fact]
    public void Store_RemembersDecisions_AndTreatsDamagedFileAsUndecided()
    {
        var store = new ProjectTrustStore(SettingsPath);
        Assert.Null(store.Get(_project.Path));

        Assert.True(store.Set(_project.Path + Path.DirectorySeparatorChar, true));
        Assert.True(store.Set(_user.Path, false));
        var reloaded = new ProjectTrustStore(SettingsPath);
        Assert.True(reloaded.Get(_project.Path));
        Assert.False(reloaded.Get(_user.Path));
        Assert.Null(reloaded.Get(_project.Path + "-suffix"));
        Assert.Equal([_project.Path], reloaded.TrustedRoots);

        File.WriteAllText(TrustPath, "{ 损坏");
        Assert.Null(new ProjectTrustStore(SettingsPath).Get(_project.Path));
    }

    [Fact]
    public async Task Service_AsksOnce_AndGrantOrRevokeAppliesToRunningServer()
    {
        var package = _project.Combine("packages", "test.editor@1.0.0");
        var assembly = typeof(EditorDslPluginFactory).Assembly.Location;
        Directory.CreateDirectory(package);
        File.Copy(assembly, Path.Combine(package, Path.GetFileName(assembly)));
        _project.WriteFile("o8package.json", $$"""
            {
              "old8lang": { "plugins": [ {
                "packageId": "test.editor", "entryAssembly": "Old8Lang.Tests.Shared.dll", "entryType": "{{typeof(EditorDslPluginFactory).FullName}}"
              } ] },
              "References": [ { "PackageId": "test.editor", "Version": "1.0.0" } ]
            }
            """);
        var file = _project.Combine("main.old8");
        const string code = "p <- dsl edit \"\"\"\nbad\n\"\"\"\n";
        File.WriteAllText(file, code);

        await using var lsp = new LspClient(new ToolPathsResolver());
        var reported = new SemaphoreSlim(0);
        var cleared = new SemaphoreSlim(0);
        var semanticRefresh = new SemaphoreSlim(0);
        lsp.SemanticTokensRefreshRequested += () => semanticRefresh.Release();
        lsp.DiagnosticsReceived += diagnostics =>
        {
            if (LspClient.FromDocumentUri(diagnostics.Uri).EndsWith("main.old8", StringComparison.Ordinal))
            {
                (diagnostics.Diagnostics.Any(item => item.Message.Contains("不允许 bad", StringComparison.Ordinal)) ? reported : cleared).Release();
            }
        };

        var host = new Host(_project.Path);
        var service = new ProjectTrustService(lsp, new ProjectTrustStore(SettingsPath), host);
        await lsp.StartAsync(_project.Path);
        await lsp.DidOpenAsync(file, code, 1);
        Assert.True(await cleared.WaitAsync(TimeSpan.FromSeconds(30)));

        // 默认不信任：询问一次，之后不再打扰。
        await service.SyncAsync();
        await service.SyncAsync();
        Assert.Equal(["test.editor@1.0.0 / Old8Lang.Tests.Shared.dll"], Assert.Single(host.Asked));
        Assert.False(File.Exists(Path.Combine(package, EditorDslPluginFactory.LoadedFile)));

        host.Answer = true;
        await service.ChangeAsync();
        Assert.True(await reported.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.True(await semanticRefresh.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.True(File.Exists(Path.Combine(package, EditorDslPluginFactory.LoadedFile)));
        Assert.Contains(await lsp.RequestSemanticTokensAsync(file), token =>
            token.Line == 1 && token.Character == 0 && token.Length == 3 && token.TypeName == "keyword");

        while (cleared.Wait(0))
        {
        }

        while (semanticRefresh.Wait(0))
        {
        }

        host.Answer = false;
        await service.ChangeAsync();
        Assert.True(await cleared.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.True(await semanticRefresh.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.DoesNotContain(await lsp.RequestSemanticTokensAsync(file), token =>
            token.Line == 1 && token.Character == 0 && token.Length == 3 && token.TypeName == "keyword");
        Assert.False(new ProjectTrustStore(SettingsPath).Get(_project.Path));
        Assert.False(File.Exists(Path.Combine(package, EditorDslPluginFactory.ExecutedFile)));
        Assert.Equal(3, host.Asked.Count);
        await lsp.StopAsync();
    }

    [Fact]
    public async Task Service_DoesNotAsk_WhenProjectHasNoPlugins()
    {
        _project.WriteFile("o8package.json", """{ "name": "plain" }""");
        await using var lsp = new LspClient(new ToolPathsResolver());
        var host = new Host(_project.Path) { Answer = true };
        var service = new ProjectTrustService(lsp, new ProjectTrustStore(SettingsPath), host);

        await service.SyncAsync();
        await service.ChangeAsync();

        Assert.Empty(host.Asked);
        Assert.Contains("没有配置 DSL 插件", host.StatusBarMessage);
        Assert.False(File.Exists(TrustPath));
    }

    private sealed class Host(string root) : IProjectTrustHost
    {
        public bool Answer { get; set; }

        public List<IReadOnlyList<string>> Asked { get; } = [];

        public Func<string, IReadOnlyList<string>, Task<bool>>? ConfirmProjectTrustAsync => (_, plugins) =>
        {
            Asked.Add(plugins);
            return Task.FromResult(Answer);
        };

        public IReadOnlyList<string> CollectConfiguredProjectRoots() => [root];

        public string? CurrentProjectRoot => root;

        public string StatusBarMessage { get; set; } = "";
    }
}
