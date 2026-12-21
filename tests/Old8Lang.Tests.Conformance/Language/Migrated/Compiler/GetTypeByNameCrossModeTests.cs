using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 按名取类型值 <c>GetType("X")</c> 的跨模式回归（changes/Todo.md 批次 43）。
/// </summary>
/// <remarks>
/// 裁决沿用解释器既有语义：<c>GetType("User")</c> / <c>GetType("int")</c> 返回类型值，
/// 打印为该类型名、<c>.Name</c> 同值、可继续调用 <c>IsPrimitive()</c>；未知类型名三模式统一
/// <c>INVALID_OPERATION_ERROR</c> 且可被 <c>try/catch</c> 捕获。此前 IL/VM 在把类型值作为
/// 模块/静态类桥接实参时会二次求值并报「类型表达式求值失败」，本组用例锁定该修复。
/// </remarks>
public class GetTypeByNameCrossModeTests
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
            Old8Lang.Compiler.Compiler.Compile(ast, "gettype_by_name", interpreter)();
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
        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void GetTypeByName_UserClassAndBuiltin_UseLanguageTypeValuesInAllModes()
    {
        const string code = """
            class User { }
            u <- User()
            PrintLine(TypeOf(u).Name)
            PrintLine(GetType("User"))
            PrintLine(GetType("User").Name)
            PrintLine(GetType("int"))
            PrintLine(GetType("int").Name)
            PrintLine(GetType("int").IsPrimitive())
            PrintLine(TypeOf(1).Name)
            """;

        AssertSameOutputInAllModes(code, "User\nUser\nUser\nInt\nInt\ntrue\nInt");
    }

    [Fact]
    public void GetTypeByName_UnknownType_IsCatchableLanguageErrorInAllModes()
    {
        const string code = """
            class User { }
            try {
                PrintLine(GetType("NoSuchType"))
            } catch (e) {
                PrintLine("caught:" + e.ErrorCode)
            }
            """;

        AssertSameOutputInAllModes(code, "caught:INVALID_OPERATION_ERROR");
    }

    [Fact]
    public void GetTypeByName_InvalidArgument_IsCatchableLanguageErrorInAllModes()
    {
        // 非字符串实参（含 null）统一「类型名必须是字符串」；空串按未知类型名处理，
        // 三模式都是可捕获的 INVALID_OPERATION_ERROR（IL 不再生成无效程序）。
        const string code = """
            try {
                PrintLine(GetType(123))
            } catch (e) {
                PrintLine("caught:" + e.ErrorCode)
            }
            try {
                PrintLine(GetType(null))
            } catch (e) {
                PrintLine("caught:" + e.ErrorCode)
            }
            try {
                PrintLine(GetType(""))
            } catch (e) {
                PrintLine("caught:" + e.ErrorCode)
            }
            """;

        AssertSameOutputInAllModes(code,
            "caught:INVALID_OPERATION_ERROR\ncaught:INVALID_OPERATION_ERROR\ncaught:INVALID_OPERATION_ERROR");
    }

    [Fact]
    public void GetTypeByName_TypeValueAsModuleBridgeArgument_ReachesHostInAllModes()
    {
        // 类型值经过模块/静态类桥接（IL 会先把实参求值成运行期值再交回解释器执行）时
        // 不得再按待求值类型表达式回算；这里由宿主实参校验给出统一的 ARGUMENT_ERROR。
        var target = Path.Combine(Path.GetTempPath(), "old8lang_batch43_gettype.csv")
            .Replace("\\", "/");
        var code = $$"""
            import "Csv"
            class User { }
            try {
                Csv.WriteCsv("{{target}}", GetType("User"))
            } catch (e) {
                PrintLine("caught:" + e.ErrorCode)
            }
            """;

        AssertSameOutputInAllModes(code, "caught:ARGUMENT_ERROR");
    }
}
