using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Compiler;

/// <summary>
/// 集合语义的跨模式契约：混合类型拼接的错误、集合相等性与双参数比较器排序。
/// </summary>
[Collection("Sequential")]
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
}
