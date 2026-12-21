using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// G1 回归：可空值类型用 object 承载（null 与装箱值），以及 IL 变量绑定身份/槽位保守合并。
/// 对应 Todo 确定性缺口 T01 / T02 / T05。
/// </summary>
public class NullableStorageRegressionTests
{
    private static void RunAllThreeModes(string code, string fileName)
    {
        var interp = new LangInterpreter();
        interp.Build(code, fileName).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code, fileName), fileName, ilInterp);
        ilAction();

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code, fileName));
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        vm.Execute();
    }

    private static Exception Unwrap(Exception exception)
    {
        while (exception is System.Reflection.TargetInvocationException { InnerException: not null } wrapper)
        {
            exception = wrapper.InnerException!;
        }

        return exception;
    }

    private static void AssertAllThreeModesThrowTypeMismatch(string code, string fileName)
    {
        var interp = new LangInterpreter();
        var interpreterError = Assert.ThrowsAny<Exception>(() =>
            interp.Build(code, fileName).Run(interp.Manager));
        Assert.Contains("类型不匹配", interpreterError.Message);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code, fileName), fileName, ilInterp);
        var ilError = Unwrap(Assert.ThrowsAny<Exception>(ilAction));
        Assert.Contains("类型不匹配", ilError.Message);

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code, fileName));
        var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile);
        var vmError = Assert.ThrowsAny<Exception>(vm.Execute);
        Assert.Contains("类型不匹配", vmError.Message);
    }

    [Fact]
    public void NullStartGlobal_ReadBeforeAndAfterFunctionWrite_AllModes()
    {
        const string code = """
            g <- null

            func setG() -> void {
                g <- 7
            }

            func readGPlain() -> object {
                return g
            }

            Assert.Equal(99, readGPlain() ?? 99)
            setG()
            Assert.Equal(7, readGPlain() ?? 99)
            """;

        RunAllThreeModes(code, "nullable_global_read.old8");
    }

    [Fact]
    public void FunctionLocal_WithAnnotation_DoesNotCollideWithTopLevelBinding_AllModes()
    {
        const string code = """
            func explode() -> int {
                x <- 1 / 0
                return x
            }

            x:int? <- null
            Assert.Equal(5, x ?? 5)
            """;

        RunAllThreeModes(code, "nullable_binding_identity.old8");
    }

    [Fact]
    public void NullableValueAnnotations_LocalParamReturn_AllModes()
    {
        const string code = """
            func noValue() -> int? {
                v:int? <- null
                return v
            }

            func valueOf(v: int?) -> int {
                return v ?? -1
            }

            Assert.Equal(7, noValue() ?? 7)
            Assert.Equal(-1, valueOf(null))
            Assert.Equal(9, valueOf(9))

            b:bool? <- null
            Assert.Equal(true, b ?? true)
            b <- false
            Assert.Equal(false, b ?? true)
            """;

        RunAllThreeModes(code, "nullable_value_matrix.old8");
    }

    [Fact]
    public void NullableCapturedClosure_WriteBackAndCoalesce_AllModes()
    {
        const string code = """
            func capture() -> int {
                v:int? <- null
                f <- () -> {
                    v <- 41
                    return (v ?? 0) + 1
                }
                r <- f()
                return r + (v ?? 0)
            }

            Assert.Equal(83, capture())
            """;

        RunAllThreeModes(code, "nullable_captured_closure.old8");
    }

    [Fact]
    public void NullableParamAndGlobal_WriteThenRead_AllModes()
    {
        const string code = """
            func paramCase(n:int?) -> int {
                n <- 41
                return n ?? 0
            }

            g:int? <- null
            func globalWriteRead() -> int {
                g <- 7
                return g ?? 0
            }

            Assert.Equal(41, paramCase(null))
            Assert.Equal(7, globalWriteRead())
            Assert.Equal(7, g ?? -1)
            """;

        RunAllThreeModes(code, "nullable_write_then_read.old8");
    }

    [Fact]
    public void NonNullableValue_AssignedNull_ThrowsTypeMismatch_AllModes()
    {
        AssertAllThreeModesThrowTypeMismatch("""
            n:int <- null
            """, "nullable_nonnull_null.old8");
    }

    [Fact]
    public void NullableValue_AssignedWrongType_ThrowsTypeMismatch_AllModes()
    {
        AssertAllThreeModesThrowTypeMismatch("""
            bad:int? <- "text"
            """, "nullable_bad_type.old8");
    }
}
