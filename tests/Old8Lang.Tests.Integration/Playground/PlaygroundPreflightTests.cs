using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Playground;

/// <summary>浏览器中不可用的能力必须在执行前拦截，且指出位置。</summary>
public class PlaygroundPreflightTests
{
    private const string Async = "浏览器中暂不支持 async/await 与 Task";
    private const string Thread = "浏览器中不支持线程";
    private const string Native = "浏览器中不支持 extern 与 native";

    private const string AsyncFunction = """
        PrintLine("SHOULD_NOT_PRINT")
        async func f() {
            return 1
        }

        """;

    [Theory]
    [InlineData("x <- await f()", 5)]
    [InlineData("x <- f()", 5)]
    [InlineData("h <- f", 5)]
    [InlineData("g <- async () -> 1", 5)]
    [InlineData("x <- Task.FromResult(1)", 5)]
    [InlineData("q <- Task.Run", 5)]
    [InlineData("x <- [1, 2].Map(f)", 5)]
    [InlineData("try {\n    x <- await f()\n} catch e {\n    PrintLine(\"swallowed\")\n}", 6)]
    [InlineData("func outer() {\n    return f()\n}", 6)]
    [InlineData("func outer() {\n    g <- () -> f()\n    return g\n}", 6)]
    [InlineData("class A {\n    func m() {\n        return f()\n    }\n}", 7)]
    [InlineData("class A {\n    static func m() {\n        return f()\n    }\n}", 7)]
    [InlineData("mixin M {\n    func m() {\n        return f()\n    }\n}", 7)]
    [InlineData("extension string {\n    func m() {\n        return f()\n    }\n}", 7)]
    public void AsyncUsage_IsRejectedBeforeExecution(string usage, int line)
    {
        Assert.Contains($"{line}: {Async}", PlaygroundHarness.Rejected(AsyncFunction + usage));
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
        Assert.Contains($"{line}: {Async}", PlaygroundHarness.Rejected("PrintLine(\"SHOULD_NOT_PRINT\")\n" + usage));
    }

    // async for 与普通 for-in 编译结果相同，不含任何 async 指令，只能靠来源识别。
    [Theory]
    [InlineData("async for x in Buffer([1, 2], 1) {\n    PrintLine(x)\n}")]
    [InlineData("async for x in WithCancellation([1, 2], 1) {\n    PrintLine(x)\n}")]
    [InlineData("s <- ParallelMap([1, 2], (x) -> x, 1, 1, true)")]
    [InlineData("s <- Buffer(...[[1, 2], 1])")]
    [InlineData("s <- Buffer(source: [1, 2], capacity: 1)")]
    [InlineData("make <- Buffer")]
    public void AsyncSequenceGlobal_IsRejectedBeforeExecution(string usage)
    {
        Assert.Contains($"2: {Async}", PlaygroundHarness.Rejected("PrintLine(\"SHOULD_NOT_PRINT\")\n" + usage));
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

        Assert.Contains($"4: {Async}", errors);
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
    [InlineData("import \"File\" as F", 1, "模块 'File' 在浏览器中不可用，可用模块：Crypto、Csv、Math、Regex、Scope、TemplateEngine、Time")]
    [InlineData("dynamic import \"Math\" as m", 1, "浏览器中不支持动态导入")]
    [InlineData("func f() {\n    import \"./util\" as u\n}", 2, "Playground 只支持单文件，无法导入 './util'")]
    [InlineData("if true {\n    import \"OS\" as o\n}", 2, "模块 'OS' 在浏览器中不可用，可用模块：Crypto、Csv、Math、Regex、Scope、TemplateEngine、Time")]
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
            x <- Task.FromResult(1)
            """);

        Assert.Equal([$"1: {Thread}", $"2: {Async}"], errors);
    }
}
