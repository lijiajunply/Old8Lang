using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// Todo 773 收口回归：<c>Spawn</c> 非函数实参与 <c>Assert</c> 断言失败的三模式口径。
/// - <c>Spawn(42)</c> 原先解释器抛 TYPE_ERROR、IL 生成无效 IL（CLR 层报错）、虚拟机静默创建线程；
///   现在三种模式都抛可被语言级 try/catch 捕获的 TYPE_ERROR，且脚本继续执行。
/// - <c>Assert(false, "x")</c> 是断言失败路径（<c>Assert(actual, expected)</c> 比较不相等），
///   三种模式都抛可捕获的 ASSERTION_ERROR。
/// </summary>
public class SpawnAndAssertArgumentContractCrossModeTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "spawn_assert_contract", ilInterp);
        ilAction();

        var vm = new VM(new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
        vm.Execute();
    }

    [Fact]
    public void Spawn_NonFunctionArgument_ThrowsCatchableTypeErrorInAllModes()
    {
        RunAllThreeModes("""
            caught <- "none"
            try {
                Spawn(42)
            } catch (e) {
                caught <- e.ErrorCode
            }
            Assert.Equal("TYPE_ERROR", caught)
            """);
    }

    [Fact]
    public void Assert_MismatchedValues_ThrowsCatchableAssertionErrorInAllModes()
    {
        RunAllThreeModes("""
            caught <- "none"
            try {
                Assert(false, "x")
            } catch (e) {
                caught <- e.ErrorCode
            }
            Assert.Equal("ASSERTION_ERROR", caught)
            """);
    }

    [Fact]
    public void InvalidSpawnAndFailedAssert_DoNotStopScriptInAllModes()
    {
        // 与批次 15 探针一致：两个入口各被捕获一次后，脚本继续执行到结尾。
        RunAllThreeModes("""
            caught <- 0
            try {
                Spawn(42)
            } catch (e) {
                caught <- caught + 1
            }
            try {
                Assert(false, "x")
            } catch (e) {
                caught <- caught + 1
            }
            Assert.Equal(2, caught)
            """);
    }

    [Fact]
    public void Spawn_FunctionTarget_StillWorksInAllModes()
    {
        // 校验改动没有误伤合法入口：函数目标仍能创建线程、启动并取回返回值。
        RunAllThreeModes("""
            func doubleIt(v:int) -> int {
                return v * 2
            }
            task <- Spawn(doubleIt, 21)
            task.Start()
            Assert.Equal(42, task.Join())
            """);
    }
}
