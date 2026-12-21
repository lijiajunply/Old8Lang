using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 两处语法边界的三模式契约：<c>() -&gt; void</c> 空 lambda（裸 void 归一为 void 字面量）
/// 与字面量接收者方法调用（<c>42.ToStr()</c>）在解释器 / IL / 虚拟机下一致。
/// </summary>
public class VoidLiteralAndLiteralReceiverCrossModeTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            bytecode.WriteTo(writer);
        ms.Position = 0;
        using var reader = new BinaryReader(ms);
        var reloaded = BytecodeFile.ReadFrom(reader);
        new VM(reloaded).Execute();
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
