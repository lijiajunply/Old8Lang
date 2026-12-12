using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.VirtualMachine.Integration;

/// <summary>
/// 闭包捕获与嵌套函数作用域的虚拟机回归用例。
/// </summary>
[Collection("Sequential")]
public class VMClosureScopeRegressionTests
{
    private static string ExecuteVm(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        var bytecodeFile = new BytecodeCompiler().Compile(ast);

        var originalOut = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            new Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
            return writer.ToString().Trim().Replace("\r\n", "\n");
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    [Fact]
    public void LambdaCapturingThis_KeepsPrivateMemberAccess()
    {
        var output = ExecuteVm("""
            class Counter {
                private count <- 0
                func make() {
                    return () -> {
                        this.count <- this.count + 1
                        return this.count
                    }
                }
            }

            c <- Counter()
            f <- c.make()
            PrintLine(f())
            PrintLine(f())
            PrintLine(f())
            """);

        Assert.Equal("1\n2\n3", output);
    }

    [Fact]
    public void AsyncLambdaCapture_AccumulatesAcrossIterations()
    {
        var output = ExecuteVm("""
            async func flow() -> int {
                res <- {}
                await ForEachAsync({1, 2}, async (x) -> {
                    res.Add(x)
                    return x
                })
                return res.Count()
            }
            t <- flow()
            r <- await t
            PrintLine("count=" + r.ToStr())
            """);

        Assert.Equal("count=2", output);
    }

    [Fact]
    public void FunctionTypeParameterAnnotation_IsNotTreatedAsDefaultValue()
    {
        var output = ExecuteVm("""
            func applyTyped(f:(int) -> int, x:int) -> int {
                return f(x)
            }

            g <- (x:int) -> x * 2
            PrintLine(applyTyped(g, 7))
            PrintLine(applyTyped((x:int) -> x + 3, 12))
            """);

        Assert.Equal("14\n15", output);
    }

    [Fact]
    public void SameNamedNestedFunctions_ResolveInOwnOuterScope()
    {
        var output = ExecuteVm("""
            func outerA() {
                result <- "unset"
                func inner() {
                    result <- "a"
                }
                inner()
                return result
            }

            func outerB() {
                suffix <- "b"
                func inner() {
                    suffix <- suffix + "?"
                }
                inner()
                return suffix
            }

            PrintLine(outerA())
            PrintLine(outerB())
            """);

        Assert.Equal("a\nb?", output);
    }
}
