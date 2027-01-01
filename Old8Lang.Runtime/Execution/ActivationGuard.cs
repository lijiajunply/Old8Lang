using System.Runtime.CompilerServices;
using Old8Lang.Error;

namespace Old8Lang.Execution;

/// <summary>字段初始化和生成器恢复会绕过普通函数的调用深度检查。仅统计正在执行的层，挂起不占深度。</summary>
internal readonly struct ActivationGuard : IDisposable
{
    [ThreadStatic] private static int _depth;

    // 生成器每层会递归进入循环、访问器和清理代码，线程池工作线程的可用栈比主线程小。
    public static ActivationGuard Enter(SourcePosition position, int limit = 200)
    {
        if (_depth >= limit || !RuntimeHelpers.TryEnsureSufficientExecutionStack())
            throw new RecursionError(position, limit);

        _depth++;
        return new ActivationGuard();
    }

    public void Dispose() => _depth--;
}
