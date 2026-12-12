using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Runtime;

/// <summary>
/// 集合运算的共享运行期实现（IL 模式调用）。
/// </summary>
/// <remarks>
/// <c>+</c> 对数组/列表按顺序拼接：解释器与虚拟机通过
/// <c>ArrayLangValue.Plus</c> / <c>ListLangValue.Plus</c> 执行，
/// IL 模式的原生数组与 <c>List&lt;object&gt;</c> 则由这里承接，
/// 保证三种模式结果一致。
/// </remarks>
public static class LangCollectionOperations
{
    /// <summary>数组按顺序拼接。</summary>
    public static object[] ConcatArrays(Array left, Array right)
    {
        var result = new object[left.Length + right.Length];
        Array.Copy(left, 0, result, 0, left.Length);
        Array.Copy(right, 0, result, left.Length, right.Length);
        return result;
    }

    /// <summary>列表按顺序拼接（原生 <see cref="List{T}"/> / 任意 <see cref="IEnumerable"/>）。</summary>
    public static List<object?> ConcatLists(IEnumerable left, IEnumerable right)
    {
        var result = new List<object?>();
        foreach (var item in left) result.Add(item);
        foreach (var item in right) result.Add(item);
        return result;
    }

    /// <summary>混合类型集合相加的错误消息（三种模式共用同一句主体文案）。</summary>
    /// <remarks>
    /// 解释器/虚拟机拿得到运行期值，IL 只拿得到静态类型，
    /// 因此拆成值重载与类型重载，保证三处的错误消息主体逐字一致。
    /// </remarks>
    public static string AdditionMismatchMessage(string leftTypeName, string rightTypeName) =>
        $"无法对类型 {leftTypeName} 和 {rightTypeName} 执行加法";

    /// <summary>混合类型集合相加的错误消息（运行期值口径）。</summary>
    public static string AdditionMismatchMessage(object? left, object? right) =>
        AdditionMismatchMessage(VMReflectionHelper.DescribeValueType(left),
            VMReflectionHelper.DescribeValueType(right));

    /// <summary>混合类型集合相加的错误消息（IL 静态类型口径）。</summary>
    public static string AdditionMismatchMessage(Type? leftType, Type? rightType) =>
        AdditionMismatchMessage(VMReflectionHelper.DescribeTypeName(leftType),
            VMReflectionHelper.DescribeTypeName(rightType));
}

/// <summary>
/// 集合相等性的共享实现：IL 与虚拟机的原生数组/列表/字典按语言值深度比较。
/// </summary>
/// <remarks>
/// 原生集合的 <see cref="object.Equals(object, object)"/> 只比较引用，
/// 内容相同的两份集合会得到 false；这里统一包装成语言值后复用
/// <c>ArrayLangValue.Equal</c> / <c>ListLangValue.Equal</c> / <c>DictionaryLangValue.Equal</c>
/// 的逐元素语义，与解释器保持一致，避免三个后端各写一套深度比较。
/// </remarks>
public static class LangCollectionEquality
{
    /// <summary>用集合语义比较两个运行期值；非集合值退回动态相等（装箱枚举按 int32 比较）。</summary>
    public static bool DeepEquals(object? left, object? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is null || right is null) return false;
        if (!IsCollection(left) && !IsCollection(right)) return IlValueBridge.EqualsForDynamic(left, right);

        return IlValueBridge.Wrap(left).Equal(IlValueBridge.Wrap(right));
    }

    /// <summary>运行期判断：该值是否按集合语义参与相等比较。</summary>
    /// <remarks>
    /// 字符串虽然是 <see cref="IEnumerable"/>，但按标量比较；
    /// 语言值（解释器包装形态）由调用方已有的 <c>Equal</c> 分支处理，不在这里重复包装。
    /// </remarks>
    public static bool IsCollection(object? value) => value switch
    {
        null => false,
        string => false,
        LangValueType => false,
        IDictionary => true,
        IList => true,
        _ => false
    };

    /// <summary>编译期判断：静态类型是原生数组/列表/字典时用集合深度相等。</summary>
    public static bool IsCollectionType(Type? type)
    {
        if (type is null || type == typeof(string) || type == typeof(object)) return false;
        if (typeof(LangValueType).IsAssignableFrom(type)) return false;
        return typeof(IDictionary).IsAssignableFrom(type)
            || typeof(IList).IsAssignableFrom(type)
            || type.IsArray;
    }
}
