using System.Diagnostics;
using System.Runtime.Loader;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Hosting;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Functions;

/// <summary>
/// 第五轮遗留闭包语义修复回归测试：
/// 1. 内存 IL 同函数内第二个（及后续）闭包对新增局部变量的共享写回；
/// 2. 持久化 DLL 闭包标量写回与用户类字段捕获读写（ALC 加载 + 独立进程）；
/// 3. 解释器 / 内存 IL / VM / 持久化 DLL 四路径结果一致。
/// </summary>
[Collection("Sequential")]
public class MultiClosureSharedCaptureTests
{
    private static int RunInterpreterInt(string code, string varName = "result")
    {
        var host = new Old8HostBuilder().Build();
        var interp = host.CreateInterpreter();
        var ast = interp.Build(code);
        ast.Run(interp.Manager);
        var val = interp.Manager.GetValue(new LangId(varName));
        return Assert.IsType<IntLangValue>(val).Value;
    }

    private static int RunIlInt(string code, string varName = "result")
    {
        var host = new Old8HostBuilder().Build();
        var interp = host.CreateInterpreter();
        var ast = interp.Build(code);
        var action = Old8Lang.Compiler.Compiler.Compile(ast, "multi_closure_test.old8", interp);
        action();
        var val = interp.Manager.GetValue(new LangId(varName));
        return Assert.IsType<IntLangValue>(val).Value;
    }

    private static int RunVmInt(string code, string varName = "result")
    {
        var host = new Old8HostBuilder().Build();
        var interp = host.CreateInterpreter();
        var ast = interp.Build(code);
        var bytecode = new BytecodeCompiler().Compile(ast);
        var vm = new Bytecode.VM.VirtualMachine(bytecode);
        vm.Execute();
        var raw = vm.GetGlobalVariable(varName);
        return Convert.ToInt32(raw);
    }

    private static async Task RunPersistedDllAsync(string code, string expectedOutput)
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"old8_multiclosure_dll_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var dllPath = Path.Combine(tempDir, "MultiClosureDll.dll");
            var host = new Old8HostBuilder().Build();
            var interp = host.CreateInterpreter();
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

            var alc = new AssemblyLoadContext($"MultiClosure-{Guid.NewGuid():N}", isCollectible: true);
            try
            {
                var assembly = alc.LoadFromAssemblyPath(dllPath);
                var output = new StringWriter();
                var originalOutput = TestOutput.Out;
                try
                {
                    TestOutput.SetOut(output);
                    assembly.EntryPoint!.Invoke(
                        null,
                        assembly.EntryPoint.GetParameters().Length == 0 ? null : [Array.Empty<string>()]);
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

            using var proc = Process.Start(new ProcessStartInfo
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
                Assert.Fail("持久化 DLL 独立进程执行超时");
            }

            var stdout = await stdoutTask;
            var stderr = await stderrTask;
            Assert.True(proc.ExitCode == 0, $"独立进程失败 (rc={proc.ExitCode}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
            Assert.Equal(expectedOutput, stdout.Trim());
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch (Exception __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }
            }
        }
    }

    public static IEnumerable<object[]> MultiClosureCases()
    {
        // 1. 先只读闭包，后声明新局部变量 matchedCount，再创建第二个闭包写回 matchedCount
        yield return
        [
            """
            func runPipeline(n:int) -> int {
                threshold:int <- 30
                discount:int <- 5
                filterFn <- (amount:int) -> {
                    return amount >= threshold
                }
                matchedCount:int <- 0
                postFn <- (amount:int) -> {
                    if filterFn(amount) {
                        matchedCount <- matchedCount + 1
                        return amount - discount
                    }
                    return amount
                }
                total:int <- 0
                i:int <- 0
                while i < n {
                    amt:int <- (i % 100) + 1
                    total <- total + postFn(amt)
                    i <- i + 1
                }
                return total + matchedCount
            }
            result:int <- runPipeline(1000)
            """,
            47660
        ];

        // 2. 双闭包不同捕获集合，共同写回旧变量 x 并写回新增变量 y
        yield return
        [
            """
            func runShared() -> int {
                x:int <- 1
                f1 <- () -> {
                    x <- x + 10
                    return x
                }
                y:int <- 2
                f2 <- () -> {
                    x <- x + 100
                    y <- y + 20
                    return x + y
                }
                a:int <- f1()
                b:int <- f2()
                c:int <- f1()
                return x * 1000 + y * 10 + (a + b + c)
            }
            result:int <- runShared()
            """,
            121 * 1000 + 22 * 10 + (11 + 133 + 121)
        ];

        // 3. 外层直接修改已共享变量，两个闭包读取均看到最新值
        yield return
        [
            """
            func runOuterWrite() -> int {
                x:int <- 1
                f1 <- () -> { return x }
                y:int <- 2
                f2 <- () -> { return x + y }
                x <- 10
                y <- 20
                return f1() * 100 + f2()
            }
            result:int <- runOuterWrite()
            """,
            1030
        ];

        // 4. 多次调用外层函数的实例隔离（四模式一致）
        yield return
        [
            """
            func computeIsolated(seed:int) -> int {
                x:int <- seed
                inc <- () -> {
                    x <- x + 1
                    return x
                }
                y:int <- seed * 10
                addBoth <- () -> {
                    x <- x + 2
                    y <- y + 5
                    return x + y
                }
                a:int <- inc()
                b:int <- addBoth()
                return a + b + x + y
            }
            result:int <- computeIsolated(1) * 1000 + computeIsolated(10)
            """,
            40 * 1000 + 247
        ];

        // 5. 嵌套闭包透传外层共享 Cell 写回
        yield return
        [
            """
            func runNestedWriteback() -> int {
                x:int <- 1
                outer <- () -> {
                    inner <- () -> {
                        x <- x + 10
                        return x
                    }
                    return inner()
                }
                r:int <- outer()
                return r * 100 + x
            }
            result:int <- runNestedWriteback()
            """,
            1111
        ];

        // 6. EventHandler_DispatchCycle 原貌（标量 calls 写回 + 用户类方法调用）
        yield return
        [
            """
            class EventSink {
                public total:int <- 0
                public func accumulate(v:int) -> int {
                    this.total <- this.total + v
                    return this.total
                }
            }

            func runEventCycle(n:int) -> int {
                sink:EventSink <- EventSink()
                calls:int <- 0
                onEvent <- (delta:int) -> {
                    calls <- calls + 1
                    return sink.accumulate(delta)
                }
                dispatch <- (v:int) -> {
                    return onEvent(v)
                }
                i:int <- 0
                while i < n {
                    dispatch((i % 10) + 1)
                    i <- i + 1
                }
                return sink.total + calls
            }
            result:int <- runEventCycle(1000)
            """,
            6500
        ];

        // 7. OrderPipeline_PrecreatedReuse 原貌（持久化 DLL 闭包捕获并修改用户类实例字段）
        yield return
        [
            """
            class OrderStats {
                public matched:int <- 0
            }

            func runPrecreated(n:int) -> int {
                threshold:int <- 30
                discount:int <- 5
                stats:OrderStats <- OrderStats()
                filterFn <- (amount:int) -> {
                    return amount >= threshold
                }
                postFn <- (amount:int) -> {
                    if filterFn(amount) {
                        stats.matched <- stats.matched + 1
                        return amount - discount
                    }
                    return amount
                }
                total:int <- 0
                i:int <- 0
                while i < n {
                    amt:int <- (i % 100) + 1
                    total <- total + postFn(amt)
                    i <- i + 1
                }
                return total + stats.matched
            }
            result:int <- runPrecreated(1000)
            """,
            47660
        ];
    }

    [Theory]
    [MemberData(nameof(MultiClosureCases))]
    public async Task MultiClosureAndUserClassCapture_ConsistentAcrossAllModesAndPersistedDll(string code, int expected)
    {
        Assert.Equal(expected, RunInterpreterInt(code));
        Assert.Equal(expected, RunIlInt(code));
        Assert.Equal(expected, RunVmInt(code));
        await RunPersistedDllAsync(code + "\nPrintLine(result)", expected.ToString());
    }

    [Fact]
    public async Task EscapingMultiClosure_InstanceIsolation_ConsistentAcrossIlVmAndPersistedDll()
    {
        const string code = """
            func makePair(seed:int) -> object {
                x:int <- seed
                inc <- () -> {
                    x <- x + 1
                    return x
                }
                y:int <- seed * 10
                addBoth <- () -> {
                    x <- x + 2
                    y <- y + 5
                    return x + y
                }
                return () -> {
                    a:int <- inc()
                    b:int <- addBoth()
                    return a + b + x + y
                }
            }
            p1 <- makePair(1)
            p2 <- makePair(10)
            r1:int <- p1()
            r2:int <- p2()
            r3:int <- p1()
            result:int <- r1 * 10000 + r2 * 100 + r3
            """;

        const int expected = 40 * 10000 + 247 * 100 + 59;
        Assert.Equal(expected, RunIlInt(code));
        Assert.Equal(expected, RunVmInt(code));
        await RunPersistedDllAsync(code + "\nPrintLine(result)", expected.ToString());
    }
}
