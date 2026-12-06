using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Text.Json;
using Microsoft.Diagnostics.NETCore.Client;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Etlx;
using Microsoft.Diagnostics.Tracing.EventPipe;
using Microsoft.Diagnostics.Tracing.Parsers;
using Microsoft.Diagnostics.Tracing.Parsers.Clr;

namespace Diagnostics;

internal static class TraceWork
{
    internal static int RunChannelTrace(string[] args)
    {
        var outDir = args.Length > 1 ? args[1] : "traces";
        var layer = args.Length > 2 ? args[2] : "rm";
        var workers = args.Length > 3 ? int.Parse(args[3]) : 4;
        var seconds = args.Length > 4 ? int.Parse(args[4]) : 10;
        var wait = args.Length > 5 ? int.Parse(args[5]) : 0;
        Directory.CreateDirectory(outDir);

        var nettrace = Path.Combine(outDir, $"channel-{layer}-w{workers}-t{wait}.nettrace");
        var summaryPath = Path.Combine(outDir, $"channel-{layer}-w{workers}-t{wait}.json");

        var providers = new[]
        {
            new EventPipeProvider("Microsoft-DotNETCore-SampleProfiler", EventLevel.Informational),
            new EventPipeProvider("Microsoft-Windows-DotNETRuntime", EventLevel.Verbose,
                0x10 /* Jit */ | 0x8 /* Loader */ | 0x4000 /* Contention */ | 0x10000 /* Threading */ |
                0x40000000 /* Stack */)
        };

        var client = new DiagnosticsClient(Environment.ProcessId);
        using var session = client.StartEventPipeSession(providers, requestRundown: false);
        Console.WriteLine($"trace started pid={Environment.ProcessId} file={nettrace}");

        using (var stream = File.Create(nettrace))
        {
            var copy = Task.Run(() => session.EventStream.CopyTo(stream));
            var rounds = ChannelWork.RunSustained(layer, workers, seconds, wait);
            session.Stop();
            copy.Wait(TimeSpan.FromSeconds(60));
            Console.WriteLine($"trace stopped rounds={rounds}");
        }

        Summarize(nettrace, summaryPath);
        return 0;
    }

    internal static void RunStackSummary(string nettracePath, string outPath)
    {
        if (!File.Exists(nettracePath))
        {
            Console.Error.WriteLine($"trace not found: {nettracePath}");
            return;
        }

        var etlxPath = Path.ChangeExtension(nettracePath, ".etlx");
        if (!File.Exists(etlxPath))
        {
            Console.WriteLine($"converting {nettracePath} -> {etlxPath}");
            TraceLog.CreateFromEventPipeDataFile(nettracePath, etlxPath);
        }

        using var log = new TraceLog(etlxPath);
        long sampleCount = 0;
        long unresolved = 0;
        var sampleLeaves = new Dictionary<string, long>();
        var contentionLeaves = new Dictionary<string, long>();
        var contentionStacks = new Dictionary<string, long>();
        long contentionCount = 0;
        long contentionUnresolved = 0;

        foreach (var ev in log.Events)
        {
            if (ev.ProviderName == "Microsoft-DotNETCore-SampleProfiler")
            {
                if (ev.EventName != "ThreadSample") continue;
                sampleCount++;
                var leaf = LeafOf(ev.CallStack());
                if (leaf is null) unresolved++;
                else sampleLeaves[leaf] = sampleLeaves.GetValueOrDefault(leaf) + 1;
            }
            else if (ev is ContentionStartTraceData)
            {
                contentionCount++;
                var stack = ev.CallStack();
                var leaf = LeafOf(stack);
                if (leaf is null)
                {
                    contentionUnresolved++;
                }
                else
                {
                    contentionLeaves[leaf] = contentionLeaves.GetValueOrDefault(leaf) + 1;
                    var chain = ChainOf(stack, 4);
                    if (chain is not null)
                        contentionStacks[chain] = contentionStacks.GetValueOrDefault(chain) + 1;
                }
            }
        }

        var summary = new
        {
            file = Path.GetFullPath(nettracePath),
            etlx = Path.GetFullPath(etlxPath),
            sampleCount,
            sampleUnresolved = unresolved,
            topSampleLeaves = sampleLeaves.OrderByDescending(x => x.Value).Take(30)
                .Select(x => new { frame = x.Key, count = x.Value }).ToList(),
            contentionCount,
            contentionUnresolved,
            topContentionLeaves = contentionLeaves.OrderByDescending(x => x.Value).Take(30)
                .Select(x => new { frame = x.Key, count = x.Value }).ToList(),
            topContentionStacks = contentionStacks.OrderByDescending(x => x.Value).Take(20)
                .Select(x => new { stack = x.Key, count = x.Value }).ToList()
        };

        File.WriteAllText(outPath, JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"wrote {outPath}");
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            summary.sampleCount,
            summary.sampleUnresolved,
            summary.contentionCount,
            summary.contentionUnresolved,
            topSample = summary.topSampleLeaves.FirstOrDefault(),
            topContention = summary.topContentionLeaves.FirstOrDefault()
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string? LeafOf(TraceCallStack? stack)
    {
        try
        {
            return stack?.CodeAddress?.FullMethodName;
        }
        catch
        {
            return null;
        }
    }

    private static string? ChainOf(TraceCallStack? stack, int maxFrames)
    {
        try
        {
            var frames = new List<string>();
            for (var frame = stack; frame is not null && frames.Count < maxFrames; frame = frame.Caller)
            {
                var name = frame.CodeAddress?.FullMethodName;
                if (!string.IsNullOrEmpty(name)) frames.Add(name);
            }
            return frames.Count == 0 ? null : string.Join(" <- ", frames);
        }
        catch
        {
            return null;
        }
    }

    internal static void Summarize(string nettracePath, string outPath)
    {
        if (!File.Exists(nettracePath))
        {
            Console.Error.WriteLine($"trace not found: {nettracePath}");
            return;
        }

        var providers = new Dictionary<string, long>();
        var contention = new List<(double Ms, double DurationNs, int ThreadId, string Stack)>();
        var jitMethods = new List<(string Namespace, string Name, long IlSize, double TimestampMs)>();
        var modules = new List<(string Name, double TimestampMs)>();
        long sampleCount = 0;
        long stackWalkCount = 0;
        var stackDepthHistogram = new Dictionary<int, long>();
        var firstTimestampMs = double.MaxValue;
        var lastTimestampMs = double.MinValue;

        using (var source = new EventPipeEventSource(nettracePath))
        {
            source.AllEvents += data =>
            {
                var name = data.ProviderName ?? "?";
                providers[name] = providers.GetValueOrDefault(name) + 1;
                var ts = data.TimeStampRelativeMSec;
                if (ts < firstTimestampMs) firstTimestampMs = ts;
                if (ts > lastTimestampMs) lastTimestampMs = ts;
            };

            source.Clr.ContentionStart += data =>
            {
                var stack = SafeStack(() => string.Join(" <- ", StackFrames(data.CallStack())));
                contention.Add((data.TimeStampRelativeMSec, 0.0, data.ThreadID, stack));
            };

            source.Clr.ContentionStop += data =>
            {
                var durationNs = Safe(() => data.DurationNs, 0.0);
                contention.Add((data.TimeStampRelativeMSec, durationNs, data.ThreadID, ""));
            };

            source.Clr.MethodJittingStarted += data =>
            {
                var ns = Safe(() => data.MethodNamespace, "?");
                var name = Safe(() => data.MethodName, "?");
                var ilSize = Safe(() => data.MethodILSize, 0L);
                jitMethods.Add((ns, name, ilSize, data.TimeStampRelativeMSec));
            };

            source.Clr.LoaderModuleLoad += data =>
            {
                var name = Safe(() => data.ModuleILPath, Safe(() => data.ModuleNativePath, "?"));
                modules.Add((name, data.TimeStampRelativeMSec));
            };

            var sampleProfiler = new SampleProfilerTraceEventParser(source);
            sampleProfiler.ThreadSample += _ => sampleCount++;
            sampleProfiler.ThreadStackWalk += data =>
            {
                stackWalkCount++;
                var depth = Safe(() => data.FrameCount, 0);
                stackDepthHistogram[depth] = stackDepthHistogram.GetValueOrDefault(depth) + 1;
            };

            source.Process();
        }

        var contentionWithDuration = contention.Where(x => x.DurationNs > 0).ToList();
        var summary = new
        {
            file = Path.GetFullPath(nettracePath),
            sizeBytes = new FileInfo(nettracePath).Length,
            firstEventMs = firstTimestampMs == double.MaxValue ? (double?)null : firstTimestampMs,
            lastEventMs = lastTimestampMs == double.MinValue ? (double?)null : lastTimestampMs,
            spanMs = firstTimestampMs == double.MaxValue ? 0 : lastTimestampMs - firstTimestampMs,
            providerEventCounts = providers,
            sampleCount,
            stackWalkCount,
            stackDepthHistogram = stackDepthHistogram.OrderBy(x => x.Key)
                .Select(x => new { depth = x.Key, count = x.Value }).ToList(),
            contentionStartCount = contention.Count(x => x.DurationNs == 0),
            contentionStopCount = contentionWithDuration.Count,
            totalContentionMs = contentionWithDuration.Sum(x => x.DurationNs) / 1_000_000.0,
            contentionByThread = contentionWithDuration.GroupBy(x => x.ThreadId)
                .Select(g => new
                {
                    threadId = g.Key,
                    count = g.Count(),
                    totalMs = g.Sum(x => x.DurationNs) / 1_000_000.0
                })
                .OrderByDescending(x => x.totalMs).Take(20).ToList(),
            contentionStacks = contention.Where(x => !string.IsNullOrEmpty(x.Stack) && x.Stack != "(none)")
                .GroupBy(x => x.Stack)
                .Select(g => new { stack = g.Key, count = g.Count() })
                .OrderByDescending(x => x.count).Take(20).ToList(),
            jitMethodCount = jitMethods.Count,
            jitIlBytes = jitMethods.Sum(x => x.IlSize),
            jitFirstMs = jitMethods.Count == 0 ? (double?)null : jitMethods.Min(x => x.TimestampMs),
            jitLastMs = jitMethods.Count == 0 ? (double?)null : jitMethods.Max(x => x.TimestampMs),
            jitTimeline10ms = jitMethods.GroupBy(x => (long)(x.TimestampMs / 10))
                .OrderBy(g => g.Key)
                .Select(g => new
                {
                    bucketStartMs = g.Key * 10,
                    count = g.Count(),
                    ilBytes = g.Sum(x => x.IlSize)
                }).ToList(),
            topJitNamespaces = jitMethods.GroupBy(x => x.Namespace)
                .Select(g => new
                {
                    ns = g.Key,
                    count = g.Count(),
                    ilBytes = g.Sum(x => x.IlSize),
                    firstMs = g.Min(x => x.TimestampMs)
                })
                .OrderByDescending(x => x.count).Take(30).ToList(),
            topJitMethodsByIl = jitMethods.OrderByDescending(x => x.IlSize).Take(20)
                .Select(x => new { method = x.Namespace + "." + x.Name, ilSize = x.IlSize, ms = x.TimestampMs })
                .ToList(),
            moduleLoadCount = modules.Count,
            topModules = modules.GroupBy(x => x.Name)
                .Select(g => new { module = g.Key, count = g.Count(), firstMs = g.Min(x => x.TimestampMs) })
                .OrderBy(x => x.firstMs).Take(30).ToList()
        };

        File.WriteAllText(outPath, JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"wrote {outPath}");
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            summary.sampleCount,
            summary.contentionStartCount,
            summary.contentionStopCount,
            summary.totalContentionMs,
            summary.jitMethodCount,
            summary.moduleLoadCount,
            summary.spanMs
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static string NamespaceOf(string methodName)
    {
        var idx = methodName.LastIndexOf('.');
        return idx > 0 ? methodName[..idx] : methodName;
    }

    private static string SafeStack(Func<string> factory)
    {
        try
        {
            var stack = factory();
            return string.IsNullOrEmpty(stack) ? "(none)" : stack;
        }
        catch
        {
            return "(unavailable)";
        }
    }

    private static IEnumerable<string> StackFrames(TraceCallStack? stack)
    {
        for (var frame = stack; frame is not null; frame = frame.Caller)
        {
            string name;
            try
            {
                name = frame.CodeAddress.FullMethodName;
            }
            catch
            {
                name = "";
            }
            if (!string.IsNullOrEmpty(name)) yield return name;
        }
    }

    private static T Safe<T>(Func<T> factory, T fallback)
    {
        try
        {
            return factory();
        }
        catch
        {
            return fallback;
        }
    }
}
