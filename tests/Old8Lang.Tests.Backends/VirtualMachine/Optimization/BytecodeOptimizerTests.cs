using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.VirtualMachine.Optimization;

[Collection("Sequential")]
public class BytecodeOptimizerTests
{
    private static BytecodeFile CompileCode(string code, bool enableOptimization = true)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        var compiler = new BytecodeCompiler(interpreter.Manager.StandardLibraries)
        {
            Interpreter = interpreter,
            EnableOptimization = enableOptimization
        };
        return compiler.Compile(ast);
    }

    private static object? ExecuteFile(BytecodeFile file)
    {
        var vm = new Bytecode.VM.VirtualMachine(file);
        vm.Execute();
        return vm.GetGlobalVariable("result");
    }

    [Fact]
    public void ConstantFolding_FoldsArithmeticAndComparisonConstants()
    {
        const string code = """
            func calc() -> int {
                a <- (10 + 20) * 3 - 5
                return a
            }
            result <- calc()
            """;

        var unoptimized = CompileCode(code, enableOptimization: false);
        var optimized = CompileCode(code, enableOptimization: true);

        var unoptFunc = unoptimized.Functions.First(f => f.Name == "calc");
        var optFunc = optimized.Functions.First(f => f.Name == "calc");

        Assert.True(optFunc.Instructions.Count < unoptFunc.Instructions.Count,
            $"优化后指令数 ({optFunc.Instructions.Count}) 应小于未优化 ({unoptFunc.Instructions.Count})");
        Assert.DoesNotContain(optFunc.Instructions, i => i.OpCode is OpCode.Add or OpCode.Mul or OpCode.Sub);

        Assert.Equal(85, ExecuteFile(unoptimized));
        Assert.Equal(85, ExecuteFile(optimized));
    }

    [Fact]
    public void DeadCodeElimination_RemovesUnreachableCodeAfterReturnAndConstBranch()
    {
        const string code = """
            func test() -> int {
                if false {
                    x <- 999
                    return x
                }
                return 42
                dead <- 123
                return dead
            }
            result <- test()
            """;

        var unoptimized = CompileCode(code, enableOptimization: false);
        var optimized = CompileCode(code, enableOptimization: true);

        var unoptFunc = unoptimized.Functions.First(f => f.Name == "test");
        var optFunc = optimized.Functions.First(f => f.Name == "test");

        Assert.True(optFunc.Instructions.Count < unoptFunc.Instructions.Count);
        Assert.Equal(42, ExecuteFile(optimized));
    }

    [Fact]
    public void SuperinstructionFusion_FusesLoopIncrementAccumulateAndBranch()
    {
        const string code = """
            func sumTo(n: int) -> int {
                s <- 0
                i <- 1
                while i <= n {
                    s <- s + i
                    i <- i + 1
                }
                return s
            }
            result <- sumTo(100)
            """;

        var optimized = CompileCode(code, enableOptimization: true);
        var sumFunc = optimized.Functions.First(f => f.Name == "sumTo");

        Assert.Contains(sumFunc.Instructions, i => i.OpCode == OpCode.IncLocal);
        Assert.Contains(sumFunc.Instructions, i => i.OpCode == OpCode.LoadLocalAddStore);
        Assert.Contains(sumFunc.Instructions, i => i.OpCode == OpCode.BranchIfGreater);

        Assert.Equal(5050, ExecuteFile(optimized));
    }

    [Fact]
    public void Superinstructions_SurviveBytecodeSerializationRoundTrip()
    {
        const string code = """
            func compute(n: int) -> int {
                total <- 0
                i <- 0
                while i < n {
                    total <- total + i
                    i <- i + 1
                }
                return total
            }
            result <- compute(50)
            """;

        var optimized = CompileCode(code, enableOptimization: true);
        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            optimized.WriteTo(writer);
        }

        ms.Position = 0;
        BytecodeFile reloaded;
        using (var reader = new BinaryReader(ms, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            reloaded = BytecodeFile.ReadFrom(reader);
        }

        Assert.Equal(1225, ExecuteFile(reloaded));
    }

    [Fact]
    public void Optimization_PreservesTryCatchFinallyExceptionTableOffsets()
    {
        const string code = """
            func safeDiv(a: int, b: int) -> int {
                out <- 0
                try {
                    x <- 1 + 2
                    out <- a / b + x
                } catch (e) {
                    out <- -1
                } finally {
                    out <- out + 10
                }
                return out
            }
            result <- safeDiv(10, 0) + safeDiv(10, 2)
            """;

        var optimized = CompileCode(code, enableOptimization: true);
        // safeDiv(10, 0) = -1 + 10 = 9; safeDiv(10, 2) = (5 + 3) + 10 = 18; total = 27
        Assert.Equal(27, ExecuteFile(optimized));
    }
}
