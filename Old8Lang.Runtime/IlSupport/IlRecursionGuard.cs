using System.Runtime.CompilerServices;
using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>IL 转译函数的递归深度守卫，让无限递归成为可捕获的 RECURSION_ERROR。</summary>
public static class IlRecursionGuard
{
    private const int MaxDepth = 256;

    [ThreadStatic]
    private static int _depth;

    private static readonly AsyncLocal<int> AsyncDepth = new();

    public static Guard Enter(SourcePosition position)
    {
        EnsureSufficientStack(position);
        var next = _depth + 1;
        if (next > MaxDepth)
            throw new RecursionError(position, MaxDepth);
        _depth = next;
        return new Guard(true);
    }

    /// <summary>异步函数按执行流（AsyncLocal）计数：挂起时不会把深度泄漏给同线程的其他任务。</summary>
    public static AsyncGuard EnterAsync(SourcePosition position)
    {
        EnsureSufficientStack(position);
        var next = AsyncDepth.Value + 1;
        if (next > MaxDepth)
            throw new RecursionError(position, MaxDepth);
        AsyncDepth.Value = next;
        return new AsyncGuard(true);
    }

    private static void EnsureSufficientStack(SourcePosition position)
    {
        try
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
        }
        catch (InsufficientExecutionStackException)
        {
            throw new RecursionError(position, MaxDepth);
        }
    }

    public readonly struct Guard : IDisposable
    {
        private readonly bool _entered;

        internal Guard(bool entered) => _entered = entered;

        public void Dispose()
        {
            if (_entered && _depth > 0) _depth--;
        }
    }

    public readonly struct AsyncGuard : IDisposable
    {
        private readonly bool _entered;

        internal AsyncGuard(bool entered) => _entered = entered;

        public void Dispose()
        {
            if (_entered && AsyncDepth.Value > 0) AsyncDepth.Value--;
        }
    }
}
