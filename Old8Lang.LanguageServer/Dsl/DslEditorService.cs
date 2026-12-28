using System.Collections.Concurrent;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Tooling.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Old8Lang.LanguageServer.Dsl;

/// <summary>
/// DSL 正文的检查、补全、悬停与高亮。插件只在使用者信任的工作区内、在独立进程中运行
/// </summary>
/// <param name="workspaceIndex">提供工作区根目录</param>
/// <param name="launcher">插件进程的启动方式，默认使用语言服务器自身</param>
/// <param name="packageRoots">按项目根返回插件包目录，默认与命令行相同</param>
public sealed class DslEditorService(
    WorkspaceIndex? workspaceIndex = null,
    DslHostLauncher? launcher = null,
    Func<string, IReadOnlyList<string>>? packageRoots = null) : IDisposable
{
    public const int MaxBodyLength = 1024 * 1024;
    private static readonly TimeSpan AnalyzeLimit = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan TokenizeLimit = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan InteractiveLimit = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan WatchInterval = TimeSpan.FromSeconds(2);
    private static readonly StringComparison PathComparison =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>一个块的检查结果：插件给出的问题，或显示在标识处的提示</summary>
    private sealed record BlockResult(IReadOnlyList<DslHostDiagnosticDto> Items, string? Notice = null);

    private sealed record DocumentCache(string Stamp, ConcurrentDictionary<(string Id, string Body), BlockResult> Blocks);

    private readonly ConcurrentDictionary<string, DslProjectHost> _hosts = new(PathComparer);
    private readonly ConcurrentDictionary<string, DocumentCache> _documents = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string> _watched = new(PathComparer);
    private readonly ConcurrentDictionary<string, IReadOnlyList<DslConfigProblem>> _loadProblems = new(PathComparer);
    private readonly Lock _gate = new();
    private IReadOnlyList<string> _trustedRoots = [];
    private Timer? _watcher;
    private bool _disposed;

    /// <summary>插件配置或插件包内容变化，已显示的结果需要重新计算</summary>
    public event Action? ConfigurationChanged;

    /// <summary>插件进程已经就绪，之前因等待启动而缺少的高亮可以重新请求</summary>
    public event Action? HostReady;

    /// <summary>需要告诉使用者的问题，例如插件已停用</summary>
    public event Action<string>? Warning;

    /// <summary>
    /// 设置使用者信任的目录，替换之前的全部设置。不再信任的项目立即结束插件进程
    /// </summary>
    public void SetTrustedRoots(IEnumerable<string> roots)
    {
        lock (_gate)
        {
            _trustedRoots = [.. roots.Select(WorkspaceConfigurationStore.NormalizeRoot).Where(root => root.Length > 0)];
        }

        foreach (var root in _hosts.Keys.Where(root => !IsTrusted(root)))
        {
            if (_hosts.TryRemove(root, out var host))
            {
                host.Dispose();
            }

            _loadProblems.TryRemove(root, out _);
        }

        _documents.Clear();
    }

    public bool IsTrusted(string root)
    {
        IReadOnlyList<string> trusted;
        lock (_gate)
        {
            if (_disposed)
            {
                return false;
            }

            trusted = _trustedRoots;
        }

        return trusted.Any(item => root.Equals(item, PathComparison) ||
                                   root.StartsWith(item + Path.DirectorySeparatorChar, PathComparison));
    }

    /// <summary>项目插件进程的编号；没有运行时为空</summary>
    /// <remarks>由文档 URI 得到的项目根在 Windows 上盘符为小写，因此与信任判断一样按平台规则比较路径</remarks>
    public int? GetHostProcessId(string root)
    {
        var normalized = WorkspaceConfigurationStore.NormalizeRoot(root);
        return _hosts.GetValueOrDefault(normalized)?.ProcessId;
    }

    /// <summary>丢弃文档已有的检查结果，下次重新检查</summary>
    public void Forget(string uri) => _documents.TryRemove(uri, out _);

    /// <summary>配置中的问题，以及插件加载失败的原因</summary>
    internal (string Root, IReadOnlyList<DslConfigProblem> Problems)? GetConfigurationProblems(string uri) =>
        Resolve(uri) is { HasPlugins: true } config
            ? (config.Root, [.. config.Problems, .. _loadProblems.GetValueOrDefault(config.Root) ?? []])
            : null;

    /// <summary>立即可用的结果；<c>IsComplete</c> 为假时还需要 <see cref="AnalyzeAsync"/></summary>
    internal (List<DiagnosticInfo> Items, bool IsComplete) GetKnown(string uri, IReadOnlyList<DslRegion> regions)
    {
        var config = Resolve(uri);
        var blocks = GetBlocks(uri, config);
        var canRun = CanRun(config);
        var items = new List<DiagnosticInfo>();
        var complete = true;
        foreach (var region in regions)
        {
            if (config is not { HasPlugins: true })
            {
                items.Add(region.Notice(DiagnosticSeverity.Information,
                    "项目没有配置 DSL 插件，请在 o8package.json 的 old8lang.plugins 中声明。"));
            }
            else if (region.Body.Length > MaxBodyLength)
            {
                items.Add(region.Notice(DiagnosticSeverity.Information, "DSL 正文超过 1 MiB，不提供编辑器检查。"));
            }
            else if (blocks.TryGetValue((region.DslId, region.Body), out var known))
            {
                items.AddRange(Describe(region, known));
            }
            else
            {
                complete &= !canRun;
            }
        }

        return (items, complete);
    }

    /// <summary>检查还没有结果的块，返回全部块的问题。单个块超时或失败时忽略该块</summary>
    internal async Task<List<DiagnosticInfo>> AnalyzeAsync(
        string uri, IReadOnlyList<DslRegion> regions, CancellationToken token)
    {
        var config = Resolve(uri);
        if (config is not null && CanRun(config))
        {
            var blocks = GetBlocks(uri, config);
            foreach (var region in regions)
            {
                var key = (region.DslId, region.Body);
                if (region.Body.Length <= MaxBodyLength && !blocks.ContainsKey(key) &&
                    await InvokeAsync(uri, config, region, DslHostProtocol.AnalyzeMethod, null, AnalyzeLimit, true, token)
                        .ConfigureAwait(false) is { } result)
                {
                    blocks[key] = Interpret(config, region, result.Response, result.Plugins);
                }
            }
        }

        return GetKnown(uri, regions).Items;
    }

    internal async Task<IReadOnlyList<DslHostCompletionDto>> CompleteAsync(
        string uri, DslRegion region, DslHostPointDto position, CancellationToken token) =>
        (await EditAsync(uri, region, DslHostProtocol.CompleteMethod, position, InteractiveLimit, token).ConfigureAwait(false))
        ?.Completions ?? [];

    internal async Task<string?> HoverAsync(
        string uri, DslRegion region, DslHostPointDto position, CancellationToken token) =>
        (await EditAsync(uri, region, DslHostProtocol.HoverMethod, position, InteractiveLimit, token).ConfigureAwait(false))?.Hover;

    internal async Task<IReadOnlyList<DslHostTokenDto>> TokenizeAsync(string uri, DslRegion region, CancellationToken token) =>
        (await EditAsync(uri, region, DslHostProtocol.TokenizeMethod, null, TokenizeLimit, token).ConfigureAwait(false))?.Tokens ?? [];

    private async Task<DslHostResponse?> EditAsync(
        string uri, DslRegion region, string method, DslHostPointDto? position, TimeSpan limit, CancellationToken token)
    {
        if (region.Body.Length > MaxBodyLength || Resolve(uri) is not { } config || !CanRun(config))
        {
            return null;
        }

        return (await InvokeAsync(uri, config, region, method, position, limit, false, token).ConfigureAwait(false))?.Response;
    }

    private async Task<(DslHostResponse Response, IReadOnlyList<DslHostPluginStatusDto> Plugins)?> InvokeAsync(
        string uri, DslProjectConfig config, DslRegion region, string method, DslHostPointDto? position,
        TimeSpan limit, bool waitForStart, CancellationToken token)
    {
        var file = DocumentUriPaths.ToFilePath(uri);
        var document = new DslHostDocumentDto(region.DslId, region.Body, file, Path.GetDirectoryName(file) ?? config.Root);
        var host = _hosts.GetOrAdd(config.Root, root => new DslProjectHost(
            launcher ?? DslHostLauncher.Default,
            () => IsTrusted(root),
            () => HostReady?.Invoke(),
            message => Warning?.Invoke(message)));
        var result = await host.InvokeAsync(
            config, new DslHostRequest(0, method, Document: document, Position: position), limit, waitForStart, token)
            .ConfigureAwait(false);
        if (result is { } value)
        {
            _loadProblems[config.Root] =
            [
                .. value.Plugins.Where(plugin => plugin.Error is not null)
                    .Select(plugin => new DslConfigProblem(plugin.PackageId, plugin.Error!))
            ];
        }

        return result;
    }

    private static BlockResult Interpret(
        DslProjectConfig config, DslRegion region, DslHostResponse response, IReadOnlyList<DslHostPluginStatusDto> plugins)
    {
        if (response.Error is { } error)
        {
            return new BlockResult([], $"DSL 插件检查失败：{error}");
        }

        // 有插件没能加载时，无法确定标识是否写错。
        var isUnknown = config.Problems.Count == 0 && plugins.All(plugin => plugin.Error is null) &&
                        !plugins.Any(plugin => plugin.DslIds.Contains(region.DslId));
        return new BlockResult(response.Diagnostics ?? [], isUnknown ? $"没有插件提供 DSL '{region.DslId}'。" : null);
    }

    private static IEnumerable<DiagnosticInfo> Describe(DslRegion region, BlockResult result)
    {
        var items = result.Items.Select(region.ToDiagnostic);
        return result.Notice is { } notice ? items.Append(region.Notice(DiagnosticSeverity.Warning, notice)) : items;
    }

    private bool CanRun(DslProjectConfig? config) => config is { Plugins.Count: > 0 } && IsTrusted(config.Root);

    /// <summary>读取文档所在项目的配置，并开始留意它的变化</summary>
    private DslProjectConfig? Resolve(string uri)
    {
        var context = ProjectContextResolver.ResolveForUri(uri, workspaceIndex?.Roots);
        if (context.ConfigPath is null || context.RootDirectory is null)
        {
            return null;
        }

        var root = WorkspaceConfigurationStore.NormalizeRoot(context.RootDirectory);
        var config = LoadConfig(root);
        if (_watched.TryAdd(root, config.Stamp))
        {
            lock (_gate)
            {
                if (!_disposed)
                {
                    _watcher ??= new Timer(_ => CheckConfiguration(), null, WatchInterval, WatchInterval);
                }
            }
        }

        return config;
    }

    private DslProjectConfig LoadConfig(string root) => DslProjectConfig.Load(root, packageRoots?.Invoke(root));

    private void CheckConfiguration()
    {
        var changed = false;
        foreach (var (root, stamp) in _watched)
        {
            if (LoadConfig(root).Stamp != stamp)
            {
                // 重新发布时会再次登记仍在使用的项目。
                changed |= _watched.TryRemove(root, out _);
                _loadProblems.TryRemove(root, out _);
            }
        }

        if (changed)
        {
            ConfigurationChanged?.Invoke();
        }
    }

    private ConcurrentDictionary<(string Id, string Body), BlockResult> GetBlocks(string uri, DslProjectConfig? config)
    {
        var stamp = config?.Stamp ?? "";
        return _documents.AddOrUpdate(
            uri,
            _ => new DocumentCache(stamp, new()),
            (_, current) => current.Stamp == stamp ? current : new DocumentCache(stamp, new())).Blocks;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _watcher?.Dispose();
        }

        foreach (var host in _hosts.Values)
        {
            host.Dispose();
        }

        _hosts.Clear();
    }
}
