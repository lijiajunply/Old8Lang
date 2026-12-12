using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.VirtualMachine.Exception;

/// <summary>
/// 虚拟机错误值表面：裸 catch 绑定隐含名 exception；错误值 ToStr()/ToString() 只返回裸消息，
/// 不带 Old8Lang.Error.Xxx: 前缀；被抛字符串访问 .Message 报 ATTRIBUTE_ERROR。
/// </summary>
[Collection("Sequential")]
public class VmErrorValueSurfaceTests
{
    private static string ExecuteVMCode(string code)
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

    [Fact]
    public void BareCatch_BindsImplicitExceptionName()
    {
        var code = @"
            try { x <- 1 / 0 } catch {
                PrintLine(""code="" + exception.ErrorCode)
            }
        ";

        Assert.Equal("code=ZERO_DIVISION_ERROR", ExecuteVMCode(code));
    }

    [Fact]
    public void DivisionByZero_ToStr_ReturnsBareMessage()
    {
        var code = @"
            try { x <- 1 / 0 } catch (e) {
                PrintLine(""str="" + e.ToStr())
            }
        ";

        Assert.Equal("str=除零错误", ExecuteVMCode(code));
    }

    [Fact]
    public void DivisionByZero_ToString_ReturnsBareMessage()
    {
        var code = @"
            try { x <- 1 / 0 } catch (e) {
                PrintLine(""str="" + e.ToString())
            }
        ";

        Assert.Equal("str=除零错误", ExecuteVMCode(code));
    }

    [Fact]
    public void ThrownString_MessageAccess_RaisesAttributeError()
    {
        var code = @"
            try {
                throw ""boom""
            } catch (e) {
                try {
                    msg <- e.Message
                } catch (x) {
                    PrintLine(""err="" + x.ErrorCode)
                }
            }
        ";

        Assert.Equal("err=ATTRIBUTE_ERROR", ExecuteVMCode(code));
    }
}
