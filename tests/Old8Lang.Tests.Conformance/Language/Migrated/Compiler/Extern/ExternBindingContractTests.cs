using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Extern;

/// <summary>
/// 原生 extern 符号解析时点与错误码的三模式契约（Todo「原生 extern 符号解析时点不一」收口）。
/// </summary>
/// <remarks>
/// 契约裁决：三种模式都在**首次调用**时解析原生符号，缺符号统一抛可捕获的
/// <c>METHOD_NOT_FOUND_ERROR</c>，缺库 / 库格式错误统一抛可捕获的 <c>IO_ERROR</c>。
/// 因此「只声明不调用」在三种模式下都不报错。
/// </remarks>
public class ExternBindingContractTests
{
    private static readonly string NativeLibraryName = OperatingSystem.IsWindows()
        ? "msvcrt.dll"
        : OperatingSystem.IsMacOS()
            ? "libc.dylib"
            : "libc.so.6";

    private static readonly string MissingLibraryName = OperatingSystem.IsWindows()
        ? "no_such_library_old8lang_test.dll"
        : OperatingSystem.IsMacOS()
            ? "no_such_library_old8lang_test.dylib"
            : "no_such_library_old8lang_test.so";

    private static void RunAllThreeModes(string code)
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);

        var ilInterpreter = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(
            ilInterpreter.Build(code), "extern_binding_contract", ilInterpreter);
        ilAction();

        var vm = new VM(new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
        vm.Execute();
    }

    [Fact]
    public void MissingSymbol_DeclaredButNotCalled_AllModesProceed()
    {
        // 仅声明缺符号、不调用：三种模式都正常执行后续语句（解释器不再在导入阶段报错）。
        RunAllThreeModes($$"""
            extern "{{NativeLibraryName}}" func no_such_symbol_old8lang_test_98765() -> int
            marker <- 1
            Assert.Equal(1, marker)
            """);
    }

    [Fact]
    public void MissingLibrary_DeclaredButNotCalled_AllModesProceed()
    {
        RunAllThreeModes($$"""
            extern "{{MissingLibraryName}}" func abs(x:int) -> int
            marker <- 2
            Assert.Equal(2, marker)
            """);
    }

    [Fact]
    public void MissingSymbol_Called_ThrowsCatchableMethodNotFoundInAllModes()
    {
        RunAllThreeModes($$"""
            caught <- "none"
            extern "{{NativeLibraryName}}" func no_such_symbol_old8lang_test_98765() -> int
            try {
                caught <- no_such_symbol_old8lang_test_98765()
            } catch (e) {
                caught <- e.ErrorCode
            }
            Assert.Equal("METHOD_NOT_FOUND_ERROR", caught)
            """);
    }

    [Fact]
    public void MissingLibrary_Called_ThrowsCatchableIoErrorInAllModes()
    {
        RunAllThreeModes($$"""
            caught <- "none"
            extern "{{MissingLibraryName}}" func abs(x:int) -> int
            try {
                caught <- abs(-1)
            } catch (e) {
                caught <- e.ErrorCode
            }
            Assert.Equal("IO_ERROR", caught)
            """);
    }

    [Fact]
    public void MalformedLibrary_Called_ThrowsCatchableIoErrorInAllModes()
    {
        // 库格式错误（把文本文件当动态库加载）诊断不回归：仍是 IO_ERROR，不泄漏宿主异常。
        var fakeLibrary = Path.Combine(Path.GetTempPath(), $"old8lang_not_a_library_{Guid.NewGuid():N}.dylib");
        File.WriteAllText(fakeLibrary, "this is not a shared library");

        try
        {
            RunAllThreeModes($$"""
                caught <- "none"
                extern "{{fakeLibrary.Replace("\\", "/")}}" func abs(x:int) -> int
                try {
                    caught <- abs(-1)
                } catch (e) {
                    caught <- e.ErrorCode
                }
                Assert.Equal("IO_ERROR", caught)
                """);
        }
        finally
        {
            File.Delete(fakeLibrary);
        }
    }

    [Fact]
    public void ValidSymbol_Called_AllModesReturnSameResult()
    {
        RunAllThreeModes($$"""
            extern "{{NativeLibraryName}}" func abs(x:int) -> int
            Assert.Equal(42, abs(-42))
            """);
    }
}
