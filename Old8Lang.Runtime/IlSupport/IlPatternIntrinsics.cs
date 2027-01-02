using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>Roslyn 后端条件模式绑定的运行期入口。</summary>
public static class IlPatternIntrinsics
{
    public static bool Match(object?[] descriptor, object? value, IRuntimeContext? manager,
        out object?[]? bindings)
    {
        bindings = IfPatternRuntime.TryMatchDescriptor(descriptor, value, manager?.ToLegacyManager());
        return bindings is not null;
    }

    /// <summary>字典推导式等位置直接取得结构化模式绑定，接受统一运行上下文契约。</summary>
    public static object?[]? TryMatch(object?[] descriptor, object? value, IRuntimeContext? manager) =>
        IfPatternRuntime.TryMatchDescriptor(descriptor, value, manager?.ToLegacyManager());

    public static bool Bind(out object? slot, object?[]? bindings, int index)
    {
        if (bindings is null || index < 0 || index >= bindings.Length)
        {
            slot = null;
            return false;
        }

        slot = bindings[index];
        return true;
    }

    /// <summary>绑定到强类型类槽位；值不是该类实例时报 <c>TYPE_ERROR</c>。</summary>
    public static bool Bind<T>(out T? slot, object?[]? bindings, int index) where T : IlClassInstance
    {
        var bound = Bind(out object? value, bindings, index);
        slot = IlFast.CastClass<T>(value);
        return bound;
    }
}
