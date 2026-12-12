using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.VirtualMachine;

/// <summary>
/// 批次 11 回归：VM 的 select 接收写回位置，以及 Task 续延的 <c>.Result</c> 传播。
/// </summary>
/// <remarks>
/// 两条缺陷都表现为「函数体/回调内部的正确结果出不去」：
/// <list type="bullet">
/// <item>select 接收分支只认局部槽，函数体内 <c>case v from ch</c> 写回全局或闭包捕获变量时
/// 会新开一个局部槽，返回后外层读到的仍是旧值。</item>
/// <item>VM 通过反射读 <c>TaskLangValue.Result</c>，属性 getter 在任务未完成时返回 null，
/// 于是续延任务的 <c>.Result</c> 在回调值与 null 之间跳动。</item>
/// </list>
/// 用例断言精确值；解释器/IL 是这两处的参照实现。
/// </remarks>
[Collection("Sequential")]
public class VMSelectWriteBackAndTaskResultTests
{
    private static BytecodeFile Compile(string code) => CompileHelper.CompileToBytecode(code);

    private static string ExecuteVMCode(string code)
    {
        var originalOut = Console.Out;
        using var stringWriter = new StringWriter();
        Console.SetOut(stringWriter);

        try
        {
            new VM(Compile(code)).Execute();
            return stringWriter.ToString().Replace("\r\n", "\n").Trim();
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    [Fact]
    public void SelectReceive_InFunction_WritesBackToGlobalVariable()
    {
        // Arrange
        var code = """
            ch <- ChannelCreateBounded(1)
            v <- 0

            func take() -> string {
                select {
                    case v from ch -> {
                        PrintLine("in=" + v.ToStr())
                    }
                }
                return v.ToStr()
            }

            ChannelSend(ch, 200)
            ret <- take()
            PrintLine("ret=" + ret)
            PrintLine("outer=" + v.ToStr())
            ChannelDispose(ch)
            """;

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        Assert.Equal("in=200\nret=200\nouter=200", output);
    }

    [Fact]
    public void SelectReceive_InFunction_WritesBackToGlobalVariableVisibleToCaller()
    {
        // Arrange：写回后由调用点直接读全局，避免只看函数内返回值
        var code = """
            ch <- ChannelCreateBounded(1)
            v <- 0

            func take(channel) -> void {
                select {
                    case v from channel -> { }
                }
            }

            ChannelSend(ch, 7)
            take(ch)
            ChannelDispose(ch)
            """;

        // Act
        var bytecodeFile = Compile(code);
        var vm = new VM(bytecodeFile);
        vm.Execute();

        // Assert
        Assert.Equal(7, vm.GetGlobalVariable("v"));
    }

    [Fact]
    public void SelectReceive_InNestedFunction_WritesBackToCapturedOuterLocal()
    {
        // Arrange：v 是外层函数的局部变量，被内层函数捕获
        var code = """
            func outer() -> string {
                ch <- ChannelCreateBounded(1)
                v <- 0

                func take(channel) -> string {
                    select {
                        case v from channel -> {
                            PrintLine("in=" + v.ToStr())
                        }
                    }
                    return v.ToStr()
                }

                ChannelSend(ch, 200)
                r <- take(ch)
                ChannelDispose(ch)
                PrintLine("ret=" + r)
                return v.ToStr()
            }

            PrintLine("outer=" + outer())
            """;

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        Assert.Equal("in=200\nret=200\nouter=200", output);
    }

    [Fact]
    public void SelectReceive_AtMainTopLevel_StillWritesBackToGlobal()
    {
        // Arrange：顶层直接 select（修复前就正常，作为不回归的护栏）
        var code = """
            ch <- ChannelCreateBounded(1)
            v <- 0

            ChannelSend(ch, 5)
            select {
                case v from ch -> { }
            }
            PrintLine("v=" + v.ToStr())
            ChannelDispose(ch)
            """;

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        Assert.Equal("v=5", output);
    }

    [Fact]
    public void TaskThen_Result_ReturnsCallbackValue()
    {
        // Arrange
        var code = """
            r <- Task.Run(() -> 41).Then((x:int) -> x + 1).Result
            PrintLine("then=" + r.ToStr())
            """;

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        Assert.Equal("then=42", output);
    }

    [Fact]
    public void TaskCatch_Result_ReturnsCallbackValue()
    {
        // Arrange
        var code = """
            r <- Task.Run(() -> { throw "boom" }).Catch((msg:string) -> "caught: " + msg).Result
            PrintLine("catch=" + r.ToStr())
            """;

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        Assert.Equal("catch=caught: boom", output);
    }

    [Fact]
    public void TaskContinueWith_Result_ReturnsCallbackValue()
    {
        // Arrange
        var code = """
            r <- Task.Run(() -> 3).ContinueWith((x:int) -> x * 2).Result
            PrintLine("continue=" + r.ToStr())
            """;

        // Act
        var output = ExecuteVMCode(code);

        // Assert
        Assert.Equal("continue=6", output);
    }

    [Fact]
    public void TaskContinuationResults_AreStableAcrossRepeatedExecution()
    {
        // Arrange：缺陷症状是「重跑偶尔才拿到回调值」，因此重复执行同一段代码
        var code = """
            t1 <- Task.Run(() -> 41).Then((x:int) -> x + 1).Result
            t2 <- Task.Run(() -> 3).ContinueWith((x:int) -> x * 2).Result
            t3 <- Task.Run(() -> { throw "boom" }).Catch((msg:string) -> "caught: " + msg).Result
            PrintLine(t1.ToStr() + "|" + t2.ToStr() + "|" + t3.ToStr())
            """;

        // Act & Assert
        for (var run = 0; run < 5; run++)
        {
            Assert.Equal("42|6|caught: boom", ExecuteVMCode(code));
        }
    }
}
