using System.Runtime.CompilerServices;
using Old8Lang.Compiler.CodeGeneration;

namespace Old8Lang.AST.Expression;

/// <summary>编译过程的运算类型缓存，按 LocalManager 作用域隔离并随其回收。</summary>
internal static class OperationTypeCache
{
    private static readonly ConditionalWeakTable<LocalManager, Dictionary<Operation, Type?>> Scopes = new();

    [ThreadStatic]
    private static int _bypassDepth;

    /// <summary>
    /// 在变量被模式绑定/流敏感窄化临时遮蔽的作用域内推断时跳过缓存：
    /// 同一 AST 节点在不同遮蔽上下文下结果类型不同，不能把分支内结果写回共享缓存。
    /// </summary>
    internal static IDisposable Bypass()
    {
        _bypassDepth++;
        return new BypassScope();
    }

    internal static Type? Get(LocalManager local, Operation node) =>
        _bypassDepth == 0 && Scopes.TryGetValue(local, out var map) && map.TryGetValue(node, out var type)
            ? type
            : null;

    internal static void Set(LocalManager local, Operation node, Type? type)
    {
        if (_bypassDepth == 0)
        {
            Scopes.GetValue(local, static _ => new Dictionary<Operation, Type?>())[node] = type;
        }
    }

    private sealed class BypassScope : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _bypassDepth--;
        }
    }
}
