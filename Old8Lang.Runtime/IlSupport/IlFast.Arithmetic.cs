using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// 标量算术的内联快速路径。冷路径先登记语句位置，再交给动态原语抛出与动态形态相同的错误，
/// 因此热路径不需要逐语句标记位置。
/// </summary>
public static partial class IlFast
{
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int AddChecked(int left, int right, string file, int line, int column)
    {
        // 未溢出时，和小于左操作数当且仅当右操作数为负。
        var sum = unchecked(left + right);
        if (sum < left != right < 0) ThrowOverflow(IlDynamicIntrinsics.IntegerAddition, file, line, column);
        return sum;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int SubtractChecked(int left, int right, string file, int line, int column)
    {
        var difference = unchecked(left - right);
        if (difference > left != right < 0)
            ThrowOverflow(IlDynamicIntrinsics.IntegerSubtraction, file, line, column);
        return difference;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int MultiplyChecked(int left, int right, string file, int line, int column)
    {
        var product = (long)left * right;
        if (product != unchecked((int)product))
            ThrowOverflow(IlDynamicIntrinsics.IntegerMultiplication, file, line, column);
        return unchecked((int)product);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int NegateChecked(int value, string file, int line, int column)
    {
        if (value == int.MinValue) ThrowOverflow(IlDynamicIntrinsics.IntegerNegation, file, line, column);
        return -value;
    }

    /// <summary>原生 int 槽位的后缀自增自减，返回更新前的值。</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int PostIncrementInt(ref int slot, bool isIncrement, string file, int line, int column)
    {
        var old = slot;
        slot = isIncrement
            ? AddChecked(old, 1, file, line, column)
            : SubtractChecked(old, 1, file, line, column);
        return old;
    }

    /// <summary>原生 double 槽位的后缀自增自减，返回更新前的值。</summary>
    public static double PostIncrementDouble(ref double slot, bool isIncrement)
    {
        var old = slot;
        slot = isIncrement ? AddDouble(old, 1) : SubtractDouble(old, 1);
        return old;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int DivideInt(int left, int right, string file, int line, int column) =>
        unchecked((uint)(right + 1)) > 1u ? left / right : DivideIntSlow(left, right, file, line, column);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int RemainderInt(int left, int right, string file, int line, int column) =>
        unchecked((uint)(right + 1)) > 1u ? left % right : RemainderIntSlow(left, right, file, line, column);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double DivideDouble(double left, double right, string file, int line, int column) =>
        right != 0 ? left / right : DivideDoubleSlow(left, right, file, line, column);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double AddDouble(double left, double right)
    {
        var result = left + right;
        return double.IsNaN(result) ? (double)IlDynamicIntrinsics.Add(left, right)! : result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double SubtractDouble(double left, double right)
    {
        var result = left - right;
        return double.IsNaN(result) ? (double)IlDynamicIntrinsics.Sub(left, right)! : result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static double MultiplyDouble(double left, double right)
    {
        var result = left * right;
        return double.IsNaN(result) ? (double)IlDynamicIntrinsics.Mul(left, right)! : result;
    }

    /// <summary>读取未初始化顶层变量的错误。</summary>
    public static Exception UndefinedName(string name, string file, int line, int column) =>
        new NameError(new SourcePosition(line, column, file), name);

    /// <summary>
    /// 不标 <c>NoInlining</c>：可回收程序集没有 PGO，JIT 只有分析到方法体恒抛出，才会把溢出分支移出热循环。
    /// </summary>
    [DoesNotReturn]
    private static void ThrowOverflow(string operation, string file, int line, int column) =>
        throw IlDynamicIntrinsics.IntegerOverflow(operation, new SourcePosition(line, column, file));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int DivideIntSlow(int left, int right, string file, int line, int column)
    {
        IlExecutionLocationTracker.Mark(file, line, column);
        return (int)IlDynamicIntrinsics.Div(left, right)!;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int RemainderIntSlow(int left, int right, string file, int line, int column)
    {
        IlExecutionLocationTracker.Mark(file, line, column);
        return (int)IlDynamicIntrinsics.Mod(left, right)!;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double DivideDoubleSlow(double left, double right, string file, int line, int column)
    {
        IlExecutionLocationTracker.Mark(file, line, column);
        return (double)IlDynamicIntrinsics.Div(left, right)!;
    }
}
