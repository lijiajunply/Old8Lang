using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.Generators;

/// <summary>
/// 异步生成器执行状态
/// 保存异步生成器函数的执行上下文，支持暂停和恢复
/// </summary>
public class AsyncGeneratorState(
    FunctionMetadata function,
    object?[]? arguments = null,
    CancellationToken cancellationToken = default)
{
    /// <summary>函数元数据</summary>
    public FunctionMetadata Function { get; } = function;

    /// <summary>函数所属字节码文件的常量池（模块异步生成器必须使用声明文件自己的常量池）。</summary>
    public ConstantPool? ConstantPool { get; init; }

    /// <summary>异步生成器帧的闭包/模块环境。</summary>
    public ClosureEnvironment? ClosureEnvironment { get; init; }

    /// <summary>当前指令指针</summary>
    public int InstructionPointer { get; set; }

    /// <summary>局部变量</summary>
    public object?[] Locals { get; set; } = new object?[function.LocalCount];

    /// <summary>操作数栈</summary>
    public VmValue[] Stack { get; set; } = [];

    /// <summary>生成器状态</summary>
    public GeneratorStatus Status { get; set; } = GeneratorStatus.NotStarted;

    /// <summary>当前yield的值</summary>
    public LangValueType? CurrentValue { get; set; }

    /// <summary>调用参数（用于首次执行）</summary>
    public object?[]? Arguments { get; set; } = arguments;

    /// <summary>挂起时尚未执行的 defer 闭包动作（栈顶在前）。</summary>
    public List<object>? DeferredActions { get; set; }

    /// <summary>挂起时尚未执行的旧式内联 defer 起始位置（栈顶在前）。</summary>
    public List<int>? DeferredStarts { get; set; }

    /// <summary>取消令牌</summary>
    public CancellationToken CancellationToken { get; set; } = cancellationToken;

    /// <summary>等待中的Task</summary>
    public Task<LangValueType>? PendingTask { get; set; }

    /// <summary>挂起在 await 点时等待的任务值（非阻塞等待模型保存）。</summary>
    public TaskLangValue? PendingAwaitTask { get; set; }

    /// <summary>挂起的 await 是否忽略取消（await 不可取消形式）。</summary>
    public bool PendingAwaitIgnoresCancellation { get; set; }

    /// <summary>挂起的 await 指令位置。</summary>
    public SourcePosition PendingAwaitPosition { get; set; }

    /// <summary>当前挂起是等待 await 完成，而不是 yield。</summary>
    public bool SuspendedAtAwait { get; set; }

    /// <summary>
    /// 保存当前执行状态（在yield时调用）
    /// </summary>
    public void SaveState(int ip, object?[] locals, VmValue[] stack)
    {
        InstructionPointer = ip;

        // 深拷贝局部变量
        Array.Copy(locals, Locals, Math.Min(locals.Length, Locals.Length));

        // 深拷贝求值栈（保留 VmValue 的原始类型与引用槽位）
        Stack = stack.Length == 0 ? [] : (VmValue[])stack.Clone();

        Status = GeneratorStatus.Suspended;
        SuspendedAtAwait = false;
        PendingAwaitTask = null;
    }

    /// <summary>在 await 未完成任务时保存挂起状态；等待任务由异步续体恢复。</summary>
    public void SaveAwaitState(int ip, object?[] locals, VmValue[] stack,
        TaskLangValue pendingTask, bool ignoreCancellation, SourcePosition position)
    {
        SaveState(ip, locals, stack);
        SuspendedAtAwait = true;
        PendingAwaitTask = pendingTask;
        PendingAwaitIgnoresCancellation = ignoreCancellation;
        PendingAwaitPosition = position;
    }

    /// <summary>
    /// 恢复执行状态（在MoveNextAsync时调用）
    /// </summary>
    public void RestoreState(out int ip, out object?[] locals, out VmValue[] stack)
    {
        ip = InstructionPointer;

        // 恢复局部变量
        locals = new object?[Locals.Length];
        Array.Copy(Locals, locals, Locals.Length);

        // 恢复求值栈
        stack = Stack.Length == 0 ? [] : (VmValue[])Stack.Clone();
    }

    /// <summary>
    /// 标记生成器已完成
    /// </summary>
    public void Complete()
    {
        Status = GeneratorStatus.Completed;
        CurrentValue = null;
        PendingTask = null;
        PendingAwaitTask = null;
        SuspendedAtAwait = false;
    }
}
