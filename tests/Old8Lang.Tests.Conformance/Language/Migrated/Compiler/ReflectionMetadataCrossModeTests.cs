using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 反射元数据跨模式一致性回归（changes/Todo.md 1752/1757/1768）：
/// 函数对象、全局函数 parameters、继承字段在解释器/IL/VM 输出逐字一致。
/// </summary>
public class ReflectionMetadataCrossModeTests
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
    public void GetFunctionInfo_GlobalFunction_ExposesParametersInAllModes()
    {
        const string code = """
            info <- GetFunctionInfo("PrintLine")
            PrintLine(info["name"].ToStr() + "|" + info["type"].ToStr() + "|" + info["parameters"].Count().ToStr() + "|" + info["parameters"][0]["name"].ToStr() + "|" + info["parameters"][0]["type"].ToStr())
            """;

        AssertSameOutputInAllModes(code, "PrintLine|global_function|1|values|object");
    }

    [Fact]
    public void GetFunctionInfo_NamedFunctionValue_ReportsUserFunctionInAllModes()
    {
        const string code = """
            func add(a:int, b:string) -> int {
                return a
            }
            info <- GetFunctionInfo(add)
            PrintLine(info["name"].ToStr() + "|" + info["type"].ToStr() + "|" + info["parameters"].ToStr() + "|" + info["parameterCount"].ToStr() + "|" + info["hasDefaultParams"].ToStr() + "|" + info["isGeneric"].ToStr())
            """;

        AssertSameOutputInAllModes(code, "add|user_function|[\"a\", \"b\"]|2|false|false");
    }

    [Fact]
    public void GetFunctionInfo_LambdaValue_ReportsLambdaInAllModes()
    {
        const string code = """
            doubled <- (x:int) -> x * 2
            info <- GetFunctionInfo(doubled)
            PrintLine(info["name"].ToStr() + "|" + info["type"].ToStr() + "|" + info["parameters"].ToStr() + "|" + info["parameterCount"].ToStr() + "|" + info["hasDefaultParams"].ToStr() + "|" + info["isGeneric"].ToStr())
            """;

        AssertSameOutputInAllModes(code, "<lambda>|user_function|[\"x\"]|1|false|false");
    }

    [Fact]
    public void GetFunctionInfo_ClassMethod_ReportsClassMethodInAllModes()
    {
        const string code = """
            class Person {
                public func greet() -> string {
                    return "hi"
                }
            }
            p <- Person()
            info <- GetFunctionInfo(p, "greet")
            PrintLine(info["name"].ToStr() + "|" + info["type"].ToStr() + "|" + info["className"].ToStr() + "|" + info["parameterCount"].ToStr() + "|" + info["isStatic"].ToStr() + "|" + info["isPublic"].ToStr())
            """;

        AssertSameOutputInAllModes(code, "greet|class_method|Person|0|false|true");
    }

    [Fact]
    public void GetTypeInfo_InheritedFields_FollowParentFirstOrderInAllModes()
    {
        const string code = """
            class Animal {
                public name:string <- ""
            }
            class Dog extends Animal {
                public age:int <- 0
            }
            ti <- GetTypeInfo("Dog")
            fields <- ti["fields"]
            PrintLine(fields.Count().ToStr() + "|" + fields.ToStr())
            """;

        AssertSameOutputInAllModes(code, "2|[\"name\", \"age\"]");
    }
}
