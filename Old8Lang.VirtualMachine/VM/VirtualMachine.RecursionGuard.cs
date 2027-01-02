using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

namespace Old8Lang.Bytecode.VM;

partial class VirtualMachine
{
    // 一次递归错误展开的上下文。清理代码执行期间会暂时挂起它，使清理内部捕获的
    // 异常与递归错误不会污染外层展开状态或误消费待替换的清理异常。
    private sealed class RecursionUnwindContext(RecursionError error)
    {
        public RecursionError Error { get; } = error;
        public Exception? PendingCleanupException { get; set; }
    }

    // 异常展开、finally/defer 清理和生成器恢复都需要在触发保护后继续执行一段时间。
    // 在运行时探针之上额外预留一段栈，避免刚越过阈值时在清理路径耗尽宿主栈。
    private const int VmStackReserveBytes = 128 * 1024;

    /// <summary>共享执行会话是否曾触发递归保护，包括被语言层捕获或异步任务内触发的错误。</summary>
    public bool RecursionLimitReached => _globalsState.RecursionLimitReached;

    [SkipLocalsInit]
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool HasVmStackSpace()
    {
        Span<byte> reserve = stackalloc byte[VmStackReserveBytes];
        var hasSpace = RuntimeHelpers.TryEnsureSufficientExecutionStack();
        TouchStackReserve(reserve);
        return hasSpace;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TouchStackReserve(Span<byte> reserve)
    {
        reserve[0] = 1;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsRecursionReserveActive(ThreadExecutionState state) =>
        state.RecursionUnwind is not null || state.RecursionCleanupDepth > 0;

    private bool HasVmStackSpaceForCall()
    {
        // 递归错误展开或清理期间复用先前预留的余量完成 finally/defer 清理；
        // 不再叠加新的 128 KB 预留，否则清理入口本身就会再次触发保护。
        if (IsRecursionReserveActive(GetThreadState()))
            return RuntimeHelpers.TryEnsureSufficientExecutionStack();

        if (OperatingSystem.IsBrowser() || OperatingSystem.IsWasi())
            return HasVmStackSpace();

        // 桌面栈向低地址增长：同一线程已验证过更深的栈位置时，较浅调用无需重复探测。
        byte marker = 0;
        var address = (nuint)Unsafe.ByteOffset(ref Unsafe.NullRef<byte>(), ref marker);
        if (s_checkedStackAddress != 0 && address >= s_checkedStackAddress)
            return true;
        if (!HasVmStackSpace()) return false;
        s_checkedStackAddress = address;
        return true;
    }

    private void EnsureVmStackSpace(FunctionMetadata function)
    {
        if (!HasVmStackSpaceForCall())
            ThrowRecursionError(function);
    }

    private void ThrowRecursionError(FunctionMetadata function)
    {
        _globalsState.RecursionLimitReached = true;
        var error = new RecursionError(
            new Old8Lang.AST.Expression.LangId(function.Name, position: function.DeclarationPosition),
            "递归调用耗尽可用栈空间，请检查递归终止条件或改用迭代");
        GetThreadState().RecursionUnwind = new RecursionUnwindContext(error);
        throw error;
    }

    private void ResetStaleRecursionUnwindState()
    {
        var state = GetThreadState();
        if (state.RecursionCleanupDepth != 0) return;
        state.RecursionUnwind = null;
    }

    private Exception CreateVmException(VmValue exceptionValue)
    {
        var payload = exceptionValue.ToObject();
        if (payload is RecursionError recursionError)
        {
            GetThreadState().RecursionUnwind = new RecursionUnwindContext(recursionError);
            return recursionError;
        }

        return new VmException(payload);
    }
}
