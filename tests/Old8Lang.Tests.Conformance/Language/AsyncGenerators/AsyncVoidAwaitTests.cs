using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.AsyncGenerators;

/// <summary>
/// T13 回归：await 无返回值异步函数产生 void，与语言 null 区分；
/// `??` 对 void 结果不触发右侧，显式 `return null` 仍按语言 null 处理。
/// </summary>
public class AsyncVoidAwaitTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "async_void_await", ilInterp);
        ilAction();

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
    }

    private const string VoidVersusNullCode = """
        counter <- 0

        async func fallThrough() {
            counter <- counter + 1
        }

        async func bareReturn() {
            return
        }

        async func annotatedVoid() -> void {
            return
        }

        async func explicitNull() {
            return null
        }

        async func relayVoid() {
            return await bareReturn()
        }

        a <- await fallThrough()
        b <- await bareReturn()
        c <- await annotatedVoid()
        d <- await explicitNull()
        e <- await relayVoid()

        ra <- a ?? "rhsA"
        rb <- b ?? "rhsB"
        rc <- c ?? "rhsC"
        rd <- d ?? "rhsD"
        re <- e ?? "rhsE"

        // 无返回值路径均为 void，右侧不参与求值
        Assert.Equal("", ra.ToStr())
        Assert.Equal("", rb.ToStr())
        Assert.Equal("", rc.ToStr())
        Assert.Equal("", re.ToStr())

        // 显式 return null 仍是语言 null，右侧生效
        Assert.Equal("rhsD", rd)

        // 只有 fallThrough 的同步段执行过一次
        Assert.Equal(1, counter)
        """;

    private const string VoidAwaitPassedToFunctionCode = """
        async func noValue(tag) {
            PrintLine(tag)
        }

        func reveal(value) -> string {
            return value.ToStr()
        }

        v <- await noValue("V")
        // void 以空值形态作为参数传递，不变成语言 null
        Assert.Equal("", reveal(v))
        """;

    [Fact]
    public void AwaitVoid_IsDistinctFromNull_AcrossThreeModes()
    {
        RunAllThreeModes(VoidVersusNullCode);
    }

    [Fact]
    public void AwaitVoid_AsArgument_StaysVoid_AcrossThreeModes()
    {
        RunAllThreeModes(VoidAwaitPassedToFunctionCode);
    }
}
