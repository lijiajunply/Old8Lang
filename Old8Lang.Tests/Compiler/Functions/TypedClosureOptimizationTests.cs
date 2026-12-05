using System.Reflection;
using System.Runtime.Loader;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Functions;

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

    [Fact]
    public void TypedLocalClosure_PersistedDll_CompilesAndExecutesInIsolatedProcess()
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
            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit(10_000);

            Assert.True(proc.ExitCode == 0, $"独立进程执行失败 (rc={proc.ExitCode}):\nSTDOUT:\n{stdout}\nSTDERR:\n{stderr}");
            Assert.Contains("sum=5650", stdout);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, recursive: true); } catch { }
            }
        }
    }
}
