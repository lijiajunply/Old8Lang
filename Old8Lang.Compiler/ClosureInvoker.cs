using System.Linq.Expressions;

namespace Old8Lang.Compiler;

/// <summary>
/// 闭包调用转发器。模板期只创建一次开放委托，运行期创建闭包时只需分配一个转发器实例和
/// 一个强类型委托，避免对 <see cref="System.Reflection.Emit.DynamicMethod"/> 反复调用
/// <c>CreateDelegate(Type, object)</c> 的反射绑定成本。
/// </summary>
internal static class ClosureInvokerFactory
{
    internal static Type? TryGetInvokerType(Type[] parameterTypes, Type returnType)
    {
        if (parameterTypes.Any(static type => type.IsByRef || type.IsPointer))
        {
            return null;
        }

        var isVoid = returnType == typeof(void);
        return parameterTypes.Length switch
        {
            0 => isVoid ? typeof(ClosureInvoker0Void) : typeof(ClosureInvoker0<>).MakeGenericType(returnType),
            1 => isVoid
                ? typeof(ClosureInvoker1Void<>).MakeGenericType(parameterTypes[0])
                : typeof(ClosureInvoker1<,>).MakeGenericType(parameterTypes[0], returnType),
            2 => isVoid
                ? typeof(ClosureInvoker2Void<,>).MakeGenericType(parameterTypes[0], parameterTypes[1])
                : typeof(ClosureInvoker2<,,>).MakeGenericType(parameterTypes[0], parameterTypes[1], returnType),
            3 => isVoid
                ? typeof(ClosureInvoker3Void<,,>).MakeGenericType(parameterTypes[0], parameterTypes[1], parameterTypes[2])
                : typeof(ClosureInvoker3<,,,>).MakeGenericType(parameterTypes[0], parameterTypes[1], parameterTypes[2], returnType),
            4 => isVoid
                ? typeof(ClosureInvoker4Void<,,,>).MakeGenericType(parameterTypes[0], parameterTypes[1], parameterTypes[2], parameterTypes[3])
                : typeof(ClosureInvoker4<,,,,>).MakeGenericType(parameterTypes[0], parameterTypes[1], parameterTypes[2], parameterTypes[3], returnType),
            _ => null
        };
    }

    internal static Type? TryGetBodyDelegateType(Type[] parameterTypes, Type returnType)
    {
        try
        {
            return Expression.GetDelegateType([typeof(object[]), .. parameterTypes, returnType]);
        }
        catch (ArgumentException) when (parameterTypes.Length > 16)
        {
            return null;
        }
    }
}

public sealed class ClosureInvoker0Void
{
    private readonly Action<object?[]> _body;
    private readonly object?[] _environment;

    public ClosureInvoker0Void(Action<object?[]> body, object?[] environment)
    {
        _body = body;
        _environment = environment;
    }

    public void Invoke() => _body(_environment);
}

public sealed class ClosureInvoker0<TResult>
{
    private readonly Func<object?[], TResult> _body;
    private readonly object?[] _environment;

    public ClosureInvoker0(Func<object?[], TResult> body, object?[] environment)
    {
        _body = body;
        _environment = environment;
    }

    public TResult Invoke() => _body(_environment);
}

public sealed class ClosureInvoker1Void<T1>
{
    private readonly Action<object?[], T1> _body;
    private readonly object?[] _environment;

    public ClosureInvoker1Void(Action<object?[], T1> body, object?[] environment)
    {
        _body = body;
        _environment = environment;
    }

    public void Invoke(T1 arg1) => _body(_environment, arg1);
}

public sealed class ClosureInvoker1<T1, TResult>
{
    private readonly Func<object?[], T1, TResult> _body;
    private readonly object?[] _environment;

    public ClosureInvoker1(Func<object?[], T1, TResult> body, object?[] environment)
    {
        _body = body;
        _environment = environment;
    }

    public TResult Invoke(T1 arg1) => _body(_environment, arg1);
}

public sealed class ClosureInvoker2Void<T1, T2>
{
    private readonly Action<object?[], T1, T2> _body;
    private readonly object?[] _environment;

    public ClosureInvoker2Void(Action<object?[], T1, T2> body, object?[] environment)
    {
        _body = body;
        _environment = environment;
    }

    public void Invoke(T1 arg1, T2 arg2) => _body(_environment, arg1, arg2);
}

public sealed class ClosureInvoker2<T1, T2, TResult>
{
    private readonly Func<object?[], T1, T2, TResult> _body;
    private readonly object?[] _environment;

    public ClosureInvoker2(Func<object?[], T1, T2, TResult> body, object?[] environment)
    {
        _body = body;
        _environment = environment;
    }

    public TResult Invoke(T1 arg1, T2 arg2) => _body(_environment, arg1, arg2);
}

public sealed class ClosureInvoker3Void<T1, T2, T3>
{
    private readonly Action<object?[], T1, T2, T3> _body;
    private readonly object?[] _environment;

    public ClosureInvoker3Void(Action<object?[], T1, T2, T3> body, object?[] environment)
    {
        _body = body;
        _environment = environment;
    }

    public void Invoke(T1 arg1, T2 arg2, T3 arg3) => _body(_environment, arg1, arg2, arg3);
}

public sealed class ClosureInvoker3<T1, T2, T3, TResult>
{
    private readonly Func<object?[], T1, T2, T3, TResult> _body;
    private readonly object?[] _environment;

    public ClosureInvoker3(Func<object?[], T1, T2, T3, TResult> body, object?[] environment)
    {
        _body = body;
        _environment = environment;
    }

    public TResult Invoke(T1 arg1, T2 arg2, T3 arg3) => _body(_environment, arg1, arg2, arg3);
}

public sealed class ClosureInvoker4Void<T1, T2, T3, T4>
{
    private readonly Action<object?[], T1, T2, T3, T4> _body;
    private readonly object?[] _environment;

    public ClosureInvoker4Void(Action<object?[], T1, T2, T3, T4> body, object?[] environment)
    {
        _body = body;
        _environment = environment;
    }

    public void Invoke(T1 arg1, T2 arg2, T3 arg3, T4 arg4) => _body(_environment, arg1, arg2, arg3, arg4);
}

public sealed class ClosureInvoker4<T1, T2, T3, T4, TResult>
{
    private readonly Func<object?[], T1, T2, T3, T4, TResult> _body;
    private readonly object?[] _environment;

    public ClosureInvoker4(Func<object?[], T1, T2, T3, T4, TResult> body, object?[] environment)
    {
        _body = body;
        _environment = environment;
    }

    public TResult Invoke(T1 arg1, T2 arg2, T3 arg3, T4 arg4) => _body(_environment, arg1, arg2, arg3, arg4);
}
