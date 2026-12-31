using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.GlobalFunctions.Implementations.Concurrency;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Interpreter.Threading;

/// <summary>
/// AtomicInt 全局函数解释器路径的特征测试：求值、资源状态与异常。
/// </summary>
public class AtomicIntGlobalFunctionInterpreterTests
{
    static AtomicIntGlobalFunctionInterpreterTests()
    {
        InterpreterBackend.Register();
    }

    [Fact]
    public void Operations_ShareOneResource()
    {
        var manager = new VariateManager();
        var id = Int(new AtomicIntCreateFunction().Execute([new IntLangValue(10)], manager, default));

        Assert.Equal(10, Int(new AtomicIntGetFunction().Execute([new IntLangValue(id)], manager, default)));

        new AtomicIntSetFunction().Execute([new IntLangValue(id), new IntLangValue(20)], manager, default);
        Assert.Equal(20, Int(new AtomicIntGetFunction().Execute([new IntLangValue(id)], manager, default)));

        Assert.Equal(21, Int(new AtomicIntIncrementFunction().Execute([new IntLangValue(id)], manager, default)));
        Assert.Equal(20, Int(new AtomicIntDecrementFunction().Execute([new IntLangValue(id)], manager, default)));
        Assert.Equal(25, Int(new AtomicIntAddFunction().Execute([new IntLangValue(id), new IntLangValue(5)], manager, default)));

        Assert.True(Bool(new AtomicIntCompareAndSetFunction()
            .Execute([new IntLangValue(id), new IntLangValue(25), new IntLangValue(30)], manager, default)));
        Assert.Equal(30, Int(new AtomicIntGetFunction().Execute([new IntLangValue(id)], manager, default)));
        Assert.False(Bool(new AtomicIntCompareAndSetFunction()
            .Execute([new IntLangValue(id), new IntLangValue(25), new IntLangValue(99)], manager, default)));
        Assert.Equal(30, Int(new AtomicIntGetFunction().Execute([new IntLangValue(id)], manager, default)));

        Assert.IsType<VoidLangValue>(new AtomicIntDisposeFunction().Execute([new IntLangValue(id)], manager, default));
        Assert.Throws<ArgumentException>(() => new AtomicIntGetFunction().Execute([new IntLangValue(id)], manager, default));
    }

    [Fact]
    public void NonIntArgument_ThrowsLanguageError()
    {
        var manager = new VariateManager();
        var error = Assert.Throws<Old8Lang.Error.InvalidOperationError>(
            () => new AtomicIntCreateFunction().Execute([new BoolLangValue(true)], manager, default));
        Assert.Contains("参数必须是整数", error.Message);
    }

    private static int Int(LangValueType value) => Assert.IsType<IntLangValue>(value).Value;

    private static bool Bool(LangValueType value) => Assert.IsType<BoolLangValue>(value).Value;
}