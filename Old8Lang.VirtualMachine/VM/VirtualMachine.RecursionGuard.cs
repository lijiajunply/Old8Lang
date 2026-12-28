using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

namespace Old8Lang.Bytecode.VM;

partial class VirtualMachine
{
    // 异常展开、finally/defer 清理和生成器恢复都需要在触发保护后继续执行一段时间。
    // 在运行时探针之上额外预留一段栈，避免刚越过阈值时在清理路径耗尽宿主栈。
    private const int VmStackReserveBytes = 128 * 1024;

    /// <summary>本实例是否曾触发递归保护，包括被语言层捕获的错误。</summary>
    public bool RecursionLimitReached { get; private set; }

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

    private bool HasVmStackSpaceForCall()
    {
        // 递归错误展开期间复用先前预留的余量完成 finally/defer 清理；
        // 不再叠加一份新的预留，否则清理入口本身就会再次触发保护。
        return GetThreadState().RecursionUnwinding
            ? RuntimeHelpers.TryEnsureSufficientExecutionStack()
            : HasVmStackSpace();
    }

    private void EnsureVmStackSpace(FunctionMetadata function)
    {
        if (!HasVmStackSpaceForCall())
            ThrowRecursionError(function);
    }

    private void ThrowRecursionError(FunctionMetadata function)
    {
        RecursionLimitReached = true;
        var state = GetThreadState();
        state.RecursionUnwinding = true;
        throw new RecursionError(
            new Old8Lang.AST.Expression.LangId(function.Name, position: function.DeclarationPosition),
            "递归调用耗尽可用栈空间，请检查递归终止条件或改用迭代");
    }

    private void ResetStaleRecursionUnwindState()
    {
        var state = GetThreadState();
        if (state.RecursionCleanupDepth != 0) return;
        state.RecursionUnwinding = false;
        state.PendingRecursionCleanupException = null;
    }

    private void ClearRecursionUnwindState()
    {
        var state = GetThreadState();
        state.RecursionUnwinding = false;
        state.PendingRecursionCleanupException = null;
    }

    private void ExecuteRecursionFinallysSafely(CallFrame frame, FunctionMetadata function)
    {
        var state = GetThreadState();
        state.RecursionCleanupDepth++;
        try
        {
            ExecuteRecursionFinallys(frame, function);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 清理自身抛出的新错误暂存起来，继续沿宿主栈展开；
            // 到达语言 catch 或根帧时再以新错误接管，避免在栈底附近重新分发异常。
            state.PendingRecursionCleanupException = ex;
        }
        finally
        {
            state.RecursionCleanupDepth--;
        }
    }

    private Exception CreateVmException(VmValue exceptionValue)
    {
        var payload = exceptionValue.ToObject();
        if (payload is RecursionError recursionError)
        {
            GetThreadState().RecursionUnwinding = true;
            return recursionError;
        }

        return new VmException(payload);
    }
}
