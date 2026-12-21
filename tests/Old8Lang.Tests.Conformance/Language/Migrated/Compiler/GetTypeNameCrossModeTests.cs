using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 值的 <c>.GetType()</c> 跨模式语义回归（changes/Todo.md）：
/// 语言层统一返回与全局 <c>TypeOf</c> 等价的类型值，<c>.Name</c> 给出语言类型名
/// （<c>Int</c> / <c>String</c> / <c>Bool</c> / <c>Double</c> / <c>Char</c> / <c>List</c> /
/// <c>Dictionary</c> / 用户类名），解释器/IL/VM 输出逐字一致。
/// </summary>
public class GetTypeNameCrossModeTests
{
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
            return writer.ToString().Trim();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunIl(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter)();
            return string.Join(
                "\n",
                writer.ToString()
                    .Split('\n')
                    .Where(line => !line.StartsWith("[编译信息]", StringComparison.Ordinal)))
                .Trim();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunVm(string code)
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));

        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            new VM(bytecode).Execute();
            return writer.ToString().Trim();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static void AssertSameOutputInAllModes(string code, string expected)
    {
        var interpreterOutput = RunInterpreter(code);
        var ilOutput = RunIl(code);
        var vmOutput = RunVm(code);

        Assert.Equal(expected, interpreterOutput);
        Assert.Equal(expected, ilOutput);
        Assert.Equal(expected, vmOutput);
    }

    [Fact]
    public void GetTypeName_PrimitiveAndUnionParams_MatchLanguageNamesInAllModes()
    {
        const string code = """
            func show(v: int | string | bool) -> string {
                return v.GetType().Name
            }
            func showInt(v: int) -> string {
                return v.GetType().Name
            }
            func showStr(v: string) -> string {
                return v.GetType().Name
            }
            func showBool(v: bool) -> string {
                return v.GetType().Name
            }
            func showDouble(v: double) -> string {
                return v.GetType().Name
            }
            func showChar(v: char) -> string {
                return v.GetType().Name
            }
            PrintLine(show(1) + "," + show("s") + "," + show(true))
            PrintLine(showInt(1) + "," + showStr("s") + "," + showBool(true) + "," + showDouble(1.5) + "," + showChar('c'))
            PrintLine(TypeOf(1).Name + "," + TypeOf("s").Name)
            """;

        AssertSameOutputInAllModes(code,
            "Int,String,Bool\nInt,String,Bool,Double,Char\nInt,String");
    }

    [Fact]
    public void GetTypeName_Collections_MatchLanguageNamesInAllModes()
    {
        const string code = """
            list <- {1, 2}
            dict <- {"a": 1}
            PrintLine(list.GetType().Name + "," + dict.GetType().Name)
            PrintLine(TypeOf(list).Name + "," + TypeOf(dict).Name)
            """;

        AssertSameOutputInAllModes(code, "List,Dictionary\nList,Dictionary");
    }

    [Fact]
    public void GetTypeName_UserClassInstance_UsesClassNameInAllModes()
    {
        const string code = """
            class Point {
                public x: int <- 0
                func Kind() -> string {
                    return this.GetType().Name
                }
            }
            p <- Point()
            PrintLine(p.GetType().Name)
            PrintLine(Point().GetType().Name)
            PrintLine(p.Kind())
            PrintLine(TypeOf(p).Name)
            """;

        AssertSameOutputInAllModes(code, "Point\nPoint\nPoint\nPoint");
    }

    [Fact]
    public void GetTypeName_UserDeclaredMethod_KeepsPrecedenceInAllModes()
    {
        const string code = """
            class Weird {
                func GetType() -> string {
                    return "custom"
                }
            }
            PrintLine(Weird().GetType())
            """;

        AssertSameOutputInAllModes(code, "custom");
    }
}
