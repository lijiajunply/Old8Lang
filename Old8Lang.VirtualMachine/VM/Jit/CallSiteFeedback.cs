using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 单态特化用的调用点反馈，嵌在本虚拟机的委托里，只由所有者线程访问。
/// 连续窗口由同一接收者类型主导且样本足够后请求特化，类型变化时撤回；特化后统计保护失败并决定降级。
/// </summary>
internal sealed class CallSiteFeedback(
    FunctionTierState owner, Instruction instruction, VmJitPolicy policy, long globalsOwnerId)
{
    private const int MaxTrackedTypes = 4;

    private readonly ClassMetadata?[] _types = new ClassMetadata?[MaxTrackedTypes];
    private readonly int[] _counts = new int[MaxTrackedTypes];
    private ClassMetadata? _previousDominant;
    private int _windowSamples;
    private int _resting;
    private int _stableSamples;
    private int _unstableWindows;
    private int _failureWindowStart;
    private int _windowFailures;

    /// <summary>是否仍在采样；由生成的代码直接读取，停用后不再调用 <see cref="Observe"/>。</summary>
    public bool Active = true;

    /// <summary>特化代码中该调用点的执行次数，由生成的代码直接递增，允许回绕。</summary>
    public int GuardedExecutions;

    public Instruction Instruction { get; } = instruction;

    /// <summary>
    /// 稳定类型在本虚拟机中已证明唯一的方法绑定；为 null 表示尚未稳定或已停用。
    /// 指令上的内联缓存由共享字节码的虚拟机轮流覆盖，必须在稳定的当时取出保存。
    /// </summary>
    public MethodCallInlineCache.Entry? Binding { get; private set; }

    /// <summary>可以特化的接收者类型。</summary>
    public ClassMetadata? StableType => Binding?.Class;

    public long GuardFailures { get; private set; }

    /// <summary>通用委托在分派前调用；休眠期间只付一次计数开销。</summary>
    public void Observe(VmValue receiver)
    {
        if (_resting > 0)
        {
            _resting--;
            return;
        }

        if (receiver.Kind != VmValueKind.Object ||
            receiver.AsObject is not BytecodeObjectInstance { Metadata: { } type })
        {
            // 列表、字符串等内建接收者没有可内联的字节码方法，继续采样只会给每次调用增加开销。
            Stop();
            owner.ReviewSpecializationRequest();
            return;
        }

        for (var slot = 0; slot < MaxTrackedTypes; slot++)
        {
            if (_types[slot] is null || ReferenceEquals(_types[slot], type))
            {
                _types[slot] = type;
                _counts[slot]++;
                break;
            }
        }

        if (++_windowSamples == policy.SpecializationWindow)
        {
            CloseWindow();
        }
    }

    /// <summary>特化代码的类型保护失败；调用本身由原分派器完成。</summary>
    public void RecordGuardFailure()
    {
        GuardFailures++;
        var executions = ++GuardedExecutions;
        if (executions - _failureWindowStart > policy.GuardFailureWindow)
        {
            _failureWindowStart = executions - 1;
            _windowFailures = 0;
        }

        if (++_windowFailures >= policy.GuardFailureLimit)
        {
            owner.Despecialize();
        }
    }

    /// <summary>降级后休眠一段时间，再重新采样。</summary>
    public void Rest()
    {
        ClearWindow();
        _previousDominant = null;
        _stableSamples = 0;
        _unstableWindows = 0;
        Binding = null;
        ResetFailures();
        _resting = policy.SpecializationCooldown;
    }

    /// <summary>
    /// 清零保护失败计数。降级后仍在执行的旧特化帧会继续累计，不能让新发布的特化承担。
    /// </summary>
    public void ResetFailures()
    {
        _windowFailures = 0;
        _failureWindowStart = GuardedExecutions;
    }

    /// <summary>该调用点不再参与特化。</summary>
    public void Stop()
    {
        Binding = null;
        Active = false;
    }

    private void CloseWindow()
    {
        ClassMetadata? dominant = null;
        for (var slot = 0; slot < MaxTrackedTypes; slot++)
        {
            if (_counts[slot] * 100L >= policy.SpecializationWindow * 95L)
            {
                dominant = _types[slot];
            }
        }

        var repeated = dominant is not null && ReferenceEquals(dominant, _previousDominant);
        var changed = dominant is null || (_previousDominant is not null && !repeated);
        // 达到下限后不再增长，单次超长循环不会溢出。
        _stableSamples = Math.Min(
            policy.SpecializationMinSamples, policy.SpecializationWindow + (repeated ? _stableSamples : 0));
        _previousDominant = dominant;
        ClearWindow();
        if (changed)
        {
            Binding = null;
            CountUnstableWindow(rest: dominant is null);
        }
        else if (repeated && Binding is null && _stableSamples >= policy.SpecializationMinSamples)
        {
            Binding = (Instruction.InlineCache as MethodCallInlineCache)?.Lookup(dominant!, globalsOwnerId);
            if (Binding is null)
            {
                CountUnstableWindow(rest: false);
            }
        }
        else
        {
            return;
        }

        owner.ReviewSpecializationRequest();
    }

    /// <summary>类型分布不稳定，或目标没有可用的唯一绑定；次数过多即停用，避免无收益地一直采样。</summary>
    private void CountUnstableWindow(bool rest)
    {
        if (++_unstableWindows >= policy.MaxUnstableWindows)
        {
            Stop();
        }
        else if (rest)
        {
            _resting = policy.SpecializationCooldown;
        }
    }

    private void ClearWindow()
    {
        Array.Clear(_types);
        Array.Clear(_counts);
        _windowSamples = 0;
    }
}
