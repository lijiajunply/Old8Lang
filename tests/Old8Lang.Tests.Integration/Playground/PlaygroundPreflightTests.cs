using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Playground;

/// <summary>浏览器中不可用的能力必须在执行前拦截，且指出位置。</summary>
public class PlaygroundPreflightTests
{
    private const string Async = "浏览器中暂不支持异步序列";
    private const string AsyncMethod = "浏览器中暂不支持该异步任务 API";
    private const string AsyncGenerator = "浏览器中暂不支持异步生成器";
    private const string Blocking = "浏览器中不支持阻塞等待";
    private const string Thread = "浏览器中不支持线程";
    private const string Native = "浏览器中不支持 extern 与 native";

    private const string AsyncFunction = """
        PrintLine("SHOULD_NOT_PRINT")
        async func f() {
            return 1
        }

        """;

    [Theory]
    [InlineData("x <- await f()")]
    [InlineData("x <- f()")]
    [InlineData("h <- f")]
    [InlineData("g <- async () -> 1")]
    [InlineData("x <- Task.FromResult(1)")]
    [InlineData("try {\n    x <- await f()\n} catch e {\n    PrintLine(\"swallowed\")\n}")]
    public void AsyncUsage_IsAllowedAndExecutes(string usage)
    {
        var (result, _) = PlaygroundHarness.Run(AsyncFunction + usage + "\nPrintLine(\"OK\")");
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.DoesNotContain(result.Diagnostics, diagnostic => diagnostic.Severity == PlaygroundSeverity.Error);
    }

    [Theory]
    [InlineData("q <- Task.Run", 5, Thread)]
    [InlineData("q <- Task.StartNew", 5, Thread)]
    [InlineData("t <- Task.Delay(1)\nt.Wait()", 6, Blocking)]
    [InlineData("t <- Task.Delay(100)\nx <- t.Result", 6, Blocking)]
    [InlineData("Task.WaitAll([Task.FromResult(1)])", 5, Blocking)]
    [InlineData("t <- Task.Delay(1)\nt.Await()", 6, Blocking)]
    [InlineData("t <- Task.Delay(1)\nt.GetAwaiter()", 6, Blocking)]
    public void BlockedTaskUsage_IsRejectedBeforeExecution(string usage, int line, string message)
    {
        Assert.Contains($"{line}: {message}", PlaygroundHarness.Rejected(AsyncFunction + usage));
    }

    [Theory]
    [InlineData("s <- [1, 2].AsAsync()", 2)]
    [InlineData("items <- [1, 2]\ns <- items.AsAsync()", 3)]
    [InlineData("items <- [1, 2]\nr <- items.ToListAsync()", 3)]
    [InlineData("items <- [1, 2]\nr <- items.ForEachAsync((x) -> x)", 3)]
    [InlineData("items <- [1, 2]\nr <- items.ParallelMap((x) -> x, 1, 1, true)", 3)]
    [InlineData("items <- [1, 2]\nr <- items.ParallelMap(callback: (x) -> x, concurrency: 1, capacity: 1, ordered: true)", 3)]
    [InlineData("items <- [1, 2]\nr <- items.Buffer(1)", 3)]
    [InlineData("items <- [1, 2]\nr <- items.WithCancellation(1)", 3)]
    [InlineData("t <- 1\nr <- t.Then((x) -> x)", 3)]
    [InlineData("t <- 1\nr <- t.ContinueWith((x) -> x)", 3)]
    [InlineData("t <- 1\nr <- t.WithTimeout(10)", 3)]
    [InlineData("func outer(items) {\n    return items.AsAsync()\n}", 3)]
    [InlineData("g <- (items) -> items.AsAsync()", 2)]
    [InlineData("class A {\n    func m(items) {\n        return items.AsAsync()\n    }\n}", 4)]
    [InlineData("try {\n    r <- [1, 2].AsAsync().ToListAsync()\n} catch e {\n    PrintLine(\"swallowed\")\n}", 3)]
    [InlineData("s <- [1, 2].AsAsync(...[])", 2)]
    [InlineData("async for x in [1, 2].AsAsync(...[]) {\n    PrintLine(x)\n}", 2)]
    [InlineData("items <- [1, 2]\nr <- items.Buffer(...[1])", 3)]
    [InlineData("t <- 1\ncallbacks <- [(x) -> x]\nr <- t.Then(...callbacks)", 4)]
    public void AsyncInstanceMethod_IsRejectedBeforeExecution(string usage, int line)
    {
        var errors = PlaygroundHarness.Rejected("PrintLine(\"SHOULD_NOT_PRINT\")\n" + usage);
        Assert.Contains(errors, error => error == $"{line}: {Async}" || error == $"{line}: {AsyncMethod}");
    }

    // async for 与普通 for-in 编译结果相同，不含任何 async 指令，只能靠来源识别。
    [Theory]
    [InlineData("async for x in Buffer([1, 2], 1) {\n    PrintLine(x)\n}")]
    [InlineData("async for x in WithCancellation([1, 2], 1) {\n    PrintLine(x)\n}")]
    [InlineData("s <- ParallelMap([1, 2], (x) -> x, 1, 1, true)")]
    [InlineData("s <- Buffer(...[[1, 2], 1])")]
    [InlineData("s <- Buffer(source: [1, 2], capacity: 1)")]
    [InlineData("make <- Buffer")]
    [InlineData("s <- buffer([1, 2], 1)")]
    [InlineData("s <- toListAsync([1, 2])")]
    [InlineData("s <- foreachasync([1, 2], (x) -> x)")]
    [InlineData("s <- parallelmap([1, 2], (x) -> x, 1, 1, true)")]
    [InlineData("s <- withcancellation([1, 2], 1)")]
    [InlineData("s <- bUfFeR(...[[1, 2], 1])")]
    [InlineData("s <- bUfFeR(source: [1, 2], capacity: 1)")]
    [InlineData("s <- tolIstAsync(...[[1, 2]])")]
    [InlineData("make <- buffer")]
    public void AsyncSequenceGlobal_IsRejectedBeforeExecution(string usage)
    {
        Assert.Contains($"2: {Async}", PlaygroundHarness.Rejected("PrintLine(\"SHOULD_NOT_PRINT\")\n" + usage));
    }

    [Theory]
    [InlineData("t <- SPAWN(() -> 1)", "2: " + Thread)]
    [InlineData("Sleep(1)", "2: " + Thread)]
    [InlineData("sLeEp(1)", "2: " + Thread)]
    [InlineData("Thread.Sleep(1)", "2: " + Thread)]
    [InlineData("t <- Thread.CurrentThread", "2: " + Thread)]
    [InlineData("n <- GetCurrentThreadId()", "2: " + Thread)]
    [InlineData("try {\n    s <- buffer([1, 2], 1)\n} catch e {\n    PrintLine(\"swallowed\")\n}", "3: " + Async)]
    [InlineData("m <- Mutex()", "2: " + Blocking)]
    [InlineData("ChannelReceive(1)", "2: " + Blocking)]
    public void RestrictedGlobal_CaseVariantsAndThreadApis_AreRejectedBeforeExecution(string usage, string expected)
    {
        Assert.Equal([expected], PlaygroundHarness.Rejected("PrintLine(\"SHOULD_NOT_PRINT\")\n" + usage));
    }

    [Fact]
    public void UserFunctionWithLowerCaseRestrictedName_IsAllowed()
    {
        var (result, output) = PlaygroundHarness.Run("""
            func buffer(x) {
                return x + 1
            }
            PrintLine(buffer(1))
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("2\n", output);
    }

    [Fact]
    public void AsyncSequenceGlobal_IsRejected_EvenIfUserMethodHasSameName()
    {
        var errors = PlaygroundHarness.Rejected("""
            class Flow {
                func Buffer(x) {
                    return x
                }
            }
            s <- Buffer([1, 2], 1)
            """);

        Assert.Equal([$"6: {Async}"], errors);
    }

    [Theory]
    [InlineData("func Buffer(x) {\n    return x + 1\n}\nPrintLine(Buffer(1))\nPrintLine(Buffer(...[2]))", "2\n3\n")]
    [InlineData("class Buffer {\n    func Size() {\n        return 3\n    }\n}\nPrintLine(Buffer().Size())", "3\n")]
    [InlineData("Buffer <- [1, 2]\nPrintLine(Buffer.Count())", "2\n")]
    [InlineData("func make(Buffer) {\n    return () -> Buffer + 1\n}\ng <- make(1)\nPrintLine(g())", "2\n")]
    [InlineData("func apply(Buffer) {\n    return Buffer(...[1])\n}\nPrintLine(apply((x) -> x + 1))", "2\n")]
    public void UserDeclaration_NamedLikeAsyncGlobal_IsAllowed(string source, string expected)
    {
        var (result, output) = PlaygroundHarness.Run(source);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal(expected, output);
    }

    [Theory]
    [InlineData("AsAsync")]
    [InlineData("Buffer")]
    [InlineData("ForEachAsync")]
    [InlineData("Then")]
    [InlineData("load")]
    public void UserMethod_CalledWithSpread_IsAllowed(string name)
    {
        var (result, output) = PlaygroundHarness.Run($$"""
            async func load(x) {
                return x
            }
            class Flow {
                func {{name}}(x) {
                    return x + 1
                }
            }
            PrintLine(Flow().{{name}}(...[1]))
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("2\n", output);
    }

    [Fact]
    public void UserAsAsync_WithSequenceArgument_IsAllowed()
    {
        var (result, output) = PlaygroundHarness.Run("""
            class Flow {
                func AsAsync(items) {
                    return items.Count()
                }
            }
            PrintLine(Flow().AsAsync([1, 2]))
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("2\n", output);
    }

    [Theory]
    [InlineData("AsAsync")]
    [InlineData("ParallelMap")]
    [InlineData("Buffer")]
    [InlineData("ToListAsync")]
    [InlineData("ForEachAsync")]
    [InlineData("Then")]
    [InlineData("ContinueWith")]
    [InlineData("WithTimeout")]
    public void UserMethod_NamedLikeAsyncMethod_IsAllowed(string name)
    {
        var (result, output) = PlaygroundHarness.Run($$"""
            class Flow {
                func {{name}}(x) {
                    return x + 1
                }
            }
            flow <- Flow()
            PrintLine(flow.{{name}}(1))
            PrintLine(Flow().{{name}}(2))
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("2\n3\n", output);
    }

    [Fact]
    public void ExtensionMethod_NamedLikeAsyncMethod_IsAllowed()
    {
        var (result, output) = PlaygroundHarness.Run("""
            extension string {
                func Then(suffix) {
                    return this + suffix
                }
            }
            PrintLine("a".Then("b"))
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("ab\n", output);
    }

    [Theory]
    [InlineData("s <- [1, 2].AsAsync()", 6)]
    [InlineData("items <- [1, 2]\ns <- items.AsAsync()", 7)]
    public void BuiltInAsAsync_IsRejected_EvenIfUserClassDeclaresSameName(string usage, int line)
    {
        const string userClass = """
            class Flow {
                func AsAsync() {
                    return 1
                }
            }

            """;

        Assert.Equal([$"{line}: {Async}"], PlaygroundHarness.Rejected(userClass + usage));
    }

    [Fact]
    public void AsyncGenerator_IsRejected()
    {
        var errors = PlaygroundHarness.Rejected("""
            async func gen() {
                yield 1
            }
            s <- gen()
            """);

        Assert.Contains(errors, error => error.EndsWith(AsyncGenerator, StringComparison.Ordinal));
    }

    [Fact]
    public void AsyncFunction_DeclaredButNeverUsed_IsAllowed()
    {
        var (result, output) = PlaygroundHarness.Run("""
            async func f() {
                return 1
            }
            PrintLine("ok")
            """);

        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("ok\n", output);
    }

    [Fact]
    public void Spawn_IsRejected_ButUserFunctionWithSameNameIsAllowed()
    {
        Assert.Equal([$"1: {Thread}"], PlaygroundHarness.Rejected("t <- Spawn(() -> 1)"));

        var (result, output) = PlaygroundHarness.Run("""
            func Spawn(x) {
                return x + 1
            }
            PrintLine(Spawn(1))
            """);
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal("2\n", output);
    }

    [Theory]
    [InlineData("try {\n    t <- Spawn(() -> 1)\n} catch e {\n    PrintLine(\"swallowed\")\n}\nSpawn <- 5", 3, Thread)]
    [InlineData("try {\n    s <- Buffer([1, 2], 1)\n} catch e {\n    PrintLine(\"swallowed\")\n}\nBuffer <- 5", 3, Async)]
    public void PostAssignment_InsideTryCatch_DoesNotShadowConcurrentGlobal(string usage, int line, string message)
    {
        Assert.Equal([$"{line}: {message}"], PlaygroundHarness.Rejected("PrintLine(\"SHOULD_NOT_PRINT\")\n" + usage));
    }

    [Fact]
    public void UnreachableAndOtherFunctionAssignments_DoNotShadowConcurrentGlobal()
    {
        const string source = """
            PrintLine("SHOULD_NOT_PRINT")
            func unused() {
                if false {
                    Spawn <- () -> 1
                }
            }
            try {
                t <- Spawn(() -> 1)
            } catch e {
                PrintLine("swallowed")
            }
            Spawn <- 5
            """;

        Assert.Equal([$"8: {Thread}"], PlaygroundHarness.Rejected(source));
    }

    [Theory]
    [InlineData("Spawn <- (x) -> x + 1\nPrintLine(Spawn(1))", "2\n")]
    [InlineData("Buffer <- (x) -> x * 2\nPrintLine(Buffer(3))", "6\n")]
    [InlineData("CaptureAsync <- (x) -> x + 2\nPrintLine(CaptureAsync(3))", "5\n")]
    [InlineData("TaskCompletionSource <- (x) -> x + 3\nPrintLine(TaskCompletionSource(4))", "7\n")]
    public void EarlierGlobalAssignment_ShadowsConcurrentGlobal(string source, string expected)
    {
        var (result, output) = PlaygroundHarness.Run(source);

        Assert.Empty(result.Diagnostics);
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal(expected, output);
    }

    // FIX-09：同名成员不得放行内置或未知接收者的异步方法调用，必须在执行前拒绝且不产生输出。
    [Theory]
    [InlineData("class Flow {\n    func AsAsync() {\n        return 1\n    }\n}\nfunc run(items) {\n    return items.AsAsync()\n}\ns <- run([1, 2])", 8)]
    [InlineData("class Holder {\n    func init() {\n        this.AsAsync <- 1\n    }\n}\nfunc run(items) {\n    return items.AsAsync()\n}\nh <- Holder()\ns <- run([1, 2])", 8)]
    [InlineData("class Flow {\n    func AsAsync(x) {\n        return x\n    }\n}\ns <- [1, 2].AsAsync(...[])", 7)]
    public void Fix09_UserSameNameMember_IsRejectedBeforeExecution(string source, int line)
    {
        AssertRejectedUnsupportedBeforePrint(source, line);
    }

    [Theory]
    [InlineData("extension string {\n    func AsAsync(x) {\n        return x\n    }\n}\ns <- [1, 2].AsAsync(...[1])", 7)]
    [InlineData("class Flow {\n    func Then(x) {\n        return x\n    }\n}\nt <- 1\nr <- t.Then((x) -> x)", 8)]
    [InlineData("class Flow {\n    func Buffer(x) {\n        return x\n    }\n}\nfunc run() {\n    item <- [1, 2]\n    return item.Buffer(1)\n}\ns <- run()", 9)]
    [InlineData("class Flow {\n    func ParallelMap(callback, concurrency, capacity, ordered) {\n        return callback\n    }\n}\nfunc run(items) {\n    return items.ParallelMap(callback: (x) -> x, concurrency: 1, capacity: 1, ordered: true)\n}\ns <- run([1, 2])", 8)]
    [InlineData("class Flow {\n    func Buffer(x) {\n        return x\n    }\n}\ns <- [1, 2].Buffer(...[1])", 7)]
    public void Fix09_SameNameMemberWithBuiltInOrUnknownReceiver_IsRejectedBeforeExecution(string source, int line)
    {
        AssertRejectedUnsupportedBeforePrint(source, line);
    }

    // 回归：闭包可通过共享单元改写捕获的形参，入口注解不能覆盖后续真实值。
    [Fact]
    public void Fix09_CapturedParameterRewrittenByClosure_CannotBypassAsAsync()
    {
        AssertRejectedUnsupportedBeforePrint("""
            extension object {
                func AsAsync() {
                    return this
                }
            }
            func outer(s: string) {
                mutate <- () -> {
                    del s
                    s <- [1, 2]
                }
                mutate()
                return s.AsAsync()
            }
            r <- outer("x")
            """, 13);
    }

    // 回归：基类注解形参可能是子类，子类运算符重载会改写全局，不能保留旧的接收者事实。
    [Fact]
    public void Fix09_AnnotatedBaseParameterSubclassMutation_CannotBypassAsAsync()
    {
        AssertRejectedUnsupportedBeforePrint("""
            extension object {
                func AsAsync() {
                    return this
                }
            }
            class Flow {
            }
            class Sub : Flow {
                func _add(other) {
                    g <- [1, 2]
                    return this
                }
            }
            g <- null
            func run(flow: Flow) {
                g <- Flow()
                v <- flow + 1
                return g.AsAsync()
            }
            run(Sub())
            """, 19);
    }

    // 回归：this 的动态类型可能是基类，子类独有的同步方法不能压掉基类缺少成员时的拒绝证明。
    [Fact]
    public void Fix09_SubclassOnlySyncMethod_DoesNotSuppressAsyncMethodRejection()
    {
        AssertRejectedUnsupportedBeforePrint("""
            class Base {
                func go() {
                    return this.Then(1)
                }
            }
            class Sub : Base {
                func Then(x) {
                    return x
                }
            }
            PrintLine(Base().go())
            """, 4);
    }

    private static void AssertRejectedUnsupportedBeforePrint(string source, int line)
    {
        var (result, output) = PlaygroundHarness.Run("PrintLine(\"SHOULD_NOT_PRINT\")\n" + source);

        Assert.Equal(PlaygroundStatus.Rejected, result.Status);
        Assert.Equal(string.Empty, output);
        var diagnostic = Assert.Single(result.Diagnostics);
        Assert.Equal(PlaygroundErrorCodes.Unsupported, diagnostic.Code);
        Assert.Equal(line, diagnostic.Line);
        Assert.Contains(diagnostic.Message, new[] { Async, AsyncMethod, AsyncGenerator, Blocking, Thread, Native });
    }

    [Theory]
    [InlineData("extern \"Old8LangLib\" MathLib *\nPrintLine(1)")]
    [InlineData("extern \"Old8LangLib\" Time { GetTimeNow, TimeStamp }\nPrintLine(1)")]
    [InlineData("extern \"C#:System\" Math {\n    func Pow(x:double, y:double):double\n}\nPrintLine(1)")]
    [InlineData("extern \"msvcrt.dll\" func abs(x:int):int\nPrintLine(1)")]
    [InlineData("extern \"pymodule:math\" {\n    func sqrt(x:double):double\n}\nPrintLine(1)")]
    [InlineData("extern \"js:util.js\" {\n    func add(a:int, b:int):int\n}\nPrintLine(1)")]
    public void NativeInterop_IsRejected(string source)
    {
        Assert.Contains($"1: {Native}", PlaygroundHarness.Rejected(source));
    }

    [Theory]
    [InlineData("import \"./lib/util\" as u", 1, "Playground 只支持单文件，无法导入 './lib/util'")]
    [InlineData("import { a } from \"./util.old8\"", 1, "Playground 只支持单文件，无法导入 './util.old8'")]
    [InlineData("import \"File\" as F", 1, "模块 'File' 在浏览器中不可用，可用模块：Crypto、Csv、Gui、Math、Regex、Scope、TemplateEngine、Time")]
    [InlineData("dynamic import \"Math\" as m", 1, "浏览器中不支持动态导入")]
    [InlineData("func f() {\n    import \"./util\" as u\n}", 2, "Playground 只支持单文件，无法导入 './util'")]
    [InlineData("if true {\n    import \"OS\" as o\n}", 2, "模块 'OS' 在浏览器中不可用，可用模块：Crypto、Csv、Gui、Math、Regex、Scope、TemplateEngine、Time")]
    [InlineData("if true {\n    dynamic import \"Math\" as m\n}", 2, "浏览器中不支持动态导入")]
    public void UnavailableImport_IsRejectedWithPosition(string source, int line, string message)
    {
        Assert.Equal([$"{line}: {message}"], PlaygroundHarness.Rejected(source));
    }

    [Fact]
    public void EveryUnsupportedUse_IsReportedInSourceOrder()
    {
        var errors = PlaygroundHarness.Rejected("""
            t <- Spawn(() -> 1)
            Task.WaitAll([])
            """);

        Assert.Equal([$"1: {Thread}", $"2: {Blocking}"], errors);
    }

    [Theory]
    [InlineData("extension object {\n    func Then(x) { return x + 1 }\n}\nPrintLine(\"a\".Then(1))", "2\n")]
    [InlineData("mixin P {\n    func Then(x) { return x + 1 }\n}\nmixin Q : P {}\nclass A : Q {}\nPrintLine(A().Then(1))", "2\n")]
    [InlineData("extension object {\n    func Then(x) { return x + 1 }\n}\nextension string {\n    func Then(x) { return x + 2 }\n}\nPrintLine(\"a\".Then(1))", "3\n")]
    [InlineData("mixin P {\n    func Then(x) { return x + 1 }\n}\nmixin Q : P {\n    func Then(x) { return x + 2 }\n}\nclass A : Q {}\nPrintLine(A().Then(1))", "3\n")]
    public void Fix09_DispatchApplicableSynchronousMember_IsAllowed(string source, string expected)
    {
        var (result, output) = PlaygroundHarness.Run(source);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal(expected, output);
    }

    [Theory]
    [InlineData("extension object {\n    func Then(x) { return x + 1 }\n}\nclass Flow {}\nPrintLine(Flow().Then(1))", "2\n")]
    [InlineData("extension object {\n    func Buffer(x) { return x + 1 }\n}\nPrintLine(\"a\".Buffer(1))", "2\n")]
    public void Fix09_ProvableSynchronousMember_IsAllowed(string source, string expected)
    {
        var (result, output) = PlaygroundHarness.Run(source);
        Assert.Empty(result.Diagnostics);
        Assert.Equal(PlaygroundStatus.Succeeded, result.Status);
        Assert.Equal(expected, output);
    }

    [Theory]
    [InlineData("extension object {\n    func AsAsync(x) { return x }\n}\ns <- [1, 2].AsAsync(...[1])", 5)]
    [InlineData("extension object {\n    func Then(x) { return x + 1 }\n}\nfunc run(receiver) {\n    return receiver.Then(1)\n}\nr <- run(\"a\")", 6)]
    [InlineData("class Flow { func AsAsync() { return 42 } }\nfunc cb(flow: Flow) {\n    return flow.AsAsync()\n}\nr <- [[1, 2]].Map(cb)", 4)]
    [InlineData("extension string { func AsAsync() { return 42 } }\nfunc cb(s: string) {\n    return s.AsAsync()\n}\nr <- [[1, 2]].Map(cb)", 4)]
    [InlineData("class Flow { func AsAsync() { return 42 } }\nfunc cb(flow: Flow) {\n    return flow.AsAsync()\n}\nclass Holder {\n    public f <- null\n    func init(fn) { this.f <- fn }\n}\nh <- Holder(cb)\nr <- h.f([1, 2])", 4)]
    [InlineData("class Flow { func AsAsync() { return 42 } }\nclass Op {\n    func _add(other: Flow) {\n        return other.AsAsync()\n    }\n}\nr <- Op() + [1, 2]", 5)]
    public void Fix09_DispatchUnsafeReceiver_IsRejected(string source, int line)
    {
        AssertRejectedUnsupportedBeforePrint(source, line);
    }

}
