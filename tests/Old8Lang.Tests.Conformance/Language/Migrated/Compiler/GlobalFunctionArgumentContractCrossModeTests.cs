using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// R3 探针回归：全局函数非法实参与 lock 包装器成员的三模式口径。
/// - ToObj 非字符串实参统一抛可捕获的 TYPE_ERROR，不再返回 null / 抛 CLR 异常
/// - Lock(...) 未列出的成员转发给内部值，与解释器 ToStr 等成员集合一致
/// - Len / Sleep / GetType 等探针函数在三种模式下结论一致
/// </summary>
public class GlobalFunctionArgumentContractCrossModeTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "global_fn_contract", ilInterp);
        ilAction();

        var vm = new VM(new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
        vm.Execute();
    }

    [Fact]
    public void ToObj_NonStringArgument_ThrowsCatchableTypeErrorInAllModes()
    {
        // 解释器原先抛 TypeError，IL 抛 CLR InvalidOperationException，VM 静默返回 null；
        // 现在三者都抛可捕获的 TYPE_ERROR。
        RunAllThreeModes("""
            caught <- "none"
            try {
                ToObj(42)
            } catch (e) {
                caught <- e.ErrorCode
            }
            Assert.Equal("TYPE_ERROR", caught)
            """);
    }

    [Fact]
    public void ToObj_StringArgument_StillDeserializesInAllModes()
    {
        RunAllThreeModes("""
            obj <- ToObj("{\"a\": 1}")
            Assert.Equal(1, obj["a"])
            """);
    }

    [Fact]
    public void LockedVariable_ForwardsUnlistedMembersToInnerValueInAllModes()
    {
        // 解释器把 ToStr / ToUpper / Length / Substring 等未列出的成员转发给内部值，
        // IL 与 VM 现在走同一动态成员分派。
        RunAllThreeModes("""
            Assert.Equal("abc", Lock("abc").ToStr())
            Assert.Equal("5", Lock(5).ToStr())
            Assert.Equal("ABC", Lock("abc").ToUpper())
            Assert.Equal(3, Lock("abc").Length())
            Assert.Equal("bc", Lock("abc").Substring(1))
            """);
    }

    [Fact]
    public void LockedVariable_AtomicMembers_KeepWorkingInAllModes()
    {
        RunAllThreeModes("""
            counter <- Lock(1)
            Assert.Equal(7, counter.Add(6))
            Assert.Equal(8, counter.Increment())
            Assert.Equal(7, counter.Decrement())
            counter.Set(42)
            Assert.Equal(42, counter.Get())
            Assert.Equal(43, counter.Update((current) -> current + 1))
            """);
    }

    [Fact]
    public void Len_NonCollectionArgument_ThrowsInvalidOperationInInterpreterAndVm()
    {
        const string code = """
            caught <- "none"
            try {
                Len(42)
            } catch (e) {
                caught <- e.ErrorCode
            }
            Assert.Equal("INVALID_OPERATION_ERROR", caught)
            """;

        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var vm = new VM(new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
        vm.Execute();

        // IL 在编译期按静态类型拒绝同一调用（既有约定：静态可判定的类型错误不推迟到运行期）。
        var ilInterp = new LangInterpreter();
        var error = Assert.ThrowsAny<Old8Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "len_contract", ilInterp)());
        Assert.Equal(InvalidOperationError.ErrorCode, error.ErrorCode);
    }

    [Fact]
    public void Sleep_NumericArgument_IsAcceptedInAllModes()
    {
        // 解释器原先对 double 直接强转 IntLangValue，抛不可捕获的 CLR InvalidCastException。
        RunAllThreeModes("""
            Sleep(1.5)
            Assert.True(true)
            """);
    }

    [Fact]
    public void GetType_UnknownTypeName_ThrowsInvalidOperationInInterpreterAndIl()
    {
        // 解释器报 INVALID_OPERATION_ERROR；IL 原先抛裸 CLR InvalidOperationException
        // （catch 变量读不到 ErrorCode），现在同样抛可捕获的语言错误。
        // VM 的类声明由 VM 自身的类元数据表管理，GetType 无法判定未知名字，暂未对齐（见报告）。
        const string code = """
            caught <- "none"
            try {
                GetType("NoSuchType")
            } catch (e) {
                caught <- e.ErrorCode
            }
            Assert.Equal("INVALID_OPERATION_ERROR", caught)
            """;

        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "gettype_contract", ilInterp);
        ilAction();
    }
}
