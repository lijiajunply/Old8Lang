
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 两处语法边界的三模式契约：<c>() -&gt; void</c> 空 lambda（裸 void 归一为 void 字面量）
/// 与字面量接收者方法调用（<c>42.ToStr()</c>）在解释器 / IL / 虚拟机下一致。
/// </summary>
public class VoidLiteralAndLiteralReceiverCrossModeTests
{
    private static void RunAllThreeModes(string code)
    {
        MigratedConformanceBridge.VerifyAllModes(code);
    }

    [Fact]
    public void EmptyLambdaWithVoidBody_BindsAndCallsAcrossAllThreeModes()
    {
        RunAllThreeModes("""
            doNothing <- () -> void
            counter <- 0
            doNothing()
            result <- counter
            Assert.Equal(0, result)
            """);
    }

    [Fact]
    public void ReturnVoidInNamedFunction_WorksAcrossAllThreeModes()
    {
        RunAllThreeModes("""
            func nothing() -> void {
                return void
            }

            nothing()
            Assert.True(true)
            """);
    }

    [Fact]
    public void LiteralReceiverMethodCalls_WorkAcrossAllThreeModes()
    {
        RunAllThreeModes("""
            Assert.Equal("42", 42.ToStr())
            Assert.Equal("1.5", 1.5.ToStr())
            Assert.Equal("42", 42.0.ToStr())
            Assert.Equal("a", "a".ToStr())
            Assert.Equal("true", true.ToStr())
            """);
    }
}
