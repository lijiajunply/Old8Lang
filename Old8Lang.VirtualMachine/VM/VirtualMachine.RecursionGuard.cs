using System.Runtime.CompilerServices;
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

    [ThreadStatic]
    private static bool s_recursionUnwinding;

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
        return s_recursionUnwinding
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
        s_recursionUnwinding = true;
        throw new RecursionError(
            new Old8Lang.AST.Expression.LangId(function.Name, position: function.DeclarationPosition),
            "递归调用耗尽可用栈空间，请检查递归终止条件或改用迭代");
    }
}
