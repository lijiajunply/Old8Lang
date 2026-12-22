using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Async;

/// <summary>
/// IL 模式异步状态机的 await 位置覆盖：
/// - <c>catch</c> / <c>finally</c> 块内通过处理器体搬移支持 <c>await</c>；
/// - 仍不支持的位置（<c>defer</c>、求值栈非空的表达式内部）必须给出明确编译错误，而不是无效 IL。
/// </summary>
public class AsyncUnsupportedAwaitTests
{
    [Fact]
    public void AwaitInsideCatch_ExecutesAndResumesCorrectly()
    {
        var code = @"
            log <- """"

            async func catchAwaitWork() -> string {
                try {
                    await Task.Delay(10)
                    throw ""boom""
                } catch (e) {
                    await Task.Delay(15)
                    log <- ""caught:"" + e.ToStr()
                    return ""recovered""
                }
            }

            result <- await catchAwaitWork()
            Assert.Equal(""recovered"", result)
            Assert.Equal(""caught:boom"", log)
        ";

        Assert.Null(CompileAndRun(code));
    }

    [Fact]
    public void AwaitInsideFinally_ExecutesAndResumesCorrectly()
    {
        var code = @"
            cleaned <- false

            async func finallyAwaitWork() -> string {
                try {
                    await Task.Delay(10)
                    return ""ok""
                } finally {
                    await Task.Delay(15)
                    cleaned <- true
                }
            }

            result <- await finallyAwaitWork()
            Assert.Equal(""ok"", result)
            Assert.True(cleaned)
        ";

        Assert.Null(CompileAndRun(code));
    }

    [Fact]
    public void AwaitInsideCatchAndFinally_CombinedControlFlow()
    {
        var code = @"
            steps <- {}

            async func combinedCatchFinallyWork() -> string {
                try {
                    steps.Add(""try"")
                    await Task.Delay(10)
                    throw ""err""
                } catch (e) {
                    steps.Add(""catch_before"")
                    await Task.Delay(10)
                    steps.Add(""catch_after:"" + e.ToStr())
                    return ""from_catch""
                } finally {
                    steps.Add(""finally_before"")
                    await Task.Delay(10)
                    steps.Add(""finally_after"")
                }
            }

            result <- await combinedCatchFinallyWork()
            Assert.Equal(""from_catch"", result)
            Assert.Equal({""try"", ""catch_before"", ""catch_after:err"", ""finally_before"", ""finally_after""}, steps)
        ";

        Assert.Null(CompileAndRun(code));
    }

    [Fact]
    public void AwaitInsideFinally_PreservesRethrownException()
    {
        var code = @"
            finallyRan <- false
            caught <- """"

            async func inner() -> void {
                try {
                    await Task.Delay(10)
                    throw ""unhandled""
                } finally {
                    await Task.Delay(10)
                    finallyRan <- true
                }
            }

            async func outer() -> void {
                try {
                    await inner()
                } catch (e) {
                    caught <- e.ToStr()
                }
            }

            await outer()
            Assert.True(finallyRan)
            Assert.Equal(""unhandled"", caught)
        ";

        Assert.Null(CompileAndRun(code));
    }

    [Fact]
    public void AwaitInsideFinally_NestedReturnPreservesValueAndOrder()
    {
        var code = @"
            order <- {}

            async func nestedFinallyReturnWork() -> string {
                try {
                    try {
                        await Task.Delay(10)
                        return ""nested_val""
                    } finally {
                        await Task.Delay(10)
                        order.Add(""inner"")
                    }
                } finally {
                    await Task.Delay(10)
                    order.Add(""outer"")
                }
            }

            result <- await nestedFinallyReturnWork()
            Assert.Equal(""nested_val"", result)
            Assert.Equal({""inner"", ""outer""}, order)
        ";

        Assert.Null(CompileAndRun(code));
    }

    [Fact]
    public void AwaitInsideFinally_BreakInLoopStillRunsFinally()
    {
        var code = @"
            count <- 0
            finallyCount <- 0

            async func breakFinallyLoopWork() -> void {
                i <- 0
                while i < 5 {
                    try {
                        count <- count + 1
                        if i == 2 {
                            break
                        }
                    } finally {
                        await Task.Delay(5)
                        finallyCount <- finallyCount + 1
                    }
                    i <- i + 1
                }
            }

            await breakFinallyLoopWork()
            Assert.Equal(3, count)
            Assert.Equal(3, finallyCount)
        ";

        Assert.Null(CompileAndRun(code));
    }

    [Fact]
    public void AwaitInsideDefer_ReportsClearError()
    {
        // defer 无挂起点：三模式统一在解析期拒绝，错误消息点名 defer。
        var code = @"
            async func work() {
                defer { await Task.FromResult(1) }
                PrintLine(""body"")
            }

            work()
        ";

        var message = CompileExpectingError(code);
        Assert.Contains("defer", message);
    }

    [Fact]
    public void AwaitInsideExpression_LiftsTemporariesAndExecutesCorrectly()
    {
        // 表达式内部 await 现通过 AST 临时变量提升支持，挂起前求值栈为空。
        var code = @"
            async func getNum(n:int) -> int {
                await Task.Delay(5)
                return n
            }

            async func work() -> int {
                PrintLine(await Task.FromResult(1))
                sum <- 10 + (await getNum(5)) + (await getNum(7))
                items <- {await getNum(1), await getNum(2)}
                return sum + items[0] + items[1]
            }

            res <- await work()
            Assert.Equal(25, res)
        ";

        Assert.Null(CompileAndRun(code));
    }

    private static Exception? CompileAndRun(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        var compiledAction = Old8Lang.Compiler.Compiler.Compile(
            ast, "test", interpreter, new Old8Lang.Compiler.CompilationOptions(VerifyIl: false));
        return Record.Exception(() => compiledAction());
    }

    private static string CompileExpectingError(string code)
    {
        // defer 内 await 由解析期拒绝；若进入编译期，也必须是明确的编译错误。
        var interpreter = new LangInterpreter();
        Old8Lang.AST.Statement.BlockStatement? ast = null;
        var buildError = Record.Exception(() => ast = interpreter.Build(code));
        if (buildError is not null)
        {
            return Assert.IsType<Old8Lang.Error.SyntaxError>(buildError).Message;
        }

        Assert.NotNull(ast);
        var error = Assert.Throws<Old8Lang.Error.CompilerException>(() =>
            Old8Lang.Compiler.Compiler.Compile(
                ast!, "test", interpreter, new Old8Lang.Compiler.CompilationOptions(VerifyIl: false)));
        return error.Message;
    }
}
