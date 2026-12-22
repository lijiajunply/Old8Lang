using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>Roslyn 转译代码使用的 del 变量存活守卫。</summary>
public static class IlDeleteIntrinsics
{
    public static void Delete(ref bool alive, string name, SourcePosition position)
    {
        if (!alive)
        {
            throw new VariableDeletedError(position, name);
        }

        alive = false;
    }

    public static object? Read(object? value, bool alive, string name, SourcePosition position)
    {
        if (!alive)
        {
            throw new VariableDeletedError(position, name);
        }

        return value;
    }
}
