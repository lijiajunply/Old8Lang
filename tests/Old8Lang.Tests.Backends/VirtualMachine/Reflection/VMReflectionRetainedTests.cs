using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.VirtualMachine.Reflection;

/// <summary>
/// 虚拟机模式反射系统测试
/// 测试反射功能在虚拟机模式下的字节码编译和执行
/// </summary>
[Collection("Sequential")]
public class VMReflectionRetainedTests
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
    #region InvokeMethod 测试






    #endregion

    #region GetField 测试





    #endregion

    #region SetField 测试





    #endregion

    #region CreateInstance 测试





    #endregion

    #region IsInstanceOf 测试




    [Fact]
    public void IsInstanceOf_WithInheritance_UsesExactClassMatch()
    {
        // Arrange
        var code = @"
            class Animal { }
            class Dog extends Animal { }
            d <- Dog()
            result <- IsInstanceOf(d, ""Animal"")
            PrintLine(result.ToStr())
        ";

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        Assert.Equal("false", output);
    }

    #endregion

    #region 文档对齐 API 测试


    [Fact]
    public void GetFunctionInfo_WithClassMethod_ReturnsMetadataInVmMode()
    {
        // Arrange
        var code = @"
            class Person {
                public func greet() -> string {
                    return ""hi""
                }
            }
            p <- Person()
            info <- GetFunctionInfo(p, ""greet"")
            PrintLine(info[""name""].ToStr() + ""|"" + info[""type""].ToStr() + ""|"" + info[""className""].ToStr())
        ";

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        Assert.Equal("greet|class_method|Person", output);
    }

    #endregion
    #region 综合测试






    #endregion
}
