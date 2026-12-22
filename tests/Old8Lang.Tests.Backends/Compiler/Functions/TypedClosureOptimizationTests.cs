using System.Runtime.Loader;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Functions;

/// <summary>
/// 阶段 3 IL 类型化闭包调用与创建回归测试：
/// 覆盖强类型直调、动态重绑定回退、形参遮蔽、嵌套逃逸、0/1/2/多参数及持久化 DLL。
/// </summary>
[Collection("Sequential")]
public class TypedClosureOptimizationTests
{
    private static int RunIlInt(string code, string varName = "result")
    {
        var interp = new LangInterpreter();
        var ast = interp.Build(code);
        var action = Old8Lang.Compiler.Compiler.Compile(ast, "typed_closure_test.old8", interp);
        action();
        var val = interp.Manager.GetValue(new LangId(varName));
        return Assert.IsType<IntLangValue>(val).Value;
    }

    [Fact]
    public void TypedLocalClosure_MultiCaptureAndLoop_ProducesExactResult()
    {
        const string code = """
            a:int <- 1
            b:int <- 2
            c:int <- 3
            d:int <- 4
            adder <- (x:int) -> {
                return x + a + b + c + d
            }
            sum:int <- 0
            i:int <- 0
            while i < 1000 {
                sum <- sum + adder(i)
                i <- i + 1
            }
            result:int <- sum
            """;

        Assert.Equal(509_500, RunIlInt(code));
    }

    [Fact]
    public void TypedLocalClosure_DynamicRebindAcrossBranches_SafelyFallsBack()
    {
        const string code = """
            func run(flag:bool) -> int {
                fn <- (x:int) -> { return x + 10 }
                if flag {
                    fn <- (x:int) -> { return x * 2 }
                }
                return fn(5)
            }
            r1:int <- run(false)
            r2:int <- run(true)
            result:int <- r1 * 100 + r2
            """;

        Assert.Equal(1510, RunIlInt(code));
    }

    [Fact]
    public void TypedLocalClosure_ParameterShadowingOuterVariable_UsesParameter()
    {
        const string code = """
            x:int <- 100
            f <- (x:int) -> {
                return x + 1
            }
            result:int <- f(5) + x
            """;

        Assert.Equal(106, RunIlInt(code));
    }

    [Fact]
    public void TypedLocalClosure_NestedEscapingClosures_AndMultiArity()
    {
        const string code = """
            func makeOuter(a:int) -> object {
                return (b:int) -> {
                    return (c:int) -> {
                        return a + b + c
                    }
                }
            }

            f0 <- () -> { return 7 }
            f2 <- (x:int, y:int) -> { return x * 10 + y }
            f3 <- (x:int, y:int, z:int) -> { return x + y + z }

            mid <- makeOuter(10)
            inner <- mid(20)
            result:int <- f0() + f2(3, 4) + f3(1, 2, 3) + inner(30)
            """;

        Assert.Equal(7 + 34 + 6 + 60, RunIlInt(code));
    }

    private const string CapturedDelegateCode = """
        func runCaptured(n:int) -> int {
            f <- (x:int) -> { return x + 1 }
            wrapper <- (x:int) -> { return f(x) }
            sum:int <- 0
            i:int <- 0
            while i < n {
                sum <- sum + wrapper(i)
                i <- i + 1
            }
            return sum
        }
        result:int <- runCaptured(50000)
        """;

    [Fact]
    [Trait("Category", "PerformanceSmoke")]
    public void CapturedDelegate_KnownSignature_DoesNotAllocatePerCall()
    {
        var interp = new LangInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(interp.Build(CapturedDelegateCode), "captured_delegate.old8", interp);
        for (var i = 0; i < 10; i++)
        {
            action();
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        action();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(1_250_025_000, Assert.IsType<IntLangValue>(interp.Manager.GetValue(new LangId("result"))).Value);
        Assert.True(allocated < 25_000, $"50k captured calls allocated {allocated:N0} B");
    }

    [Fact]
    public void TypedLocalClosure_DifferentParameterSignature_FallbackEvaluatesArgumentsOnce()
    {
        const string code = """
            func run(flag:bool) -> int {
                calls:int <- 0
                next <- () -> { calls <- calls + 1; return calls }
                fn <- (x:int) -> { return x + 10 }
                if flag {
                    fn <- (x:object) -> { return 20 }
                }
                value:int <- fn(next())
                return value * 100 + next()
            }
            result:int <- run(false) + run(true)
            """;
        Assert.Equal(3104, RunIlInt(code));
    }

    public static IEnumerable<object[]> CapturedDelegateCases()
    {
        yield return [CapturedDelegateCode, 1_250_025_000];
        yield return ["""
            func choose() -> function { return (x:int) -> { return "value" } }
            func run(flag:bool) -> object {
                f <- (x:int) -> { return x + 1 }
                if flag { f <- choose() }
                wrapper <- (x:int) -> { return f(x) }
                return wrapper(5)
            }
            Assert.Equal(6, run(false))
            Assert.Equal("value", run(true))
            result:int <- 1
            """, 1];
        yield return ["""
            func run(flag:bool) -> object {
                f <- (x:int) -> { return x + 1 }
                if flag { f <- (x:int) -> { return "value" } }
                wrapper <- (x:int) -> { return f(x) }
                return wrapper(5)
            }
            Assert.Equal(6, run(false))
            Assert.Equal("value", run(true))
            result:int <- 1
            """, 1];
        yield return ["""
            func run() -> int {
                f <- (x:int, y:int) -> { return x * 10 + y }
                wrapper <- () -> { return f(y:4, x:3) }
                return wrapper()
            }
            result:int <- run()
            """, 34];
        yield return ["""
            func run(flag:bool) -> int {
                f <- (x:int) -> { return x + 10 }
                if flag { f <- (x:object) -> { return 20 } }
                wrapper <- (x:int) -> { return f(x) }
                return wrapper(5)
            }
            result:int <- run(false) * 100 + run(true)
            """, 1520];
        yield return ["""
            func run() -> int {
                f <- (x:int) -> { return x + 10 }
                other <- (x:int) -> { return x * 2 }
                wrapper <- (f:function) -> { return f(4) }
                return wrapper(other)
            }
            result:int <- run()
            """, 8];
        yield return ["""
            func make(n:int) -> object {
                f <- (x:int) -> { return x + n }
                return (x:int) -> { return f(x) }
            }
            first <- make(10)
            second <- make(20)
            result:int <- first(1) * 100 + second(2)
            """, 1122];
        yield return ["""
            func run() -> int {
                f <- (a:int, b:int, c:int, d:int, e:int, g:int, h:int, i:int) -> {
                    return a + b + c + d + e + g + h + i
                }
                wrapper <- () -> { return f(1, 2, 3, 4, 5, 6, 7, 8) }
                return wrapper()
            }
            result:int <- run()
            """, 36];
        yield return ["""
            func make() -> object {
                state:int <- 0
                return () -> { state <- state + 1; return state }
            }
            f <- make()
            result:int <- f() * 100 + f()
            """, 102];
    }

    public static IEnumerable<object[]> WritableCaptureCases()
    {
        yield return ["""
            func make() -> object {
                f <- () -> { return 1 }
                return (change:bool) -> {
                    if change { f <- () -> { return 2 } }
                    return f()
                }
            }
            wrapper <- make()
            result:int <- wrapper(false) * 100 + wrapper(true) * 10 + wrapper(false)
            """, 122];
        yield return ["""
            func make(seed:int) -> object {
                state:int <- seed
                return (early:bool) -> {
                    state <- state + 1
                    if early { return state }
                    state <- state + 10
                    return state
                }
            }
            first <- make(0)
            second <- make(100)
            result:int <- first(true) * 10000 + first(false) * 100 + second(true)
            """, 11301];
        yield return ["""
            func make() -> object {
                state:int <- 0
                return (fail:bool) -> {
                    state <- state + 1
                    if fail { throw "expected" }
                    return state
                }
            }
            f <- make()
            try { f(true) } catch (e) { }
            result:int <- f(false)
            """, 2];
        yield return ["""
            func make(seed:int) -> object {
                state:int <- seed
                return () -> {
                    state <- state + 1
                    return () -> { state <- state + 10; return state }
                }
            }
            outer <- make(0)
            first <- outer()
            second <- outer()
            result:int <- first() * 10000 + first() * 100 + second()
            """, 122232];
        yield return ["""
            func make() -> object {
                state:int <- 100
                return (state:int) -> { state <- state + 1; return state }
            }
            f <- make()
            result:int <- f(1) * 100 + f(5)
            """, 206];
    }

    [Theory]
    [MemberData(nameof(WritableCaptureCases))]
    public async Task WritableCapture_AllExecutionBoundaries(string code, int expected)
    {
        Assert.Equal(expected, RunIlInt(code));
        await RunPersistedAsync(code + "\nPrintLine(result)", expected.ToString());
    }

    [Theory]
    [MemberData(nameof(CapturedDelegateCases))]
    public void CapturedDelegate_Semantics_InMemory(string code, int expected)
    {
        Assert.Equal(expected, RunIlInt(code));
    }

    public static IEnumerable<object[]> PersistedDelegateCases() => CapturedDelegateCases().SkipLast(1);

    [Theory]
    [MemberData(nameof(PersistedDelegateCases))]
    public async Task CapturedDelegate_PersistedDll_LoadAndIsolatedProcess(string code, int expected)
    {
        await RunPersistedAsync(code + "\nfunc readResult() -> int { return result }\nPrintLine(readResult())", expected.ToString());
    }

    [Fact]
    public async Task CapturedDelegate_PersistedDll_WritableEscapingCapture_PreservesState()
    {
        var writableCase = CapturedDelegateCases().Last();
        await RunPersistedAsync((string)writableCase[0] + "\nfunc readResult() -> int { return result }\nPrintLine(readResult())", "102");
    }

    [Fact]
    public async Task TypedLocalClosure_PersistedDll_CompilesAndExecutesInIsolatedProcess()
    {
        const string code = """
            func runLoop() -> int {
                a:int <- 3
                b:int <- 4
                adder <- (x:int) -> { return x + a + b }
                sum:int <- 0
                i:int <- 0
                while i < 100 {
                    sum <- sum + adder(i)
                    i <- i + 1
                }
                return sum
            }
            PrintLine("sum=" + runLoop().ToStr())
            """;

        await RunPersistedAsync(code, "sum=5650");
    }

    private static async Task RunPersistedAsync(string code, string expectedOutput)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8_stage3_dll_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dllPath = Path.Combine(tempDir, "TypedClosureDll.dll");
            var interp = new LangInterpreter();
            var result = PersistedIlCompiler.CompileToDll(
                code,
                new DllCompilationOptions
                {
                    OutputPath = dllPath,
                    OutputKind = DllOutputKind.ConsoleApplication,
                    GenerateRuntimeConfig = true,
                    GenerateDepsJson = true,
                    CopyRuntimeDependencies = true
                },
                interp);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.True(File.Exists(dllPath));

            var alc = new AssemblyLoadContext($"Stage3-{Guid.NewGuid():N}", isCollectible: true);
            try
            {
                var assembly = alc.LoadFromAssemblyPath(dllPath);
                var output = new StringWriter();
                var originalOutput = TestOutput.Out;
                try
                {
                    TestOutput.SetOut(output);
                    assembly.EntryPoint!.Invoke(null, assembly.EntryPoint.GetParameters().Length == 0 ? null : [Array.Empty<string>()]);
                }
                finally
                {
                    TestOutput.SetOut(originalOutput);
                }
                Assert.Equal(expectedOutput, output.ToString().Trim());
            }
            finally
            {
                alc.Unload();
            }

            using var proc = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "dotnet",
                Arguments = $"\"{dllPath}\"",
                WorkingDirectory = tempDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            })!;
            var stdoutTask = proc.StandardOutput.ReadToEndAsync();
            var stderrTask = proc.StandardError.ReadToEndAsync();
            if (!proc.WaitForExit(10_000))
            {
                proc.Kill(entireProcessTree: true);
                Assert.Fail("持久化闭包独立进程执行超时");
            }
            var stdout = await stdoutTask;
            var stderr = await stderrTask;

            Assert.True(proc.ExitCode == 0, $"独立进程执行失败 (rc={proc.ExitCode}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
            Assert.Equal(expectedOutput, stdout.Trim());
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
            }
        }
    }
}
