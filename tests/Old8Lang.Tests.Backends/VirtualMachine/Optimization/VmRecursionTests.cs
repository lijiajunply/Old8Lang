using System.Diagnostics;
using Old8Lang.Bytecode.VM;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;
using Old8Lang.Error;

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

        // Debug 帧较大，显式使用桌面主线程的栈预算，避免测试运行器的小栈提前限制正常递归；
        // Linux 运行时每帧栈占用略高，给深层生成器链留出余量。
        var stackSize = OperatingSystem.IsLinux() ? 12 * 1024 * 1024 : 8 * 1024 * 1024;
        Exception? failure = null;
        var worker = new Thread(() => failure = Record.Exception(VerifyPolicies), stackSize);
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
            // 字节码帧的原生栈占用远大于编译委托：Off/Adaptive 只验证 100 层，5000 层仅默认 Eager 路径可承受。
            var finiteDepth = policy.Mode == VmJitMode.Eager ? 5000 : 100;
            var finite = Run($$"""
                func depth(n:int):int {
                    if n == 0 { return 0 }
                    return depth(n - 1) + 1
                }
                PrintLine(depth({{finiteDepth}}))
                """);
            Assert.Equal("", finite.Error);
            Assert.Equal($"{finiteDepth}", finite.Output.Trim());

            foreach (var source in new[]
            {
                recursive + "\nf(0)",
                "class C { func recur() { return this.recur() + 1 } }\nC().recur()",
                "func f() { return g() + 1 }\nfunc g() { return f() + 1 }\nf()",
                "func f(n) { return [n].Map((x) -> f(x)) }\nf(1)",
                "func f(n) {\n    try { x <- n } catch e { }\n    return f(n + 1) + 1\n}\nf(0)",
                "func f(n) {\n    try { return f(n + 1) + 1 } finally { x <- 1 }\n}\nf(0)",
                "extension int {\n    func Recur() { return this.Recur() + 1 }\n}\n5.Recur()",
                "class C {\n    public x:int { get { return this.x } }\n}\nC().x",
                "func f(n) {\n    if n == 0 { yield 1; return }\n    for x in f(n - 1) { yield x }\n}\nfor v in f(100000) { PrintLine(v) }"
            })
                Assert.Contains("RECURSION_ERROR", Run(source).Error);

            var caught = Run(recursive + "\ntry { f(0) } catch e { PrintLine(e.Type) }\nPrintLine(42)");
            Assert.Equal("", caught.Error);
            Assert.Equal("RecursionError\n42", caught.Output.ReplaceLineEndings("\n").Trim());

            var finallyCleanup = Run("""
                count <- 0
                func f(n) {
                    try { return f(n + 1) + 1 } finally { count <- count + 1 }
                }
                try { f(0) } catch e { PrintLine(e.Type) }
                PrintLine((count > 100).ToStr())
                """);
            Assert.Equal("", finallyCleanup.Error);
            Assert.Equal("RecursionError\ntrue", finallyCleanup.Output.ReplaceLineEndings("\n").Trim());

            var deferCleanup = Run("""
                count <- 0
                func f(n) {
                    defer { count <- count + 1 }
                    return f(n + 1) + 1
                }
                try { f(0) } catch e { PrintLine(e.Type) }
                PrintLine((count > 100).ToStr())
                """);
            Assert.Equal("", deferCleanup.Error);
            Assert.Equal("RecursionError\ntrue", deferCleanup.Output.ReplaceLineEndings("\n").Trim());

            var generatorCaught = Run("""
                func f(n) {
                    if n == 0 { yield 1; return }
                    for x in f(n - 1) { yield x }
                }
                try {
                    for v in f(100000) { PrintLine(v) }
                } catch e { PrintLine(e.Type) }
                PrintLine(42)
                """);
            Assert.Equal("", generatorCaught.Error);
            Assert.Equal("RecursionError\n42", generatorCaught.Output.ReplaceLineEndings("\n").Trim());

            var cleanupThrows = Run("""
                count <- 0
                func f(n) {
                    try { return f(n + 1) + 1 } finally {
                        count <- count + 1
                        if count == 5 { throw ValueError("cleanup") }
                    }
                }
                try { f(0) } catch e { PrintLine(e.Type) }
                """);
            Assert.Equal("", cleanupThrows.Error);
            Assert.Equal("ValueError", cleanupThrows.Output.ReplaceLineEndings("\n").Trim());

            var hotOperator = Run("""
                count <- 0
                class C {
                    public func _add(o) { return this + o }
                }
                func h(c) {
                    try { x <- c + c } finally { count <- count + 1 }
                }
                try { h(C()) } catch e { PrintLine(e.Type) }
                PrintLine(count.ToStr())
                """);
            Assert.Equal("", hotOperator.Error);
            Assert.Equal("RecursionError\n1", hotOperator.Output.ReplaceLineEndings("\n").Trim());

            var typedCatch = Run("""
                func f(n) {
                    try { return f(n + 1) + 1 } catch e:ValueError { return 0 }
                }
                try { f(0) } catch e { PrintLine(e.Type) }
                """);
            Assert.Equal("", typedCatch.Error);
            Assert.Equal("RecursionError", typedCatch.Output.ReplaceLineEndings("\n").Trim());

            var generatorCleanupThrows = Run("""
                count <- 0
                func g(n) {
                    try {
                        yield n
                        if n > 0 { for x in g(n - 1) { yield x } }
                    } finally {
                        count <- count + 1
                        if count == 5 { throw ValueError("gen-cleanup") }
                    }
                }
                try { for v in g(10) { } } catch e { PrintLine(e.Type) }
                """);
            Assert.Equal("", generatorCleanupThrows.Error);
            Assert.Equal("ValueError", generatorCleanupThrows.Output.ReplaceLineEndings("\n").Trim());

            var generatorRecursionCleanupThrows = Run("""
                count <- 0
                func g(n) {
                    if n == 0 { yield 1; return }
                    try {
                        for x in g(n - 1) { yield x }
                    } finally {
                        count <- count + 1
                        if count == 5 { throw ValueError("gen-cleanup") }
                    }
                }
                try { for v in g(5000) { PrintLine(v) } } catch e { PrintLine(e.Type) }
                PrintLine((count > 0).ToStr())
                """);
            Assert.Equal("", generatorRecursionCleanupThrows.Error);
            Assert.Equal("ValueError\ntrue", generatorRecursionCleanupThrows.Output.ReplaceLineEndings("\n").Trim());

            var file = VmTieringHarness.Compile(recursive + "\ntry { f(0) } catch e { PrintLine(e.Type) }");
            var machine = VM.Create(file, policy);
            machine.Output = TextWriter.Null;
            machine.Execute();
            Assert.True(machine.RecursionLimitReached);
        }

        // 清理代码内部捕获普通异常/嵌套递归错误时隔离外层展开上下文；
        // 内层 finally 抛错后仍执行外层 finally；嵌套生成器按内到外释放。
        VmOutcome AdaptiveRun(string source) =>
            VmTieringHarness.Observe(VmTieringHarness.Compile(source), VmJitPolicy.Adaptive);

        var cleanupHelperThrows = AdaptiveRun("""
            count <- 0
            func helper(k) {
                try {
                    if k == 0 { x <- [1][5] } else { x <- 10 / 0 }
                } catch e { return e.Type }
                return "after"
            }
            func f(n) {
                try { return f(n + 1) + 1 } finally {
                    count <- count + 1
                    if count == 5 { PrintLine(helper(0)); PrintLine(helper(1)) }
                }
            }
            try { f(0) } catch e { PrintLine("outer:" + e.Type) }
            PrintLine((count > 100).ToStr())
            """);
        Assert.Equal("", cleanupHelperThrows.Error);
        Assert.Equal("IndexError\nZeroDivisionError\nouter:RecursionError\ntrue",
            cleanupHelperThrows.Output.ReplaceLineEndings("\n").Trim());

        var nestedRecursionInCleanup = AdaptiveRun("""
            count <- 0
            func boom(n) { return boom(n + 1) + 1 }
            func helper() {
                try { boom(0) } catch e { return "helper-caught:" + e.Type }
                return "after"
            }
            func f(n) {
                try { return f(n + 1) + 1 } finally {
                    count <- count + 1
                    if count == 3 { throw ValueError("cleanup") }
                    if count == 5 { PrintLine(helper()) }
                }
            }
            try { f(0) } catch e { PrintLine("outer:" + e.Type) }
            PrintLine((count > 100).ToStr())
            """);
        Assert.Equal("", nestedRecursionInCleanup.Error);
        Assert.Equal("helper-caught:RecursionError\nouter:ValueError\ntrue",
            nestedRecursionInCleanup.Output.ReplaceLineEndings("\n").Trim());

        var nestedFinallyCleanupThrows = AdaptiveRun("""
            entered <- 0
            disposed <- 0
            outer <- 0
            class R {
                func dispose() {
                    disposed <- disposed + 1
                    if disposed == 5 { throw ValueError("dispose") }
                }
            }
            func f(n) {
                entered <- entered + 1
                try {
                    using r <- R() { return f(n + 1) + 1 }
                } finally { outer <- outer + 1 }
            }
            try { f(0) } catch e { PrintLine("caught:" + e.Type) }
            PrintLine((entered == disposed and entered == outer and outer > 100).ToStr())
            """);
        Assert.Equal("", nestedFinallyCleanupThrows.Error);
        Assert.Equal("caught:ValueError\ntrue",
            nestedFinallyCleanupThrows.Output.ReplaceLineEndings("\n").Trim());

        var dispatchFinallyCallsHelper = AdaptiveRun("""
            count <- 0
            func helper(x) { return x + 1 }
            func f(n) {
                try {
                    try {
                        return f(n + 1) + 1
                    } finally {
                        count <- count + 1
                        if count == 1 {
                            PrintLine("before-helper")
                            PrintLine("helper=" + helper(1).ToStr())
                            PrintLine("after-helper")
                        } else {
                            helper(1)
                        }
                    }
                } catch e:ValueError {
                    return 0
                }
            }
            try { f(0) } catch e { PrintLine("outer:" + e.Type) }
            PrintLine((count > 100).ToStr())
            """);
        Assert.Equal("", dispatchFinallyCallsHelper.Error);
        Assert.Equal("before-helper\nhelper=2\nafter-helper\nouter:RecursionError\ntrue",
            dispatchFinallyCallsHelper.Output.ReplaceLineEndings("\n").Trim());

        var directThrowSkipsOuterFinalizerAgain = AdaptiveRun("""
            entered <- 0
            inner <- 0
            outer <- 0
            func f(n) {
                entered <- entered + 1
                try {
                    try {
                        return f(n + 1) + 1
                    } finally {
                        inner <- inner + 1
                        if inner == 5 { throw ValueError("inner") }
                    }
                } finally {
                    outer <- outer + 1
                }
            }
            try { f(0) } catch e { PrintLine("caught:" + e.Type) }
            PrintLine((entered == inner and inner == outer and outer > 100).ToStr())
            """);
        Assert.Equal("", directThrowSkipsOuterFinalizerAgain.Error);
        Assert.Equal("caught:ValueError\ntrue",
            directThrowSkipsOuterFinalizerAgain.Output.ReplaceLineEndings("\n").Trim());

        var dispatchCleanupCaughtThenRethrow = AdaptiveRun("""
            func rec(n) { return rec(n + 1) + 1 }
            func failer() { throw ValueError("cleanup") }
            func f(useRecursion) {
                try {
                    try {
                        if useRecursion { rec(0) } else { PrintLine("shallow") }
                    } finally {
                        failer()
                    }
                } catch e:ValueError {
                    PrintLine("caught-val:" + e.Message)
                    throw TypeError("second")
                } catch e:TypeError {
                    PrintLine("same-frame-type-caught:" + e.Message)
                    return 0
                }
            }
            try { PrintLine("result=" + f(false).ToStr()) }
            catch e { PrintLine("outer-shallow:" + e.Type + ":" + e.Message) }
            try { PrintLine("result=" + f(true).ToStr()) }
            catch e { PrintLine("outer-rec:" + e.Type + ":" + e.Message) }
            """);
        Assert.Equal("", dispatchCleanupCaughtThenRethrow.Error);
        Assert.Equal("shallow\ncaught-val:cleanup\nouter-shallow:TypeError:second\ncaught-val:cleanup\nouter-rec:TypeError:second",
            dispatchCleanupCaughtThenRethrow.Output.ReplaceLineEndings("\n").Trim());

        var nestedGeneratorOrder = AdaptiveRun("""
            func g(n) {
                try {
                    yield n
                    if n > 0 { for x in g(n - 1) { yield x } }
                } finally { PrintLine("finally " + n.ToStr()) }
            }
            for v in g(3) { if v == 1 { break } }
            PrintLine("done")
            """);
        Assert.Equal("", nestedGeneratorOrder.Error);
        Assert.Equal("finally 1\nfinally 2\nfinally 3\ndone",
            nestedGeneratorOrder.Output.ReplaceLineEndings("\n").Trim());

        var nestedGeneratorErrorPriority = AdaptiveRun("""
            func g(n) {
                try {
                    yield n
                    if n > 0 { for x in g(n - 1) { yield x } }
                } finally {
                    if n == 1 { throw TypeError("inner1") }
                    if n == 3 { throw ValueError("outer3") }
                }
            }
            try {
                for v in g(3) { if v == 1 { break } }
            } catch e {
                PrintLine("caught:" + e.Type + ":" + e.Message)
            }
            """);
        Assert.Equal("", nestedGeneratorErrorPriority.Error);
        Assert.Equal("caught:ValueError:outer3",
            nestedGeneratorErrorPriority.Output.ReplaceLineEndings("\n").Trim());

        var generatorCleanupRecursion = AdaptiveRun("""
            count <- 0
            outer <- 0
            func boom(n) { return boom(n + 1) + 1 }
            func g(n) {
                try {
                    yield n
                    if n > 0 { for x in g(n - 1) { yield x } }
                } finally {
                    count <- count + 1
                    if n == 2 { boom(0) }
                }
            }
            func h() {
                try { for v in g(2) { if v == 1 { break } } } finally { outer <- outer + 1 }
            }
            try { h() } catch e { PrintLine("caught:" + e.Type) }
            PrintLine("count=" + count.ToStr() + " outer=" + outer.ToStr())
            """);
        Assert.Equal("", generatorCleanupRecursion.Error);
        Assert.Equal("caught:RecursionError\ncount=2 outer=1",
            generatorCleanupRecursion.Output.ReplaceLineEndings("\n").Trim());

        // 深层挂起生成器链释放必须迭代处理，不能在栈底递归释放。
        var deepGenerator = VmTieringHarness.Observe(VmTieringHarness.Compile("""
            count <- 0
            func g(n) {
                try {
                    yield n
                    if n > 0 { for x in g(n - 1) { yield x } }
                } finally {
                    count <- count + 1
                }
            }
            try { for v in g(3500) { if v == 1 { break } } } catch e { PrintLine(e.Type) }
            PrintLine(count.ToStr())
            """), VmJitPolicy.Adaptive);
        Assert.Equal("", deepGenerator.Error);
        Assert.Equal("3500", deepGenerator.Output.ReplaceLineEndings("\n").Trim());

        // 递归错误穿透没有异常表的帧时，也必须合并该帧已消耗的回跳额度。
        var bounceFile = VmTieringHarness.Compile("""
            func bounce(n:int):int {
                i:int <- 0
                while i < 2 { i <- i + 1 }
                return bounce(n + 1) + 1
            }
            result <- 0
            """);
        var bounceMachine = VmTieringHarness.Start(bounceFile, VmTieringHarness.Adaptive(1_000_000, 1_000_000));
        var bounceError = Record.Exception(() => bounceMachine.Call(bounceFile, "bounce", 0));
        Assert.IsType<RecursionError>(bounceError);
        var bounceState = bounceMachine.GetJitSnapshot().Find("bounce");
        Assert.NotNull(bounceState);
        Assert.True(bounceState!.BackEdges > 0);
    }
}
