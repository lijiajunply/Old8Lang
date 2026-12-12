using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.VirtualMachine.Statements;

/// <summary>
/// using 内 defer 顺序保留：VM 在外层 catch 之前执行 defer，-f/-il 先执行 catch，属已知跨模式差异（changes/Todo.md）。
/// </summary>
[Collection("Sequential")]
public class VMUsingRetainedTests
{
    /// <summary>
    /// 执行虚拟机代码并捕获控制台输出
    /// </summary>
    private string ExecuteVMCode(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        // 编译为字节码
        var compiler = new BytecodeCompiler();
        var bytecodeFile = compiler.Compile(ast);

        // 捕获控制台输出
        var originalOut = Console.Out;
        using var stringWriter = new StringWriter();
        Console.SetOut(stringWriter);

        try
        {
            // 执行字节码
            var vm = new Bytecode.VM.VirtualMachine(bytecodeFile);
            vm.Execute();

            return stringWriter.ToString().Trim();
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    [Fact]
    public void UsingWithDeferAndException_BothExecute()
    {
        // Arrange
        // 注意：在虚拟机模式下，defer 在异常处理前执行（因为异常触发了函数的退出流程）
        var code = @"
            func test() -> void {
                try {
                    using ch <- ChannelCreate() {
                        PrintLine(""Using channel"")
                        defer PrintLine(""Defer cleanup"")
                        ChannelSend(ch, 100)
                        throw ""Test exception""
                    }
                } catch (e) {
                    PrintLine(""Caught: "" + e.ToStr())
                }
            }
            test()
        ";

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.Equal("Using channel", lines[0]);
        // 虚拟机模式下，defer 在异常处理前执行
        Assert.Equal("Defer cleanup", lines[1]);
        Assert.Equal("Caught: Test exception", lines[2]);
    }

    [Fact]
    public void UsingWithDefer_ExecutesInCorrectOrder()
    {
        // Arrange
        // 注意：defer 是函数级作用域，在函数返回前执行，而非代码块结束时
        var code = @"
            func test() -> void {
                using mutex <- MutexCreate() {
                    PrintLine(""Using mutex"")
                    defer PrintLine(""Defer cleanup"")
                    MutexLock(mutex)
                    PrintLine(""Lock acquired"")
                    MutexUnlock(mutex)
                }
                PrintLine(""After using"")
            }
            test()
        ";

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, lines.Length);
        Assert.Equal("Using mutex", lines[0]);
        Assert.Equal("Lock acquired", lines[1]);
        Assert.Equal("After using", lines[2]); // using 块结束后继续执行
        Assert.Equal("Defer cleanup", lines[3]); // defer 在函数返回前执行
    }

    [Fact]
    public void UsingWithMultipleDefers_ExecutesInCorrectOrder()
    {
        // Arrange
        // 注意：defer 是函数级作用域，在函数返回前执行（LIFO 顺序）
        var code = @"
            func test() -> void {
                using mutex <- MutexCreate() {
                    defer PrintLine(""Defer 1"")
                    defer PrintLine(""Defer 2"")
                    defer PrintLine(""Defer 3"")
                    PrintLine(""Main code"")
                }
                PrintLine(""After using"")
            }
            test()
        ";

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        var lines = output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, lines.Length);
        Assert.Equal("Main code", lines[0]);
        Assert.Equal("After using", lines[1]); // using 块结束后继续执行
        Assert.Equal("Defer 3", lines[2]); // LIFO 顺序，defer 在函数返回前执行
        Assert.Equal("Defer 2", lines[3]);
        Assert.Equal("Defer 1", lines[4]);
    }
}
