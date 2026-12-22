using Old8Lang.Interpreter;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>Roslyn 后端条件模式绑定的运行期入口。</summary>
public static class IlPatternIntrinsics
{
    public static bool Match(object?[] descriptor, object? value, VariateManager? manager,
        out object?[]? bindings)
    {
        bindings = IfPatternRuntime.TryMatchDescriptor(descriptor, value, manager);
        return bindings is not null;
    }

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
}
