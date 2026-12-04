using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Concurrency;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 虚拟机模式下的线程值类型
/// </summary>
public partial class VMThreadLangValue : LangValueType, IDisposable
{
    private readonly int _threadId;
    private readonly bool _ownsWrapper;
    private VMThreadWrapper? _wrapper;
    private (object? FuncObject, object?[] Arguments)? _retryPayload;
    private int _disposed;

    /// <summary>
    /// 兼容构造：包装由 <see cref="ResourceManager"/> 管理的线程 ID（用于裸 ID 路径）。
    /// </summary>
    public VMThreadLangValue(int threadId, SourcePosition position = default)
        : base(position)
    {
        _threadId = threadId;
    }

    /// <summary>
    /// 托管构造：直接持有 <see cref="VMThreadWrapper"/> 与可选的重试负载，
    /// 随对象不可达由 GC 自动回收，不向 <see cref="ResourceManager"/> 静态字典写入强引用。
    /// </summary>
    internal VMThreadLangValue(
        int threadId,
        VMThreadWrapper wrapper,
        (object? FuncObject, object?[] Arguments)? retryPayload = null,
        SourcePosition position = default)
        : base(position)
    {
        _threadId = threadId;
        _wrapper = wrapper ?? throw new ArgumentNullException(nameof(wrapper));
        _retryPayload = retryPayload;
        _ownsWrapper = true;
    }

    public int ThreadId => _threadId;

    private VMThreadWrapper GetActiveWrapper()
    {
        var wrapper = Volatile.Read(ref _wrapper);
        if (Volatile.Read(ref _disposed) != 0 || wrapper is null)
        {
            throw new ArgumentException($"Thread ID {_threadId} 不存在");
        }

        return wrapper;
    }

    /// <summary>
    /// 启动线程
    /// </summary>
    public void Start()
    {
        if (_ownsWrapper)
        {
            GetActiveWrapper().Start();
            return;
        }

        ResourceManager.StartThread(_threadId);
    }

    /// <summary>
    /// 等待线程完成并获取结果
    /// </summary>
    public LangValueType Join()
    {
        var result = _ownsWrapper
            ? GetActiveWrapper().Join()
            : ResourceManager.JoinThread(_threadId);
        return ConvertToLangValue(result);
    }

    /// <summary>
    /// 检查线程是否存活
    /// </summary>
    public bool IsAlive()
    {
        return _ownsWrapper
            ? GetActiveWrapper().IsAlive
            : ResourceManager.IsThreadAlive(_threadId);
    }

    /// <summary>
    /// 等待线程完成，返回是否在超时前完成。
    /// </summary>
    internal bool WaitCompletion(int millisecondsTimeout)
    {
        return _ownsWrapper
            ? GetActiveWrapper().WaitCompletion(millisecondsTimeout)
            : ResourceManager.WaitThreadCompletion(_threadId, millisecondsTimeout);
    }

    /// <summary>
    /// 请求取消线程（协作式：仅对尚未启动的线程生效）。
    /// </summary>
    internal void Cancel()
    {
        if (_ownsWrapper)
        {
            GetActiveWrapper().RequestCancel();
            return;
        }

        ResourceManager.CancelThread(_threadId);
    }

    /// <summary>
    /// 取出可供 <c>Retry</c> 重新执行的函数对象与参数。
    /// </summary>
    internal bool TryGetRetryPayload(out object? funcObject, out object?[] arguments)
    {
        if (_ownsWrapper)
        {
            if (Volatile.Read(ref _disposed) == 0 && _retryPayload is { } payload)
            {
                funcObject = payload.FuncObject;
                arguments = payload.Arguments;
                return true;
            }

            funcObject = null;
            arguments = [];
            return false;
        }

        return ResourceManager.TryGetThreadPayload(_threadId, out funcObject, out arguments);
    }

    /// <summary>
    /// 释放线程资源
    /// </summary>
    public void Dispose()
    {
        if (_ownsWrapper)
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _retryPayload = null;
            var wrapper = Interlocked.Exchange(ref _wrapper, null);
            wrapper?.Dispose();
            return;
        }

        ResourceManager.DisposeThread(_threadId);
    }

    /// <summary>
    /// 处理点操作（方法调用）
    /// </summary>
    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        // 处理方法调用
        if (dotExpression is Instance instance)
        {
            switch (instance.Id.IdName)
            {
                case "Join":
                case "Wait":
                    return Join();

                case "Start":
                    Start();
                    return new VoidLangValue(Position);

                case "IsAlive":
                    return new BoolLangValue(IsAlive());

                case "Dispose":
                    Dispose();
                    return new VoidLangValue(Position);
            }
        }

        // 处理属性访问
        if (dotExpression is LangId langId)
        {
            switch (langId.IdName)
            {
                case "IsAlive":
                    return new BoolLangValue(IsAlive());
                case "ThreadId":
                    return new IntLangValue(_threadId);
            }
        }

        // 其他情况调用基类方法
        return base.Dot(dotExpression, manager);
    }

    /// <summary>
    /// 将对象转换为语言值类型
    /// </summary>
    internal static LangValueType ConvertToLangValue(object? obj)
    {
        if (obj is null)
            return new VoidLangValue();

        if (obj is LangValueType langValue)
            return langValue;

        return obj switch
        {
            int i => new IntLangValue(i),
            double d => new DoubleLangValue(d),
            string s => new StringLangValue(s),
            bool b => new BoolLangValue(b),
            char c => new CharLangValue(c),
            _ => new VoidLangValue()
        };
    }

    public override object GetValue()
    {
        return this;
    }

    /// <summary>
    /// 文本表示。
    /// </summary>
    /// <remarks>
    /// 必须重写：基类 <c>LangValueType.ToString()</c> 会取 <see cref="GetValue"/> 后再 <c>ToString()</c>，
    /// 而这里 <see cref="GetValue"/> 返回自身，未重写会无限递归（打印线程对象时栈溢出）。
    /// </remarks>
    public override string ToString() => $"Thread#{_threadId}";

    /// <inheritdoc />
    public override string ToDisplayString() => ToString();

}
