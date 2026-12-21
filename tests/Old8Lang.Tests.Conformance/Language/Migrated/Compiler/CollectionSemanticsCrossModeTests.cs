using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 集合语义的跨模式契约：混合类型拼接的错误、集合相等性与双参数比较器排序。
/// </summary>
public class CollectionSemanticsCrossModeTests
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
    public void MixedArrayAndListAddition_RejectedWithSameErrorInAllModes()
    {
        const string code = """
            arr <- [1, 2, 3]
            lst <- {4, 5}
            joined <- arr + lst
            """;
        const string message = "无法对类型 Array 和 List 执行加法";

        var interpreter = new LangInterpreter();
        var interpreted = Assert.ThrowsAny<Old8Exception>(() =>
            interpreter.Build(code).Run(interpreter.Manager));
        Assert.Equal(InvalidOperationError.ErrorCode, interpreted.ErrorCode);
        Assert.Contains(message, interpreted.Message);

        var ilInterpreter = new LangInterpreter();
        var compiled = Assert.ThrowsAny<Old8Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)());
        Assert.Equal(InvalidOperationError.ErrorCode, compiled.ErrorCode);
        Assert.Contains(message, compiled.Message);

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        var virtualMachine = Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode).Execute());
        Assert.Equal(InvalidOperationError.ErrorCode, virtualMachine.ErrorCode);
        Assert.Contains(message, virtualMachine.Message);
    }

    [Fact]
    public void CollectionEquality_ComparesContentsInAllModes()
    {
        const string code = """
            Assert.Equal(true, {1, 2, 3} == {1, 2, 3})
            Assert.Equal(false, {1, 2, 3} == {1, 2, 4})
            Assert.Equal(true, [1, 2] == [1, 2])
            Assert.Equal(false, [1, 2] == [1, 3])
            Assert.Equal(true, {"a": 1, "b": 2} == {"b": 2, "a": 1})
            Assert.Equal(false, {"a": 1} == {"a": 2})
            Assert.Equal(true, {{1, 2}, {3}} == {{1, 2}, {3}})
            Assert.Equal(true, {"k": [1, 2]} == {"k": [1, 2]})
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void CollectionEquality_KeepsArrayAndListDistinctInAllModes()
    {
        const string code = """
            Assert.Equal(false, [1, 2] == {1, 2})
            Assert.Equal(false, {1, 2} == (1, 2))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void SortBy_TwoParameterComparator_SortsDescendingInAllModes()
    {
        const string code = """
            sorted <- {3, 1, 2}.SortBy((a, b) -> b - a)
            Assert.Equal("3,2,1", sorted.Join(","))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void SortBy_SingleParameterSelector_StillSortsAscendingInAllModes()
    {
        const string code = """
            sorted <- {3, 1, 2}.SortBy((x) -> x)
            Assert.Equal("1,2,3", sorted.Join(","))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void ReverseSlice_WithOmittedBounds_MatchesInterpreterInAllModes()
    {
        // 反向切片省略边界时：起点默认末尾、终点默认「开头之前」；
        // IL/VM 原先按正向默认值（0 / int.MaxValue）取边界，结果为空。
        const string code = """
            text <- "abcdefghijklmnop"
            Assert.Equal("onmlkjihgfedcba", text[14::-1])
            list <- [1, 2, 3, 4, 5]
            Assert.Equal("5,4,3,2,1", list[::-1].Join(","))
            Assert.Equal("5,4,3,2,1", list[4::-1].Join(","))
            Assert.Equal("1,3,5", list[::2].Join(","))
            Assert.Equal("2,3,4", list[1:4].Join(","))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void ZeroStepSlice_RejectedWithSameErrorInAllModes()
    {
        const string code = """
            list <- [1, 2, 3]
            x <- list[::0]
            """;
        const string message = "切片步长不能为0";

        var interpreter = new LangInterpreter();
        var interpreted = Assert.ThrowsAny<Old8Exception>(() =>
            interpreter.Build(code).Run(interpreter.Manager));
        Assert.Equal(InvalidOperationError.ErrorCode, interpreted.ErrorCode);
        Assert.Contains(message, interpreted.Message);

        var ilInterpreter = new LangInterpreter();
        var compiled = Assert.ThrowsAny<Old8Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)());
        Assert.Equal(InvalidOperationError.ErrorCode, compiled.ErrorCode);
        Assert.Contains(message, compiled.Message);

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        var virtualMachine = Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode).Execute());
        Assert.Equal(InvalidOperationError.ErrorCode, virtualMachine.ErrorCode);
        Assert.Contains(message, virtualMachine.Message);
    }

    [Fact]
    public void DictionaryDotAccess_ReadsKeysAndBuiltinsInAllModes()
    {
        const string code = """
            d <- {"a": 1, "b": 2}
            Assert.Equal(1, d.a)
            Assert.Equal(2, d.Count)
            Assert.Equal(2, d.Length)
            Assert.Equal("a,b", d.Keys.Join(","))
            Assert.Equal("1,2", d.Values.Join(","))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void DictionaryDotAccess_MissingKey_ReportsKeyErrorInAllModes()
    {
        const string code = """
            d <- {"a": 1}
            x <- d.nope
            """;
        const string message = "键 'nope' 不存在";

        var interpreter = new LangInterpreter();
        var interpreted = Assert.ThrowsAny<Old8Exception>(() =>
            interpreter.Build(code).Run(interpreter.Manager));
        Assert.Equal(KeyError.ErrorCode, interpreted.ErrorCode);
        Assert.Contains(message, interpreted.Message);

        var ilInterpreter = new LangInterpreter();
        var compiled = Assert.ThrowsAny<Old8Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)());
        Assert.Equal(KeyError.ErrorCode, compiled.ErrorCode);
        Assert.Contains(message, compiled.Message);

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        var virtualMachine = Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode).Execute());
        Assert.Equal(KeyError.ErrorCode, virtualMachine.ErrorCode);
        Assert.Contains(message, virtualMachine.Message);
    }
}
