using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 字典单标识符迭代与元组切片/相等性的跨模式契约（以解释器行为为基准）。
/// </summary>
public class TupleAndDictionaryCrossModeContractTests
{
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
    public void DictionarySingleIdentifierIteration_YieldsKeyValuePairInAllModes()
    {
        // 单标识符字典迭代的循环变量是两个元素的键值对：[0] 键、[1] 值。
        // IL 原先把键字符串本身当作循环变量，pair[1] 越界（Todo 1696）。
        const string code = """
            d <- {"a": 10, "b": 20}
            collected <- ""
            for pair in d {
                Assert.Equal(2, pair.Length)
                Assert.Equal(true, pair == (pair[0], pair[1]))
                collected <- collected + pair[0] + ":" + pair[1].ToStr() + ";"
            }
            Assert.Equal("a:10;b:20;", collected)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void DictionarySingleIdentifierIteration_PrintsPairLikeInterpreterInAllModes()
    {
        // 键值对的显示形态与解释器一致：("a", 10)，而不是键字符串或带 [] 的数组。
        const string code = """
            d <- {"a": 10}
            for pair in d {
                Assert.Equal("(\"a\", 10)", pair.ToStr())
                Assert.Equal("a", pair[0])
                Assert.Equal(10, pair[1])
            }
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void TupleSlice_KeepsTupleShapeInAllModes()
    {
        // 元组切片仍产出元组：显示为 (…)，IL 原先退化成数组格式 […]，且 ToStr 不一致（Todo 1684）。
        const string code = """
            t <- (1, 2, 3, 4)
            Assert.Equal("(2, 3)", t[1:3].ToStr())
            Assert.Equal("(1, 3)", t[0:3:2].ToStr())
            Assert.Equal("(1)", t[0:1].ToStr())
            Assert.Equal(2, t[1:3].Length)
            Assert.Equal(2, t[1:3][0])
            Assert.Equal(3, t[1:3][1])
            text <- ("a", "b", "c")
            Assert.Equal("(\"a\", \"b\")", text[0:2].ToStr())
            Assert.Equal("b", text[0:2][1])
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void TupleSlice_DoesNotChangeArrayOrListDisplayInAllModes()
    {
        const string code = """
            arr <- [1, 2, 3, 4]
            Assert.Equal("[2, 3]", arr[1:3].ToStr())
            lst <- {1, 2, 3, 4}
            Assert.Equal("[2, 3]", lst[1:3].ToStr())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void TupleEquality_ComparesContentsInAllModes()
    {
        // IL 原先把值类型元组交给 ceq，长度相同、末元素不同也会得到 true（Todo 1690）。
        const string code = """
            Assert.Equal(false, (1, 2) == (1, 3))
            Assert.Equal(true, (1, 2) == (1, 2))
            Assert.Equal(false, (1, 2) == (1, 2, 3))
            Assert.Equal(false, (1, "a") == (1, "b"))
            Assert.Equal(true, (1, "a") == (1, "a"))
            Assert.Equal(false, ((1, 2), 3) == ((1, 2), 4))
            Assert.Equal(true, ((1, 2), 3) == ((1, 2), 3))
            Assert.Equal(true, (1, 2) != (1, 3))
            Assert.Equal(false, (1, 2) != (1, 2))
            """;

        RunAllThreeModes(code);
    }
}
