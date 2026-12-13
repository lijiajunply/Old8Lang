using System.Runtime.CompilerServices;

namespace Old8Lang.Runtime;

/// <summary>
/// IL 模式下「动态生成的类 → 语言层可赋值类型名」的注册表。
/// </summary>
/// <remarks>
/// IL 模式把 Old8Lang 类编译成 .NET 动态类型，但语言接口/Mixin 并不进入 CLR 的继承关系
/// （生成的类没有 <c>AddInterfaceImplementation</c>），所以 <c>isinst Runnable</c> 恒为 false。
/// <c>is</c> / <c>as</c> 对接口目标改为查询本表：
/// 表里每个类登记「自身类名 + implements 的接口名 + with 的 Mixin 名」，
/// 判定时沿 CLR 基类链逐层查找，父类的接口实现因此同样可见。
/// 运行期语义与解释器的 <c>ClassMetadata.IsAssignableTo</c> 一致。
/// </remarks>
public static class IlInterfaceRegistry
{
    /// <summary>
    /// 动态类型 → 该类型自身声明或混入的类型名（类名、接口名、Mixin 名）。
    /// 用 <see cref="ConditionalWeakTable{TKey,TValue}"/> 承载键，避免登记表把可回收的
    /// 动态程序集（RunAndCollect）钉在内存里，破坏编译会话的生命周期测试。
    /// </summary>
    private static readonly ConditionalWeakTable<Type, string[]> AssignableNames = new();

    /// <summary>登记一个 IL 生成的类及其可赋值类型名。</summary>
    public static void Register(Type runtimeType, string[] assignableTypeNames)
    {
        AssignableNames.AddOrUpdate(runtimeType, assignableTypeNames);
    }

    /// <summary>
    /// 判断 <paramref name="value"/> 的运行期类型是否实现了指定接口（或混入了指定 Mixin）。
    /// </summary>
    public static bool IsInstanceOf(object? value, string typeName)
    {
        if (value is null)
        {
            return false;
        }

        // 值类型装箱后没有登记表项；接口实现只可能出现在语言类实例上。
        for (var type = value.GetType(); type is not null && type != typeof(object); type = type.BaseType)
        {
            if (AssignableNames.TryGetValue(type, out var names))
            {
                foreach (var name in names)
                {
                    if (string.Equals(name, typeName, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>
    /// <c>as</c> 的安全转换：实现目标接口时原样返回实例，否则返回 null。
    /// </summary>
    public static object? CastTo(object? value, string typeName) =>
        IsInstanceOf(value, typeName) ? value : null;
}
