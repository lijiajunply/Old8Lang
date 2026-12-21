using Old8Lang.Error;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler;

/// <summary>
/// IL 侧「后缀自增/自减」的运行期支持。
/// </summary>
/// <remarks>
/// 解释模式与虚拟机模式在运行期按语言值判断能否自增/自减；
/// IL 模式里 <c>int</c>/<c>double</c> 槽位是静态已知数值，只有 <c>object</c> 槽位
/// 与静态已知非数值的目标需要运行期校验，入口在这里。
/// 抛出的 <see cref="InvalidOperationError"/> 是语言级异常，可被 try/catch 捕获。
/// </remarks>
public static class PostfixUpdateRuntime
{
    /// <summary>校验操作数是数值（<c>int</c> 或 <c>double</c>），是则原样返回。</summary>
    /// <exception cref="InvalidOperationError">操作数不是数值时抛出。</exception>
    public static object? EnsureNumeric(object? value, int line, int column)
    {
        if (value is int or double)
            return value;

        throw new InvalidOperationError(
            new SourcePosition(line, column),
            PostfixUpdateRules.BuildNonNumericMessage(PostfixUpdateRules.DescribeBoxed(value)));
    }

    /// <summary>IL 发射的运行时抛错入口：静态类型已知非数值时使用。</summary>
    public static InvalidOperationError ThrowNonNumeric(int line, int column, string actualTypeName)
        => throw new InvalidOperationError(
            new SourcePosition(line, column),
            PostfixUpdateRules.BuildNonNumericMessage($"'{actualTypeName}'"));
}
