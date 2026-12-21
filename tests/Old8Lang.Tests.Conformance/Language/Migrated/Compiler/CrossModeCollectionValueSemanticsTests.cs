using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 值语义的跨模式契约：同一段代码在解释 / IL / VM 三种模式下必须产生逐字相同的标准输出。
/// 覆盖两处曾经分叉的集合值语义：字典字面量重复键、JSON 对象的集合形状。
/// </summary>
public class CrossModeCollectionValueSemanticsTests
{
    /// <summary>
    /// 依次在三种模式下执行同一段代码，返回解释器基线的标准输出，并断言 IL / VM 的输出与之逐字相同。
    /// </summary>
    private static string RunAllThreeModes(string code)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);

        try
        {
            var interpreter = new LangInterpreter();
            interpreter.Build(code).Run(interpreter.Manager);
            var expected = writer.ToString();
            writer.GetStringBuilder().Clear();

            var ilInterpreter = new LangInterpreter();
            // 编译阶段会打印「[编译信息] 编译成功」，先清空缓冲，只比较程序本身的输出。
            var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter);
            writer.GetStringBuilder().Clear();
            ilAction();
            var ilOutput = writer.ToString();
            writer.GetStringBuilder().Clear();

            // 走一遍字节码序列化往返，确保缺陷不在持久化层被掩盖。
            var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
            using var stream = new MemoryStream();
            using (var bytecodeWriter = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
            {
                bytecode.WriteTo(bytecodeWriter);
            }

            stream.Position = 0;
            using var reader = new BinaryReader(stream);
            new VM(BytecodeFile.ReadFrom(reader)).Execute();
            var vmOutput = writer.ToString();

            Assert.Equal(expected, ilOutput);
            Assert.Equal(expected, vmOutput);
            return expected;
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    [Fact]
    public void DuplicateDictLiteralKeys_LastValueWinsAndCountIsOne()
    {
        // 契约：字典字面量的重复键「最后写入胜出」，字典只有一个条目。
        // 解释器曾保留第一个值却把重复键算进 Count；IL 曾直接抛 duplicate key 异常。
        var output = RunAllThreeModes("""
            d <- {"a": 1, "a": 2}
            Assert.Equal(1, d.Count())
            Assert.Equal(1, d.Length)
            Assert.Equal(2, d["a"])
            PrintLine(d.Count().ToStr() + ":" + d["a"].ToStr())
            PrintLine(d.ToStr())
            """);

        Assert.Equal("1:2\n{\"a\": 2}\n", output);
    }

    [Fact]
    public void DuplicateDictLiteralKeys_KeepFirstInsertionPosition()
    {
        // 与 .NET Dictionary 设置已有键的行为一致：值取最后一次，遍历位置保持首次出现处。
        var output = RunAllThreeModes("""
            d <- {"a": 1, "b": 9, "a": 2}
            PrintLine(d.ToStr())
            """);

        Assert.Equal("{\"a\": 2, \"b\": 9}\n", output);
    }

    [Fact]
    public void EmptyJsonObject_HasZeroCountAndLength()
    {
        // 解释器把 JSON 对象合成到 __JsonObject__ 类实例上，元数据没有方法表，
        // Count()/Length 曾抛 ATTRIBUTE_ERROR；IL / VM 反序列化成字典后是 0。
        var output = RunAllThreeModes("""
            o <- JsonDeserialize("{}")
            Assert.Equal(0, o.Count())
            Assert.Equal(0, o.Length)
            PrintLine(o.Count().ToStr())
            PrintLine(o.Length.ToStr())
            PrintLine(JsonSerialize(o))
            """);

        Assert.Equal("0\n0\n{}\n", output);
    }

    [Fact]
    public void NonEmptyJsonObject_StillReportsEntryCount()
    {
        // 补齐 Count()/Length 后，非空 JSON 对象的形状查询也必须保持为属性个数。
        var output = RunAllThreeModes("""
            o <- JsonDeserialize("{\"a\": 1, \"b\": 2}")
            Assert.Equal(2, o.Count())
            Assert.Equal(2, o.Length)
            PrintLine(o.Count().ToStr())
            """);

        Assert.Equal("2\n", output);
    }

    [Fact]
    public void JsonObjectWithArrayValue_NestedShapeIsUnaffectedByObjectFix()
    {
        // 约束检查：对象修复不改变嵌套数组的集合形状；对象的形状查询仍等于属性个数。
        var output = RunAllThreeModes("""
            o <- JsonDeserialize("{\"a\": [1, 2, 3]}")
            Assert.Equal(1, o.Count())
            Assert.Equal(3, o["a"].Count())
            Assert.Equal(3, o["a"].Length)
            PrintLine(o.Count().ToStr())
            PrintLine(o["a"].Count().ToStr())
            """);

        Assert.Equal("1\n3\n", output);
    }

    [Fact]
    public void JsonDeserializeAndToObj_TopLevelArrayAndScalar_MatchAcrossModes()
    {
        // 解释器的 ToObj 曾只接受对象，顶层数组/标量会报反序列化失败；
        // 现在与 IL / VM 的原生结果对齐：数组是 list（Len 为元素数），标量是原始值。
        var output = RunAllThreeModes("""
            arr <- JsonDeserialize("[1, 2]")
            Assert.True(arr is list)
            Assert.False(arr is array)
            Assert.Equal(2, Len(arr))
            Assert.Equal("1,2", arr.Join(","))
            empty <- ToObj("[]")
            Assert.False(empty == null)
            Assert.True(empty is list)
            Assert.Equal(0, empty.Count())
            num <- ToObj("42")
            obj <- ToObj("{\"a\": 1}")
            PrintLine(arr.Join(","))
            PrintLine(empty.Count().ToStr())
            PrintLine(num.ToStr())
            PrintLine((obj.Count().ToStr() + "," + obj.a.ToStr()))
            """);

        Assert.Equal("1,2\n0\n42\n1,1\n", output);
    }
}
