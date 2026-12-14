using Old8Lang.Modules.Abstractions;

namespace Old8Lang.Runtime.Dsl;

/// <summary>
/// DSL 插件描述：标识、版本与支持的 DSL id。
/// </summary>
/// <remarks>
/// 描述由插件工厂提供，宿主在注册时校验契约主版本；DSL id 区分大小写。
/// </remarks>
/// <param name="pluginId">插件标识（同一宿主内唯一）。</param>
/// <param name="implementationVersion">插件实现版本。</param>
/// <param name="contractMajorVersion">插件实现的契约主版本。</param>
/// <param name="dslIds">插件支持的 DSL 标识。</param>
public sealed class DslPluginDescriptor(
    string pluginId,
    string implementationVersion,
    int contractMajorVersion,
    IEnumerable<string> dslIds)
{
    /// <summary>当前运行时支持的 DSL 契约主版本。</summary>
    public const int CurrentContractMajorVersion = 1;

    /// <summary>插件标识。</summary>
    public string PluginId { get; } = !string.IsNullOrWhiteSpace(pluginId)
        ? pluginId
        : throw new ArgumentException("插件标识不能为空。", nameof(pluginId));

    /// <summary>插件实现版本。</summary>
    public string ImplementationVersion { get; } = implementationVersion ?? "";

    /// <summary>插件声明的契约主版本。</summary>
    public int ContractMajorVersion { get; } = contractMajorVersion;

    /// <summary>插件支持的 DSL 标识（区分大小写、无重复）。</summary>
    public IReadOnlyList<string> DslIds { get; } = NormalizeDslIds(dslIds);

    private static IReadOnlyList<string> NormalizeDslIds(IEnumerable<string> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        var result = new List<string>();
        foreach (var id in ids)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new ArgumentException("DSL id 不能为空。", nameof(ids));
            }

            if (result.Contains(id, StringComparer.Ordinal))
            {
                throw new ArgumentException($"DSL id '{id}' 在插件描述中重复。", nameof(ids));
            }

            result.Add(id);
        }

        if (result.Count == 0)
        {
            throw new ArgumentException("插件至少需要声明一个 DSL id。", nameof(ids));
        }

        return result;
    }
}

/// <summary>
/// DSL 插件工厂：每个宿主注册一个工厂，求值时由工厂创建独立执行实例。
/// </summary>
public interface IDslPluginFactory
{
    /// <summary>插件描述。</summary>
    DslPluginDescriptor Descriptor { get; }

    /// <summary>为一次求值创建执行实例；实例不要求可并发共享。</summary>
    IDslPluginExecution CreateExecution();
}

/// <summary>
/// 可选的插件模块导出：由宿主在注册工厂时一并注册，供 Old8Lang 代码通过普通模块方法
/// 消费 DSL 结果或执行领域操作。
/// </summary>
public interface IDslPluginModuleProvider
{
    /// <summary>随插件一起装配到宿主的标准库模块。</summary>
    IEnumerable<IStandardLibraryModule> Modules { get; }
}

/// <summary>
/// 单次 DSL 求值的执行实例。
/// </summary>
public interface IDslPluginExecution
{
    /// <summary>执行原文并返回领域结果。</summary>
    /// <param name="request">包含原文、源文件与基准目录的请求。</param>
    /// <returns>插件结果。</returns>
    DslPluginResult Execute(DslPluginRequest request);
}

/// <summary>
/// 一次 DSL 求值的请求。
/// </summary>
/// <param name="dslId">DSL 标识。</param>
/// <param name="body">原文正文（未转义、未去缩进）。</param>
/// <param name="sourceFile">包含原文块的真实源文件；无文件入口时为空字符串。</param>
/// <param name="bodyPosition">正文起始位置（文件、行、列）。</param>
/// <param name="sourceDirectory">相对导入的基准目录（包含源文件的目录；无文件入口时为进程当前目录）。</param>
public sealed class DslPluginRequest(
    string dslId,
    string body,
    string sourceFile,
    SourcePosition bodyPosition,
    string sourceDirectory)
{
    /// <summary>DSL 标识。</summary>
    public string DslId { get; } = dslId ?? throw new ArgumentNullException(nameof(dslId));

    /// <summary>原文正文。</summary>
    public string Body { get; } = body ?? throw new ArgumentNullException(nameof(body));

    /// <summary>包含原文块的真实源文件；无文件入口时为空字符串。</summary>
    public string SourceFile { get; } = sourceFile ?? "";

    /// <summary>正文起始位置。</summary>
    public SourcePosition BodyPosition { get; } = bodyPosition;

    /// <summary>相对导入的基准目录。</summary>
    public string SourceDirectory { get; } = sourceDirectory ?? "";

    /// <summary>是否有真实源文件。</summary>
    public bool HasSourceFile => SourceFile.Length > 0;
}

/// <summary>
/// 插件执行结果。
/// </summary>
/// <param name="payload">领域结果；由运行时包装为 <see cref="DslValue"/>。</param>
public sealed class DslPluginResult(object? payload)
{
    /// <summary>领域结果。</summary>
    public object? Payload { get; } = payload;
}

/// <summary>
/// 插件诊断：把宿主调用点、插件内部位置与原始异常统一成一个结构。
/// </summary>
/// <param name="code">错误码。</param>
/// <param name="message">错误消息。</param>
/// <param name="position">映射到宿主源文件的位置。</param>
/// <param name="endPosition">宿主位置的结束点（可选）。</param>
/// <param name="relatedPosition">关联位置（例如插件读取的导入文件）。</param>
/// <param name="originalException">原始异常。</param>
public sealed class DslDiagnostic(
    string code,
    string message,
    SourcePosition position,
    SourcePosition? endPosition = null,
    SourcePosition? relatedPosition = null,
    Exception? originalException = null)
{
    /// <summary>错误码。</summary>
    public string Code { get; } = code ?? "";

    /// <summary>错误消息。</summary>
    public string Message { get; } = message ?? "";

    /// <summary>映射到宿主源文件的位置。</summary>
    public SourcePosition Position { get; } = position;

    /// <summary>宿主位置的结束点。</summary>
    public SourcePosition? EndPosition { get; } = endPosition;

    /// <summary>关联位置。</summary>
    public SourcePosition? RelatedPosition { get; } = relatedPosition;

    /// <summary>原始异常。</summary>
    public Exception? OriginalException { get; } = originalException;
}
