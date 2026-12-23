using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Async;

/// <summary>
/// 验证 <c>await using</c> 只在允许挂起的异步函数内可用、资源释放语义三端一致，
/// 以及显式 <c>try/finally</c> + <c>await DisposeAsync()</c> 写法在三端一致。
/// </summary>
public class AwaitUsingCrossModeTests
{
    private const string ResourcePrelude = """
        async func releaseResource(name, fail) {
            PrintLine("release-start:" + name)
            await Task.Delay(5)
            if fail {
                throw ValueError("cleanup-" + name)
            }
            PrintLine("release-end:" + name)
        }

        class Res {
            name <- ""
            fail <- false
            func init(name, fail) {
                this.name <- name
                this.fail <- fail
            }
            func DisposeAsync() {
                return releaseResource(this.name, this.fail)
            }
        }

        """;

    private static (string Stdout, string Stderr) Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        var originalError = TestOutput.Error;
        using var outWriter = new StringWriter();
        using var errorWriter = new StringWriter();
        TestOutput.SetOut(outWriter);
        TestOutput.SetError(errorWriter);
        try
        {
            action();
            return (
                outWriter.ToString().Trim().Replace("\r\n", "\n"),
                errorWriter.ToString().Trim().Replace("\r\n", "\n"));
        }
        finally
        {
            TestOutput.SetOut(originalOut);
            TestOutput.SetError(originalError);
        }
    }

    private static (string Stdout, string Stderr) RunInterpreter(string code)
    {
        var (output, stderr, error) = MigratedConformanceBridge.RunOutcomeWithStderr(ExecutionMode.Interpreter, code);
        if (error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }

        return (output.Trim(), stderr.Trim());
    }

    private static (string Stdout, string Stderr) RunIl(string code)
    {
        var (output, stderr, error) = MigratedConformanceBridge.RunOutcomeWithStderr(ExecutionMode.Il, code);
        if (error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }

        return (output.Trim(), stderr.Trim());
    }

    private static (string Stdout, string Stderr) RunVm(string code)
    {
        var (output, stderr, error) = MigratedConformanceBridge.RunOutcomeWithStderr(ExecutionMode.Vm, code);
        if (error is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
        }

        return (output.Trim(), stderr.Trim());
    }

    private static string NormalizeIlStdout(string stdout)
    {
        const string banner = "[编译信息] 编译成功";
        var normalized = stdout.StartsWith(banner, StringComparison.Ordinal)
            ? stdout[banner.Length..].TrimStart('\n')
            : stdout;
        var timing = normalized.IndexOf("\n------------------\n", StringComparison.Ordinal);
        if (timing >= 0)
            normalized = normalized[..timing];
        return normalized.Trim();
    }

    private static string NormalizeVmStdout(string stdout)
    {
        var timing = stdout.IndexOf("\n------------------\n", StringComparison.Ordinal);
        return (timing >= 0 ? stdout[..timing] : stdout).Trim();
    }

    private static void AssertStdoutAllModes(string code, string expected)
    {
        var interpreter = RunInterpreter(code);
        Assert.Equal(expected, interpreter.Stdout);

        var il = RunIl(code);
        Assert.Equal(expected, NormalizeIlStdout(il.Stdout));

        var vm = RunVm(code);
        Assert.Equal(expected, NormalizeVmStdout(vm.Stdout));

        Assert.Empty(interpreter.Stderr);
        Assert.Empty(il.Stderr);
        Assert.Empty(vm.Stderr);
    }

    [Theory]
    [InlineData("await using r <- Res() { PrintLine(\"x\") }")]
    [InlineData("func f() { await using r <- Res() { PrintLine(\"x\") } }")]
    public void AwaitUsingSyntax_RejectedOutsideAsyncFunctionInAllModes(string code)
    {
        var interpreterError = Assert.Throws<SyntaxError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code));
        Assert.Contains("异步函数", interpreterError.Message);

        Assert.Throws<SyntaxError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, "await_using"));
        Assert.Throws<SyntaxError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code));
    }

    [Fact]
    public void AwaitUsingInAsyncFunction_ReleasesResourceAllModes()
    {
        const string code = ResourcePrelude + """
            async func use() {
                await using r <- Res("U", false) {
                    PrintLine("using-body")
                    await Task.Delay(1)
                }
                PrintLine("after-using")
            }
            await use()
            """;
        AssertStdoutAllModes(code, """
            using-body
            release-start:U
            release-end:U
            after-using
            """);
    }

    [Fact]
    public void AwaitUsingInsideDefer_RejectedAtParseTimeInAllModes()
    {
        const string code = """
            async func f() {
                defer {
                    await using r <- R() {
                        PrintLine("x")
                    }
                }
            }
            """;
        var interpreterError = Assert.Throws<SyntaxError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code));
        Assert.Contains("defer 块内不支持 await using", interpreterError.Message);
        Assert.Throws<SyntaxError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, "await_using"));
        Assert.Throws<SyntaxError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code));
    }

    [Fact]
    public void ExplicitTryFinallyAwaitRelease_SuspensionAndExitPaths_AllModes()
    {
        const string code = ResourcePrelude + """
            async func normalReturn():string {
                r <- Res("A", false)
                try {
                    PrintLine("body-start")
                    await Task.Delay(30)
                    PrintLine("body-end")
                    return "done"
                } finally {
                    await r.DisposeAsync()
                }
            }
            async func loopRun() {
                for i <- 0, i < 4, i++ {
                    r <- Res("L" + i.ToStr(), false)
                    try {
                        PrintLine("loop:" + i.ToStr())
                        await Task.Delay(1)
                        if i == 0 { continue }
                        if i == 2 { break }
                    } finally {
                        await r.DisposeAsync()
                    }
                    PrintLine("loop-after:" + i.ToStr())
                }
                PrintLine("loops-done")
            }
            async func deferRun() {
                defer { PrintLine("defer-run") }
                r <- Res("D", false)
                try {
                    PrintLine("defer-body")
                    await Task.Delay(1)
                } finally {
                    await r.DisposeAsync()
                }
                PrintLine("defer-after")
            }
            async func resultRun():any {
                r <- Res("E", false)
                try {
                    PrintLine("result-body")
                    await Task.Delay(1)
                    return Result<int, string>.Ok(7)
                } finally {
                    await r.DisposeAsync()
                }
                return Result<int, string>.Err("bad")
            }
            t <- normalReturn()
            PrintLine("caller-after-call")
            PrintLine("await:" + await t)
            await loopRun()
            await deferRun()
            res <- await resultRun()
            PrintLine("result:" + res.IsSuccess().ToStr() + ":" + res.GetOrNull().ToStr())
            """;

        const string expected = """
            body-start
            caller-after-call
            body-end
            release-start:A
            release-end:A
            await:done
            loop:0
            release-start:L0
            release-end:L0
            loop:1
            release-start:L1
            release-end:L1
            loop-after:1
            loop:2
            release-start:L2
            release-end:L2
            loops-done
            defer-body
            release-start:D
            release-end:D
            defer-after
            defer-run
            result-body
            release-start:E
            release-end:E
            result:true:7
            """;
        AssertStdoutAllModes(code, expected);
    }

    [Fact]
    public void ExplicitTryFinallyAwaitRelease_FailureMatrix_AllModes()
    {
        const string code = ResourcePrelude + """
            async func bodyFail() {
                r <- Res("B", false)
                try {
                    PrintLine("body-fail")
                    await Task.Delay(1)
                    throw ValueError("boom")
                } finally {
                    await r.DisposeAsync()
                }
            }
            async func cleanupFail() {
                r <- Res("C", true)
                try {
                    PrintLine("cleanup-body")
                    await Task.Delay(1)
                } finally {
                    await r.DisposeAsync()
                }
                PrintLine("unreachable")
            }
            async func cleanupPrimary() {
                r <- Res("P", true)
                primary <- null
                try {
                    PrintLine("primary-body")
                    await Task.Delay(1)
                    throw ValueError("primary")
                } catch e {
                    primary <- e
                }
                try {
                    await r.DisposeAsync()
                } catch ce {
                    if primary != null {
                        Error("清理失败: ", ce)
                    } else {
                        throw ce
                    }
                }
                if primary != null {
                    throw primary
                }
            }
            try { await bodyFail() } catch e { PrintLine("caught:" + e.Type + ":" + e.Message) }
            try { await cleanupFail() } catch e { PrintLine("caught:" + e.Type + ":" + e.Message) }
            PrintLine("after-cleanup")
            try { await cleanupPrimary() } catch e { PrintLine("caught:" + e.Type + ":" + e.Message) }
            PrintLine("failure-matrix-done")
            """;

        const string expected = """
            body-fail
            release-start:B
            release-end:B
            caught:ValueError:boom
            cleanup-body
            release-start:C
            caught:ValueError:cleanup-C
            after-cleanup
            primary-body
            release-start:P
            caught:ValueError:primary
            failure-matrix-done
            """;

        var interpreter = RunInterpreter(code);
        Assert.Equal(expected, interpreter.Stdout);
        Assert.Contains("清理失败: cleanup-P", interpreter.Stderr);

        var il = RunIl(code);
        Assert.Equal(expected, NormalizeIlStdout(il.Stdout));
        Assert.Contains("清理失败: cleanup-P", il.Stderr);

        var vm = RunVm(code);
        Assert.Equal(expected, NormalizeVmStdout(vm.Stdout));
        Assert.Contains("清理失败: cleanup-P", vm.Stderr);
    }
}
