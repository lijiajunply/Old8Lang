using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Tests.Runtime.Values;

public class DoubleDivisorBoundaryTests
{
    [Theory]
    [InlineData(0.0000001)]
    [InlineData(-0.0000001)]
    public void DivideAndMod_AcceptSmallNonzeroDivisors(double divisor)
    {
        var dividend = new DoubleLangValue(1.0);
        var operand = new DoubleLangValue(divisor);

        Assert.Equal(1.0 / divisor, Assert.IsType<DoubleLangValue>(dividend.Divide(operand)).Value);
        Assert.Equal(1.0 % divisor, Assert.IsType<DoubleLangValue>(dividend.Mod(operand)).Value);
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(long.MinValue)]
    public void DivideAndMod_RejectBothSignedZeros(long zeroBits)
    {
        var dividend = new DoubleLangValue(1.0);
        var zero = new DoubleLangValue(BitConverter.Int64BitsToDouble(zeroBits));

        Assert.Throws<ZeroDivisionError>(() => dividend.Divide(zero));
        Assert.Throws<ZeroDivisionError>(() => dividend.Mod(zero));
    }
}
