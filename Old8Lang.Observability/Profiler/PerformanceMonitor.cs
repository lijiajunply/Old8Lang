using System.Collections.Concurrent;
using System.Diagnostics;

namespace Old8Lang.Profiler;

/// <summary>
/// 性能监控器实现
/// </summary>
public class PerformanceMonitor : IPerformanceMonitor
{
    private PerformanceMonitorConfig _config = PerformanceMonitorConfig.Default;
    private PerformanceMetrics _metrics = new();
    private readonly Stopwatch _stopwatch = new();
    private readonly object _lock = new();
    private long _initialMemory;
    private long _initialAllocatedBytes;
    private long _initialSampledAllocatedBytes;
    private int _initialGCCount;

    private const int MaxMemorySamples = 600;
    private static readonly TimeSpan MemorySampleInterval = TimeSpan.FromMilliseconds(50);
    private long _lastMemorySampleTicks;

    // 缓存统计
    private long _cacheHits;
    private long _cacheMisses;

    // 函数级别指标缓存
    private readonly ConcurrentDictionary<string, FunctionMetrics> _functionMetrics = new();

    // 作用域级别指标缓存
    private readonly ConcurrentDictionary<string, ScopeMetrics> _scopeMetrics = new();

    // 性能基线（用于退化检测）
    private PerformanceMetrics? _baselineMetrics;
    private Func<IEnumerable<ObjectPoolStats>>? _objectPoolStatisticsSource;

    /// <summary>
    /// 配置对象池统计来源。观测程序集不依赖具体执行后端；解释器在创建时提供自己的对象池。
    /// </summary>
    public void SetObjectPoolStatisticsSource(Func<IEnumerable<ObjectPoolStats>> objectPoolStatisticsSource)
    {
        ArgumentNullException.ThrowIfNull(objectPoolStatisticsSource);
        _objectPoolStatisticsSource = objectPoolStatisticsSource;
    }

    /// <summary>
    /// 检查监控是否启用
    /// </summary>
    public bool IsMonitoring { get; private set; }

    /// <inheritdoc />
    public bool DetailedMonitoringEnabled => IsMonitoring && _config.Enabled && _config.DetailedMonitoring;

    /// <summary>
    /// 启动性能监控
    /// </summary>
    public void StartMonitoring(PerformanceMonitorConfig? config = null)
    {
        if (IsMonitoring)
        {
            throw new InvalidOperationException("性能监控已在运行。请先调用 StopMonitoring()。");
        }

        _config = config ?? PerformanceMonitorConfig.Default;

        if (!_config.Validate())
        {
            throw new ArgumentException("无效的配置参数", nameof(config));
        }

        lock (_lock)
        {
            _metrics = new PerformanceMetrics
            {
                StartTime = DateTime.Now
            };

            _functionMetrics.Clear();
            _scopeMetrics.Clear();

            if (_config.EnableMemoryTracking)
            {
                // 记录基线时不做强制回收：强制 GC 会扭曲被测程序的分配行为与停顿时间。
                _initialMemory = GC.GetTotalMemory(false);
                // 汇总值必须精确：非精确计数按块刷新，短监控窗口的差值可能为 0。
                _initialAllocatedBytes = GC.GetTotalAllocatedBytes(precise: true);
                _initialSampledAllocatedBytes = GC.GetTotalAllocatedBytes(precise: false);
                _initialGCCount = GC.CollectionCount(0);
            }

            _lastMemorySampleTicks = 0;
            _stopwatch.Restart();
            IsMonitoring = true;
        }
    }

    /// <summary>
    /// 停止性能监控
    /// </summary>
    public void StopMonitoring()
    {
        if (!IsMonitoring)
        {
            return;
        }

        lock (_lock)
        {
            _stopwatch.Stop();
            _metrics.EndTime = DateTime.Now;
            _metrics.ExecutionTimeMs = _stopwatch.ElapsedMilliseconds;

            if (_config.EnableMemoryTracking)
            {
                var currentMemory = GC.GetTotalMemory(false);
                _metrics.MemoryUsageBytes = Math.Max(0, currentMemory - _initialMemory);
                _metrics.PeakManagedHeapBytes = currentMemory;
                _metrics.TotalAllocatedBytes =
                    Math.Max(0, GC.GetTotalAllocatedBytes(precise: true) - _initialAllocatedBytes);
                _metrics.GCCollectionCount = GC.CollectionCount(0) - _initialGCCount;
            }

            MaybeSampleMemory(force: true);

            // 计算缓存命中率
            if (_metrics.VariableLookupCount > 0)
            {
                // 优先使用全局缓存统计
                if (_cacheHits + _cacheMisses > 0)
                {
                    _metrics.CacheHitRate = (double)_cacheHits / (_cacheHits + _cacheMisses);
                }
                else if (_config.DetailedMonitoring)
                {
                    // 回退到作用域统计
                    var totalHits = _scopeMetrics.Values.Sum(s => s.CacheHitCount);
                    _metrics.CacheHitRate = (double)totalHits / _metrics.VariableLookupCount;
                }
            }

            // 复制函数和作用域指标
            if (_config.DetailedMonitoring)
            {
                _metrics.FunctionMetrics.AddRange(_functionMetrics.Values.Take(_config.MaxFunctionMetrics));
                _metrics.ScopeMetrics.AddRange(_scopeMetrics.Values.Take(_config.MaxScopeMetrics));
            }

            // 收集对象池统计信息
            _metrics.ObjectPoolStats.Clear();
            if (_objectPoolStatisticsSource is not null)
            {
                _metrics.ObjectPoolStats.AddRange(_objectPoolStatisticsSource());
            }

            IsMonitoring = false;
        }
    }

    /// <summary>
    /// 获取当前性能指标
    /// </summary>
    public PerformanceMetrics GetMetrics()
    {
        if (IsMonitoring)
        {
            throw new InvalidOperationException("性能监控未启用。请先调用 StartMonitoring()。");
        }

        lock (_lock)
        {
            return _metrics;
        }
    }

    /// <summary>
    /// 重置性能指标
    /// </summary>
    public void ResetMetrics()
    {
        lock (_lock)
        {
            _metrics = new PerformanceMetrics();
            _functionMetrics.Clear();
            _scopeMetrics.Clear();
            _cacheHits = 0;
            _cacheMisses = 0;
            _stopwatch.Reset();
        }
    }

    /// <summary>
    /// 记录函数调用
    /// </summary>
    public void RecordFunctionCall(string functionName, long executionTimeMs)
        => RecordFunctionCall(functionName, executionTimeMs, 0);

    /// <inheritdoc />
    public void RecordFunctionCall(string functionName, long executionTimeMs, long allocatedBytes)
    {
        if (!IsMonitoring || !_config.Enabled)
        {
            return;
        }

        // 采样检查
        if (_config.SampleRate < 1.0 && Random.Shared.NextDouble() > _config.SampleRate)
        {
            return;
        }

        lock (_lock)
        {
            _metrics.FunctionCallCount++;
        }

        MaybeSampleMemory();

        if (_config.DetailedMonitoring && _functionMetrics.Count < _config.MaxFunctionMetrics)
        {
            _functionMetrics.AddOrUpdate(
                functionName,
                _ => new FunctionMetrics
                {
                    FunctionName = functionName,
                    CallCount = 1,
                    TotalTimeMs = executionTimeMs,
                    MinTimeMs = executionTimeMs,
                    MaxTimeMs = executionTimeMs,
                    AllocatedBytes = Math.Max(0, allocatedBytes)
                },
                (_, existing) =>
                {
                    existing.CallCount++;
                    existing.TotalTimeMs += executionTimeMs;
                    existing.MinTimeMs = Math.Min(existing.MinTimeMs, executionTimeMs);
                    existing.MaxTimeMs = Math.Max(existing.MaxTimeMs, executionTimeMs);
                    existing.AllocatedBytes += Math.Max(0, allocatedBytes);
                    return existing;
                });
        }
    }

    /// <summary>
    /// 按固定间隔采样托管堆与累计分配，形成内存趋势；不触发 GC，避免干扰被测程序。
    /// </summary>
    private void MaybeSampleMemory(bool force = false)
    {
        if (!_config.EnableMemoryTracking)
        {
            return;
        }

        var now = Stopwatch.GetTimestamp();
        if (!force && _lastMemorySampleTicks != 0 &&
            Stopwatch.GetElapsedTime(_lastMemorySampleTicks, now) < MemorySampleInterval)
        {
            return;
        }

        lock (_lock)
        {
            if (!force && _lastMemorySampleTicks != 0 &&
                Stopwatch.GetElapsedTime(_lastMemorySampleTicks, now) < MemorySampleInterval)
            {
                return;
            }

            var sample = new MemorySample
            {
                Timestamp = DateTime.Now,
                ManagedBytes = GC.GetTotalMemory(false),
                AllocatedBytes = Math.Max(0, GC.GetTotalAllocatedBytes(precise: false) - _initialSampledAllocatedBytes)
            };

            if (_metrics.MemoryHistory.Count >= MaxMemorySamples)
            {
                if (!force)
                {
                    return;
                }

                _metrics.MemoryHistory[^1] = sample;
            }
            else
            {
                _metrics.MemoryHistory.Add(sample);
            }

            _lastMemorySampleTicks = now;
        }
    }

    /// <summary>
    /// 记录变量查找
    /// </summary>
    public void RecordVariableLookup(string scopeId, bool cacheHit)
    {
        if (!IsMonitoring || !_config.Enabled)
        {
            return;
        }

        if (!_config.EnableCacheTracking)
        {
            return;
        }

        lock (_lock)
        {
            _metrics.VariableLookupCount++;

            // 更新全局缓存统计
            if (cacheHit)
            {
                _cacheHits++;
            }
            else
            {
                _cacheMisses++;
            }
        }

        if (_config.DetailedMonitoring && _scopeMetrics.Count < _config.MaxScopeMetrics)
        {
            _scopeMetrics.AddOrUpdate(
                scopeId,
                _ => new ScopeMetrics
                {
                    ScopeId = scopeId,
                    LookupCount = 1,
                    CacheHitCount = cacheHit ? 1 : 0,
                    CacheMissCount = cacheHit ? 0 : 1
                },
                (_, existing) =>
                {
                    existing.LookupCount++;
                    if (cacheHit)
                    {
                        existing.CacheHitCount++;
                    }
                    else
                    {
                        existing.CacheMissCount++;
                    }
                    return existing;
                });
        }

        MaybeSampleMemory();
    }

    /// <summary>
    /// 记录对象分配
    /// </summary>
    public void RecordObjectAllocation(string objectType)
    {
        if (!IsMonitoring || !_config.Enabled)
        {
            return;
        }

        lock (_lock)
        {
            _metrics.ObjectAllocationCount++;
        }

        MaybeSampleMemory();
    }

    /// <summary>
    /// 记录循环迭代
    /// </summary>
    public void RecordLoopIteration()
    {
        if (!IsMonitoring || !_config.Enabled)
        {
            return;
        }

        lock (_lock)
        {
            _metrics.LoopIterationCount++;
        }

        MaybeSampleMemory();
    }

    /// <summary>
    /// 设置性能基线（用于退化检测）
    /// </summary>
    public void SetBaseline()
    {
        lock (_lock)
        {
            _baselineMetrics = _metrics;
        }
    }

    /// <summary>
    /// 检测性能退化
    /// </summary>
    /// <param name="degradationThreshold">退化阈值（0-1，例如 0.2 表示允许20%的退化）</param>
    /// <returns>如果检测到退化返回 true</returns>
    public bool DetectPerformanceDegradation(double degradationThreshold = 0.2)
    {
        lock (_lock)
        {
            if (_baselineMetrics is null || _metrics.ExecutionTimeMs == 0)
                return false;

            if (_baselineMetrics.ExecutionTimeMs == 0)
                return false;

            var degradationRatio = (double)(_metrics.ExecutionTimeMs - _baselineMetrics.ExecutionTimeMs)
                                   / _baselineMetrics.ExecutionTimeMs;

            return degradationRatio > degradationThreshold;
        }
    }
}
