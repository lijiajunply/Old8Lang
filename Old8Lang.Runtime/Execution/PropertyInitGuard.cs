using System.Runtime.CompilerServices;
using Old8Lang.Error;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Execution;

/// <summary>记录对象是否仍处于构造/初始化阶段，供 IL 后端执行 init-only 属性写入约束。</summary>
public static class PropertyInitGuard
{
    private sealed class State
    {
        public int Depth;
    }

    private static readonly ConditionalWeakTable<object, State> States = new();

    public static void Begin(object instance)
    {
        if (instance is IlClassInstance il)
        {
            il.InitializationDepth++;
            return;
        }

        States.GetOrCreateValue(instance).Depth++;
    }

    public static void End(object instance)
    {
        if (instance is IlClassInstance il)
        {
            if (il.InitializationDepth > 0) il.InitializationDepth--;
            return;
        }

        if (States.TryGetValue(instance, out var state) && state.Depth > 0)
            state.Depth--;
    }

    public static bool IsInitializing(object instance) => instance is IlClassInstance il
        ? il.InitializationDepth > 0
        : States.TryGetValue(instance, out var state) && state.Depth > 0;

    public static void EnsureInitializing(object instance, string propertyName)
    {
        if (IsInitializing(instance))
            return;
        throw new InvalidOperationError(new SourcePosition(), $"属性 '{propertyName}' 只能在构造阶段写入");
    }
}
