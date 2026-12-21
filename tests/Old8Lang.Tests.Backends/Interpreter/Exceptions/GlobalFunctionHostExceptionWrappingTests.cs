using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Interpreter.Exceptions;

/// <summary>
/// 解释器全局函数调用边界的宿主异常包装：全局函数直接调用 .NET API（并发原语、反射等），
/// 宿主 <see cref="ArgumentException"/> 原先会逃出解释器导致脚本被未处理异常终止，
/// 语言 try/catch 抓不到。现在与实例方法的 Old8Exception 路径、VM 的全局函数边界一致，
/// 包装成可捕获的 INVALID_OPERATION_ERROR。
/// </summary>
public class GlobalFunctionHostExceptionWrappingTests
{
    [Theory]
    [InlineData("MutexTryLock(42, 10)", "MutexTryLock", "Mutex ID 42 不存在")]
    [InlineData("Cancel(42)", "Cancel", "取消令牌源 ID 42 不存在")]
    [InlineData("ChannelCreateBounded(0)", "ChannelCreateBounded", "通道容量必须大于等于1")]
    [InlineData("SemaphoreCreate(-1, 5)", "SemaphoreCreate", "信号量参数无效")]
    [InlineData("CyclicBarrierCreate(0)", "CyclicBarrierCreate", "参与者数量必须大于0")]
    [InlineData("CountDownLatchCreate(-1)", "CountDownLatchCreate", "计数不能为负数")]
    public void HostExceptionFromGlobalFunction_IsWrappedAsLanguageError(
        string call, string functionName, string hostMessagePart)
    {
        // Arrange
        var interpreter = new LangInterpreter();

        // Act
        var error = Assert.Throws<InvalidOperationError>(() =>
            interpreter.Build(call).Run(interpreter.Manager));

        // Assert：错误码与措辞与 VM 全局函数边界一致，宿主异常类型名不外泄
        Assert.Equal("INVALID_OPERATION_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.StartsWith($"调用全局函数 {functionName} 时发生错误: ", error.OriginalMessage);
        Assert.Contains(hostMessagePart, error.OriginalMessage);
        Assert.DoesNotContain("Old8Lang.AST.Expression.Value", error.OriginalMessage);
    }

    [Theory]
    [InlineData("MutexTryLock(42, 10)")]
    [InlineData("Cancel(42)")]
    [InlineData("ChannelCreateBounded(0)")]
    [InlineData("SemaphoreCreate(-1, 5)")]
    [InlineData("CyclicBarrierCreate(0)")]
    [InlineData("CountDownLatchCreate(-1)")]
    public void HostExceptionFromGlobalFunction_IsCatchableByLanguageTryCatch(string call)
    {
        // Arrange
        var code = $$"""
            caught <- 0
            message <- ""
            try {
                {{call}}
            } catch (e) {
                caught <- caught + 1
                message <- e.ToStr()
            }
            """;
        var interpreter = new LangInterpreter();

        // Act
        interpreter.Build(code).Run(interpreter.Manager);

        // Assert：进入 catch 且拿到结构化错误消息，脚本没有被未处理异常终止
        Assert.Equal(1, Assert.IsType<IntLangValue>(
            interpreter.Manager.GetValue(new LangId("caught"))).Value);
        var message = Assert.IsType<StringLangValue>(interpreter.Manager.GetValue(new LangId("message"))).Value;
        Assert.StartsWith("调用全局函数 ", message);
        Assert.Contains("时发生错误: ", message);
    }

    [Fact]
    public void LanguageErrorFromGlobalFunction_IsNotDoubleWrapped()
    {
        // Arrange：Range 自己抛的是语言级错误（非宿主异常），包装层必须原样透传
        var interpreter = new LangInterpreter();

        // Act
        var error = Assert.Throws<InvalidOperationError>(() =>
            interpreter.Build("values <- Range(1, 10, 0)").Run(interpreter.Manager));

        // Assert
        Assert.Equal("Range 的 step 不能为 0", error.OriginalMessage);
    }

    [Fact]
    public void Sleep_AcceptsFractionalMilliseconds()
    {
        // IL 侧 conv.i4、VM 侧 Convert.ToInt32 都能接受小数；解释器原先抛宿主
        // InvalidCastException（Sleep(1.5)）。现在按 int 口径取整，三种模式都正常返回。
        // Arrange
        var code = """
            finished <- false
            try {
                Sleep(1.5)
                finished <- true
            } catch (e) {
                finished <- false
            }
            """;
        var interpreter = new LangInterpreter();

        // Act
        interpreter.Build(code).Run(interpreter.Manager);

        // Assert
        Assert.True(Assert.IsType<BoolLangValue>(
            interpreter.Manager.GetValue(new LangId("finished"))).Value);
    }
}
