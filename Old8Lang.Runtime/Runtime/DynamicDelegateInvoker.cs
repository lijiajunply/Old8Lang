using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Runtime;

/// <summary>调用运行期才可确定类型的委托（对 0/1/2 参数提供零数组分配与高频强类型快路径）。</summary>
public static class DynamicDelegateInvoker
{
    /// <summary>调用 0 参数委托，避免分配空 object[] 与 DynamicInvoke 反射。</summary>
    public static object? Invoke0(object? callable)
    {
        if (callable is not Delegate function)
        {
            throw new InvalidOperationException("表达式结果不是可调用的函数值");
        }

        return function switch
        {
            Func<int> f => f(),
            Func<double> f => f(),
            Func<bool> f => f(),
            Func<string> f => f(),
            Func<object?> f => f(),
            Action a => InvokeAction0(a),
            _ => IlValueBridge.InvokeDelegate(function, Array.Empty<object?>())
        };
    }

    /// <summary>调用 1 个 int 参数委托，消除参数装箱与 object[] 分配。</summary>
    public static object? Invoke1Int(object? callable, int arg0)
    {
        if (callable is not Delegate function)
        {
            throw new InvalidOperationException("表达式结果不是可调用的函数值");
        }

        return function switch
        {
            Func<int, int> f => f(arg0),
            Func<int, bool> f => f(arg0),
            Func<int, double> f => f(arg0),
            Func<int, string> f => f(arg0),
            Func<int, object?> f => f(arg0),
            Action<int> a => InvokeAction1Int(a, arg0),
            Func<object?, int> f => f(arg0),
            Func<object?, object?> f => f(arg0),
            _ => IlValueBridge.InvokeDelegate(function, [arg0])
        };
    }

    /// <summary>调用 1 参数委托，避免分配 object[1] 与 DynamicInvoke 反射。</summary>
    public static object? Invoke1(object? callable, object? arg0)
    {
        if (callable is not Delegate function)
        {
            throw new InvalidOperationException("表达式结果不是可调用的函数值");
        }

        return function switch
        {
            Func<int, int> f when arg0 is int i0 => f(i0),
            Func<object?, object?> f => f(arg0),
            Func<int, object?> f when arg0 is int i0 => f(i0),
            Func<object?, int> f => f(arg0),
            Func<double, double> f when arg0 is double d0 => f(d0),
            Func<int, bool> f when arg0 is int i0 => f(i0),
            Func<string, string> f when arg0 is string s0 => f(s0),
            Func<string, int> f when arg0 is string s0 => f(s0),
            Action<int> a when arg0 is int i0 => InvokeAction1Int(a, i0),
            Action<object?> a => InvokeAction1Obj(a, arg0),
            _ => IlValueBridge.InvokeDelegate(function, [arg0])
        };
    }

    /// <summary>调用 2 参数委托，避免分配 object[2] 与 DynamicInvoke 反射。</summary>
    public static object? Invoke2(object? callable, object? arg0, object? arg1)
    {
        if (callable is not Delegate function)
        {
            throw new InvalidOperationException("表达式结果不是可调用的函数值");
        }

        return function switch
        {
            Func<int, int, int> f when arg0 is int i0 && arg1 is int i1 => f(i0, i1),
            Func<object?, object?, object?> f => f(arg0, arg1),
            Func<double, double, double> f when arg0 is double d0 && arg1 is double d1 => f(d0, d1),
            Action<int, int> a when arg0 is int i0 && arg1 is int i1 => InvokeAction2Int(a, i0, i1),
            Action<object?, object?> a => InvokeAction2Obj(a, arg0, arg1),
            _ => IlValueBridge.InvokeDelegate(function, [arg0, arg1])
        };
    }

    /// <summary>调用任意参数委托，非委托值会抛出异常。</summary>
    public static object? Invoke(object? callable, object?[] arguments)
    {
        if (callable is not Delegate function)
        {
            throw new InvalidOperationException("表达式结果不是可调用的函数值");
        }

        return IlValueBridge.InvokeDelegate(function, arguments);
    }

    private static object? InvokeAction0(Action a)
    {
        a();
        return null;
    }

    private static object? InvokeAction1Int(Action<int> a, int arg0)
    {
        a(arg0);
        return null;
    }

    private static object? InvokeAction1Obj(Action<object?> a, object? arg0)
    {
        a(arg0);
        return null;
    }

    private static object? InvokeAction2Int(Action<int, int> a, int arg0, int arg1)
    {
        a(arg0, arg1);
        return null;
    }

    private static object? InvokeAction2Obj(Action<object?, object?> a, object? arg0, object? arg1)
    {
        a(arg0, arg1);
        return null;
    }
}
