using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.GlobalFunctions.Implementations.Concurrency;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Concurrency;

/// <summary>
/// AtomicInt 全局函数族的特征测试：注册元数据、解释器与 VM 路径的现有行为。
/// </summary>
[Collection("Sequential")]
public class AtomicIntGlobalFunctionTests
{
    public static TheoryData<BaseGlobalFunction, string, string[], int, int, Type, bool> Functions => new()
    {
        { new AtomicIntCreateFunction(), "AtomicIntCreate", ["initialValue"], 1, 1, typeof(int), false },
        { new AtomicIntGetFunction(), "AtomicIntGet", ["atomicId"], 1, 1, typeof(int), false },
        { new AtomicIntSetFunction(), "AtomicIntSet", ["atomicId", "newValue"], 2, 2, typeof(void), true },
        { new AtomicIntIncrementFunction(), "AtomicIntIncrement", ["atomicId"], 1, 1, typeof(int), false },
        { new AtomicIntDecrementFunction(), "AtomicIntDecrement", ["atomicId"], 1, 1, typeof(int), false },
        { new AtomicIntAddFunction(), "AtomicIntAdd", ["atomicId", "delta"], 2, 2, typeof(int), false },
        { new AtomicIntCompareAndSetFunction(), "AtomicIntCompareAndSet", ["atomicId", "expectedValue", "newValue"], 3, 3, typeof(bool), false },
        { new AtomicIntDisposeFunction(), "AtomicIntDispose", ["atomicId"], 1, 1, typeof(void), true }
    };

    [Theory]
    [MemberData(nameof(Functions))]
    public void Metadata_MatchesContract(
        BaseGlobalFunction function,
        string name,
        string[] parameterNames,
        int min,
        int max,
        Type returnType,
        bool returnsVoid)
    {
        Assert.Equal(name, Assert.Single(function.Names));
        Assert.Equal(parameterNames, function.ParameterNames!);
        Assert.Equal(min, function.MinParameterCount);
        Assert.Equal(max, function.MaxParameterCount);
        Assert.Equal(returnType == typeof(void) ? typeof(VoidLangValue) : returnType, function.GetReturnType([], null!));
        Assert.Equal(returnsVoid, function.ReturnsVoid);
    }

    [Fact]
    public void VmOperations_WrapResultsLikeTheLanguageLayer()
    {
        var id = Assert.IsType<int>(new AtomicIntCreateFunction().ExecuteInVM([10]));
        Assert.Equal(10, Assert.IsType<int>(new AtomicIntGetFunction().ExecuteInVM([id])));

        Assert.Same(VoidLangValue.Instance, new AtomicIntSetFunction().ExecuteInVM([id, 20]));
        Assert.Equal(21, Assert.IsType<int>(new AtomicIntIncrementFunction().ExecuteInVM([id])));
        Assert.Equal(18, Assert.IsType<int>(new AtomicIntAddFunction().ExecuteInVM([id, -3])));
        Assert.True(Assert.IsType<bool>(
            new AtomicIntCompareAndSetFunction().ExecuteInVM([id, 18, 7])));
        Assert.Equal(7, Assert.IsType<int>(new AtomicIntGetFunction().ExecuteInVM([id])));
    }

    [Fact]
    public void ParameterCountValidation_UsesConfiguredBounds()
    {
        var manager = new VariateManager();
        var error = Assert.Throws<ArgumentError>(
            () => new AtomicIntGetFunction().Execute([], manager, default));
        Assert.Contains("AtomicIntGet 函数需要至少 1 个参数", error.Message);

        var overflow = Assert.Throws<ArgumentError>(
            () => new AtomicIntAddFunction().Execute([new IntLangValue(1), new IntLangValue(2), new IntLangValue(3)], manager, default));
        Assert.Contains("AtomicIntAdd 函数最多接受 2 个参数", overflow.Message);

        Assert.Throws<ArgumentException>(() => new AtomicIntGetFunction().ExecuteInVM([]));
    }
}