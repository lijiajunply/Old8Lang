using Old8LangLib;

namespace Old8Lang.Tests.Libraries.Standard;

/// <summary>
/// Math.VectorAdd 的语言集合实参转换（Todo 631 回归）。
/// 语言列表在宿主侧是 <c>List&lt;object?&gt;</c>，模块入口必须显式转换为 <c>double[]</c>，
/// 不能再以宿主 InvalidCastException 或静默截断收场。
/// </summary>
public class MathLibVectorAddTests
{
    private static List<object?> LangRow(params object?[] cells) => [.. cells];

    [Fact]
    public void VectorAdd_WithLanguageShapedVectors_SumsComponentwise()
    {
        // 语言侧单个二维列表在绑定层展开为多个向量实参
        object[] languageArguments = [LangRow(1.0, 2.0), LangRow(3.0, 4.0)];

        var result = MathLib.VectorAdd(languageArguments);

        Assert.Equal([4.0, 6.0], result);
    }

    [Fact]
    public void VectorAdd_WithSingleNestedList_IsAcceptedAsVectorGroup()
    {
        List<object?> nested = [LangRow(1.0, 2.0), LangRow(3.0, 4.0)];

        var result = MathLib.VectorAdd(nested);

        Assert.Equal([4.0, 6.0], result);
    }

    private static readonly double[] firstVector = [ 1.0, 2.0 ];
    private static readonly double[] secondVector = [ 3.0, 4.0 ];

    [Fact]
    public void VectorAdd_WithHostArrays_KeepsHostCallContract()
    {
        Assert.Equal([4.0, 6.0], MathLib.VectorAdd(firstVector, secondVector));
        object[] nestedVectors = [new[] { 1.0, 2.0 }, new[] { 3.0, 4.0 }];
        Assert.Equal([4.0, 6.0], MathLib.VectorAdd(nestedVectors));
    }

    [Fact]
    public void VectorAdd_UnequalDimensions_ThrowsArgumentException()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            MathLib.VectorAdd(LangRow(1.0, 2.0), LangRow(3.0)));

        Assert.Equal("vectors", exception.ParamName);
    }

    [Fact]
    public void VectorAdd_NonNumericCell_ThrowsArgumentExceptionWithCellPath()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            MathLib.VectorAdd(LangRow(1.0, 2.0), LangRow(3.0, "x")));

        Assert.Equal("vectors[1][1]", exception.ParamName);
    }

    [Fact]
    public void VectorAdd_NonListArgument_ThrowsArgumentException()
    {
        var exception = Assert.Throws<ArgumentException>(() => MathLib.VectorAdd("abc"));

        Assert.Equal("vectors", exception.ParamName);
    }

    [Fact]
    public void VectorAdd_EmptyRow_ThrowsArgumentExceptionWithRowPath()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            MathLib.VectorAdd(LangRow(), LangRow(1.0)));

        Assert.Equal("vectors[0]", exception.ParamName);
    }

    [Fact]
    public void VectorAdd_EmptyArguments_ThrowsArgumentException()
    {
        Assert.Equal("vectors", Assert.Throws<ArgumentException>(() => MathLib.VectorAdd()).ParamName);
        Assert.Equal("vectors", Assert.Throws<ArgumentException>(() =>
            MathLib.VectorAdd(new List<object?>())).ParamName);
    }
}
