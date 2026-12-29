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

    public static readonly IReadOnlyList<MatrixDefectRule> Rules =
    [
        new("CMD-086", ByInterpreter, "Extra", "TypeValue", "!IsPrimitive"),
        new("CMD-086", ByInterpreter, "Missing", "TypeValue,ValueType", "*"),
        new("CMD-086", ByInterpreter, "Missing", "Array", "Set,Get,Slice"),
        new("CMD-086", ByInterpreter, "Missing", "Tuple", "Get,Slice"),
        new("CMD-086", ByInterpreter, "Extra", "Tuple", "Slice"),
        new("CMD-086", ByInterpreter, "Missing,Extra", "List", "Slice"),
        new("CMD-087", ByInterpreter, "Null,WrongType", "Global", "GetEnv"),
        new("CMD-088", ByInterpreter, "Missing", "Dictionary", "GetValue"),

        new("CMD-087", ByIl, "Null", "Global",
            $"{Disposers},AtomicIntCreate,Sleep,CountDownLatchCreate,Exec,GetEnv,Any,ForEach,int,double,char,Len"),
        new("CMD-087", ByIl, "WrongType", "Global", "Exec,GetEnv"),
        new("CMD-088", ByIl, "Extra", "Tuple", "ToStr"),

        new("CMD-087", ByVm, "Null", "Global", $"{Disposers},AtomicIntCreate,Sleep,CountDownLatchCreate,Exec,GetEnv,int,double,char"),
        new("CMD-087", ByVm, "WrongType", "Global", "Exec,GetEnv"),
        new("CMD-087", ByVm, "Null,WrongType", "List", VmCallbacks),
        new("CMD-087", ByVm, "Null", "List", "SetItem"),
        new("CMD-087", ByVm, "Null,WrongType", "Dictionary", "Map,Filter,ForEach")
    ];
}
