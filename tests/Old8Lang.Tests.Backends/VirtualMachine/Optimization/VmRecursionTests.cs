using System.Diagnostics;
using Old8Lang.Bytecode.VM;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

public class VmRecursionTests
{
    [Fact]
    public async Task RecursiveCallsAreGuarded()
    {
        // 回归可能直接终止 CLR，隔离在单独的测试宿主中。
        const string marker = "OLD8_RECURSION_CHILD";
        if (Environment.GetEnvironmentVariable(marker) != "1")
        {
            var start = new ProcessStartInfo("dotnet")
            {
                ArgumentList = { "vstest", "--Logger:console;verbosity=normal", typeof(VmRecursionTests).Assembly.Location,
                    $"--Tests:{nameof(VmRecursionTests)}.{nameof(RecursiveCallsAreGuarded)}" },
                Environment = { [marker] = "1" },
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            using var child = Process.Start(start)!;
            var stdout = child.StandardOutput.ReadToEndAsync();
            var stderr = child.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
            try { await child.WaitForExitAsync(timeout.Token); }
            finally { if (!child.HasExited) child.Kill(entireProcessTree: true); }
            var log = await stdout + await stderr;
            if (child.ExitCode != 0) Assert.Fail(log[..Math.Min(3000, log.Length)]);
            Assert.Contains(nameof(RecursiveCallsAreGuarded), log);
            return;
        }

        // Debug 帧较大，显式使用桌面主线程的栈预算，避免测试运行器的小栈提前限制正常递归。
        Exception? failure = null;
        var worker = new Thread(() => failure = Record.Exception(VerifyPolicies), 8 * 1024 * 1024);
        worker.Start();
        worker.Join();
        if (failure is not null) Assert.Fail(failure.ToString());
    }

    private static void VerifyPolicies()
    {
        const string recursive = "func f(n) { return f(n + 1) + 1 }";
        foreach (var policy in new[] { VmJitPolicy.Off, VmJitPolicy.Eager, VmJitPolicy.Adaptive })
        {
            VmOutcome Run(string source) => VmTieringHarness.Observe(VmTieringHarness.Compile(source), policy);
            var finite = Run("""
                func depth(n:int):int {
                    if n == 0 { return 0 }
                    return depth(n - 1) + 1
                }
                PrintLine(depth(100))
                """);
            Assert.Equal("", finite.Error);
            Assert.Equal("100", finite.Output.Trim());

            foreach (var source in new[]
            {
                recursive + "\nf(0)",
                "class C { func recur() { return this.recur() + 1 } }\nC().recur()",
                "func f() { return g() + 1 }\nfunc g() { return f() + 1 }\nf()",
                "func f(n) { return [n].Map((x) -> f(x)) }\nf(1)"
            })
                Assert.Contains("RECURSION_ERROR", Run(source).Error);

            var caught = Run(recursive + "\ntry { f(0) } catch e { PrintLine(e.Type) }\nPrintLine(42)");
            Assert.Equal("", caught.Error);
            Assert.Equal("RecursionError\n42", caught.Output.ReplaceLineEndings("\n").Trim());
        }
    }
}
