using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Functions;

/// <summary>
/// IL 重载选择按实参静态类型精确匹配的回归：
/// double 实参不能落到 int 专用重载（会被截断），应回退泛型；
/// int 实参仍命中 int 专用重载，int 实参可无损放宽到 double 专用重载。
/// int/string 实参命中非泛型专用重载在三种模式下一致。
/// </summary>
public class OverloadResolutionByArgumentTypeTests
{
    private const string OverloadProgram = """
        func process<T>(value:T) -> string {
            return "generic: " + value.ToStr()
        }
        func process(value:int) -> string {
            return "int: " + value.ToStr()
        }
        func process(value:string) -> string {
            return "string: " + value
        }
        """;

    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    }

    [Fact]
    public void DoubleArgument_PrefersGenericOverIntSpecialized_AcrossAllThreeModes()
    {
        // 修复前 IL 输出 int: 3（double 被截断进 int 重载），与解释器/VM 的 generic: 3.14 不一致。
        RunAllThreeModes(OverloadProgram + """

            Assert.Equal("generic: 3.14", process(3.14))
            Assert.Equal("generic: 2.5", process(2.5))
            """);
    }

    [Fact]
    public void IntAndStringArguments_HitSpecializedOverloads_AcrossAllThreeModes()
    {
        RunAllThreeModes(OverloadProgram + """

            Assert.Equal("int: 42", process(42))
            Assert.Equal("string: x", process("x"))
            """);
    }

    [Fact]
    public void DoubleArgument_WithOnlyIntAndStringSpecialized_FallsBackToGeneric_AcrossAllModes()
    {
        // 相邻形态：没有泛型时 IL 原先也会把 double 截断进 int 重载。
        RunAllThreeModes("""
            func pick<T>(value:T) -> string {
                return "generic: " + value.ToStr()
            }
            func pick(value:int) -> string {
                return "int: " + value.ToStr()
            }
            func pick(value:string) -> string {
                return "string: " + value
            }

            Assert.Equal("generic: 3.14", pick(3.14))
            """);
    }

    [Fact]
    public void IntArgument_WidensToDoubleSpecialized_AcrossAllThreeModes()
    {
        // int 实参进 double 形参是无损放宽，三模式一致。
        RunAllThreeModes("""
            func dbl(value:double) -> string {
                return "double: " + value.ToStr()
            }

            Assert.Equal("double: 7", dbl(7))
            """);
    }

    [Fact]
    public void DoubleArgument_WithOnlyIntSpecialized_ThrowsTypeError_AcrossAllModes()
    {
        // 没有匹配重载时，三模式都应按类型错误处理，而不是把 3.14 截断成 3。
        const string code = """
            func only(value:int) -> int {
                return value
            }

            only(3.14)
            """;

        var interpreter = new LangInterpreter();
        var interpreterError = Assert.ThrowsAny<Old8Exception>(() =>
            interpreter.Build(code).Run(interpreter.Manager));
        Assert.Contains("类型不匹配", interpreterError.Message);

        var ilInterpreter = new LangInterpreter();
        var compiled = Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter);
        var ilError = Assert.ThrowsAny<Old8Exception>(() => compiled());
        Assert.Contains("类型不匹配", ilError.Message);

        var vm = new VM(new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
        var vmError = Assert.ThrowsAny<Old8Exception>(() => vm.Execute());
        Assert.Contains("类型不匹配", vmError.Message);
    }
}
