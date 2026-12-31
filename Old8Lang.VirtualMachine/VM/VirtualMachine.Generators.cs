using Old8Lang.AST.Expression;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private static object?[] CopyLocalsToObjects(VmValue[] locals, int count)
    {
        var len = Math.Min(count, locals.Length);
        var result = new object?[len];
        for (int i = 0; i < len; i++)
        {
            result[i] = locals[i].Kind == VmValueKind.UpValue
                ? locals[i].AsUpValue
                : locals[i].ToObject();
        }

        return result;
    }

    private static void RestoreLocalsFromObjects(object?[] source, VmValue[] target)
    {
        var len = Math.Min(source.Length, target.Length);
        for (int i = 0; i < len; i++)
        {
            target[i] = source[i] is UpValueCell cell
                ? VmValue.FromUpValue(cell)
                : VmValue.FromObject(source[i]);
        }
    }
    /// <summary>
    /// 恢复生成器执行
    /// </summary>
    /// <param name="generatorId">生成器ID</param>
    /// <returns>yield的值，如果生成器已完成则返回null</returns>
    public LangValueType? ResumeGenerator(int generatorId)
    {
        if (!_generators.TryGetValue(generatorId, out var generatorState))
        {
            throw new Exception($"生成器 {generatorId} 不存在");
        }

        // 检查生成器状态
        if (generatorState.Status == GeneratorStatus.Completed)
        {
            return null;
        }

        ResetStaleRecursionUnwindState();
        var recursionState = GetThreadState();
        EnsureVmStackSpace(generatorState.Function);

        int ip;
        object?[] locals;
        Stack<LangValueType> stack;

        // 首次执行：初始化参数到局部变量
        if (generatorState.Status == GeneratorStatus.NotStarted)
        {
            ip = 0;
            locals = new object?[generatorState.Function.LocalCount];
            stack = new Stack<LangValueType>();

            // 将参数复制到局部变量（参数占据前N个局部变量槽位）
            if (generatorState.Arguments != null)
            {
                for (int i = 0; i < generatorState.Arguments.Length && i < locals.Length; i++)
                {
                    locals[i] = generatorState.Arguments[i];
                }
            }
        }
        else
        {
            // 恢复执行状态
            generatorState.RestoreState(out ip, out locals, out stack);
        }

        // 重置状态为运行中（重要：这样可以区分 yield 暂停和函数正常结束）
        generatorState.Status = GeneratorStatus.NotStarted; // 使用 NotStarted 作为"运行中"状态

        // 创建调用帧
        var frame = new CallFrame(generatorState.Function, generatorState.Function.LocalCount)
        {
            IP = ip,
            GeneratorId = generatorId,
            ConstantPool = generatorState.ConstantPool ?? _bytecodeFile.ConstantPool,
            ClosureEnvironment = generatorState.ClosureEnvironment
        };

        // 设置局部变量
        RestoreLocalsFromObjects(locals, frame.Locals);
        frame.RestoreDeferredActions(generatorState.DeferredActions);
        frame.RestoreDeferStarts(generatorState.DeferredStarts);

        // 保存调用者的栈状态和调用栈
        var callerStack = Stack.SnapshotBottomToTop();

        // 恢复生成器的栈
        Stack.Clear();
        foreach (var item in stack.Reverse())
        {
            Stack.PushObject(item);
        }

        // 生成器帧的求值栈只包含它自己的元素，帧基准固定为 0；
        // catch 展开时据此丢弃异常前压入的临时值。
        frame.OperandStackBase = 0;

        CallStack.Push(frame);

        var completedNormally = false;
        var yielded = false;
        try
        {
            // 继续执行指令直到下一个yield或函数结束
            while (frame.IP < generatorState.Function.Instructions.Count)
            {
                var instruction = generatorState.Function.Instructions[frame.IP];
                frame.IP++;

                try
                {
                    ExecuteInstruction(instruction, frame);

                    // 检查是否遇到了yield（通过检查状态是否变为 Suspended）
                    if (generatorState.Status == GeneratorStatus.Suspended)
                    {
                        completedNormally = true;
                        yielded = true;
                        // 返回yield的值
                        return generatorState.CurrentValue;
                    }
                }
                catch (Exception ex) when (ex is not RecursionError ||
                                           HasRecursionLanguageCatch(generatorState.Function, frame.IP - 1))
                {
                    if (ex is not RecursionError && recursionState.RecursionUnwind is not null &&
                        recursionState.RecursionCleanupDepth == 0)
                    {
                        recursionState.RecursionUnwind = null;
                    }
                    // 异常处理
                    ExecuteDefers(frame);
                    if (!HandleException(ref ex, frame, generatorState.Function))
                    {
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex).Throw();
                    }
                }
            }

            // 函数正常结束
            generatorState.Complete();
            completedNormally = true;
            return null;
        }
        finally
        {
            if (recursionState.RecursionUnwind is not null)
            {
                if (completedNormally && recursionState.RecursionCleanupDepth == 0)
                {
                    recursionState.RecursionUnwind = null;
                }
                else if (!completedNormally)
                {
                    ExecuteRecursionFinallysSafely(frame, generatorState.Function);
                }
            }
            // 挂起在 yield 时 defer 留给生成器完成或关闭时执行，已随状态保存。
            if (!yielded)
                ExecuteDefers(frame);
            CallStack.Pop();

            // 恢复调用者的栈状态
            Stack.RestoreFromBottom(callerStack);
        }
    }

    /// <summary>
    /// 释放挂起的同步生成器：在挂起点展开尚未执行的 finally 并移除状态。
    /// 嵌套生成器先按帧内 for-in 枚举器找到子生成器并迭代预释放（内层先于外层），
    /// 避免深层链在 C# 栈上递归释放溢出，同时保持与正常消费一致的清理顺序。
    /// </summary>
    public void DisposeGenerator(int generatorId)
    {
        var state = GetThreadState();
        if (state.GeneratorDisposalDepth > 0)
        {
            (state.PendingGeneratorDisposals ??= new Queue<int>()).Enqueue(generatorId);
            return;
        }

        var savedOuterUnwind = state.RecursionUnwind;
        state.GeneratorDisposalDepth = 1;
        state.PendingGeneratorDisposals = new Queue<int>();
        Exception? firstError = null;
        RecursionUnwindContext? firstErrorUnwind = null;
        try
        {
            var (rootError, rootUnwind) = DisposeGeneratorTree(generatorId);
            firstError = rootError;
            firstErrorUnwind = rootUnwind;
            while (state.PendingGeneratorDisposals.TryDequeue(out var pending))
            {
                var (pendingError, pendingUnwind) = DisposeGeneratorTree(pending);
                if (firstError is null && pendingError is not null)
                {
                    firstError = pendingError;
                    firstErrorUnwind = pendingUnwind;
                }
            }
        }
        finally
        {
            state.GeneratorDisposalDepth = 0;
            state.PendingGeneratorDisposals = null;
        }

        if (firstError is null)
        {
            state.RecursionUnwind = savedOuterUnwind;
            return;
        }

        state.RecursionUnwind = firstError is RecursionError recursionError
            ? firstErrorUnwind ?? new RecursionUnwindContext(recursionError)
            : null;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(firstError).Throw();
    }

    private sealed class GeneratorDisposalFrame
    {
        public int Id { get; init; }
        public bool Expanded { get; set; }
        public List<int> Children { get; set; } = [];
        public int NextChild { get; set; }
        public Exception? PendingError { get; set; }
        public RecursionUnwindContext? PendingUnwind { get; set; }
    }

    private (Exception? Error, RecursionUnwindContext? Unwind) DisposeGeneratorTree(int rootId)
    {
        if (!_generators.ContainsKey(rootId))
            return (null, null);

        var stack = new Stack<GeneratorDisposalFrame>();
        var visited = new HashSet<int> { rootId };
        stack.Push(new GeneratorDisposalFrame { Id = rootId });
        var state = GetThreadState();
        Exception? rootError = null;
        RecursionUnwindContext? rootUnwind = null;

        while (stack.Count > 0)
        {
            var frame = stack.Peek();
            if (!frame.Expanded)
            {
                frame.Expanded = true;
                if (_generators.TryGetValue(frame.Id, out var generatorState))
                    frame.Children = FindOwnedChildGenerators(generatorState, frame.Id);
            }

            if (frame.NextChild < frame.Children.Count)
            {
                var childId = frame.Children[frame.NextChild++];
                if (visited.Add(childId))
                    stack.Push(new GeneratorDisposalFrame { Id = childId });
                continue;
            }

            stack.Pop();
            var error = frame.PendingError;
            var unwind = frame.PendingUnwind;
            state.RecursionUnwind = null;
            DisposeGeneratorOne(frame.Id, ref error, ref unwind);
            if (stack.Count == 0)
            {
                rootError = error;
                rootUnwind = unwind;
            }
            else if (error is not null)
            {
                var parent = stack.Peek();
                parent.PendingError = error;
                parent.PendingUnwind = unwind;
            }
        }

        return (rootError, rootUnwind);
    }

    private List<int> FindOwnedChildGenerators(GeneratorState generatorState, int selfId)
    {
        var children = new List<int>();
        var seen = new HashSet<int>();
        void Consider(object? value)
        {
            if (value is UpValueCell upValue)
                value = upValue.ObjectValue;
            if (value is not BytecodeGeneratorLangValue.RawEnumerator enumerator)
                return;

            var owner = enumerator.Owner;
            if (owner.IsCompleted || owner.GeneratorId == selfId) return;
            if (!_generators.TryGetValue(owner.GeneratorId, out var childState) ||
                childState.Status != GeneratorStatus.Suspended)
                return;
            if (seen.Add(owner.GeneratorId)) children.Add(owner.GeneratorId);
        }

        for (var i = generatorState.Locals.Length - 1; i >= 0; i--)
            Consider(generatorState.Locals[i]);
        foreach (var item in generatorState.Stack)
            Consider(item);
        return children;
    }

    private void DisposeGeneratorOne(int generatorId, ref Exception? firstError,
        ref RecursionUnwindContext? firstErrorUnwind)
    {
        if (!_generators.Remove(generatorId, out var generatorState))
        {
            return;
        }

        var state = GetThreadState();
        state.RecursionUnwind = null;
        try
        {
            // 未开始：函数体尚未执行，没有需要展开的清理
            if (generatorState.Status == GeneratorStatus.Suspended)
            {
                generatorState.RestoreState(out var ip, out var locals, out var stack);
                AbortSuspendedGenerator(generatorState.Function, generatorId, null, ip, locals, stack,
                    generatorState.ConstantPool, generatorState.ClosureEnvironment,
                    generatorState.DeferredActions, generatorState.DeferredStarts);
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            firstError = ex;
            firstErrorUnwind = state.RecursionUnwind is { } context && ReferenceEquals(context.Error, ex)
                ? context
                : null;
        }
        finally
        {
            state.RecursionUnwind = null;
            generatorState.Complete();
        }
    }

    /// <summary>
    /// 在挂起点展开生成器尚未执行的 finally（内层在外层之前）。
    /// </summary>
    /// <param name="asyncGeneratorId">参数。</param>
    /// <param name="function">参数。</param>
    /// <param name="generatorId">参数。</param>
    /// <param name="locals">参数。</param>
    /// <param name="stack">参数。</param>
    /// <param name="ip">挂起时保存的下一条指令位置（-1 即 yield/await 本身，用于定位所在受保护区域）</param>
    private void AbortSuspendedGenerator(
        FunctionMetadata function,
        int? generatorId,
        int? asyncGeneratorId,
        int ip,
        object?[] locals,
        Stack<LangValueType> stack,
        ConstantPool? constantPool = null,
        ClosureEnvironment? closureEnvironment = null,
        List<object>? deferredActions = null,
        List<int>? deferredStarts = null)
    {
        EnsureVmStackSpace(function);

        var frame = new CallFrame(function, function.LocalCount)
        {
            IP = ip,
            GeneratorId = generatorId,
            AsyncGeneratorId = asyncGeneratorId,
            ConstantPool = constantPool ?? _bytecodeFile.ConstantPool,
            ClosureEnvironment = closureEnvironment
        };
        RestoreLocalsFromObjects(locals, frame.Locals);
        frame.RestoreDeferredActions(deferredActions);
        frame.RestoreDeferStarts(deferredStarts);

        var callerStack = Stack.SnapshotBottomToTop();
        Stack.Clear();
        foreach (var item in stack.Reverse())
        {
            Stack.PushObject(item);
        }

        // 与 ResumeGenerator 一致：取消/清理期间帧基准为 0
        frame.OperandStackBase = 0;

        CallStack.Push(frame);
        try
        {
            try
            {
                var pending = new PendingReturnState();
                ExecuteFinallyBlocksForReturn(frame, function, ref pending);
            }
            finally
            {
                // 设计约定：生成器提前关闭时先展开 finally，再执行 defer。
                ExecuteDefers(frame);
            }
        }
        finally
        {
            CallStack.Pop();
            Stack.RestoreFromBottom(callerStack);
        }
    }
}
