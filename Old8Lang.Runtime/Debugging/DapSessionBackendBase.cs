using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Old8Lang.Testing;

namespace Old8Lang.Debugging;

/// <summary>
/// 调试后端共享的 DAP 请求处理壳：断点存储、暂停快照、栈/作用域/变量/求值与步进控制。
/// VM 与解释器后端只需实现执行循环、断点验证、步进转发与运行时私有变量。
/// </summary>
public abstract partial class DapSessionBackendBase : IDapSessionBackend
{
    protected const int MainThreadId = 1;
    protected const int RuntimeScopeBase = 500_000;

    protected static readonly IReadOnlyDictionary<string, object?> EmptyVariables =
        new Dictionary<string, object?>(StringComparer.Ordinal);

    protected readonly Lock StateLock = new();
    protected readonly ManualResetEventSlim ResumeGate = new(initialState: false);
    protected IDapProtocolSink Protocol { get; private set; } = null!;

    protected string? ProgramPath { get; private set; }
    protected string? WorkingDirectory { get; private set; }
    protected bool StopOnEntry { get; private set; }
    protected bool NoDebug { get; private set; }
    protected PathMapper Mapper { get; private set; } = PathMapper.Empty;
    protected string Mode { get; private set; } = "vm";

    protected string? PausedExceptionDescription { get; set; }
    protected string? PausedExceptionType { get; set; }

    protected readonly Dictionary<string, List<DapBreakpointSpec>> LineBreakpoints =
        new(StringComparer.OrdinalIgnoreCase);

    protected readonly List<DapFunctionBreakpointSpec> FunctionBreakpoints = [];
    protected bool StopOnCaughtExceptions { get; set; }
    protected bool StopOnUncaughtExceptions { get; set; }

    protected DapPausedSnapshot? PausedSnapshot;
    protected int PausedTopLine;
    protected volatile bool AbortRequested;

    private readonly Dictionary<string, int> _sourceReferences = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, string> _sourceReferencePaths = new();
    private readonly Dictionary<string, int> _sourceLineCounts = new(StringComparer.Ordinal);
    private bool _disposed;


    /// <inheritdoc />
    public string ExecutionMode => Mode;

    /// <inheritdoc />
    public virtual void Launch(DapLaunchOptions options, IDapProtocolSink protocol)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(protocol);
        Protocol = protocol;
        ProgramPath = options.ProgramPath;
        WorkingDirectory = options.WorkingDirectory;
        StopOnEntry = options.StopOnEntry;
        NoDebug = options.NoDebug;
        Mode = options.Mode;
        Mapper = options.PathMapper;
    }

    /// <summary>子类在 Launch 时读取的原始参数由创建方传入；保存供后续使用。</summary>
    protected DapLaunchOptions? LaunchOptions { get; private set; }

    /// <summary>保存启动选项（供子类在调用 base.Launch 前读取）。</summary>
    protected void StoreLaunchOptions(DapLaunchOptions options) => LaunchOptions = options;

    /// <inheritdoc />
    public void HandleRequest(int requestSeq, string command, JsonObject? args)
    {
        switch (command)
        {
            case "disassemble":
                HandleDisassemble(requestSeq, args);
                break;
            case "source":
                HandleSource(requestSeq, args);
                break;
            case "setBreakpoints":
                HandleSetBreakpoints(requestSeq, args);
                break;
            case "setFunctionBreakpoints":
                HandleSetFunctionBreakpoints(requestSeq, args);
                break;
            case "setExceptionBreakpoints":
                HandleSetExceptionBreakpoints(requestSeq, args);
                break;
            case "exceptionInfo":
                HandleExceptionInfo(requestSeq);
                break;
            case "configurationDone":
                Protocol.SendSuccessResponse(requestSeq, "configurationDone", new JsonObject());
                StartExecution();
                break;
            case "threads":
                HandleThreads(requestSeq);
                break;
            case "stackTrace":
                HandleStackTrace(requestSeq, args);
                break;
            case "scopes":
                HandleScopes(requestSeq, args);
                break;
            case "variables":
                HandleVariables(requestSeq, args);
                break;
            case "evaluate":
                HandleEvaluate(requestSeq, args);
                break;
            case "continue":
                HandleContinue(requestSeq);
                break;
            case "next":
                HandleNext(requestSeq);
                break;
            case "stepIn":
                HandleStepIn(requestSeq);
                break;
            case "stepOut":
                HandleStepOut(requestSeq);
                break;
            case "pause":
                HandlePause(requestSeq);
                break;
            default:
                Protocol.SendSuccessResponse(requestSeq, command, new JsonObject());
                break;
        }
    }

    /// <summary>开始后台执行（configurationDone 之后调用一次）。</summary>
    protected abstract void StartExecution();

    /// <summary>中止执行并等待后台线程退出。</summary>
    protected abstract void StopCore();

    /// <summary>释放子类资源。</summary>
    protected virtual void DisposeCore()
    {
    }

    /// <summary>解释模式不支持已捕获异常断点。</summary>
    protected virtual bool SupportsCaughtExceptions => true;

    /// <summary>根据断点变化计算响应中的 verified 列表。</summary>
    protected virtual JsonArray ApplyLineBreakpointsForResponse(string normalizedPath,
        List<DapBreakpointSpec> requested)
    {
        var result = new JsonArray();
        var id = 1;
        foreach (var bp in requested)
        {
            result.Add(new JsonObject
            {
                ["id"] = id++,
                ["verified"] = NoDebug || LineExists(normalizedPath, bp.Line),
                ["line"] = bp.Line
            });
        }

        return result;
    }

    /// <summary>函数断点变更后的响应列表。</summary>
    protected virtual JsonArray ApplyFunctionBreakpointsForResponse(List<DapFunctionBreakpointSpec> requested)
    {
        var result = new JsonArray();
        var id = 1;
        foreach (var _ in requested)
        {
            result.Add(new JsonObject { ["id"] = id++, ["verified"] = true });
        }

        return result;
    }

    /// <summary>异常断点变更后的钩子。</summary>
    protected virtual void OnExceptionBreakpointsChanged()
    {
    }

    protected abstract void OnContinue();
    protected abstract void OnNext(int? originLine);
    protected abstract void OnStepIn(int? originLine);
    protected abstract void OnStepOut();
    protected abstract void OnPause();

    /// <summary>处理 disassemble 请求（默认报告当前无字节码）。</summary>
    protected virtual void HandleDisassemble(int requestSeq, JsonObject? args)
    {
        _ = args;
        Protocol.SendErrorResponse(requestSeq, "disassemble", "当前没有已加载的字节码。");
    }

    /// <summary>选择 evaluate 请求的变量提供者（默认基于暂停快照）。</summary>
    protected virtual IDebugVariableProvider CreateEvaluationProvider(DapPausedFrameSnapshot? frame, int? frameId)
    {
        _ = frameId;
        Dictionary<string, object?>? globals;
        lock (StateLock)
        {
            globals = PausedSnapshot?.Globals;
        }

        return new DictionaryDebugVariableProvider(frame?.Locals ?? EmptyVariables,
            globals ?? EmptyVariables);
    }

    /// <summary>异常断点回调等使用的日志格式化；默认在暂停帧/全局上求值。</summary>
    protected virtual string FormatLogMessage(string template)
    {
        DapPausedSnapshot? snapshot;
        lock (StateLock)
        {
            snapshot = PausedSnapshot;
        }

        return FormatLogMessageWithProvider(template,
            new DictionaryDebugVariableProvider(snapshot?.Frames.FirstOrDefault()?.Locals ?? EmptyVariables,
                snapshot?.Globals ?? EmptyVariables));
    }

    protected static string FormatLogMessageWithProvider(string template, IDebugVariableProvider provider) =>
        System.Text.RegularExpressions.Regex.Replace(template, "\\{([^{}]+)\\}", match =>
            DebugExpressionEvaluator.Shared.TryEvaluate(match.Groups[1].Value, provider, out var value, out _)
                ? DebugValueAccess.Format(value)
                : match.Value);

    /// <summary>在暂停帧/全局字典上执行表达式求值（兼容入口）。</summary>
    public static bool TryEvaluateExpression(
        string expression,
        IReadOnlyDictionary<string, object?>? locals,
        IReadOnlyDictionary<string, object?>? globals,
        out object? result,
        out string? error)
    {
        var provider = new DictionaryDebugVariableProvider(locals ?? EmptyVariables, globals);
        return DebugExpressionEvaluator.Shared.TryEvaluate(expression, provider, out result, out error);
    }

    /// <summary>按 launch 参数中的测试运行选项创建测试记录器（未启用时返回 null）。</summary>
    protected static TestRunRecorder? CreateTestRunRecorder(JsonObject? args, string fullProgramPath, string sourceText)
    {
        var filtersNode = args?["testFilter"];
        var eventsPath = args?["testEvents"]?.GetValue<string>();
        var runId = args?["testRunId"]?.GetValue<string>();
        var filters = new List<string>();
        if (filtersNode is JsonArray array)
        {
            foreach (var item in array)
            {
                if (item is JsonValue value && value.TryGetValue<string>(out var filter) && !string.IsNullOrWhiteSpace(filter))
                {
                    filters.Add(filter);
                }
            }
        }
        else if (filtersNode is JsonValue single && single.TryGetValue<string>(out var singleFilter) &&
                 !string.IsNullOrWhiteSpace(singleFilter))
        {
            filters.Add(singleFilter);
        }

        if (filters.Count == 0 && string.IsNullOrWhiteSpace(eventsPath) && string.IsNullOrWhiteSpace(runId))
        {
            return null;
        }

        var projectRoot = FindTestProjectRoot(fullProgramPath);
        var relativePath = projectRoot is not null
            ? Path.GetRelativePath(projectRoot, fullProgramPath).Replace('\\', '/')
            : Path.GetFileName(fullProgramPath);
        return new TestRunRecorder(
            relativePath,
            sourceText,
            string.IsNullOrWhiteSpace(runId) ? Guid.NewGuid().ToString("N") : runId,
            filters,
            eventsPath);
    }

    private static string? FindTestProjectRoot(string filePath)
    {
        var directory = Path.GetDirectoryName(Path.GetFullPath(filePath));
        for (var i = 0; i < 12 && !string.IsNullOrEmpty(directory); i++)
        {
            if (File.Exists(Path.Combine(directory, "o8package.json")))
            {
                return directory;
            }

            var parent = Directory.GetParent(directory)?.FullName;
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, directory, StringComparison.Ordinal))
            {
                break;
            }

            directory = parent;
        }

        return null;
    }

    protected void SendStoppedEvent(string reason)
    {
        Protocol.SendEvent("stopped", new JsonObject
        {
            ["reason"] = reason,
            ["threadId"] = MainThreadId,
            ["allThreadsStopped"] = true
        });
    }

    /// <summary>进入暂停态：保存快照并发送 stopped 事件，然后阻塞执行线程等待恢复。</summary>
    protected void PublishPaused(DapPausedSnapshot snapshot, int topLine, string reason)
    {
        lock (StateLock)
        {
            if (AbortRequested)
            {
                throw new DapAbortException();
            }

            PausedSnapshot = snapshot;
            PausedTopLine = Math.Max(1, topLine);
            ResumeGate.Reset();
        }

        SendStoppedEvent(reason);
        ResumeGate.Wait();

        if (AbortRequested)
        {
            throw new DapAbortException();
        }
    }

    protected void ClearPausedState()
    {
        lock (StateLock)
        {
            PausedSnapshot = null;
        }
    }

    protected bool TryGetLineBreakpoint(string path, int line, out DapBreakpointSpec breakpoint)
    {
        var normalized = NormalizePath(path);
        lock (StateLock)
        {
            if (LineBreakpoints.TryGetValue(normalized, out var list))
            {
                foreach (var item in list)
                {
                    if (item.Line == line)
                    {
                        breakpoint = item;
                        return true;
                    }
                }
            }
        }

        breakpoint = null!;
        return false;
    }

    protected List<DapFunctionBreakpointSpec> SnapshotFunctionBreakpoints()
    {
        lock (StateLock)
        {
            return [.. FunctionBreakpoints];
        }
    }

    protected bool LineExists(string path, int line)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return false;
        }

        if (!_sourceLineCounts.TryGetValue(path, out var count))
        {
            try
            {
                count = File.ReadLines(path).Count();
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException
                                                          or ArgumentException or NotSupportedException
                                                          or System.Security.SecurityException or ObjectDisposedException)
            {
                count = 0;
            }

            _sourceLineCounts[path] = count;
        }

        return line >= 1 && line <= count;
    }

    protected static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException
                                                      or ArgumentException or NotSupportedException
                                                      or System.Security.SecurityException or ObjectDisposedException)
        {
            return path;
        }
    }

    private int GetSourceReference(string path)
    {
        if (_sourceReferences.TryGetValue(path, out var existing))
        {
            return existing;
        }

        var id = _sourceReferences.Count + 1;
        _sourceReferences[path] = id;
        _sourceReferencePaths[id] = path;
        return id;
    }
}
