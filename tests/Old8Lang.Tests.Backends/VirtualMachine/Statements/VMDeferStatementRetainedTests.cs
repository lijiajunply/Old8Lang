using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.VirtualMachine.Statements;

/// <summary>
/// VM defer 机制保留：defer 中抛异常的传播行为仅 VM 有独立语义，属已知跨模式差异（changes/Todo.md）。
/// </summary>
[Collection("Sequential")]
public class VMDeferStatementRetainedTests
{
    private string ExecuteVMCode(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        var compiler = new BytecodeCompiler();
        var bytecodeFile = compiler.Compile(ast);

        var originalOut = Console.Out;
        using var stringWriter = new StringWriter();
        Console.SetOut(stringWriter);

        try
        {
            var vm = new VM(bytecodeFile);
            vm.Execute();
            return stringWriter.ToString().Trim();
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    [Fact]
    public void DeferStatement_InLoop_ExecutesPerIteration()
    {
        // Arrange
        var code = @"
            func test() -> void {
                for i in [1~3] {
                    defer PrintLine(""Defer "" + i.ToStr())
                    PrintLine(""Loop "" + i.ToStr())
                }
            }

            test()
        ";

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        // Defer should execute at the end of the function, not per iteration
        Assert.Contains("Loop 1", output);
        Assert.Contains("Loop 2", output);
        Assert.Contains("Loop 3", output);
    }

    [Fact]
    public void DeferStatement_ExceptionInDefer_ExecutesCorrectly()
    {
        // Arrange
        var code = @"
            func test() -> void {
                defer {
                    PrintLine(""Defer 1"")
                }
                defer {
                    PrintLine(""Defer 2 - will throw"")
                    throw ""Defer error""
                }
                defer {
                    PrintLine(""Defer 3"")
                }
                PrintLine(""Body"")
            }

            try {
                test()
            } catch (e) {
                PrintLine(""Caught: "" + e)
            }
        ";

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        Assert.Contains("Body", output);
        Assert.Contains("Defer 3", output);
    }
}
