using System.Diagnostics;
using System.Text.Json;

namespace Diagnostics;

internal static class StartupWork
{
    private const string TinySource = """
        func fib(n:int) -> int {
            if n < 2 { return n }
            return fib(n - 1) + fib(n - 2)
        }
        total <- 0
        i <- 0
        while i < 200 {
            total <- total + fib(i % 12)
            i <- i + 1
        }
        PrintLine(total.ToStr())
        """;

    internal static void Run(string outPath)
    {
        var iterations = new List<object>();
        var process = Process.GetCurrentProcess();
        var sinceProcessStartMs = (DateTime.Now - process.StartTime).TotalMilliseconds;

        for (var iteration = 0; iteration < 3; iteration++)
        {
            var sw = Stopwatch.StartNew();
            var phases = new Dictionary<string, double>();
            var alloc0 = GC.GetTotalAllocatedBytes(true);

            var builder = new Old8Lang.Hosting.Old8HostBuilder();
            phases["builderCreateMs"] = sw.Elapsed.TotalMilliseconds;

            Old8Lang.Modules.Official.OfficialModules.RegisterAll(builder);
            phases["moduleRegisterMs"] = sw.Elapsed.TotalMilliseconds;

            var host = builder.Build();
            phases["hostBuildMs"] = sw.Elapsed.TotalMilliseconds;

            host.InstallAsDefault();
            phases["installDefaultMs"] = sw.Elapsed.TotalMilliseconds;

            var interpreter = host.CreateInterpreter();
            phases["interpreterCreateMs"] = sw.Elapsed.TotalMilliseconds;

            var ast = interpreter.Build(TinySource);
            phases["parseMs"] = sw.Elapsed.TotalMilliseconds;

            var bytecode = host.CreateBytecodeCompiler().Compile(ast);
            phases["bytecodeCompileMs"] = sw.Elapsed.TotalMilliseconds;

            var vm = host.CreateVirtualMachine(bytecode);
            vm.Execute();
            phases["vmExecuteMs"] = sw.Elapsed.TotalMilliseconds;

            var ilAction = Old8Lang.Compiler.Compiler.Compile(ast, "startup-probe", interpreter);
            phases["ilCompileMs"] = sw.Elapsed.TotalMilliseconds;

            ilAction();
            phases["ilExecuteMs"] = sw.Elapsed.TotalMilliseconds;

            iterations.Add(new
            {
                iteration,
                phases,
                totalBeforeIlMs = phases["vmExecuteMs"],
                totalMs = sw.Elapsed.TotalMilliseconds,
                allocatedB = GC.GetTotalAllocatedBytes(true) - alloc0
            });
        }

        var summary = new
        {
            timestampUtc = DateTime.UtcNow,
            pid = Environment.ProcessId,
            sinceProcessStartMs,
            processors = Environment.ProcessorCount,
            runtime = Environment.Version.ToString(),
            serverGc = System.Runtime.GCSettings.IsServerGC,
            tieredCompilation = AppContext.TryGetSwitch("System.Runtime.TieredCompilation", out var tiered) ? tiered : (bool?)null,
            iterations
        };

        File.WriteAllText(outPath, JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }));
        Console.WriteLine($"wrote {outPath}");
    }
}
