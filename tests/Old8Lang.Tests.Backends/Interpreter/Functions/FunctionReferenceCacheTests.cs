using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Interpreter.Functions;

public class FunctionReferenceCacheTests
{
    [Theory]
    [InlineData("set")]
    [InlineData("local")]
    [InlineData("parameter")]
    [InlineData("parent")]
    public void UpdatingCachedBinding_InvalidatesCachedValue(string update)
    {
        var manager = new VariateManager();
        var id = new LangId("f");
        var first = IntLangValue.Create(1);
        manager.Set(id, first);
        manager.CacheFunctionReference("f", first);
        var replacement = IntLangValue.Create(2);
        switch (update)
        {
            case "set": manager.Set(id, replacement); break;
            case "local": manager.SetLocal(id, replacement); break;
            case "parameter": manager.SetParameter(id, replacement); break;
            case "parent": manager.AddToParentScope("f", replacement); break;
        }
        Assert.Equal(false, manager.TryGetCachedFunction("f", out _));
    }

    [Fact]
    public void ReenteringScopeAtSameDepth_DoesNotReusePreviousBinding()
    {
        var manager = new VariateManager();
        manager.AddChildren();
        manager.CacheFunctionReference("f", IntLangValue.Create(1));
        manager.RemoveChildren();
        manager.AddChildren();
        Assert.Equal(false, manager.TryGetCachedFunction("f", out _));
    }

    [Fact]
    public void ReassigningFunctionReference_UsesNewFunction()
    {
        const string code = """
            func first() -> int { return 1 }
            func second() -> int { return 2 }
            f <- first
            before <- f()
            f <- second
            after <- f()
            """;
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
        Assert.Equal(1, Assert.IsType<IntLangValue>(interpreter.Manager.GetValue(new LangId("before"))).Value);
        Assert.Equal(2, Assert.IsType<IntLangValue>(interpreter.Manager.GetValue(new LangId("after"))).Value);
    }
}
