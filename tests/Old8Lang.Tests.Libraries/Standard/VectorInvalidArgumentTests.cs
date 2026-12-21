using Old8Lang.Error;
using Old8Lang.Runtime;
using Old8LangLib;

namespace Old8Lang.Tests.Libraries.Standard;

/// <summary>
/// Vector 构造与静态工厂非法实参的库级契约（Todo 850）：
/// 库对非法参数抛 <see cref="ArgumentException"/> 族异常，
/// 原生绑定层经 <see cref="HostExceptionBridge"/> 统一翻译为语言 ARGUMENT_ERROR，
/// 三种执行模式都能用语言 try/catch 捕获。
/// </summary>
public class VectorInvalidArgumentTests
{
    /// <summary>库抛出的参数异常必须翻译成语言参数错误，而不是宿主异常。</summary>
    private static void AssertLibraryArgumentError(Action action)
    {
        var exception = Assert.ThrowsAny<ArgumentException>(action);
        var languageError = HostExceptionBridge.Translate(exception, default);

        Assert.Equal(ArgumentError.ErrorCode, languageError.ErrorCode);
    }

    [Fact]
    public void VectorN_EmptyComponents_IsLanguageArgumentError()
    {
        AssertLibraryArgumentError(() => _ = new VectorN());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void VectorN_NonPositiveDimension_IsLanguageArgumentError(int dimension)
    {
        AssertLibraryArgumentError(() => _ = new VectorN(dimension));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3, 9)]
    [InlineData(3, -1)]
    public void VectorN_UnitOutOfRange_IsLanguageArgumentError(int dimension, int index)
    {
        AssertLibraryArgumentError(() => VectorN.Unit(dimension, index));
    }

    [Fact]
    public void Vector2To4_FixedConstructors_DoNotAcceptHalfArity()
    {
        // 半参构造不是库提供的签名，绑定层按「没有匹配的构造函数」报 ARGUMENT_ERROR。
        Assert.DoesNotContain(typeof(Vector2).GetConstructors(), c => c.GetParameters().Length == 1);
        Assert.DoesNotContain(typeof(Vector3).GetConstructors(), c => c.GetParameters().Length == 1);
        Assert.DoesNotContain(typeof(Vector4).GetConstructors(), c => c.GetParameters().Length == 1);
    }
}
