using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Old8Lang.Concurrency;
using Old8Lang.Hosting;

namespace Diagnostics;

internal static class Program
{
    private static int Main(string[] args)
    {
        var mode = args.Length > 0 ? args[0] : "help";
        try
        {
            switch (mode)
            {
                case "minimal":
                    Console.WriteLine("minimal-ok");
                    return 0;
                case "channel-matrix":
                    ChannelWork.RunMatrix(args.Length > 1 ? args[1] : "channel-matrix.json");
                    return 0;
                case "channel-validation":
                    ChannelWork.RunValidation(args.Length > 1 ? args[1] : "channel-validation.json");
                    return 0;
                case "channel-vm-large":
                    ChannelWork.RunVmLarge(args.Length > 1 ? args[1] : "channel-vm-large.json");
                    return 0;
                case "channel-scaling":
                    ChannelWork.RunScaling(args.Length > 1 ? args[1] : "channel-scaling.json");
                    return 0;
                case "channel-edge":
                    ChannelWork.RunEdges(args.Length > 1 ? args[1] : "channel-edge.json",
                        args.Length > 2 ? args[2] : "all");
                    return 0;
                case "channel-latency":
                    ChannelWork.RunLatency(args.Length > 1 ? args[1] : "channel-latency.json");
                    return 0;
                case "channel-load":
                    return ChannelWork.RunLoad(args);
                case "channel-trace":
                    return TraceWork.RunChannelTrace(args);
                case "trace-summary":
                    TraceWork.Summarize(args.Length > 1 ? args[1] : "trace.nettrace",
                        args.Length > 2 ? args[2] : "trace-summary.json");
                    return 0;
                case "trace-stacks":
                    TraceWork.RunStackSummary(args.Length > 1 ? args[1] : "trace.nettrace",
                        args.Length > 2 ? args[2] : "trace-stacks.json");
                    return 0;
                case "startup-inproc":
                    StartupWork.Run(args.Length > 1 ? args[1] : "startup-inproc.json");
                    return 0;
                default:
                    Console.WriteLine(
                        "usage: channel-matrix <out> | channel-validation <out> | channel-vm-large <out> | channel-edge <out> [case] | " +
                        "channel-latency <out> | channel-load <native|rm|vm> <workers> <seconds> <wait:0|-1> | " +
                        "channel-trace <outdir> <layer> <workers> <seconds> <wait> | trace-summary <nettrace> <out> | " +
                        "channel-vm-large <out> | channel-scaling <out> | startup-inproc <out> | minimal");
                    return 1;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 2;
        }
    }
}
