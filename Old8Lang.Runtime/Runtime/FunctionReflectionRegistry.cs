using System.Collections.Concurrent;
using System.Reflection;

namespace Old8Lang.Runtime;

/// <summary>
/// 函数值反射元数据：IL 后端在把函数/lambda 编译成委托时登记，
/// 运行期 <c>GetFunctionInfo</c> 据此还原函数名与形参，口径与解释器/VM 一致。
/// </summary>
public sealed record FunctionReflectionDescriptor(
    string Name,
    IReadOnlyList<string> Parameters,
    bool HasDefaultParams,
    bool IsGeneric);

/// <summary>
/// 编译后的方法到函数反射元数据的登记表。
/// 后端只登记（Compiler 引用 Runtime），Runtime 不反向依赖后端。
/// </summary>
/// <remarks>
/// 键用「方法名 + 形参类型」而不是 <see cref="MethodInfo"/> 引用：持久化程序集里登记的是
/// <c>MethodBuilder</c>，运行期委托暴露的是类型创建后的 <see cref="MethodInfo"/>，
/// 两者不是同一实例，但名称与签名一致。
/// </remarks>
public static class FunctionReflectionRegistry
{
    private static readonly ConcurrentDictionary<string, FunctionReflectionDescriptor> Descriptors = new();

    /// <summary>
    /// 登记一个已编译方法的函数反射元数据。
    /// </summary>
    public static void Register(
        MethodInfo method,
        string name,
        IEnumerable<string> parameters,
        bool hasDefaultParams,
        bool isGeneric)
    {
        Descriptors[BuildKey(method)] = new FunctionReflectionDescriptor(
            name,
            parameters.ToList(),
            hasDefaultParams,
            isGeneric);
    }

    /// <summary>
    /// 按编译方法取回函数反射元数据。
    /// </summary>
    public static bool TryGet(MethodInfo method, out FunctionReflectionDescriptor descriptor)
    {
        return Descriptors.TryGetValue(BuildKey(method), out descriptor!);
    }

    private static string BuildKey(MethodInfo method)
    {
        var parameterTypes = string.Join(
            ",",
            method.GetParameters().Select(p => p.ParameterType.AssemblyQualifiedName ?? p.ParameterType.Name));
        return $"{method.Name}|{parameterTypes}";
    }
}
