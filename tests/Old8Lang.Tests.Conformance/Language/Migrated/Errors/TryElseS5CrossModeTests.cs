using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Errors;

/// <summary>
/// S5 成功分支：解释、IL、VM 的正常/已处理/未处理路径、早退清理、else 自身抛错、
/// 确定赋值可见性与异步恢复。
/// </summary>
public class TryElseS5CrossModeTests
{
    private sealed record RunResult(string Output, Exception? Error);

    private static string Normalize(string text) => string.Join('\n', text
        .Replace("\r\n", "\n")
        .Replace('\r', '\n')
        .Split('\n')
        .Where(line => !line.StartsWith("[编译信息]", StringComparison.Ordinal)
                       && !line.StartsWith("[DEBUG]", StringComparison.Ordinal)))
        .Trim();

    private static RunResult Capture(Action action)
    {
        var original = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        Exception? error = null;
        try
        {
            action();
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            error = ex;
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return new RunResult(Normalize(writer.ToString()), error);
    }

    private static RunResult ToResult((string Output, Exception? Error) outcome)
    {
        if (outcome.Error is SyntaxError or SemanticError)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(outcome.Error).Throw();
        }

        return new RunResult(Normalize(outcome.Output), outcome.Error);
    }

    private static RunResult RunInterpreter(string code, string file = "try-else-s5.old8") =>
        ToResult(MigratedConformanceBridge.RunOutcome(ExecutionMode.Interpreter, code, file));

    private static RunResult RunIl(string code, string file = "try-else-s5.old8") =>
        ToResult(MigratedConformanceBridge.RunOutcome(ExecutionMode.Il, code, file));

    private static RunResult RunVm(string code, string file = "try-else-s5.old8") =>
        ToResult(MigratedConformanceBridge.RunOutcome(ExecutionMode.Vm, code, file));

    private static void AssertAllModes(string expected, string code)
    {
        var interpreter = RunInterpreter(code);
        var il = RunIl(code);
        var vm = RunVm(code);
        Assert.Null(interpreter.Error);
        Assert.Null(il.Error);
        Assert.Null(vm.Error);
        Assert.Equal(expected, interpreter.Output);
        Assert.Equal(expected, il.Output);
        Assert.Equal(expected, vm.Output);
    }

    [Fact]
    public void NormalHandledUnmatchedPaths_AllModes()
    {
        const string code = """
            try {
                PrintLine("try")
            } catch (ValueError e) {
                PrintLine("wrong")
            } else {
                PrintLine("else")
            } finally {
                PrintLine("finally")
            }

            try {
                throw ValueError("handled")
            } catch (ValueError e) {
                PrintLine("catch:" + e.Message)
            } else {
                PrintLine("wrong")
            } finally {
                PrintLine("finally2")
            }

            try {
                try {
                    throw ValueError("unmatched")
                } catch (KeyError e) {
                    PrintLine("wrong")
                } else {
                    PrintLine("wrong")
                } finally {
                    PrintLine("finally3")
                }
            } catch (ValueError e) {
                PrintLine("outer:" + e.Message)
            }
            """;

        AssertAllModes("try\nelse\nfinally\ncatch:handled\nfinally2\nfinally3\nouter:unmatched", code);
    }

    [Fact]
    public void BareRethrowSkipsElseAndCleansOnce_AllModes()
    {
        const string code = """
            try {
                try {
                    throw ValueError("rethrow-me")
                } catch (ValueError e) {
                    PrintLine("inner:" + e.Message)
                    throw
                } else {
                    PrintLine("wrong")
                } finally {
                    PrintLine("inner-fin")
                }
            } catch (ValueError e) {
                PrintLine("outer:" + e.Message)
            }
            """;

        AssertAllModes("inner:rethrow-me\ninner-fin\nouter:rethrow-me", code);
    }

    [Fact]
    public void ReturnBreakContinueSkipElseAndCleanOnce_AllModes()
    {
        const string code = """
            func f() -> int {
                try {
                    return 4
                } catch (ValueError e) {
                    PrintLine("wrong")
                } else {
                    PrintLine("wrong")
                } finally {
                    PrintLine("f-fin")
                }
            }
            PrintLine("r:" + f().ToStr())

            i <- 0
            while i < 3 {
                i <- i + 1
                try {
                    if i == 3 {
                        break
                    }
                    if i < 3 {
                        continue
                    }
                    PrintLine("never")
                } catch (ValueError e) {
                    PrintLine("wrong")
                } else {
                    PrintLine("wrong")
                } finally {
                    PrintLine("loop-fin:" + i.ToStr())
                }
            }
            PrintLine("done")
            """;

        AssertAllModes("f-fin\nr:4\nloop-fin:1\nloop-fin:2\nloop-fin:3\ndone", code);
    }

    [Fact]
    public void TailContinueBreakNestedFinallyAndReturn_CleanupOnce_AllModes()
    {
        const string code = """
            i <- 0
            while i < 3 {
                i <- i + 1
                try {
                    if i == 2 {
                        continue
                    }
                    PrintLine("body:" + i.ToStr())
                } finally {
                    PrintLine("fin:" + i.ToStr())
                }
            }
            PrintLine("done")

            j <- 0
            while j < 4 {
                j <- j + 1
                try {
                    try {
                        if j == 2 {
                            break
                        }
                        PrintLine("b:" + j.ToStr())
                    } finally {
                        PrintLine("inner-fin:" + j.ToStr())
                    }
                } finally {
                    PrintLine("outer-fin:" + j.ToStr())
                }
            }
            PrintLine("after-break:" + j.ToStr())

            func f() -> int {
                try {
                    try {
                        return 4
                    } finally {
                        PrintLine("ret-inner")
                    }
                } finally {
                    PrintLine("ret-outer")
                }
            }
            PrintLine("r:" + f().ToStr())
            """;

        AssertAllModes("""
            body:1
            fin:1
            fin:2
            body:3
            fin:3
            done
            b:1
            inner-fin:1
            outer-fin:1
            inner-fin:2
            outer-fin:2
            after-break:2
            ret-inner
            ret-outer
            r:4
            """, code);
    }

    [Fact]
    public void ElseErrorBypassesSiblingCatchAndCleansOnce_AllModes()
    {
        // 带 finally：else 的错误先清理再交给外层，同层 catch 不执行。
        const string withFinally = """
            try {
                try {
                    PrintLine("try")
                } catch (ValueError e) {
                    PrintLine("wrong")
                } else {
                    throw ValueError("from-else")
                } finally {
                    PrintLine("fin")
                }
            } catch (ValueError e) {
                PrintLine("outer:" + e.Message)
            }
            """;

        AssertAllModes("try\nfin\nouter:from-else", withFinally);

        // 不带 finally：else 的错误直接向外传播。
        const string withoutFinally = """
            try {
                try {
                    PrintLine("try")
                } catch (ValueError e) {
                    PrintLine("wrong")
                } else {
                    throw ValueError("no-fin")
                }
            } catch (ValueError e) {
                PrintLine("outer:" + e.Message)
            }
            """;

        AssertAllModes("try\nouter:no-fin", withoutFinally);
    }

    [Fact]
    public void DefinitelyAssignedBranchVariablesReadableInElse_AllModes()
    {
        const string code = """
            try {
                if true {
                    x <- 1
                } else {
                    x <- 2
                }
            } catch (ValueError e) {
                PrintLine("wrong")
            } else {
                PrintLine("x:" + x.ToStr())
            }

            func g() -> int {
                try {
                    PrintLine("g-try")
                } catch (ValueError e) {
                    return 2
                } else {
                    PrintLine("g-else")
                }
                return 1
            }
            PrintLine("g:" + g().ToStr())
            """;

        AssertAllModes("x:1\ng-try\ng-else\ng:1", code);
    }

    [Fact]
    public void UndefinedOnSomePathRejectedBeforeRun()
    {
        const string code = """
            try {
                if true {
                    x <- 1
                }
            } catch (ValueError e) {
                PrintLine("catch")
            } else {
                PrintLine(x)
            }
            """;

        var interpreter = Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code, "try-else-s5-da.old8"));
        Assert.Equal(8, interpreter.Position.Line);
        Assert.Contains("未确定赋值", interpreter.Message);

        Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code, "try-else-s5-da.old8"));
        Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code, "try-else-s5-da.old8"));
    }

    [Fact]
    public void NestedTryElseAndElseReturn_AllModes()
    {
        const string code = """
            try {
                try {
                    PrintLine("inner-try")
                } catch (ValueError e) {
                    PrintLine("wrong")
                } else {
                    PrintLine("inner-else")
                }
            } catch (ValueError e) {
                PrintLine("wrong")
            } else {
                PrintLine("outer-else")
            }

            func f() -> int {
                try {
                    PrintLine("f-try")
                } catch (ValueError e) {
                    PrintLine("wrong")
                } else {
                    PrintLine("f-else")
                    return 7
                } finally {
                    PrintLine("f-fin")
                }
                return 0
            }
            PrintLine("r:" + f().ToStr())
            """;

        AssertAllModes("inner-try\ninner-else\nouter-else\nf-try\nf-else\nf-fin\nr:7", code);
    }

    [Fact]
    public void NestedBlockAndNestedTryAssignmentsAreDefinite_AllModes()
    {
        const string code = """
            try {
                {
                    blockValue <- 1
                }
            } catch (ValueError e) {
                PrintLine("wrong-block")
            } else {
                PrintLine("block:" + blockValue.ToStr())
            }

            try {
                try {
                    nestedValue <- 2
                } catch (ValueError e) {
                    nestedValue <- 3
                } else {
                    nestedValue <- 4
                }
            } catch (ValueError e) {
                PrintLine("wrong-nested")
            } else {
                PrintLine("nested:" + nestedValue.ToStr())
            }
            """;

        AssertAllModes("block:1\nnested:4", code);
    }

    [Fact]
    public void TupleDestructuringTargetsAreNotReads_AllModes()
    {
        const string code = """
            try {
                (left, right) <- (1, 2)
            } catch (ValueError e) {
                PrintLine("wrong")
            } else {
                PrintLine("sum:" + (left + right).ToStr())
            }
            """;

        AssertAllModes("sum:3", code);
    }

    [Fact]
    public void UndefinedReadsInsideSkippedScopesAreRejected()
    {
        const string matchCode = """
            try {
                if true {
                    value <- 1
                }
            } catch (ValueError e) {
                PrintLine("wrong")
            } else {
                PrintLine(match 1 {
                    case _ -> value
                })
            }
            """;

        var matchError = Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, matchCode, "try-else-s5-match.old8"));
        Assert.Contains("未确定赋值", matchError.Message);

        const string deferCode = """
            func f() {
                try {
                    if true {
                        value <- 1
                    }
                } catch (ValueError e) {
                    PrintLine("wrong")
                } else {
                    defer {
                        PrintLine(value)
                    }
                }
            }
            """;

        var deferError = Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, deferCode, "try-else-s5-defer.old8"));
        Assert.Contains("未确定赋值", deferError.Message);

        const string usingCode = """
            try {
                if true {
                    value <- 1
                }
            } catch (ValueError e) {
                PrintLine("wrong")
            } else {
                using handle <- FileHandle("/tmp/unused.old8") {
                    PrintLine(value)
                }
            }
            """;

        var usingError = Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, usingCode, "try-else-s5-using.old8"));
        Assert.Contains("未确定赋值", usingError.Message);
    }

    [Fact]
    public void AsyncElseAfterAwaitRunsOnce_AllModes()
    {
        const string code = """
            async func f() -> int {
                try {
                    await Task.Delay(1)
                } catch (ValueError e) {
                    PrintLine("wrong")
                } else {
                    await Task.Delay(1)
                    PrintLine("else-async")
                } finally {
                    PrintLine("fin-async")
                }
                return 2
            }
            PrintLine("r:" + (await f()).ToStr())
            """;

        AssertAllModes("else-async\nfin-async\nr:2", code);
    }

    [Fact]
    public void AsyncElseErrorCleansThenPropagates_AllModes()
    {
        const string code = """
            async func f() -> int {
                try {
                    await Task.Delay(1)
                } catch (ValueError e) {
                    PrintLine("wrong")
                } else {
                    await Task.Delay(1)
                    throw ValueError("async-else")
                } finally {
                    PrintLine("fin")
                }
                return 3
            }
            async func g() -> int {
                try {
                    return await f()
                } catch (ValueError e) {
                    PrintLine("outer:" + e.Message)
                }
                return 0
            }
            PrintLine("r:" + (await g()).ToStr())
            """;

        AssertAllModes("fin\nouter:async-else\nr:0", code);
    }

    [Fact]
    public void NestedTryElseSeesOuterDefiniteAssignments_AllModes()
    {
        const string code = """
            try {
                outer <- 1
                try {
                    if true {
                        outer <- 2
                    }
                } catch (ValueError e) {
                    PrintLine("wrong-inner")
                } else {
                    PrintLine("inner:" + outer.ToStr())
                }
            } catch (ValueError e) {
                PrintLine("wrong-outer")
            } else {
                PrintLine("outer:" + outer.ToStr())
            }
            """;

        AssertAllModes("inner:2\nouter:2", code);
    }

    [Fact]
    public void NestedInnerElseAssignmentVisibleInOuterElse_AllModes()
    {
        const string code = """
            try {
                try {
                    x <- 4
                } catch (TypeError e) {
                    x <- 5
                    y <- x + 2
                } else {
                    y <- x + 1
                }
            } catch (e) {
                PrintLine("outer-catch")
            } else {
                PrintLine("inner:" + y.ToStr())
            }

            try {
                try {
                    throw TypeError("t")
                } catch (TypeError e) {
                    z <- 7
                } else {
                    z <- 8
                }
            } catch (e) {
                PrintLine("outer-catch2")
            } else {
                PrintLine("inner2:" + z.ToStr())
            }
            """;

        AssertAllModes("inner:5\ninner2:7", code);
    }

    [Fact]
    public void SwitchWithDefaultAssignmentVisibleInElse_AllModes()
    {
        const string code = """
            selector <- 2
            try {
                switch selector {
                    case 1 { sx <- 1 }
                    case 2 { sx <- 2 }
                    default { sx <- 3 }
                }
            } catch (e) {
                PrintLine("switch-catch")
            } else {
                PrintLine("switch:" + sx.ToStr())
            }
            """;

        AssertAllModes("switch:2", code);
    }

    [Fact]
    public void SwitchWithoutDefaultAndAsyncForLoopVariableAreRejectedBeforeRun()
    {
        const string switchCode = """
            try {
                switch 2 {
                    case 1 { sx <- 1 }
                    case 2 { sx <- 2 }
                }
            } catch (ValueError e) {
                PrintLine("wrong")
            } else {
                PrintLine(sx.ToStr())
            }
            """;

        var switchError = Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, switchCode, "try-else-s5-switch.old8"));
        Assert.Contains("未确定赋值", switchError.Message);
        Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, switchCode));
        Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, switchCode));

        const string asyncForCode = """
            try {
                async for item in [1, 2] {
                    PrintLine(item.ToStr())
                }
            } catch (ValueError e) {
                PrintLine("wrong")
            } else {
                PrintLine(item.ToStr())
            }
            """;

        var asyncForError = Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, asyncForCode, "try-else-s5-async-for-var.old8"));
        Assert.Contains("未确定赋值", asyncForError.Message);
        Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, asyncForCode));
        Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, asyncForCode));
    }

    [Fact]
    public void AsyncForLoopVariableReadInBodyAndElseRuns_AllModes()
    {
        const string code = """
            total <- 0
            try {
                async for item in [1, 2] {
                    total <- total + item
                }
            } catch (e) {
                PrintLine("wrong:" + e.Message)
            } else {
                PrintLine("async-else:" + total.ToStr())
            }
            """;

        AssertAllModes("async-else:3", code);
    }

    [Fact]
    public void CatchFilterUsesBoundNameAndVisibleElseVariables_AllModes()
    {
        const string code = """
            x <- 1
            try {
                PrintLine("outer-try")
            } catch (e) {
                PrintLine("outer-catch")
            } else {
                try {
                    throw ValueError("q")
                } catch (ValueError e) where e.Message != "" && x > 0 {
                    PrintLine("filter:" + e.Message + ":" + x.ToStr())
                }
            }
            """;

        AssertAllModes("outer-try\nfilter:q:1", code);
    }

    [Fact]
    public void UndefinedReadInCatchFilterRejectedBeforeRun()
    {
        const string code = """
            try {
                if true {
                    value <- 1
                }
            } catch (ValueError e) {
                PrintLine("catch")
            } else {
                try {
                    throw ValueError("q")
                } catch (ValueError e) where value == 1 {
                    PrintLine("filter-hit")
                }
            }
            """;

        var error = Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code, "try-else-s5-filter.old8"));
        Assert.Contains("未确定赋值", error.Message);
        Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code));
        Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code));
    }

    [Fact]
    public void LinqReadsInsideSkippedScopesAreRejected()
    {
        const string code = """
            try {
                if true {
                    value <- 1
                }
            } catch (ValueError e) {
                PrintLine("wrong")
            } else {
                result <- from item in [1, 2] where item > value select item
                PrintLine(result.Count().ToStr())
            }
            """;

        var error = Assert.Throws<SemanticError>(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Interpreter, code, "try-else-s5-linq.old8"));
        Assert.Contains("未确定赋值", error.Message);
    }
}