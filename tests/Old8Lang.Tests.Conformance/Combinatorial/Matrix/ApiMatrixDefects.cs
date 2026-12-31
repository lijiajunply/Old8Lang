using static Old8Lang.Tests.Conformance.Combinatorial.Matrix.MatrixDefectRules;

namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>API 非法实参矩阵的根因，维度依次为 种类、接收者、方法名。编号说明见 design.md §6。</summary>
internal static class ApiMatrixDefects
{
    private const string Disposers =
        "AtomicIntDispose,DisposeCancellationTokenSource,ChannelDispose,CountDownLatchDispose,CyclicBarrierDispose," +
        "MutexDispose,ReadWriteLockDispose,SemaphoreDispose";

    private const string VmCallbacks =
        "TakeWhile,SkipWhile,Partition,FlatMap,FindAll,TakeWhileIndexed,SkipWhileIndexed,SortWith";

    public static readonly IReadOnlyList<MatrixDefectRule> Rules = [];
}
