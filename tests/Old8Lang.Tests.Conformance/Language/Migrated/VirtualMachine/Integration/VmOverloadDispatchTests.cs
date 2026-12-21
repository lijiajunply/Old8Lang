using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.VirtualMachine.Integration;

/// <summary>
/// 批 19 的 VM 重载分派回归：同名泛型函数与非泛型专用重载共存时，
/// 实参类型精确命中专用重载的调用必须走专用重载，只有命中不了才回退到泛型；
/// 显式类型参数调用仍固定走泛型。分派口径与解释器 / IL 一致。
/// </summary>
public class VmOverloadDispatchTests
{
    private static string Normalize(StringWriter writer) =>
        writer.ToString().Trim().Replace("\r\n", "\n");

    private static string RunInterpreter(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            ast.Run(interpreter.Manager);
            return Normalize(writer);
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunIl(string code)
    {
        var interpreter = new LangInterpreter();
        var action = Old8Lang.Compiler.Compiler.Compile(
            interpreter.Build(code), "test", interpreter);

        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return Normalize(writer);
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunVm(string code)
    {
        var interpreter = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(interpreter.Build(code));

        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            new VM(bytecode).Execute();
            return Normalize(writer);
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static void AssertThreeModesAgree(string code)
    {
        var interpreterOutput = RunInterpreter(code);
        var ilOutput = RunIl(code);
        var vmOutput = RunVm(code);

        Assert.Equal(interpreterOutput, ilOutput);
        Assert.Equal(interpreterOutput, vmOutput);
    }

    [Fact]
    public void GenericAndDedicatedOverloads_DedicatedWinsOnExactTypeMatch()
    {
        const string code = """
            func process<T>(value:T) -> string {
                return "generic: " + value.ToStr()
            }

            func process(value:int) -> string {
                return "int: " + value.ToStr()
            }

            func process(value:string) -> string {
                return "string: " + value
            }

            // 显式类型参数固定走泛型；省略类型参数时按实参类型命中专用重载
            PrintLine(process<int>(42))
            PrintLine(process(42))
            PrintLine(process<string>("test"))
            PrintLine(process("test"))
            """;

        AssertThreeModesAgree(code);
        Assert.Equal("generic: 42\nint: 42\ngeneric: test\nstring: test", RunVm(code));
    }

    [Fact]
    public void DedicatedOnlyOverloads_DispatchByParameterTypesAndCount()
    {
        const string code = """
            func pick(value:int) -> string {
                return "int: " + value.ToStr()
            }

            func pick(value:string) -> string {
                return "string: " + value
            }

            func pick(a:int, b:int) -> string {
                return "two: " + (a + b).ToStr()
            }

            PrintLine(pick(7))
            PrintLine(pick("hi"))
            PrintLine(pick(2, 3))
            """;

        AssertThreeModesAgree(code);
        Assert.Equal("int: 7\nstring: hi\ntwo: 5", RunVm(code));
    }
}
