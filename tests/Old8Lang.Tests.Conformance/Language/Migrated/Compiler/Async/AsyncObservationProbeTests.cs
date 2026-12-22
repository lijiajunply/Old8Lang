using System.Reflection;
using System.Runtime.Loader;
using Old8Lang.Compiler.Persistence;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Async;

/// <summary>
/// T02/T03 持续观察探针：IL 异步状态机保存局部类实例后在 await 期间重绑定全局，
/// 以及同步 lambda 内调用含 await 的异步函数，均不得静默跳过或抛 MoveNext NRE。
/// </summary>
public class AsyncObservationProbeTests
{
    private const string T02RebindCode = """
        class User {
            name <- ""
            func init(n) {
                this.name <- n
            }
            func greet(s) -> string {
                return this.name + s
            }
        }
        target <- User("user")
        async func swap(s: string) -> string {
            target <- null
            return s
        }
        async func run() -> string {
            recv <- target
            tmp <- await swap("!")
            return recv.greet(tmp)
        }
        PrintLine(await run())
        PrintLine("target-null:" + (target == null).ToStr())
        """;

    private const string T02KeepCode = """
        class User {
            name <- ""
            func init(n) {
                this.name <- n
            }
            func greet(s) -> string {
                return this.name + s
            }
        }
        target <- User("user")
        async func keep(s: string) -> string {
            return s
        }
        async func run() -> string {
            recv <- target
            tmp <- await keep("!")
            return recv.greet(tmp)
        }
        PrintLine(await run())
        PrintLine("target-null:" + (target == null).ToStr())
        """;

    private const string T02SuspendedRebindCode = """
        class User {
            name <- ""
            func init(n) {
                this.name <- n
            }
            func greet(s) -> string {
                return this.name + s
            }
        }
        target <- User("user")
        async func suspendSwap(s: string) -> string {
            await Task.Delay(1)
            target <- null
            return s
        }
        async func run() -> string {
            recv <- target
            tmp <- await suspendSwap("!")
            return recv.greet(tmp)
        }
        PrintLine(await run())
        PrintLine("target-null:" + (target == null).ToStr())
        """;

    private const string T03Code = """
        counter <- 0
        tcs <- TaskCompletionSource()

        async func waitThenBump() -> int {
            counter <- counter + 1
            await tcs.Task
            counter <- counter + 1
            return counter
        }

        async func run() {
            f <- () -> {
                t <- waitThenBump()
                PrintLine("sync:" + counter.ToStr())
                tcs.TrySetResult(0)
                r <- await t
                PrintLine("final:" + counter.ToStr() + ":" + r.ToStr())
            }
            f()
        }

        await run()
        PrintLine("done")
        """;

    private static string Capture(Action action)
    {
        var writer = new StringWriter();
        var original = TestOutput.Out;
        TestOutput.SetOut(writer);
        try
        {
            action();
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        var output = writer.ToString().Replace("\r\n", "\n").Replace('\r', '\n');
        return string.Join("\n", output.Split('\n')
            .Where(line => !line.StartsWith("[编译信息]", StringComparison.Ordinal)
                           && !line.StartsWith("[DEBUG]", StringComparison.Ordinal))).Trim();
    }

    private static (string Interpreter, string Il, string Vm) RunAllModes(string code)
    {
        var interpreted = MigratedConformanceBridge.Interpreter(code, "async_observation.old8").Trim();

        var il = MigratedConformanceBridge.Il(code, "async_observation.old8").Trim();

        var vm = MigratedConformanceBridge.Vm(code, "async_observation.old8").Trim();

        return (interpreted, il, vm);
    }

    [Fact]
    public void T02_LocalClassSnapshotSurvivesGlobalRebind_SyncAndSuspended_AllModes()
    {
        foreach (var code in new[] { T02RebindCode, T02SuspendedRebindCode })
        {
            var (interpreted, il, vm) = RunAllModes(code);
            const string expected = "user!\ntarget-null:true";
            Assert.Equal(expected, interpreted);
            Assert.Equal(expected, il);
            Assert.Equal(expected, vm);
        }

        var (keepInterpreter, keepIl, keepVm) = RunAllModes(T02KeepCode);
        const string keepExpected = "user!\ntarget-null:false";
        Assert.Equal(keepExpected, keepInterpreter);
        Assert.Equal(keepExpected, keepIl);
        Assert.Equal(keepExpected, keepVm);
    }

    [Fact]
    public void T02_IlStateMachine_PromotesRecvAsField()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "o8-obs-t02-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var alc = new AssemblyLoadContext($"ObsT02-{Guid.NewGuid():N}", isCollectible: true);
        try
        {
            var dllPath = Path.Combine(tempDir, "ObsT02.dll");
            var result = MigratedHostInspection.CompilePersistedDll(T02RebindCode, new DllCompilationOptions
            {
                OutputPath = dllPath,
                OutputKind = DllOutputKind.ClassLibrary
            });
            Assert.True(result.Success, result.ErrorMessage);

            var assembly = alc.LoadFromAssemblyPath(dllPath);
            var stateMachine = assembly.GetTypes().FirstOrDefault(t =>
                t.Name.StartsWith("AsyncStateMachine_run_", StringComparison.Ordinal));
            if (stateMachine is null)
            {
                // Roslyn 后端由 C# 编译器生成状态机，按 MoveNext 与提升字段定位 run 的状态机。
                stateMachine = assembly.GetTypes().Single(t =>
                    t.GetMethod("MoveNext", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public) is not null &&
                    t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                        .Any(field => field.Name.Contains("recv", StringComparison.Ordinal)));
            }

            var fieldNames = stateMachine.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .Select(f => f.Name)
                .ToArray();
            Assert.Contains(fieldNames, name => name == "recv" || name.Contains("recv", StringComparison.Ordinal));
        }
        finally
        {
            alc.Unload();
            try { Directory.Delete(tempDir, recursive: true); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
        }
    }

    [Fact]
    public void T03_SyncLambdaWithAwait_CallsAndSideEffects_AllModesRepeated()
    {
        const string expected = "sync:1\nfinal:2:2\ndone";
        for (var iteration = 0; iteration < 3; iteration++)
        {
            var (interpreted, il, vm) = RunAllModes(T03Code);
            Assert.Equal(expected, interpreted);
            Assert.Equal(expected, il);
            Assert.Equal(expected, vm);
        }
    }
}
