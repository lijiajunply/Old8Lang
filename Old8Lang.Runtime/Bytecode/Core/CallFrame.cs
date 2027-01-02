using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Execution;

namespace Old8Lang.Bytecode.Core;

/// <summary>
/// 调用栈帧
/// </summary>
public class CallFrame
{
    /// <summary>当前执行的函数</summary>
    public FunctionMetadata Function { get; private set; }

    /// <summary>局部变量数组（类型化值存储，避免基础类型读写装箱）</summary>
    public VmValue[] Locals { get; private set; }

    /// <summary>局部变量有效槽位数量</summary>
    public int LocalCount { get; private set; }

    /// <summary>局部变量数组是否来自池</summary>
    public bool UsesPooledLocals { get; private set; }

    /// <summary>指令指针(Instruction Pointer)</summary>
    public int IP { get; set; }

    /// <summary>返回地址(调用者的栈帧)</summary>
    public CallFrame? Caller { get; set; }

    /// <summary>函数参数(用于调试)</summary>
    public object?[]? Arguments { get; set; }

    /// <summary>
    /// 性能分析采样（仅在虚拟机启用 <c>VMProfiler</c> 时非 null；帧池复用时必须清空）
    /// </summary>
    internal ProfileSample? ProfileSample { get; set; }

    private Stack<int>? _deferStack;
    private Stack<object>? _deferredActions;
    private List<(int StartIP, object Instance)>? _objectInitScopes;

    /// <summary>登记本帧内由 NewObject 开启的对象构造生命周期，随正常结束标记或异常展开收口。</summary>
    public void BeginObjectInitialization(int startIp, object instance)
    {
        PropertyInitGuard.Begin(instance);
        (_objectInitScopes ??= []).Add((startIp, instance));
    }

    /// <summary>结束本帧内指定对象的构造生命周期（对象初始化完成或已释放）。</summary>
    public void EndObjectInitialization(object instance)
    {
        if (_objectInitScopes is null) return;
        for (var i = _objectInitScopes.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_objectInitScopes[i].Instance, instance)) continue;
            PropertyInitGuard.End(instance);
            _objectInitScopes.RemoveAt(i);
            return;
        }
    }

    /// <summary>异常离开受保护区间时，结束起始指令位于该区间内的对象构造生命周期。</summary>
    public void AbortObjectInitializationsInRange(int startIp, int endIpExclusive)
    {
        if (_objectInitScopes is null || _objectInitScopes.Count == 0) return;
        for (var i = _objectInitScopes.Count - 1; i >= 0; i--)
        {
            var scope = _objectInitScopes[i];
            if (scope.StartIP < startIp || scope.StartIP >= endIpExclusive) continue;
            PropertyInitGuard.End(scope.Instance);
            _objectInitScopes.RemoveAt(i);
        }
    }

    /// <summary>帧退出、复用时结束所有仍处于构造阶段的对象生命周期。</summary>
    public void AbortAllObjectInitializations()
    {
        if (_objectInitScopes is null || _objectInitScopes.Count == 0) return;
        for (var i = _objectInitScopes.Count - 1; i >= 0; i--)
            PropertyInitGuard.End(_objectInitScopes[i].Instance);
        _objectInitScopes.Clear();
    }

    /// <summary>Defer栈 - 存储延迟执行的指令位置(LIFO顺序)，按需分配</summary>
    public Stack<int> DeferStack => _deferStack ??= new Stack<int>();

    /// <summary>
    /// 注册一个运行期延迟动作（闭包值）。
    /// </summary>
    /// <remarks>
    /// 新编译的字节码把 defer 体编译成零参闭包：循环内每轮注册一次、执行时读到变量当时的值，
    /// 执行发生在函数出口的独立调用帧里（不会触发本帧受保护区域的 finally）。
    /// </remarks>
    public void PushDeferredAction(object action) => (_deferredActions ??= new Stack<object>()).Push(action);

    /// <summary>按 LIFO 弹出一个运行期延迟动作。</summary>
    public bool TryPopDeferredAction(out object action)
    {
        if (_deferredActions is { Count: > 0 })
        {
            action = _deferredActions.Pop();
            return true;
        }

        action = null!;
        return false;
    }

    /// <summary>取出全部延迟动作（栈顶在前）并清空，供生成器挂起时保存。</summary>
    public List<object>? SnapshotDeferredActions()
    {
        if (_deferredActions is not { Count: > 0 })
            return null;
        var snapshot = new List<object>(_deferredActions.Count);
        while (_deferredActions.Count > 0)
            snapshot.Add(_deferredActions.Pop());
        return snapshot;
    }

    /// <summary>恢复生成器挂起时保存的延迟动作（栈顶在前）。</summary>
    public void RestoreDeferredActions(IReadOnlyList<object>? actions)
    {
        if (actions is not { Count: > 0 })
            return;
        _deferredActions = new Stack<object>(actions.Count);
        for (var i = actions.Count - 1; i >= 0; i--)
            _deferredActions.Push(actions[i]);
    }

    /// <summary>取出旧式内联 defer 起始位置（栈顶在前）并清空，供生成器挂起时保存。</summary>
    public List<int>? SnapshotDeferStarts()
    {
        if (_deferStack is not { Count: > 0 })
            return null;
        var snapshot = new List<int>(_deferStack.Count);
        while (_deferStack.Count > 0)
            snapshot.Add(_deferStack.Pop());
        return snapshot;
    }

    /// <summary>恢复旧式内联 defer 起始位置（栈顶在前）。</summary>
    public void RestoreDeferStarts(IReadOnlyList<int>? starts)
    {
        if (starts is not { Count: > 0 })
            return;
        _deferStack = new Stack<int>(starts.Count);
        for (var i = starts.Count - 1; i >= 0; i--)
            _deferStack.Push(starts[i]);
    }

    /// <summary>生成器ID（如果此帧是生成器函数的执行帧）</summary>
    public int? GeneratorId { get; set; }

    /// <summary>异步生成器ID（如果此帧是异步生成器函数的执行帧）</summary>
    public int? AsyncGeneratorId { get; set; }

    /// <summary>闭包捕获的变量环境（用于闭包函数）</summary>
    public ClosureEnvironment? ClosureEnvironment { get; set; }

    /// <summary>
    /// 本帧内通过 MakeClosure 声明的嵌套闭包（按函数元数据索引）。同名嵌套异步函数重入时，
    /// 调用点据此取回本帧声明的闭包环境，不被其他调用写入的全局同名槽位覆盖。
    /// </summary>
    public Dictionary<FunctionMetadata, ClosureValue>? LocalClosures { get; set; }

    /// <summary>登记本帧内刚刚创建的嵌套闭包（调用点按函数元数据取回本帧环境）。</summary>
    public void RememberLocalClosure(FunctionMetadata function, ClosureValue closure) =>
        (LocalClosures ??= new Dictionary<FunctionMetadata, ClosureValue>())[function] = closure;

    /// <summary>
    /// 注解已在运行期被 `del` 清除的局部槽位索引集合（按需分配）。
    /// 无注解写入不再受声明注解的类型检查约束；带注解的显式声明重新启用。
    /// </summary>
    public HashSet<int>? ClearedAnnotationLocals { get; set; }

    /// <summary>常量池（用于模块导入的函数）</summary>
    public ConstantPool? ConstantPool { get; set; }

    /// <summary>函数所属字节码文件（用于模块函数索引到定义模块的函数表）</summary>
    public BytecodeFile? DefiningFile { get; set; }

    /// <summary>
    /// 帧入口时共享求值栈的深度（调用方已压入的操作数仍位于该深度之下）。
    /// 异常被本帧 catch 捕获时，先把求值栈截断回该深度再压入异常对象，
    /// 这样异常发生前压入的临时值（例如守卫指令待写入值的副本）不会顶替调用方操作数。
    /// </summary>
    public int OperandStackBase { get; set; }

    /// <summary>帧入口时的错误处理器栈深度；帧退出时回收到该深度，避免遗留 catch 绑定。</summary>
    public int ErrorHandlerDepthBase { get; set; }

    /// <summary>本帧是否由真异步帧循环驱动（只有这种帧允许挂起宿主异步任务）。</summary>
    public bool IsAsyncExecutionFrame { get; set; }

    /// <summary>
    /// 本次调用是否已向求值栈留下返回值
    /// </summary>
    /// <remarks>
    /// 调用约定要求"一次调用在求值栈上恰好留下一个值"：有 return 的函数由 Return 指令压入返回值，
    /// 无返回值的函数（ReturnVoid 或函数体执行到末尾）不会压入任何值。调用方据此补一个
    /// VoidLangValue 占位，否则把无返回值的调用当作值使用时（例如 "r &lt;- f()" 而 f 没有 return）
    /// 会读到空栈。
    /// </remarks>
    public bool LeftReturnValue { get; set; }

    /// <summary>
    /// 带规约函数入口时捕获的参数标量快照（仅函数有 requires/ensures 时分配）。
    /// </summary>
    public Dictionary<int, Runtime.Contracts.ContractScalar>? ContractParameterSnapshots { get; set; }

    /// <summary>ensures 中 old(this.field) 的入口快照。</summary>
    public Dictionary<string, Runtime.Contracts.ContractScalar>? OldFieldSnapshots { get; set; }

    /// <summary>
    /// 创建调用栈帧（默认分配新的局部变量数组）
    /// </summary>
    public CallFrame(FunctionMetadata function, int localCount)
        : this(function, new VmValue[localCount], localCount, usesPooledLocals: false)
    {
    }

    /// <summary>
    /// 创建调用栈帧（允许外部提供局部变量数组）
    /// </summary>
    public CallFrame(FunctionMetadata function, VmValue[] locals, int localCount, bool usesPooledLocals)
    {
        Function = function;
        Locals = locals;
        LocalCount = localCount;
        UsesPooledLocals = usesPooledLocals;
    }

    /// <summary>
    /// 从对象池取出后重新初始化（复用帧实例，避免分配）
    /// </summary>
    internal void ReinitializeFromPool(FunctionMetadata function, VmValue[] locals, int localCount, bool usesPooledLocals)
    {
        Function = function;
        Locals = locals;
        LocalCount = localCount;
        UsesPooledLocals = usesPooledLocals;
        IP = 0;
        Caller = null;
        Arguments = null;
        _deferStack?.Clear();   // 清空但保留 Stack 实例，下次继续复用
        _deferredActions?.Clear();
        AbortAllObjectInitializations();
        GeneratorId = null;
        AsyncGeneratorId = null;
        ClosureEnvironment = null;
        LocalClosures?.Clear();
        ConstantPool = null;
        DefiningFile = null;
        InlineExecutedFinallyStarts = null;
        InlineFinallyExceptionIP = null;
        ClearedAnnotationLocals?.Clear();
        // 帧是池化复用的，必须清掉上一次调用留下的返回值标记与求值栈基准，
        // 否则复用该帧的无返回值函数会被误判为"已留下返回值"，或异常展开时截断到旧深度
        LeftReturnValue = false;
        IsAsyncExecutionFrame = false;
        OperandStackBase = 0;
        ContractParameterSnapshots = null;
        OldFieldSnapshots = null;
    }

    /// <summary>
    /// 归还对象池前清理持有的引用（防止 [ThreadStatic] 帧池作为 GC root 滞留 FunctionMetadata/GlobalSlot/Locals）
    /// </summary>
    internal void ClearForPool()
    {
        Function = null!;
        Locals = [];
        LocalCount = 0;
        UsesPooledLocals = false;
        Arguments = null;
        ClosureEnvironment = null;
        LocalClosures = null;
        ConstantPool = null;
        DefiningFile = null;
        Caller = null;
        ProfileSample = null;
        InlineExecutedFinallyStarts = null;
        InlineFinallyExceptionIP = null;
        ClearedAnnotationLocals = null;
        AbortAllObjectInitializations();
        _objectInitScopes = null;
        OperandStackBase = 0;
        ContractParameterSnapshots = null;
        OldFieldSnapshots = null;
    }

    /// <summary>
    /// 内联异常快速路径已经执行过的 finally 起点集合；慢路径分发前消费，
    /// 避免同一个 finally 在“内联探测 + HandleException”之间被重复执行。
    /// </summary>
    internal HashSet<int>? InlineExecutedFinallyStarts { get; set; }

    /// <summary>
    /// 内联展开 finally 时异常抛出的指令位置；外帧异常分派应按 finally 内的位置处理，
    /// 不能退回 return/jump 指令而误入同一 try 的 catch。
    /// </summary>
    internal int? InlineFinallyExceptionIP { get; set; }

    /// <summary>是否存在待执行的 defer（运行期动作或旧式内联指令）</summary>
    public bool HasDeferredInstructions =>
        _deferStack is { Count: > 0 } || _deferredActions is { Count: > 0 };

    /// <summary>尝试弹出一个 defer 入口</summary>
    public bool TryPopDefer(out int deferStartPosition)
    {
        if (_deferStack is { Count: > 0 })
        {
            deferStartPosition = _deferStack.Pop();
            return true;
        }

        deferStartPosition = default;
        return false;
    }

    /// <summary>
    /// 获取当前指令
    /// </summary>
    public Instruction? CurrentInstruction
    {
        get
        {
            if (IP >= 0 && IP < Function.Instructions.Count)
                return Function.Instructions[IP];
            return null;
        }
    }

    /// <summary>
    /// 是否已执行完毕
    /// </summary>
    public bool IsFinished => IP >= Function.Instructions.Count;

    public override string ToString()
    {
        return $"CallFrame[{Function.Name}, IP={IP}/{Function.Instructions.Count}]";
    }
}
