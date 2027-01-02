using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.Bytecode.VM;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Runtime;

namespace Old8Lang.Bytecode.Generators;

/// <summary>
/// 异步生成器对象（字节码虚拟机模式）
/// 表示一个可以暂停和恢复执行的异步生成器函数
/// 类似于 C# 的 IAsyncEnumerable&lt;T&gt;
/// </summary>
public class BytecodeAsyncGeneratorLangValue(int asyncGeneratorId, VirtualMachine vm, SourcePosition position = default)
    : LangValueType(position), IAsyncEnumerable<LangValueType>, IEnumerable<LangValueType>, IEnumerator,
        IAsyncSequenceProvider
{
    /// <summary>异步生成器ID</summary>
    public int AsyncGeneratorId { get; } = asyncGeneratorId;

    /// <summary>虚拟机引用</summary>
    private readonly VirtualMachine _vm = vm;

    /// <summary>当前值</summary>
    public LangValueType? Current { get; private set; }

    /// <summary>异步生成器是否已完成</summary>
    public bool IsCompleted { get; private set; }

    /// <summary>取消令牌源</summary>
    private CancellationTokenSource? _cancellationTokenSource = new();

    /// <summary>异步生成器状态</summary>
    public AsyncGeneratorState State { get; private set; } = AsyncGeneratorState.Suspended;

    /// <summary>
    /// 异步生成器状态枚举
    /// </summary>
    public enum AsyncGeneratorState
    {
        Suspended,  // 已暂停，等待下一个值
        Running,    // 正在执行
        Completed   // 已完成
    }

    /// <summary>
    /// 异步推进生成器到下一个yield点
    /// </summary>
    /// <param name="cancellationToken">取消令牌</param>
    /// <returns>如果成功yield返回true，如果生成器已完成返回false</returns>
    public async Task<bool> MoveNextAsync(CancellationToken cancellationToken = default)
    {
        if (IsCompleted)
            return false;

        State = AsyncGeneratorState.Running;

        try
        {
            // 调用虚拟机的ResumeAsyncGenerator方法来恢复异步生成器执行
            var result = await _vm.ResumeAsyncGeneratorAsync(AsyncGeneratorId, cancellationToken);

            if (result != null)
            {
                Current = result;
                State = AsyncGeneratorState.Suspended;
                return true;
            }
            else
            {
                IsCompleted = true;
                State = AsyncGeneratorState.Completed;
                Current = null;
                return false;
            }
        }
        catch (OperationCanceledException)
        {
            IsCompleted = true;
            State = AsyncGeneratorState.Completed;
            throw;
        }
    }

    /// <summary>
    /// 同步版本的MoveNext（阻塞等待）
    /// </summary>
    public bool MoveNext()
    {
        return MoveNextAsync(_cancellationTokenSource?.Token ?? CancellationToken.None)
            .GetAwaiter()
            .GetResult();
    }

    /// <summary>
    /// 取消异步生成器的执行
    /// </summary>
    public void Cancel()
    {
        _cancellationTokenSource?.Cancel();
    }

    /// <summary>
    /// 提前关闭生成器：释放暂停帧中的内部迭代器（取消并等待在途工作），并阻止后续推进。
    /// 消费方 break/return/异常退出或 Dispose 时调用。
    /// </summary>
    public void Close()
    {
        Close(true);
    }

    private void Close(bool propagateCleanupError)
    {
        _cancellationTokenSource?.Cancel();

        var cleanupError = _vm.CloseAsyncGenerator(AsyncGeneratorId);

        IsCompleted = true;
        State = AsyncGeneratorState.Completed;
        Current = null;

        if (propagateCleanupError && cleanupError is not null)
        {
            throw cleanupError;
        }
    }

    /// <summary>
    /// 真异步关闭生成器：等待挂起点 finally 与异步资源清理完成，不阻塞线程。
    /// </summary>
    public async Task CloseAsync()
    {
        _cancellationTokenSource?.Cancel();

        var cleanupError = await _vm.CloseAsyncGeneratorAsync(AsyncGeneratorId).ConfigureAwait(false);

        IsCompleted = true;
        State = AsyncGeneratorState.Completed;
        Current = null;

        if (cleanupError is not null)
        {
            throw cleanupError;
        }
    }

    /// <summary>
    /// 重置生成器状态
    /// </summary>
    public void Reset()
    {
        // 先释放暂停帧中持有的内部迭代器等资源
        var cleanupError = _vm.ResetAsyncGenerator(AsyncGeneratorId);

        State = AsyncGeneratorState.Suspended;
        Current = null;
        IsCompleted = false;

        // 创建新的取消令牌源
        _cancellationTokenSource?.Dispose();
        _cancellationTokenSource = new CancellationTokenSource();

        if (cleanupError is not null)
        {
            throw cleanupError;
        }
    }

    /// <summary>真异步重置生成器：全程 await 释放暂停帧内的异步资源。</summary>
    public async Task ResetAsync()
    {
        var cleanupError = await _vm.ResetAsyncGeneratorAsync(AsyncGeneratorId).ConfigureAwait(false);

        State = AsyncGeneratorState.Suspended;
        Current = null;
        IsCompleted = false;

        _cancellationTokenSource?.Dispose();
        _cancellationTokenSource = new CancellationTokenSource();

        if (cleanupError is not null)
        {
            throw cleanupError;
        }
    }

    public override string ToString() => $"AsyncGenerator({AsyncGeneratorId})";

    public override TResult Accept<TResult>(AST.Visitor.IVisitor<TResult> visitor)
    {
        // AsyncGeneratorLangValue 是运行时值，不参与 Visitor 遍历
        throw new NotSupportedException("AsyncGeneratorLangValue 不支持 Visitor 模式遍历");
    }

    public override object GetValue() => this;

    public IAsyncEnumerable<object?> EnumerateAsync(CancellationToken cancellationToken) =>
        LazySequenceRuntime.GuardSingleShotAsync(
            this,
            () => EnumerateUnwrappedAsync(cancellationToken),
            Position);

    private async IAsyncEnumerable<object?> EnumerateUnwrappedAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var enumerator = GetAsyncEnumerator(cancellationToken);
        try
        {
            while (await enumerator.MoveNextAsync())
            {
                yield return VirtualMachine.UnwrapToVmValue(enumerator.Current);
            }
        }
        finally
        {
            await enumerator.DisposeAsync();
        }
    }

    // IAsyncEnumerable实现，支持异步for-in循环
    public async IAsyncEnumerator<LangValueType> GetAsyncEnumerator(CancellationToken cancellationToken = default)
    {
        try
        {
            while (await MoveNextAsync(cancellationToken))
            {
                if (Current != null)
                    yield return Current;
            }
        }
        finally
        {
            // 消费方提前释放（break/异常）时回收本生成器暂停帧内的迭代器并传播清理异常
            await CloseAsync().ConfigureAwait(false);
        }
    }

    // 同步枚举器（向后兼容）
    public IEnumerator<LangValueType> GetEnumerator()
    {
        try
        {
            while (MoveNext())
            {
                if (Current != null)
                    yield return Current;
            }
        }
        finally
        {
            Close();
        }
    }

    /// <summary>
    /// 非泛型枚举器：虚拟机 for-in（GetIterator → IteratorMoveNext/Current）走这一支，
    /// 产出栈上的原生表示；泛型枚举器保留给需要 <see cref="LangValueType"/> 的语言层消费者。
    /// 本类必须实现 <see cref="IEnumerable"/>，否则虚拟机的 GetIterator 会判定它「不可迭代」。
    /// </summary>
    IEnumerator IEnumerable.GetEnumerator()
    {
        try
        {
            while (MoveNext())
            {
                yield return VirtualMachine.UnwrapToVmValue(Current);
            }
        }
        finally
        {
            Close();
        }
    }

    // 释放资源
    public void Dispose()
    {
        try
        {
            Close();
        }
        finally
        {
            _cancellationTokenSource?.Dispose();
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await CloseAsync().ConfigureAwait(false);
        }
        finally
        {
            _cancellationTokenSource?.Dispose();
        }
    }

    // IEnumerator 接口实现（用于同步迭代）：产出栈上的原生表示
    object IEnumerator.Current => VirtualMachine.UnwrapToVmValue(Current)!;

    bool IEnumerator.MoveNext() => MoveNext();

    void IEnumerator.Reset() => Reset();

    // 不支持的操作
    public override LangValueType Plus(LangValueType otherLangValueType)
        => throw new InvalidOperationError(this, "异步生成器对象不支持加法操作");

    public override LangValueType Minus(LangValueType otherLangValueType)
        => throw new InvalidOperationError(this, "异步生成器对象不支持减法操作");

    public override LangValueType Times(LangValueType otherLangValueType)
        => throw new InvalidOperationError(this, "异步生成器对象不支持乘法操作");

    public override LangValueType Divide(LangValueType otherLangValueType)
        => throw new InvalidOperationError(this, "异步生成器对象不支持除法操作");

    public override LangValueType Mod(LangValueType otherLangValueType)
        => throw new InvalidOperationError(this, "异步生成器对象不支持取模操作");

    public override LangValueType Power(LangValueType otherLangValueType)
        => throw new InvalidOperationError(this, "异步生成器对象不支持幂运算");

    public override bool Less(LangValueType? otherValue)
        => throw new InvalidOperationError(this, "异步生成器对象不支持比较操作");

    public override bool Greater(LangValueType? otherValue)
        => throw new InvalidOperationError(this, "异步生成器对象不支持比较操作");

    public override bool LessEqual(LangValueType? otherValue)
        => throw new InvalidOperationError(this, "异步生成器对象不支持比较操作");

    public override bool GreaterEqual(LangValueType? otherValue)
        => throw new InvalidOperationError(this, "异步生成器对象不支持比较操作");

    public override bool Equal(LangValueType? otherValueType)
        => otherValueType is BytecodeAsyncGeneratorLangValue other && AsyncGeneratorId == other.AsyncGeneratorId;

    protected override LangValueType ConverseCore(LangValueType otherLangValueType, Runtime.Contracts.IRuntimeContext context)
        => throw new TypeError(this, "异步生成器对象不支持类型转换");
}
