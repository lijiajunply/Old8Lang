using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection.Emit;

namespace Old8Lang.Compiler;

public static class CompiledDelegateRegistry
{
    private static readonly ConcurrentDictionary<string, Delegate> Delegates = new();

    /// <summary>
    /// 按整数 id 持有的委托表，供 IL 模式把 lambda / 函数引用当作「函数值」传给实例方法使用。
    /// 生成代码只嵌入 id，运行时通过 <see cref="Get"/> 取回委托实例。
    /// </summary>
    private static readonly ConcurrentDictionary<int, Delegate> FunctionValues = new();

    internal sealed record ClosureTemplate(
        int Id,
        DynamicMethod Method,
        Type DelegateType,
        Type? BodyDelegateType,
        Delegate? OpenBody,
        Type? InvokerType);

    private static readonly ConcurrentDictionary<int, ClosureTemplate> ClosureTemplates = new();

    private static int _nextFunctionValueId;

    public static void Register(string key, DynamicMethod method)
    {
        Delegates[key] = CreateMethodDelegate(method);
    }

    /// <summary>
    /// 把一个已编译的方法（<see cref="DynamicMethod"/> 或普通方法）
    /// 注册成运行期可直接取用的委托。
    /// </summary>
    /// <param name="method">已生成 IL 体的方法</param>
    /// <returns>委托在注册表中的 id，用于在生成的 IL 中通过 <see cref="Get"/> 取回</returns>
    public static int RegisterFunctionValue(System.Reflection.MethodInfo method)
    {
        var del = CreateMethodDelegate(method);
        var id = Interlocked.Increment(ref _nextFunctionValueId);
        FunctionValues[id] = del;
        return id;
    }

    internal static Delegate CreateMethodDelegate(System.Reflection.MethodInfo method)
    {
        var parameterTypes = method.GetParameters().Select(p => p.ParameterType).ToArray();
        var delegateType = Expression.GetDelegateType([.. parameterTypes, method.ReturnType]);
        return method.CreateDelegate(delegateType);
    }

    /// <summary>
    /// 取回 <see cref="RegisterFunctionValue"/> 注册的委托。
    /// </summary>
    public static Delegate Get(int id)
    {
        if (!FunctionValues.TryGetValue(id, out var del))
        {
            throw new InvalidOperationException($"函数值 '{id}' 未注册");
        }

        return del;
    }

    /// <summary>
    /// 注册首个参数为闭包数组的 lambda 模板，并预计算委托类型与开放委托。
    /// 开放委托只创建一次；运行期 <see cref="GetOpenBody"/> 与轻量转发器组合即可创建闭包，
    /// 不再需要对每份捕获数组执行 <c>DynamicMethod.CreateDelegate</c>。
    /// </summary>
    internal static ClosureTemplate RegisterClosureTemplate(DynamicMethod method)
    {
        var id = Interlocked.Increment(ref _nextFunctionValueId);
        var template = CreateClosureTemplate(id, method);
        ClosureTemplates[id] = template;
        return template;
    }

    internal static ClosureTemplate CreateClosureTemplate(int id, DynamicMethod method)
    {
        var parameters = method.GetParameters();
        var lambdaParameterTypes = new Type[parameters.Length - 1];
        for (var i = 1; i < parameters.Length; i++)
        {
            lambdaParameterTypes[i - 1] = parameters[i].ParameterType;
        }

        var delegateType = Expression.GetDelegateType([.. lambdaParameterTypes, method.ReturnType]);

        Delegate? openBody = null;
        Type? invokerType = null;
        var bodyDelegateType = ClosureInvokerFactory.TryGetBodyDelegateType(lambdaParameterTypes, method.ReturnType);
        if (bodyDelegateType is not null)
        {
            try
            {
                openBody = method.CreateDelegate(bodyDelegateType);
                invokerType = ClosureInvokerFactory.TryGetInvokerType(lambdaParameterTypes, method.ReturnType);
            }
            catch (Exception caughtException) when (caughtException is System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException or System.Reflection.ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
                openBody = null;
                invokerType = null;
            }
        }

        return new ClosureTemplate(id, method, delegateType, bodyDelegateType, openBody, invokerType);
    }

    /// <summary>
    /// 取回模板的开放委托（首参为捕获数组）；模板不支持快速绑定时抛出异常。
    /// 生成的 IL 可能位于 Compiler 之外的动态程序集（如异步状态机），故须公开。
    /// </summary>
    public static Delegate GetOpenBody(int id)
    {
        if (!ClosureTemplates.TryGetValue(id, out var entry) || entry.OpenBody is null)
        {
            throw new InvalidOperationException($"闭包模板 '{id}' 不支持开放委托绑定");
        }

        return entry.OpenBody;
    }

    /// <summary>
    /// 将模板的首个闭包数组参数绑定为目标对象，创建独立的函数值（回退路径）。
    /// </summary>
    public static Delegate CreateClosure(int id, object?[] capturedValues)
    {
        if (!ClosureTemplates.TryGetValue(id, out var entry))
        {
            throw new InvalidOperationException($"闭包模板 '{id}' 未注册");
        }

        return entry.Method.CreateDelegate(entry.DelegateType, capturedValues);
    }

    public static object? Invoke(string key, object?[] args)
    {
        if (!Delegates.TryGetValue(key, out var del))
        {
            throw new InvalidOperationException($"Delegate '{key}' not registered");
        }

        return del.DynamicInvoke(args);
    }
}
