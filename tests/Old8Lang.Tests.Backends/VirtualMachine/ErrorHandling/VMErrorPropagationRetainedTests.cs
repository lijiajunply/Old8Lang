using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.VirtualMachine.ErrorHandling;

[Collection("Sequential")]
public class VMErrorPropagationRetainedTests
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
            var vm = new Bytecode.VM.VirtualMachine(bytecodeFile);
            vm.Execute();

            return stringWriter.ToString().Trim();
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    #region 函数调用中的异常传播




    #endregion

    #region 异步函数中的异常传播

    [Fact]
    public void ErrorPropagation_AsyncFunction_PropagatesException()
    {
        var code = @"
            async func asyncError() -> void {
                throw ""Async error""
            }

            try {
                task <- asyncError()
                await task
                PrintLine(""No error"")
            } catch {
                PrintLine(""Caught async error"")
            }
        ";

        var output = ExecuteVMCode(code);
        Assert.Equal("Caught async error", output);
    }

    [Fact]
    public void ErrorPropagation_AsyncFunctionInTry_CatchesException()
    {
        var code = @"
            async func asyncWork() -> void {
                throw ""Async work error""
            }

            try {
                task <- asyncWork()
                await task
            } catch (e) {
                PrintLine(""Caught: "" + e.Message)
            }
        ";

        var output = ExecuteVMCode(code);
        Assert.Equal("Caught: Async work error", output);
    }

    [Fact]
    public void ErrorPropagation_NestedAsyncCalls_PropagatesException()
    {
        var code = @"
            async func innerAsync() -> void {
                throw ""Inner async error""
            }

            async func outerAsync() -> void {
                task <- innerAsync()
                await task
            }

            try {
                task <- outerAsync()
                await task
                PrintLine(""No error"")
            } catch {
                PrintLine(""Caught nested async error"")
            }
        ";

        var output = ExecuteVMCode(code);
        Assert.Equal("Caught nested async error", output);
    }

    #endregion

    #region 嵌套作用域中的异常传播



    #endregion

    #region Try-Catch-Finally 中的异常传播





    #endregion

    #region 循环中的异常传播




    #endregion

    #region 类方法中的异常传播



    #endregion

    #region Lambda 中的异常传播



    #endregion

    #region 生成器中的异常传播



    #endregion

    #region Defer 语句中的异常传播



    #endregion

    #region Using 语句中的异常传播



    #endregion

    #region Select 语句中的异常传播


    #endregion

    #region 异常链测试


    #endregion
}
