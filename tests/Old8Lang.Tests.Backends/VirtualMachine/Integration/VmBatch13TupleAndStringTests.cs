using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.VirtualMachine.Integration;

/// <summary>
/// 虚拟机元组表示与字符串重复的回归用例。
/// </summary>
/// <remarks>
/// 锁定三处「解释器 / IL 正常、虚拟机出错」的缺陷：
/// <list type="number">
/// <item>嵌套元组深层索引：虚拟机把 <c>((1, 2), 3)</c> 的内层元组沿右嵌套脊摊平成 <c>Int</c>，
/// <c>nestedT[0][0]</c> 报「无法对类型 Int 执行索引访问」。</item>
/// <item><c>Tuple.ToDict()</c>：同样的摊平让 <c>(("a", 1), ("b", 2))</c> 的末元素对子被展开成
/// <c>pair, "b", 2</c>，宿主抛「ToDict 要求列表元素是键值对」。</item>
/// <item>字符串重复：虚拟机乘法只处理数值，<c>"abc" * 3</c> 报「无法对类型 String 和 Int 执行乘法」。</item>
/// </list>
/// 每个用例同时执行解释器与虚拟机，断言两边输出一致且等于期望值。
/// </remarks>
[Collection("Sequential")]
public class VmBatch13TupleAndStringTests
{
    /// <summary>
    /// 分别在解释器与虚拟机下执行同一段代码，返回捕获到的标准输出。
    /// </summary>
    private static string Execute(string code, bool useVirtualMachine)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        var originalOut = Console.Out;
        using var writer = new StringWriter();
        Console.SetOut(writer);
        try
        {
            if (useVirtualMachine)
            {
                var bytecodeFile = new BytecodeCompiler().Compile(ast);
                new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
            }
            else
            {
                ast.Run(interpreter.Manager);
            }

            return writer.ToString().Trim().Replace("\r\n", "\n");
        }
        finally
        {
            Console.SetOut(originalOut);
        }
    }

    /// <summary>
    /// 断言解释器与虚拟机输出都等于期望值（解释器作为基线）。
    /// </summary>
    private static void AssertBothModes(string code, string expected)
    {
        var interpreterOutput = Execute(code, useVirtualMachine: false);
        Assert.Equal(expected, interpreterOutput);
        Assert.Equal(expected, Execute(code, useVirtualMachine: true));
    }

    [Fact]
    public void NestedTuple_DeepIndex_ReadsInnerTuple()
    {
        AssertBothModes(
            """
            nestedT <- ((1, 2), 3)
            PrintLine(nestedT[0][0].ToStr())
            PrintLine(nestedT[0][1].ToStr())
            PrintLine(nestedT[1].ToStr())
            PrintLine(nestedT.Count().ToStr())
            PrintLine(nestedT.ToStr())
            """,
            "1\n2\n3\n2\n((1, 2), 3)");
    }

    [Fact]
    public void TripleNestedTuple_DeepIndex_ReadsInnermost()
    {
        AssertBothModes(
            """
            t <- (((1, 2), 3), 4)
            PrintLine(t[0][0][1].ToStr())
            PrintLine(t[0][0].ToStr())
            PrintLine(t[0][1].ToStr())
            PrintLine(t[1].ToStr())
            PrintLine(t.Count().ToStr())
            PrintLine(t[0].Count().ToStr())
            PrintLine(t.ToStr())
            """,
            "2\n(1, 2)\n3\n4\n2\n2\n(((1, 2), 3), 4)");
    }

    [Fact]
    public void TupleWithTrailingTupleElement_KeepsBothElements()
    {
        // (1, (2, 3)) 与 (1, 2, 3) 的右嵌套编码同构，直接元素个数必须都是 2 / 3
        AssertBothModes(
            """
            trailing <- (1, (2, 3))
            flat <- (1, 2, 3)
            PrintLine(trailing.Count().ToStr())
            PrintLine(flat.Count().ToStr())
            PrintLine(trailing[1].Count().ToStr())
            PrintLine(trailing[1][0].ToStr())
            PrintLine(flat[1].ToStr())
            PrintLine(trailing.ToStr())
            PrintLine(flat.ToStr())
            """,
            "2\n3\n2\n2\n2\n(1, (2, 3))\n(1, 2, 3)");
    }

    [Fact]
    public void NestedTuple_WithMixedCollections_ReadsEachLayer()
    {
        AssertBothModes(
            """
            mixed <- (1, {2, 3}, [4, 5], {"k": 6})
            PrintLine(mixed[1][1].ToStr())
            PrintLine(mixed[2][0].ToStr())
            PrintLine(mixed[3]["k"].ToStr())
            PrintLine(mixed.Count().ToStr())
            PrintLine(mixed[0].ToStr())
            """,
            "3\n4\n6\n4\n1");
    }

    [Fact]
    public void ToDict_AcceptsTuplePairs()
    {
        AssertBothModes(
            """
            d <- (("a", 1), ("b", 2)).ToDict()
            PrintLine(d.ToStr())
            PrintLine(d.Count().ToStr())
            PrintLine(d["a"].ToStr())
            PrintLine(d["b"].ToStr())
            """,
            "{\"a\": 1, \"b\": 2}\n2\n1\n2");
    }

    [Fact]
    public void ToDict_StillAcceptsListAndArrayPairs()
    {
        AssertBothModes(
            """
            fromList <- {{"a", 1}, {"b", 2}}.ToDict()
            fromArray <- (["a", 1], ["b", 2]).ToDict()
            PrintLine(fromList.ToStr())
            PrintLine(fromArray.ToStr())
            """,
            "{\"a\": 1, \"b\": 2}\n{\"a\": 1, \"b\": 2}");
    }

    [Fact]
    public void ToDict_AcceptsNestedTupleValue()
    {
        // 值本身是元组时不能被当成「嵌套脊」展开
        AssertBothModes(
            """
            d <- (("k", (1, 2)),).ToDict()
            PrintLine(d["k"].ToStr())
            """,
            "(1, 2)");
    }

    [Fact]
    public void StringRepeat_PositiveZeroAndNegativeCounts()
    {
        // 与解释器同口径：次数 <= 0 得到空串（"abc" * -1 不报错）
        AssertBothModes(
            """
            PrintLine("[" + "abc" * 3 + "]")
            PrintLine("[" + "abc" * 1 + "]")
            PrintLine("[" + "abc" * 0 + "]")
            PrintLine("[" + "abc" * -1 + "]")
            PrintLine("[" + 3 * "ab" + "]")
            PrintLine("[" + "" * 5 + "]")
            """,
            "[abcabcabc]\n[abc]\n[]\n[]\n[ababab]\n[]");
    }
}
