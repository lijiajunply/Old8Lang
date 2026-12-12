using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Threading;

/// <summary>
/// IL 模式下 select 接收分支的变量绑定。
/// </summary>
/// <remarks>
/// 接收分支过去固定按 <c>LangValueType</c> 新建局部槽并直接 <c>stloc</c>：目标变量已有绑定
/// （如 <c>v &lt;- 0</c> 的 int 槽）时会把对象引用写进值类型槽，后续读到垃圾值；
/// 目标被闭包捕获或提升为全局槽时新建的局部槽也不会被读取端看到。
/// 现在接收值与普通赋值共用存储路径，按目标槽的实际 CLR 类型收敛后写回。
/// </remarks>
[Collection("Sequential")]
public class SelectReceiveBindingIlTests
{
    [Fact]
    public void ReceiveCase_BindsValueToNewVariable()
    {
        const string code = @"
            ch <- ChannelCreateBounded(4)
            ChannelSend(ch, 100)

            select {
                case v from ch -> {
                    PrintLine(v.ToStr())
                }
                default -> {
                    PrintLine(""default"")
                }
            }

            ChannelDispose(ch)
        ";

        Assert.Equal("100", CompileAndRun(code));
    }

    [Fact]
    public void ReceiveCase_BindsValueToPreassignedVariable()
    {
        const string code = @"
            ch <- ChannelCreateBounded(4)
            ChannelSend(ch, 200)

            v <- 0
            select {
                case v from ch -> {
                    PrintLine(v.ToStr())
                }
                default -> {
                    PrintLine(""default"")
                }
            }

            PrintLine(v.ToStr())
            ChannelDispose(ch)
        ";

        Assert.Equal("200\n200", CompileAndRun(code));
    }

    [Fact]
    public void DiscardReceiveAndSendCases_KeepWorking()
    {
        const string code = @"
            ch <- ChannelCreateBounded(4)
            ChannelSend(ch, 7)

            select {
                case _ from ch -> {
                    PrintLine(""discarded"")
                }
                default -> {
                    PrintLine(""receive-default"")
                }
            }

            sendCh <- ChannelCreateBounded(1)
            select {
                case sendCh <- 42 -> {
                    PrintLine(""sent"")
                }
                default -> {
                    PrintLine(""send-default"")
                }
            }

            Assert.Equal(42, ChannelReceive(sendCh))
            ChannelDispose(ch)
            ChannelDispose(sendCh)
        ";

        Assert.Equal("discarded\nsent", CompileAndRun(code));
    }

    private static string CompileAndRun(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        var originalOut = Console.Out;
        using var stringWriter = new StringWriter();
        Console.SetOut(stringWriter);

        try
        {
            Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter)();

            // 编译横幅（[编译信息] 等）不是用例输出，断言前剔除。
            var lines = stringWriter.ToString()
                .Replace("\r\n", "\n")
                .Split('\n')
                .Where(line => !line.StartsWith("[编译信息]", StringComparison.Ordinal) &&
                               !line.StartsWith("[DEBUG]", StringComparison.Ordinal));
            return string.Join("\n", lines).Trim();
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }
}
