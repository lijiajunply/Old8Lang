using Old8Lang.AST.Statement;

namespace Old8Lang.ExternProviders;

/// <summary>
/// 默认外部语言提供者注册表实现：内置 Native/C# 提供者，脚本能力按需由组合根注册。
/// </summary>
public sealed class ExternProviderRegistry : IExternProviderRegistry
{
    private static IExternProviderRegistry _default = new ExternProviderRegistry();

    /// <summary>
    /// 进程默认注册表，供尚未注入宿主注册表的兼容路径使用。
    /// </summary>
    public static IExternProviderRegistry Default => Volatile.Read(ref _default);

    /// <summary>
    /// 替换进程默认注册表。仅宿主组合根应调用。
    /// </summary>
    /// <param name="registry">要安装的注册表。</param>
    public static void SetDefault(IExternProviderRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        Interlocked.Exchange(ref _default, registry);
    }

    private readonly Lock _lock = new();
    private readonly bool _isFrozen;

    /// <summary>创建可修改的注册表。</summary>
    public ExternProviderRegistry() : this(isFrozen: false)
    {
    }

    /// <summary>创建冻结注册表：内置静态提供者可用，但禁止后续注册变更。</summary>
    internal ExternProviderRegistry(bool isFrozen)
    {
        _isFrozen = isFrozen;
    }

    private void EnsureMutable()
    {
        if (_isFrozen)
        {
            throw new InvalidOperationException("冻结的外部提供者注册表不可修改");
        }
    }
    private readonly Dictionary<ExternType, Func<IExternProvider>> _providers = new()
    {
        [ExternType.NativeDll] = static () => new NativeDllProvider(),
        [ExternType.CSharpDll] = static () => new CSharpDllProvider()
    };

    private readonly Dictionary<ExternType, IScriptExternInvoker> _scriptInvokers = new();
    private readonly List<Action> _shutdownHooks = [];

    /// <inheritdoc />
    public IReadOnlyCollection<ExternType> SupportedProviderTypes
    {
        get
        {
            lock (_lock)
            {
                return [.. _providers.Keys];
            }
        }
    }

    /// <inheritdoc />
    public void RegisterProvider(ExternType externType, Func<IExternProvider> factory)
    {
        EnsureMutable();
        ArgumentNullException.ThrowIfNull(factory);
        lock (_lock)
        {
            _providers[externType] = factory;
        }
    }

    /// <inheritdoc />
    public bool TryCreateProvider(ExternType externType, out IExternProvider? provider)
    {
        Func<IExternProvider>? factory;
        lock (_lock)
        {
            _providers.TryGetValue(externType, out factory);
        }

        provider = factory?.Invoke();
        return provider is not null;
    }

    /// <inheritdoc />
    public void RegisterScriptInvoker(ExternType externType, IScriptExternInvoker invoker)
    {
        EnsureMutable();
        ArgumentNullException.ThrowIfNull(invoker);
        lock (_lock)
        {
            _scriptInvokers[externType] = invoker;
        }
    }

    /// <inheritdoc />
    public bool SupportsScriptInvocation(ExternType externType)
    {
        lock (_lock)
        {
            return _scriptInvokers.ContainsKey(externType);
        }
    }

    /// <inheritdoc />
    public bool TryInvokeScript(
        ExternType externType,
        string source,
        string funcName,
        object?[] args,
        string? scriptBaseDirectory,
        out object? result)
    {
        IScriptExternInvoker? invoker;
        lock (_lock)
        {
            _scriptInvokers.TryGetValue(externType, out invoker);
        }

        if (invoker is null)
        {
            result = null;
            return false;
        }

        result = invoker.Invoke(externType, source, funcName, args, scriptBaseDirectory);
        return true;
    }

    /// <inheritdoc />
    public void RegisterShutdownHook(Action hook)
    {
        EnsureMutable();
        ArgumentNullException.ThrowIfNull(hook);
        lock (_lock)
        {
            if (!_shutdownHooks.Contains(hook))
            {
                _shutdownHooks.Add(hook);
            }
        }
    }

    /// <inheritdoc />
    public void ShutdownAll()
    {
        Action[] hooks;
        lock (_lock)
        {
            hooks = [.. _shutdownHooks];
            _shutdownHooks.Clear();
        }

        for (var i = hooks.Length - 1; i >= 0; i--)
        {
            try
            {
                hooks[i]();
            }
            catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // 退出清理阶段吞掉单个钩子的异常，保证其余资源仍被释放。
            }
        }
    }
}
