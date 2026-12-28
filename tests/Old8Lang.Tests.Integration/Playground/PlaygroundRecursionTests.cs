using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Playground;

/// <summary>递归保护在 Playground 执行入口下的清理与错误码回归。</summary>
public class PlaygroundRecursionTests
{
    [Fact]
    public void TypedCatchMismatch_KeepsRecursionErrorCode()
    {
        var (result, _) = PlaygroundHarness.Run("""
            func f(n) {
                try {
                    return f(n + 1) + 1
                } catch e:ValueError {
                    return 0
                }
            }
            f(0)
            """);

        Assert.Equal(PlaygroundStatus.Failed, result.Status);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal("RECURSION_ERROR", diagnostic.Code);
        Assert.True(result.RecursionLimitReached);
    }

    [Fact]
    public void CleanupException_ReplacesRecursionErrorWithoutDuplicatingCleanup()
    {
        var (result, output) = PlaygroundHarness.Run("""
            count <- 0
            func f(n) {
                try {
                    return f(n + 1) + 1
                } finally {
                    count <- count + 1
                    if count == 5 {
                        throw ValueError("cleanup")
                    }
                }
            }
            try { PrintLine(f(0)) } catch e { PrintLine("outer:" + e.Type) }
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("outer:ValueError\n", output.ReplaceLineEndings("\n"));
        Assert.True(result.RecursionLimitReached);
    }

    [Fact]
    public void UncaughtCleanupException_IsReportedAsValueError()
    {
        var (result, _) = PlaygroundHarness.Run("""
            count <- 0
            func f(n) {
                try {
                    return f(n + 1) + 1
                } finally {
                    count <- count + 1
                    if count == 5 {
                        throw ValueError("cleanup")
                    }
                }
            }
            f(0)
            """);

        Assert.Equal(PlaygroundStatus.Failed, result.Status);
        Assert.Equal("VALUE_ERROR", Assert.Single(result.Diagnostics).Code);
        Assert.True(result.RecursionLimitReached);
    }

    [Fact]
    public void SwallowedRecursionError_DoesNotLeakIntoLaterCleanup()
    {
        var (result, output) = PlaygroundHarness.Run("""
            func boom(n) { return boom(n + 1) + 1 }
            func leak() {
                defer { boom(0) }
                return 1
            }
            leak()
            disposed <- 0
            class R {
                func dispose() { disposed <- disposed + 1 }
            }
            func g() {
                using r <- R() {
                    throw ValueError("x")
                }
            }
            try { g() } catch e { }
            PrintLine("disposed=" + disposed.ToStr())
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("disposed=1\n", output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void CleanupReentry_IsolatesNestedRecursionAndNormalErrors()
    {
        var (result, output) = PlaygroundHarness.Run("""
            count <- 0
            func boom(n) { return boom(n + 1) + 1 }
            func helper() {
                try { x <- [1][5] } catch e { PrintLine("index:" + e.Type) }
                try { boom(0) } catch e { return "nested:" + e.Type }
                return "after"
            }
            func f(n) {
                try { return f(n + 1) + 1 } finally {
                    count <- count + 1
                    if count == 5 { PrintLine(helper()) }
                }
            }
            try { f(0) } catch e { PrintLine("outer:" + e.Type) }
            PrintLine((count > 100).ToStr())
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("index:IndexError\nnested:RecursionError\nouter:RecursionError\ntrue\n",
            output.ReplaceLineEndings("\n"));
        Assert.True(result.RecursionLimitReached);
    }

    [Fact]
    public void ExceptionDispatchFinally_CanCallHelperSafely()
    {
        var (result, output) = PlaygroundHarness.Run("""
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

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("before-helper\nhelper=2\nafter-helper\nouter:RecursionError\ntrue\n",
            output.ReplaceLineEndings("\n"));
        Assert.True(result.RecursionLimitReached);
    }

    [Fact]
    public void DirectThrowInInnerFinally_RunsOuterFinallyOnce()
    {
        var (result, output) = PlaygroundHarness.Run("""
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

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("caught:ValueError\ntrue\n", output.ReplaceLineEndings("\n"));
        Assert.True(result.RecursionLimitReached);
    }

    [Fact]
    public void CleanupExceptionCaughtThenRethrow_DoesNotReenterSiblingCatch()
    {
        var (result, output) = PlaygroundHarness.Run("""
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

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("shallow\ncaught-val:cleanup\nouter-shallow:TypeError:second\ncaught-val:cleanup\nouter-rec:TypeError:second\n",
            output.ReplaceLineEndings("\n"));
        Assert.True(result.RecursionLimitReached);
    }

    [Fact]
    public void NestedGeneratorDisposal_RunsInnerFinallyFirst()
    {
        var (result, output) = PlaygroundHarness.Run("""
            func g(n) {
                try {
                    yield n
                    if n > 0 { for x in g(n - 1) { yield x } }
                } finally { PrintLine("finally " + n.ToStr()) }
            }
            for v in g(3) { if v == 1 { break } }
            PrintLine("done")
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("finally 1\nfinally 2\nfinally 3\ndone\n", output.ReplaceLineEndings("\n"));
    }

    [Fact]
    public void HotOperatorRecursion_RunsEnclosingFinallyAndUsing()
    {
        var (result, output) = PlaygroundHarness.Run("""
            count <- 0
            disposed <- 0
            class C {
                public func _add(o) { return this + o }
            }
            class R {
                func dispose() { disposed <- disposed + 1 }
            }
            func h(c) {
                try {
                    using r <- R() {
                        x <- c + c
                    }
                } finally {
                    count <- count + 1
                }
            }
            try { h(C()) } catch e { PrintLine("caught:" + e.Type) }
            PrintLine(count.ToStr() + "/" + disposed.ToStr())
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("caught:RecursionError\n1/1\n", output.ReplaceLineEndings("\n"));
        Assert.True(result.RecursionLimitReached);
    }
}
