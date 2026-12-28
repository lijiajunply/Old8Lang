using System.Diagnostics;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Threading.Channels;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LanguageServer.Services;
using Old8Lang.Tests.Shared.Dsl;
using OmniSharp.Extensions.LanguageServer.Protocol;

namespace Old8Lang.Tests.LanguageServer.Services.Dsl;

/// <summary>配置并安装了 <see cref="EditorDslPluginFactory"/> 的临时项目</summary>
internal sealed class DslTestProject : IDisposable
{
    public const string PackageId = "test.editor";
    private readonly TemporaryDirectory _directory = new("o8-dsl-editor");

    public DslTestProject(string entryAssembly = "Old8Lang.Tests.Shared.dll", bool install = true)
    {
        if (install)
        {
            Install();
        }

        _directory.WriteFile("o8package.json", $$"""
            {
              "name": "dsleditor",
              "old8lang": {
                "plugins": [
                  { "packageId": "{{PackageId}}", "entryAssembly": "{{entryAssembly}}", "entryType": "{{typeof(EditorDslPluginFactory).FullName}}" }
                ]
              },
              "References": [ { "PackageId": "{{PackageId}}", "Version": "1.0.0" } ]
            }
            """);
    }

    public string Root => _directory.Path;

    public string PackageDirectory => _directory.Combine("packages", $"{PackageId}@1.0.0");

    public string Uri(string file = "main.old8") => DocumentUri.FromFileSystemPath(_directory.Combine(file)).ToString();

    public string ManifestUri => Uri("o8package.json");

    /// <summary>加载过插件的进程编号，每次加载一个</summary>
    public int[] LoadedBy => ReadMarker(EditorDslPluginFactory.LoadedFile) is { } text
        ? [.. text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)]
        : [];

    private static readonly StringComparison FileNameComparison =
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;

    private static readonly TimeSpan ProcessStartTimeTolerance = TimeSpan.FromSeconds(2);

    private readonly Lock _enteredStateLock = new();
    private readonly HashSet<string> _consumedReadyMarkers = new(
        OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase);
    private long _lastConsumedEnteredGeneration;

    /// <summary>捕获当前已发布的最高进入标记代次，供后续请求作为明确基线</summary>
    public long CaptureEnteredBaseline()
    {
        var seenGenerations = new HashSet<long>();
        long maxGeneration;
        lock (_enteredStateLock)
        {
            maxGeneration = _lastConsumedEnteredGeneration;
        }

        foreach (var filePath in Directory.EnumerateFiles(PackageDirectory, EditorDslPluginFactory.EnteredReadyPattern))
        {
            var fileName = Path.GetFileName(filePath);
            if (!TryParseReadyMarkerFileName(fileName, out var marker))
            {
                throw new InvalidDataException($"无效的进入就绪标记文件名: {fileName}");
            }

            if (!seenGenerations.Add(marker.Generation))
            {
                throw new InvalidDataException($"检测到重复的进入就绪标记代次 {marker.Generation}: {fileName}");
            }

            if (marker.Generation > maxGeneration)
            {
                maxGeneration = marker.Generation;
            }
        }

        return maxGeneration;
    }

    /// <summary>等待插件开始执行 loop 或 wait，返回执行它的进程</summary>
    public async Task<ObservedProcess> WaitForEnteredAsync(
        long? afterGeneration = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (afterGeneration is { } baseline)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(baseline);
        }

        long minExclusiveGeneration;
        lock (_enteredStateLock)
        {
            minExclusiveGeneration = afterGeneration ?? _lastConsumedEnteredGeneration;
        }

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(15));

        var signals = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropWrite,
            SingleReader = true,
            SingleWriter = false
        });

        Exception? watcherError = null;
        var disposed = 0;

        void SignalIfReadyMarker(string? name)
        {
            if (Volatile.Read(ref disposed) != 0)
            {
                return;
            }

            if (IsReadyMarkerFileName(name))
            {
                signals.Writer.TryWrite(true);
            }
        }

        void OnChangedOrCreated(object sender, FileSystemEventArgs e) => SignalIfReadyMarker(e.Name);

        void OnRenamed(object sender, RenamedEventArgs e) => SignalIfReadyMarker(e.Name);

        void OnError(object sender, ErrorEventArgs e)
        {
            if (Volatile.Read(ref disposed) != 0)
            {
                return;
            }

            var error = e.GetException() ?? new IOException($"监视 {PackageDirectory} 时发生未知文件系统错误");
            Interlocked.CompareExchange(ref watcherError, error, null);
            signals.Writer.TryComplete(error);
        }

        using var watcher = new FileSystemWatcher(PackageDirectory, EditorDslPluginFactory.EnteredReadyPattern)
        {
            IncludeSubdirectories = false,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
        };

        watcher.Created += OnChangedOrCreated;
        watcher.Changed += OnChangedOrCreated;
        watcher.Renamed += OnRenamed;
        watcher.Error += OnError;

        try
        {
            watcher.EnableRaisingEvents = true;

            while (true)
            {
                limit.Token.ThrowIfCancellationRequested();

                if (Volatile.Read(ref watcherError) is { } error)
                {
                    ExceptionDispatchInfo.Throw(error);
                }

                if (FindUnconsumedReadyMarker(minExclusiveGeneration) is { } marker)
                {
                    var observed = AttachAndVerifyProcess(marker, limit.Token, () => Volatile.Read(ref watcherError));
                    var claimed = false;
                    try
                    {
                        lock (_enteredStateLock)
                        {
                            if (_consumedReadyMarkers.Add(marker.FileName))
                            {
                                _lastConsumedEnteredGeneration = Math.Max(_lastConsumedEnteredGeneration, marker.Generation);
                                claimed = true;
                            }
                        }

                        if (claimed)
                        {
                            var result = observed;
                            observed = null;
                            return result;
                        }
                    }
                    finally
                    {
                        observed?.Dispose();
                    }

                    continue;
                }

                if (!await signals.Reader.WaitToReadAsync(limit.Token))
                {
                    if (Volatile.Read(ref watcherError) is { } terminalError)
                    {
                        ExceptionDispatchInfo.Throw(terminalError);
                    }

                    throw new IOException($"监视 {PackageDirectory} 提前结束，未收到进入就绪标记");
                }

                while (signals.Reader.TryRead(out _))
                {
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref disposed, 1);
            watcher.EnableRaisingEvents = false;
            watcher.Created -= OnChangedOrCreated;
            watcher.Changed -= OnChangedOrCreated;
            watcher.Renamed -= OnRenamed;
            watcher.Error -= OnError;
            signals.Writer.TryComplete();
        }
    }

    private EnteredReadyMarker? FindUnconsumedReadyMarker(long minExclusiveGeneration)
    {
        var seenGenerations = new HashSet<long>();
        EnteredReadyMarker? candidate = null;

        foreach (var filePath in Directory.EnumerateFiles(PackageDirectory, EditorDslPluginFactory.EnteredReadyPattern))
        {
            var fileName = Path.GetFileName(filePath);
            if (!TryParseReadyMarkerFileName(fileName, out var marker))
            {
                throw new InvalidDataException($"无效的进入就绪标记文件名: {fileName}");
            }

            if (!seenGenerations.Add(marker.Generation))
            {
                throw new InvalidDataException($"检测到重复的进入就绪标记代次 {marker.Generation}: {fileName}");
            }

            bool alreadyConsumed;
            lock (_enteredStateLock)
            {
                alreadyConsumed = _consumedReadyMarkers.Contains(marker.FileName);
            }

            if (alreadyConsumed || marker.Generation <= minExclusiveGeneration)
            {
                continue;
            }

            if (candidate is not null)
            {
                throw new InvalidOperationException(
                    $"检测到多个未消费的进入就绪标记（代次 {candidate.Value.Generation} 与 {marker.Generation}），请先通过 CaptureEnteredBaseline 指定明确基线");
            }

            candidate = marker;
        }

        return candidate;
    }

    private static ObservedProcess AttachAndVerifyProcess(
        EnteredReadyMarker marker,
        CancellationToken token,
        Func<Exception?> getWatcherError)
    {
        token.ThrowIfCancellationRequested();
        if (getWatcherError() is { } errorBeforeAttach)
        {
            ExceptionDispatchInfo.Throw(errorBeforeAttach);
        }

        ObservedProcess? observed = null;
        try
        {
            observed = ObservedProcess.Attach(marker.ProcessId);

            token.ThrowIfCancellationRequested();
            if (getWatcherError() is { } errorAfterAttach)
            {
                ExceptionDispatchInfo.Throw(errorAfterAttach);
            }

            if (observed.HasExited)
            {
                throw new InvalidOperationException(
                    $"进入就绪标记 {marker.FileName} 指向的进程 {marker.ProcessId} 已退出");
            }

            using var probe = Process.GetProcessById(marker.ProcessId);
            var actualStartUtc = probe.StartTime.ToUniversalTime();
            var expectedStartUtc = new DateTime(marker.StartTimeUtcTicks, DateTimeKind.Utc);
            if (Math.Abs((actualStartUtc - expectedStartUtc).Ticks) > ProcessStartTimeTolerance.Ticks)
            {
                throw new InvalidOperationException(
                    $"进入就绪标记 {marker.FileName} 的进程创建时间不匹配（预期 {expectedStartUtc:O}，实际 {actualStartUtc:O}）");
            }

            if (probe.HasExited || observed.HasExited)
            {
                throw new InvalidOperationException(
                    $"进入就绪标记 {marker.FileName} 指向的进程 {marker.ProcessId} 已退出");
            }

            token.ThrowIfCancellationRequested();
            if (getWatcherError() is { } errorBeforeReturn)
            {
                ExceptionDispatchInfo.Throw(errorBeforeReturn);
            }

            var result = observed;
            observed = null;
            return result;
        }
        finally
        {
            observed?.Dispose();
        }
    }

    private static bool IsReadyMarkerFileName(string? fileName) =>
        fileName is not null
        && fileName.StartsWith(EditorDslPluginFactory.EnteredReadyPrefix, FileNameComparison)
        && fileName.EndsWith(EditorDslPluginFactory.EnteredReadySuffix, FileNameComparison)
        && fileName.Length > EditorDslPluginFactory.EnteredReadyPrefix.Length + EditorDslPluginFactory.EnteredReadySuffix.Length;

    private static bool TryParseReadyMarkerFileName(string fileName, out EnteredReadyMarker marker)
    {
        marker = default;
        if (!IsReadyMarkerFileName(fileName))
        {
            return false;
        }

        var core = fileName.AsSpan(
            EditorDslPluginFactory.EnteredReadyPrefix.Length,
            fileName.Length - EditorDslPluginFactory.EnteredReadyPrefix.Length - EditorDslPluginFactory.EnteredReadySuffix.Length);

        var firstDot = core.IndexOf('.');
        if (firstDot <= 0)
        {
            return false;
        }

        var afterFirst = core[(firstDot + 1)..];
        var secondDot = afterFirst.IndexOf('.');
        if (secondDot <= 0)
        {
            return false;
        }

        var afterSecond = afterFirst[(secondDot + 1)..];
        var thirdDot = afterSecond.IndexOf('.');
        if (thirdDot <= 0)
        {
            return false;
        }

        var generationSpan = core[..firstDot];
        var pidSpan = afterFirst[..secondDot];
        var ticksSpan = afterSecond[..thirdDot];
        var nonceSpan = afterSecond[(thirdDot + 1)..];

        if (nonceSpan.Length != 32 || nonceSpan.IndexOf('.') >= 0)
        {
            return false;
        }

        foreach (var ch in nonceSpan)
        {
            if (!char.IsAsciiHexDigit(ch))
            {
                return false;
            }
        }

        if (!long.TryParse(generationSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var generation) || generation <= 0)
        {
            return false;
        }

        if (!int.TryParse(pidSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var processId) || processId <= 0)
        {
            return false;
        }

        if (!long.TryParse(ticksSpan, NumberStyles.None, CultureInfo.InvariantCulture, out var startTimeUtcTicks)
            || startTimeUtcTicks <= 0
            || startTimeUtcTicks > DateTime.MaxValue.Ticks)
        {
            return false;
        }

        marker = new EnteredReadyMarker(fileName, generation, processId, startTimeUtcTicks);
        return true;
    }

    private readonly record struct EnteredReadyMarker(
        string FileName,
        long Generation,
        int ProcessId,
        long StartTimeUtcTicks);

    public bool WasExecuted => ReadMarker(EditorDslPluginFactory.ExecutedFile) is not null;

    public void Install()
    {
        Directory.CreateDirectory(PackageDirectory);
        var source = typeof(EditorDslPluginFactory).Assembly.Location;
        File.Copy(source, Path.Combine(PackageDirectory, Path.GetFileName(source)));
    }

    /// <summary>模拟更新插件包：行为改变，同时 DLL 的修改时间改变</summary>
    public void UpdatePlugin(string version)
    {
        File.WriteAllText(Path.Combine(PackageDirectory, EditorDslPluginFactory.VersionFile), version);
        var assembly = Path.Combine(PackageDirectory, "Old8Lang.Tests.Shared.dll");
        File.SetLastWriteTimeUtc(assembly, File.GetLastWriteTimeUtc(assembly).AddMinutes(1));
    }

    public static string Source(string body) => $"piece <- dsl edit \"\"\"\n{body}\n\"\"\"\n";

    public static DocumentParseResult Parse(string uri, string text) => new DocumentManager().UpdateDocument(uri, text);

    /// <summary>等待进程结束；进程不存在也算结束</summary>
    public static bool WaitForExit(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return process.WaitForExit(15_000);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return true;
        }
    }

    public void Dispose() => _directory.Dispose();

    private string? ReadMarker(string name)
    {
        var path = Path.Combine(PackageDirectory, name);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }
}
