using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Tests.Backends.Compiler.Collections.Advanced;

public class StrictEqualityRegressionTests
{
    [Fact]
    public void NumericEqualityUsesExactValues()
    {
        Assert.Equal(false, new DoubleLangValue(1.0).Equal(new DoubleLangValue(1.00000000001)));
        Assert.Equal(false, new IntLangValue(1).Equal(new DoubleLangValue(1.00000000001)));
        Assert.Equal(true, new DoubleLangValue(1.0).Equal(new IntLangValue(1)));
    }

    [Fact]
    public void NativeListRemoveThrowsWhenMissing()
    {
        var list = new List<object?> { 1.0 };
        Assert.Throws<InvalidOperationException>(() =>
            IlNativeCollectionBridge.TryInvoke(list, "Remove", [1.00000001], null, out _));
        Assert.Single(list);
    }
}
