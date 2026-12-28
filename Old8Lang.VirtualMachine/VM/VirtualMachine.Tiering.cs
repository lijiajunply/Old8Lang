using System.Diagnostics;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.Dsl;

namespace Old8Lang.Bytecode.VM;

/// <summary>编译委托的执行资格、分层入口与诊断。</summary>
public partial class VirtualMachine
{
    private readonly VmJitPolicy _jitPolicy;
    private readonly bool _jitAllowed;
    private readonly FunctionTierTable? _tiers;
    private readonly CallSiteProfileTable? _callSites;

    private bool _jitBuilding;
    private long _delegateExecutions;
    private int _compileAttempts;
    private int _compileSuccesses;
    private int _tierInvalidations;
    private int _budgetBypasses;
    private int _untrackedEntries;
    private long _compileTicks;
    private int _compiledInstructions;

    /// <summary>以指定编译策略创建虚拟机，供测试、基准与调试宿主使用。</summary>
    internal static VirtualMachine Create(
        BytecodeFile bytecodeFile,
        VmJitPolicy jitPolicy,
        string? baseDirectory = null,
        StandardLibraryCatalog? standardLibraries = null,
        DslPluginDirectory? dslPlugins = null) =>
        new(bytecodeFile, baseDirectory, null, null, 0, null, null, null, null,
            standardLibraries ?? StandardLibraryRegistry.DefaultCatalog,
            dslPlugins ?? DslPluginDirectory.Empty,
            initializeRuntimeMetadata: true,
            jitPolicy);

    /// <summary>
    /// 当前是否可以进入编译委托。策略、平台能力、调试与分析工具、并发全局和线程归属任一否决时，
    /// 既不构建，也不复用任何已有委托。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool CanEnterCompiledCode() =>
        _jitAllowed && !_toolingEnabled && !_globalsState.IsConcurrent &&
        Environment.CurrentManagedThreadId == _ownerThreadId;

    /// <summary>
    /// 正在执行的委托能否继续进入其他委托。策略、平台能力与线程归属在进入当前委托时已确认且不会再变，
    /// 只需复查被调代码可能中途改变的工具与并发状态。
    /// </summary>
    /// <remarks>
    /// 编译代码在入口和每次外部调用之后都以 volatile 读刷新并发标志，本方法总在这样一次读取之后执行，
    /// 普通读不会被提前，取到的值不会比那次更旧；再做一次 volatile 读会让每次直调多付约 3 ns。
    /// 任务回调在线程池上另建工作虚拟机，标志须在登记回调时就由所有者线程置位，
    /// 见 <see cref="MarkConcurrentForTaskCallback(VmValue)"/>。
    /// </remarks>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool CanStayInCompiledCode()
    {
#pragma warning disable CS0420 // 有意以普通读访问 volatile 字段，理由见备注。
        ref readonly var concurrent = ref _globalsState.IsConcurrent;
#pragma warning restore CS0420
        return !_toolingEnabled && !concurrent;
    }

    /// <summary>
    /// 向任务登记语言回调时开启并发全局。等回调在线程池上创建工作虚拟机时再置位就晚了：
    /// 所有者线程可能正停在不会刷新标志的编译循环里。编译代码只为这些方法名生成本调用。
    /// </summary>
    internal void MarkConcurrentForTaskCallback(VmValue receiver)
    {
        if (receiver.Kind == VmValueKind.Object && receiver.ObjectRef is TaskLangValue)
        {
            _globalsState.IsConcurrent = true;
        }
    }

    /// <summary>字节码循环在分派方法调用前检查栈上的接收者；命名实参同样计入实参个数。</summary>
    private void MarkConcurrentForTaskCallback(Instruction instruction, VmStack stack)
    {
        if (instruction.Operand is object[] { Length: >= 2 } operands &&
            operands[0] is int argumentCount and > 1 && stack.Count >= argumentCount &&
            operands[1] is string methodName && IsTaskCallbackMethod(methodName))
        {
            MarkConcurrentForTaskCallback(stack.PeekAt(argumentCount - 1));
        }
    }

    private static bool IsTaskCallbackMethod(string methodName) => methodName is
        "Then" or "then" or "Catch" or "catch" or "Finally" or "finally" or "ContinueWith" or "continueWith";

    /// <summary>
    /// 语言函数帧的唯一入口决策。返回可执行的委托；返回 null 时执行字节码，
    /// <paramref name="observed"/> 非空则需在帧内采集回跳。
    /// </summary>
    private CompiledFunction? EnterFunction(FunctionMetadata function, out FunctionTierState? observed)
    {
        observed = null;
        if (!CanEnterCompiledCode())
        {
            return null;
        }

        if (_tiers is not { } tiers)
        {
            return TryGetCompiledFunction(function, function.GetInstructionArray(), out var shared) ? shared : null;
        }

        // 附着签名时生成的元数据副本是临时对象且从不可编译，登记只会挤占画像名额。
        if (function.HasDeclaredFunctionSignature)
        {
            return null;
        }

        var state = tiers.GetOrAdd(function);
        if (state is null)
        {
            _untrackedEntries++;
            return null;
        }

        if (state.FindCompiled() is { } current)
        {
            state.CountEntry();
            return state.WantsSpecialization && !_jitBuilding ? TrySpecialize(tiers, state) ?? current : current;
        }

        if (!state.IsVersionCurrent || state.Compiled is not null)
        {
            InvalidateTier(tiers, state);
        }

        state.CountEntry();
        ApplySharedHeat(state);
        if (state.Tier == FunctionTier.Rejected)
        {
            return null;
        }

        if (state.IsReady(_jitPolicy, tiers.CompiledRoots < _jitPolicy.MaxCompiledRoots) &&
            !_jitPolicy.ObserveOnly && !_jitBuilding &&
            TryPromote(tiers, state) is { } promoted)
        {
            return promoted;
        }

        state.AcceptsLoopEntry = _jitPolicy.ReplaceLoops && !_jitPolicy.ObserveOnly;
        observed = state;
        return null;
    }

    /// <summary>离开帧或进入异常处理时，把尚未合并的回跳并入函数总数。</summary>
    private void MergeBackEdges(FunctionTierState? observedTier, ref int granted, int remaining)
    {
        if (observedTier is not null && granted > 0)
        {
            observedTier.AddBackEdges(granted - remaining, _jitPolicy.BackEdgeThreshold);
            granted = remaining;
            ShareHeat(observedTier);
        }
    }

    /// <summary>
    /// 编译代码发起直调前的只读查询，不计入热度；返回 null 时由调用方改走普通调用。只能由正在执行的委托调用。
    /// 并发标志由调用方局部缓存传入；<paramref name="eagerTarget"/> 表示构建时已确认完整方法体的即时编译目标。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private CompiledFunction? ResolveDirectTarget(CompiledFunction target, bool currentConcurrency, bool eagerTarget)
    {
        if (_toolingEnabled || currentConcurrency)
        {
            return null;
        }

        if (eagerTarget)
        {
            // 即时编译在构建调用方时已经确认直接目标有完整方法体。
            return target;
        }

        if (target.Tier is { } tier)
        {
            return tier.FindDirectlyEnterable();
        }

        // 共享的即时编译产物在发布时已完整；自适应占位但画像已满的目标没有函数体。
        return target.Body is null ? null : target;
    }

    private void InvalidateTier(FunctionTierTable tiers, FunctionTierState state)
    {
        if (state.Compiled is not null)
        {
            tiers.CompiledRoots--;
        }

        _tierInvalidations++;
        state.Reset();
    }

    private CompiledFunction? TryPromote(FunctionTierTable tiers, FunctionTierState state)
    {
        if (tiers.CompiledRoots >= _jitPolicy.MaxCompiledRoots)
        {
            _budgetBypasses++;
            state.BypassForCapacity();
            return null;
        }

        if (TryAdoptShared(tiers, state) is { } adopted)
        {
            return adopted;
        }

        var session = new CompilationSession(_jitPolicy, tiers, state);
        var compiled = BuildTier(state, session, out var rejection, out var detail);
        if (compiled is null)
        {
            ShareTier1(state, null);
            if (rejection == VmJitRejection.UnsupportedFunction)
            {
                state.Reject(rejection);
            }
            else
            {
                state.Defer(rejection, detail, _jitPolicy);
            }

            return null;
        }

        state.Publish(compiled, session.Feedback);
        tiers.CompiledRoots++;
        _compileSuccesses++;
        _compiledInstructions += session.InstructionCount;
        ShareTier1(state, compiled);
        return compiled;
    }

    /// <summary>构建一个委托但不发布；失败时返回 null 并区分永久拒绝与可恢复失败。</summary>
    private CompiledFunction? BuildTier(
        FunctionTierState state, CompilationSession session, out VmJitRejection rejection, out string? detail)
    {
        rejection = VmJitRejection.UnsupportedFunction;
        detail = null;
        var started = Stopwatch.GetTimestamp();
        _compileAttempts++;
        _jitBuilding = true;
        _buildUsedExternalClass = false;
        try
        {
            _jitPolicy.BeforeBuild?.Invoke(state.Function);
            var compiled = new CompiledFunctionCompiler(this, state.Function, session)
                .CompileRoot(state.Function.GetInstructionArray());
            if (compiled is null)
            {
                return null;
            }

            compiled.Tier = state;
            compiled.Dependencies = session.GetInlinedDependencies();
            if (state.IsVersionCurrent && compiled.HasCurrentDependencies)
            {
                rejection = VmJitRejection.None;
                return compiled;
            }

            rejection = VmJitRejection.BuildFailure;
            detail = "构建期间字节码版本发生变化";
            return null;
        }
        catch (UnsupportedCompiledFunctionException)
        {
            return null;
        }
        catch (CompilationBudgetException)
        {
            _budgetBypasses++;
            rejection = VmJitRejection.BuildBudget;
            return null;
        }
        catch (Exception failure) when (failure is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            rejection = VmJitRejection.BuildFailure;
            detail = $"{failure.GetType().Name}: {failure.Message}";
            return null;
        }
        finally
        {
            _jitBuilding = false;
            _compileTicks += Stopwatch.GetTimestamp() - started;
        }
    }

    /// <summary>
    /// 直接调用目标尚未晋级、已失效或当前不允许执行委托时，用已求值的实参为它建普通帧。
    /// 目标在构建时已按索引绑定，这里不再按名称解析：模块函数可能正在导入方的虚拟机里执行，
    /// 按名称查找会落到导入方的同名函数上。实参校验与直接进入委托时相同。
    /// </summary>
    /// <remarks>
    /// 能走到这里的目标参数个数固定，且不是异步函数、生成器或泛型函数，构建调用方时已核对。
    /// <paramref name="callerFile"/> 只用于实参类型的可见性：编译后的主文件代码进入模块委托时传的是主文件，
    /// 它不一定是目标所属的文件。
    /// </remarks>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private VmValue InvokeDirectThroughFrame(
        Instruction instruction,
        BytecodeFile callerFile,
        ConstantPool pool,
        FunctionMetadata target,
        int argumentCount,
        VmValue a0 = default,
        VmValue a1 = default,
        VmValue a2 = default,
        VmValue a3 = default,
        VmValue a4 = default,
        VmValue a5 = default,
        VmValue a6 = default,
        VmValue a7 = default)
    {
        // 实参数组只在冷路径构造；放在调用方会让热路径的每次直调都清零这段栈空间。
        ReadOnlySpan<VmValue> arguments = [a0, a1, a2, a3, a4, a5, a6, a7];
        var stack = Stack;
        var baseline = stack.Count;
        var locals = RentLocalsBuffer(target.LocalCount);
        arguments[..Math.Min(argumentCount, target.LocalCount)].CopyTo(locals);
        if (target.TryGetPositionalFastCallTypeKinds(argumentCount, out var kinds))
        {
            for (var index = 0; index < argumentCount; index++)
            {
                ValidateCompiledArgument(
                    kinds, target, index, arguments[index], instruction, callerFile, locals);
            }
        }

        var frame = RentCallFrame(target, locals, target.LocalCount, usesPooledLocals: target.LocalCount > 0);
        // 帧内的后续调用按所属文件解析索引，必须以目标函数为准。
        var targetFile = ResolveFunctionBytecodeFile(target, pool);
        frame.ClosureEnvironment = AttachModuleGlobalsEnvironment(null, FindLoadedModuleForFile(targetFile)?.Globals);
        frame.ConstantPool = pool;
        frame.DefiningFile = targetFile;
        try
        {
            // 帧与局部变量缓冲区由 ExecuteFrame 归还。
            ExecuteFrame(frame, stack);
            return stack.Pop();
        }
        finally
        {
            while (stack.Count > baseline)
            {
                stack.PopDiscard();
            }
        }
    }

    /// <summary>
    /// 诊断：按 <see cref="TryGetCompiledMethodTarget"/> 的同一条件判定本次方法调用的走向并计数。
    /// 只由开启画像的虚拟机所编译的代码调用。
    /// </summary>
    internal void RecordMethodDispatch(Instruction instruction, VmValue receiver, int argumentCount)
    {
        const int maxPositionalArguments = 4;
        MethodDispatchOutcome outcome;
        if (receiver.Kind != VmValueKind.Object ||
            receiver.AsObject is not BytecodeObjectInstance { Metadata: { } type } ||
            instruction.InlineCache is not MethodCallInlineCache cache ||
            LookupMethodCallInlineCache(cache, type) is not { } entry)
        {
            outcome = MethodDispatchOutcome.CacheMiss;
        }
        else if (argumentCount > maxPositionalArguments || !entry.CanFastPositional ||
                 entry.ExpectedArgCount != argumentCount || entry.FastParamKinds is null)
        {
            outcome = MethodDispatchOutcome.UnsupportedShape;
        }
        else
        {
            outcome = GetCompiledFunctionCached(entry.Method.Function) is { FastParameterKinds: not null }
                ? MethodDispatchOutcome.CompiledTarget
                : MethodDispatchOutcome.TargetUnavailable;
        }

        _callSites?.Record(instruction, receiver, outcome);
    }

    /// <summary>生成当前策略计数与函数状态的只读快照。</summary>
    internal VmJitSnapshot GetJitSnapshot() => new(
        _jitPolicy.Mode,
        _jitAllowed,
        _delegateExecutions,
        _compileAttempts,
        _compileSuccesses,
        _tierInvalidations,
        _budgetBypasses,
        _untrackedEntries,
        Stopwatch.GetElapsedTime(0, _compileTicks),
        _compiledInstructions,
        _specializations,
        _tiers is null
            ? []
            : [.. _tiers.States.Select(static state => new FunctionTierSnapshot(
                state.Function.Name, state.Function.Instructions.Count, state.Tier, state.Entries, state.BackEdges,
                state.ReadyAtEntry, state.Rejection, state.FailureDetail,
                state.Specializations, state.Despecializations, state.GuardFailures))],
        _callSites is null ? [] : [.. _callSites.Sites],
        _callSites?.Dropped ?? 0,
        _sharedAdoptions,
        _loopEntries);
}
