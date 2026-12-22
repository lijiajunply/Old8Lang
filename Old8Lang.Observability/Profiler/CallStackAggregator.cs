using System.Diagnostics;
using System.Text.Json;

namespace Old8Lang.Observability.Profiler;

/// <summary>执行阶段耗时拆解（解析 / 编译 / 执行）。</summary>
public sealed record PhaseBreakdown(
    double ParseMs,
    double CompileMs,
    double ExecuteMs);

/// <summary>调用树聚合节点（支持 Total 与 Self 耗时及内存分配）。</summary>
public sealed record CallTreeNodeSnapshot(
    int Id,
    int ParentId,
    string FunctionName,
    string? SourceFile,
    int Line,
    long CallCount,
    double TotalTimeMs,
    double SelfTimeMs,
    long TotalAllocatedBytes,
    long SelfAllocatedBytes);

/// <summary>时间轴 GC 事件标记。</summary>
public sealed record GcTimelineEvent(
    double ElapsedMs,
    int Generation,
    double DurationMs,
    long BeforeBytes,
    long AfterBytes);

/// <summary>VM OpCode 热点统计。</summary>
public sealed record VmOpCodeMetric(
    string OpCode,
    long Count,
    double Ratio);

/// <summary>
/// 线程本地轻量调用栈聚合器：仅在详细性能分析模式启用，按 (parentId, functionName, file, line) 原地累加，
/// 内存占用 O(唯一调用路径数)，退出时自动推导 SelfTime 与 SelfAllocatedBytes。
/// </summary>
public sealed class CallStackAggregator
{
    private sealed class MutableNode(int id, int parentId, string functionName, string? sourceFile, int line)
    {
        public int Id { get; } = id;
        public int ParentId { get; } = parentId;
        public string FunctionName { get; } = functionName;
        public string? SourceFile { get; } = sourceFile;
        public int Line { get; } = line;
        public long CallCount;
        public long TotalTicks;
        public long TotalAllocatedBytes;
        public Dictionary<(string Name, string? File, int Line), MutableNode>? Children;
    }

    private readonly struct ActiveFrame(MutableNode node, long startTicks, long startAllocated)
    {
        public MutableNode Node { get; } = node;
        public long StartTicks { get; } = startTicks;
        public long StartAllocated { get; } = startAllocated;
    }

    private readonly Lock _sync = new();
    private readonly List<MutableNode> _allNodes = [];
    private readonly Dictionary<(string Name, string? File, int Line), MutableNode> _roots = [];
    private readonly ThreadLocal<Stack<ActiveFrame>> _threadStacks = new(() => new Stack<ActiveFrame>(32));
    private int _nextId = 1;

    public bool IsEnabled { get; set; }

    public void Reset()
    {
        lock (_sync)
        {
            _allNodes.Clear();
            _roots.Clear();
            _nextId = 1;
        }
    }

    public void Enter(string functionName, string? sourceFile = null, int line = 0)
    {
        if (!IsEnabled) return;
        var stack = _threadStacks.Value!;
        var key = (functionName, sourceFile, line);

        MutableNode node;
        lock (_sync)
        {
            if (stack.Count == 0)
            {
                if (!_roots.TryGetValue(key, out node!))
                {
                    node = new MutableNode(_nextId++, 0, functionName, sourceFile, line);
                    _roots[key] = node;
                    _allNodes.Add(node);
                }
            }
            else
            {
                var parent = stack.Peek().Node;
                parent.Children ??= [];
                if (!parent.Children.TryGetValue(key, out node!))
                {
                    node = new MutableNode(_nextId++, parent.Id, functionName, sourceFile, line);
                    parent.Children[key] = node;
                    _allNodes.Add(node);
                }
            }
        }

        stack.Push(new ActiveFrame(node, Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread()));
    }

    public void Exit()
    {
        if (!IsEnabled) return;
        var stack = _threadStacks.Value!;
        if (stack.Count == 0) return;

        var frame = stack.Pop();
        var elapsedTicks = Math.Max(0L, Stopwatch.GetTimestamp() - frame.StartTicks);
        var allocDelta = Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - frame.StartAllocated);

        lock (_sync)
        {
            frame.Node.CallCount++;
            frame.Node.TotalTicks += elapsedTicks;
            frame.Node.TotalAllocatedBytes += allocDelta;
        }
    }

    public IReadOnlyList<CallTreeNodeSnapshot> BuildSnapshot()
    {
        lock (_sync)
        {
            var tickToMs = 1000.0 / Stopwatch.Frequency;
            var childrenTicksByParent = new Dictionary<int, long>();
            var childrenAllocByParent = new Dictionary<int, long>();

            foreach (var n in _allNodes)
            {
                if (n.ParentId <= 0) continue;
                childrenTicksByParent[n.ParentId] = childrenTicksByParent.GetValueOrDefault(n.ParentId) + n.TotalTicks;
                childrenAllocByParent[n.ParentId] = childrenAllocByParent.GetValueOrDefault(n.ParentId) + n.TotalAllocatedBytes;
            }

            List<CallTreeNodeSnapshot> result = new(_allNodes.Count);
            foreach (var n in _allNodes)
            {
                var childTicks = childrenTicksByParent.GetValueOrDefault(n.Id);
                var childAlloc = childrenAllocByParent.GetValueOrDefault(n.Id);
                var selfTicks = Math.Max(0L, n.TotalTicks - childTicks);
                var selfAlloc = Math.Max(0L, n.TotalAllocatedBytes - childAlloc);

                result.Add(new CallTreeNodeSnapshot(
                    n.Id,
                    n.ParentId,
                    n.FunctionName,
                    n.SourceFile,
                    n.Line,
                    n.CallCount,
                    n.TotalTicks * tickToMs,
                    selfTicks * tickToMs,
                    n.TotalAllocatedBytes,
                    selfAlloc));
            }

            return result;
        }
    }

    public static string SerializeProfileV2Json(
        string mode,
        string? entryFile,
        PhaseBreakdown phases,
        IReadOnlyList<CallTreeNodeSnapshot> callTree,
        IReadOnlyList<GcTimelineEvent>? gcEvents = null,
        IReadOnlyList<VmOpCodeMetric>? vmTopOpCodes = null,
        long? peakManagedHeapBytes = null,
        long? totalAllocatedBytes = null,
        double? executionTimeMs = null)
    {
        var payload = new
        {
            schemaVersion = 2,
            mode,
            entryFile,
            executionTimeMs = executionTimeMs ?? (phases.ParseMs + phases.CompileMs + phases.ExecuteMs),
            peakManagedHeapBytes,
            totalAllocatedBytes,
            phaseBreakdown = new
            {
                parseMs = phases.ParseMs,
                compileMs = phases.CompileMs,
                executeMs = phases.ExecuteMs
            },
            callTree = callTree.Select(n => new
            {
                id = n.Id,
                parentId = n.ParentId,
                functionName = n.FunctionName,
                sourceFile = n.SourceFile,
                line = n.Line,
                callCount = n.CallCount,
                totalTimeMs = n.TotalTimeMs,
                selfTimeMs = n.SelfTimeMs,
                totalAllocatedBytes = n.TotalAllocatedBytes,
                selfAllocatedBytes = n.SelfAllocatedBytes
            }),
            timeline = new
            {
                gcEvents = (gcEvents ?? []).Select(g => new
                {
                    elapsedMs = g.ElapsedMs,
                    generation = g.Generation,
                    durationMs = g.DurationMs,
                    beforeBytes = g.BeforeBytes,
                    afterBytes = g.AfterBytes
                })
            },
            backendMetrics = new
            {
                vmTopOpCodes = (vmTopOpCodes ?? []).Select(o => new
                {
                    opCode = o.OpCode,
                    count = o.Count,
                    ratio = o.Ratio
                })
            }
        };

        return JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true });
    }
}
