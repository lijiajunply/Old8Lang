namespace Old8Lang.Runtime.Dsl;

/// <summary>
/// 宿主私有的 DSL 插件目录。
/// </summary>
/// <remarks>
/// 与标准库目录同理：没有宿主上下文时使用共享的 <see cref="Empty"/>，不会隐式看到
/// 进程范围内的其他插件。宿主 Build 时调用 <see cref="Freeze"/> 得到冻结副本，
/// 之后不允许再注册；同一 DSL id 重复注册直接失败，不做静默覆盖。
/// </remarks>
public sealed class DslPluginDirectory
{
    /// <summary>共享的空目录（已冻结）。</summary>
    public static DslPluginDirectory Empty { get; } = new(ownerKey: "", frozen: true);

    private readonly Dictionary<string, IDslPluginFactory> _factoriesByDslId =
        new(StringComparer.Ordinal);
    private readonly Dictionary<string, IDslPluginFactory> _factoriesByPluginId =
        new(StringComparer.Ordinal);
    private readonly bool _isFrozen;
    private readonly Lock _registrationLock = new();

    /// <summary>创建宿主私有的可变插件目录。</summary>
    /// <param name="ownerKey">宿主所有者标识；为空时自动生成。</param>
    public DslPluginDirectory(string? ownerKey = null)
        : this(
            ownerKey is null or "" ? $"dsl-host-{Guid.NewGuid():N}" : ownerKey,
            frozen: false)
    {
    }

    private DslPluginDirectory(string ownerKey, bool frozen)
    {
        OwnerKey = ownerKey;
        _isFrozen = frozen;
    }

    /// <summary>宿主所有者标识，写入每个 <see cref="DslValue"/>。</summary>
    public string OwnerKey { get; }

    /// <summary>目录是否已冻结。</summary>
    public bool IsFrozen => _isFrozen;

    /// <summary>已注册的插件描述。</summary>
    public IEnumerable<DslPluginDescriptor> Descriptors
    {
        get
        {
            lock (_registrationLock)
            {
                return [.. _factoriesByPluginId.Values.Select(factory => factory.Descriptor)];
            }
        }
    }

    /// <summary>注册插件工厂。</summary>
    /// <exception cref="InvalidOperationException">目录已冻结、DSL id 或插件 id 重复、契约主版本不兼容。</exception>
    public void Register(IDslPluginFactory factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        if (_isFrozen)
        {
            throw new InvalidOperationException(
                "DSL 插件目录已冻结；请在宿主 Build 之前注册插件。");
        }

        var descriptor = factory.Descriptor
                         ?? throw new InvalidOperationException("DSL 插件工厂的描述不能为空。");

        if (descriptor.ContractMajorVersion != DslPluginDescriptor.CurrentContractMajorVersion)
        {
            throw new InvalidOperationException(
                $"DSL 插件 '{descriptor.PluginId}' 的契约主版本为 {descriptor.ContractMajorVersion}，" +
                $"当前宿主只支持 {DslPluginDescriptor.CurrentContractMajorVersion}。");
        }

        lock (_registrationLock)
        {
            if (_factoriesByPluginId.TryGetValue(descriptor.PluginId, out var existingPlugin))
            {
                throw new InvalidOperationException(
                    $"DSL 插件 '{descriptor.PluginId}' 已注册（实现版本 '{existingPlugin.Descriptor.ImplementationVersion}'），" +
                    $"不能重复注册实现版本 '{descriptor.ImplementationVersion}'。");
            }

            foreach (var dslId in descriptor.DslIds)
            {
                if (_factoriesByDslId.TryGetValue(dslId, out var existing))
                {
                    throw new InvalidOperationException(
                        $"DSL id '{dslId}' 已被插件 '{existing.Descriptor.PluginId}' 注册，" +
                        $"不能由插件 '{descriptor.PluginId}' 重复注册。");
                }
            }

            _factoriesByPluginId.Add(descriptor.PluginId, factory);
            foreach (var dslId in descriptor.DslIds)
            {
                _factoriesByDslId.Add(dslId, factory);
            }
        }
    }

    /// <summary>按 DSL id 查找工厂。</summary>
    public IDslPluginFactory? FindFactory(string dslId)
    {
        lock (_registrationLock)
        {
            return _factoriesByDslId.GetValueOrDefault(dslId);
        }
    }

    /// <summary>创建冻结副本；之后注册会被拒绝。</summary>
    public DslPluginDirectory Freeze()
    {
        if (_isFrozen)
        {
            return this;
        }

        lock (_registrationLock)
        {
            var frozen = new DslPluginDirectory(OwnerKey, frozen: true);
            foreach (var (dslId, factory) in _factoriesByDslId)
            {
                frozen._factoriesByDslId.Add(dslId, factory);
            }

            foreach (var (pluginId, factory) in _factoriesByPluginId)
            {
                frozen._factoriesByPluginId.Add(pluginId, factory);
            }

            return frozen;
        }
    }
}
