using System.Diagnostics;
using Old8Lang.LanguageServer.Dsl;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Tests.LanguageServer.Protocol;
using Xunit.Abstractions;

namespace Old8Lang.Tests.LanguageServer.Services.Dsl;

/// <summary>使用真实插件进程验证信任、故障隔离与恢复</summary>
[Collection("Sequential")]
public sealed class DslEditorServiceTests(ITestOutputHelper output) : IDisposable
{
    private readonly DslTestProject _project = new();
    private readonly DslEditorService _service = CreateService();

    private static DslEditorService CreateService() =>
        new(launcher: DslHostLauncher.ForAssembly(StdioLspClient.LocateLanguageServerDll()));

    public void Dispose()
    {
        _service.Dispose();
        _project.Dispose();
    }

    [Fact]
    public async Task UntrustedProject_NeverStartsPlugin()
    {
        var elsewhere = Path.Combine(Path.GetTempPath(), "o8-other");
        foreach (var roots in new string[][] { [], [elsewhere], [_project.Root + "-suffix"] })
        {
            _service.SetTrustedRoots(roots);
            Assert.Empty(await AnalyzeAsync("bad"));
            var (region, _) = Region("bad");
            Assert.Empty(await _service.CompleteAsync(_project.Uri(), region, new(1, 0), CancellationToken.None));
            Assert.Null(await _service.HoverAsync(_project.Uri(), region, new(1, 0), CancellationToken.None));
            Assert.Empty(await _service.TokenizeAsync(_project.Uri(), region, CancellationToken.None));
        }

        Assert.Empty(_project.LoadedBy);
        Assert.Null(_service.GetHostProcessId(_project.Root));
    }

    [Fact]
    public async Task TrustedProject_ReportsProblems_AndStopsWhenTrustIsRevoked()
    {
        _service.SetTrustedRoots([_project.Root]);
        var problem = Assert.Single(await AnalyzeAsync("中文😀bad"));
        Assert.Equal((2, 4, 2, 7), (problem.Line, problem.Column, problem.EndLine, problem.EndColumn));
        Assert.Equal((DiagnosticSeverity.Warning, "BAD"), (problem.Severity, problem.Code));

        var processId = Assert.Single(_project.LoadedBy);
        Assert.NotEqual(Environment.ProcessId, processId);
        Assert.Equal(processId, _service.GetHostProcessId(_project.Root));
        Assert.False(_project.WasExecuted);

        _service.SetTrustedRoots([]);
        Assert.True(DslTestProject.WaitForExit(processId));
        Assert.Empty(await AnalyzeAsync("bad"));
        Assert.Single(_project.LoadedBy);
    }

    [Fact]
    public async Task HostLookup_AcceptsEquivalentPathCasing()
    {
        _service.SetTrustedRoots([_project.Root]);
        Assert.Single(await AnalyzeAsync("bad"));
        var processId = Assert.Single(_project.LoadedBy);
        var equivalent = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? _project.Root.ToUpperInvariant()
            : _project.Root;
        Assert.Equal(processId, _service.GetHostProcessId(equivalent));
    }

    [Fact]
    public async Task InvalidPositions_AreShownInsideBody()
    {
        _service.SetTrustedRoots([_project.Root]);
        var problems = await AnalyzeAsync("outside\nend");
        Assert.Equal([(3, 3), (2, 0)], problems.Select(item => (item.Line, item.Column)));
    }

    [Theory]
    [InlineData("loop")]
    [InlineData("crash")]
    [InlineData("raw")]
    public async Task FailedRequest_StopsProcess_AndNextRequestRecovers(string failure)
    {
        _service.SetTrustedRoots([_project.Root]);
        Assert.Empty(await AnalyzeAsync(failure));
        Assert.True(DslTestProject.WaitForExit(_project.LoadedBy[0]));

        Assert.Single(await AnalyzeAsync("bad"));
        Assert.Equal(2, _project.LoadedBy.Length);
    }

    [Theory]
    [InlineData("throw", "插件内部错误")]
    [InlineData("huge", "插件返回的内容过大")]
    public async Task PluginError_IsShownAtIdentifier_WithoutRestart(string body, string message)
    {
        _service.SetTrustedRoots([_project.Root]);
        var notice = Assert.Single(await AnalyzeAsync(body));
        Assert.Contains(message, notice.Message);
        Assert.Equal((1, 13), (notice.Line, notice.Column));
        Assert.Single(await AnalyzeAsync("bad"));
        Assert.Single(_project.LoadedBy);
    }

    [Fact]
    public async Task TimedOutRequest_KeepsCooperativePluginRunning()
    {
        _service.SetTrustedRoots([_project.Root]);
        Assert.Single(await AnalyzeAsync("bad"));

        // 插件一直等到收到取消才返回；两秒时限到达后请求被取消，进程不应重启。
        Assert.Empty(await AnalyzeAsync("wait"));
        Assert.Single(await AnalyzeAsync("x bad"));
        Assert.Single(_project.LoadedBy);
    }

    [Fact]
    public async Task RevokingTrust_DuringRequest_StopsProcess_WithoutRestart()
    {
        _service.SetTrustedRoots([_project.Root]);
        var request = AnalyzeAsync("loop");
        using var plugin = await _project.WaitForEnteredAsync();
        Assert.False(plugin.HasExited);
        Assert.False(request.IsCompleted);

        _service.SetTrustedRoots([]);
        Assert.True(plugin.WaitForExit());
        output.WriteLine($"plugin {plugin}");
        Assert.Empty(await request);
        Assert.Empty(await AnalyzeAsync("bad"));
        Assert.Equal([plugin.Id], _project.LoadedBy);
        Assert.Null(_service.GetHostProcessId(_project.Root));
    }

    [Fact]
    public async Task CallerCancellation_KeepsCooperativePluginRunning()
    {
        _service.SetTrustedRoots([_project.Root]);
        using var cancellation = new CancellationTokenSource();
        var request = AnalyzeAsync("wait", token: cancellation.Token);
        using var plugin = await _project.WaitForEnteredAsync();

        await cancellation.CancelAsync();
        await Task.WhenAny(request);
        Assert.True(request.IsCanceled);
        Assert.Single(await AnalyzeAsync("bad"));
        Assert.False(plugin.HasExited);
        Assert.Equal([plugin.Id], _project.LoadedBy);
        Assert.Equal(plugin.Id, _service.GetHostProcessId(_project.Root));

        _service.SetTrustedRoots([]);
        Assert.True(plugin.WaitForExit());
        output.WriteLine($"plugin {plugin}");
    }

    [Fact]
    public async Task CallerCancellation_StopsUnresponsivePluginAfterGrace_AndNextRequestRecovers()
    {
        await CancelUnresponsivePluginAndRecoverAsync(measureGrace: false);
    }

    [Fact]
    [Trait("Category", "Performance")]
    public async Task CallerCancellation_UnresponsivePlugin_GraceIsWithinOriginalWindow()
    {
        await CancelUnresponsivePluginAndRecoverAsync(measureGrace: true);
    }

    private async Task CancelUnresponsivePluginAndRecoverAsync(bool measureGrace)
    {
        _service.SetTrustedRoots([_project.Root]);
        using var cancellation = new CancellationTokenSource();
        var request = AnalyzeAsync("loop", token: cancellation.Token);
        using var plugin = await _project.WaitForEnteredAsync();

        var elapsed = Stopwatch.StartNew();
        await cancellation.CancelAsync();
        await Task.WhenAny(request);
        Assert.True(request.IsCanceled);
        Assert.False(plugin.HasExited);
        Assert.True(plugin.WaitForExit());

        // 宽限为一秒。如果取消没有生效，要等两秒时限再加一秒宽限才会结束。
        if (measureGrace)
        {
            Assert.InRange(elapsed.Elapsed, TimeSpan.FromSeconds(0.9), TimeSpan.FromSeconds(2.5));
        }
        output.WriteLine($"plugin {plugin} elapsed={elapsed.Elapsed}");

        Assert.Single(await AnalyzeAsync("bad"));
        Assert.Equal(2, _project.LoadedBy.Length);
        using var restarted = ObservedProcess.Attach(_project.LoadedBy[1]);
        Assert.NotEqual(plugin.Id, restarted.Id);
        _service.SetTrustedRoots([]);
        Assert.True(restarted.WaitForExit());
        output.WriteLine($"restarted {restarted}");
    }

    [Fact]
    public async Task RepeatedFailures_DisablePlugin_UntilPackageChanges()
    {
        var warnings = new List<string>();
        _service.Warning += warnings.Add;
        _service.SetTrustedRoots([_project.Root]);
        for (var i = 0; i < 4; i++)
        {
            Assert.Empty(await AnalyzeAsync($"crash\n{i}"));
        }

        Assert.Equal(3, _project.LoadedBy.Length);
        Assert.Contains("已停用", Assert.Single(warnings));
        Assert.Empty(await AnalyzeAsync("bad"));

        _project.UpdatePlugin("v2");
        Assert.StartsWith("v2", Assert.Single(await AnalyzeAsync("bad")).Message);
    }

    [Fact]
    public async Task ConfigurationProblems_AreFoundWithoutTrust()
    {
        using var missing = new DslTestProject(install: false);
        Assert.Empty(await AnalyzeAsync("bad", missing));
        var (root, problems) = _service.GetConfigurationProblems(missing.Uri())!.Value;
        Assert.Equal(missing.Root.TrimEnd('/'), root.TrimEnd('/'), ignoreCase: true);
        Assert.Contains("请先运行包还原/安装", Assert.Single(problems).Message);

        using var wrongEntry = new DslTestProject(entryAssembly: "Missing.dll");
        Assert.Contains("Missing.dll", Assert.Single(_service.GetConfigurationProblems(wrongEntry.Uri())!.Value.Problems).Message);

        // 没有项目清单
        var notice = Assert.Single(await _service.AnalyzeAsync(
            "untitled:Untitled-1", [Region("bad").Region], CancellationToken.None));
        Assert.Equal(DiagnosticSeverity.Information, notice.Severity);
        Assert.Contains("没有配置 DSL 插件", notice.Message);
    }

    [Fact]
    public async Task UnknownDslId_IsReported()
    {
        _service.SetTrustedRoots([_project.Root]);
        var document = DslTestProject.Parse(_project.Uri(), "p <- dsl other \"\"\"\nbad\n\"\"\"\n");
        var notice = Assert.Single(await _service.AnalyzeAsync(_project.Uri(), DslRegion.Find(document), CancellationToken.None));
        Assert.Contains("没有插件提供 DSL 'other'", notice.Message);
    }

    private Task<List<DiagnosticInfo>> AnalyzeAsync(
        string body, DslTestProject? project = null, CancellationToken token = default)
    {
        var (region, uri) = Region(body, project);
        return _service.AnalyzeAsync(uri, [region], token);
    }

    private (DslRegion Region, string Uri) Region(string body, DslTestProject? project = null)
    {
        var uri = (project ?? _project).Uri();
        return (Assert.Single(DslRegion.Find(DslTestProject.Parse(uri, DslTestProject.Source(body)))), uri);
    }
}
