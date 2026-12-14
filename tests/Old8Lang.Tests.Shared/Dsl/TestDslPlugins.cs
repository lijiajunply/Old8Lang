using Old8Lang.Runtime.Dsl;

namespace Old8Lang.Tests.Shared.Dsl;

/// <summary>
/// 测试插件 1：回显原文。用于验证契约、传参与三端结果传递。
/// </summary>
public sealed class EchoDslPluginFactory : IDslPluginFactory, IDslPluginModuleProvider
{
    public static EchoDslPluginFactory Instance { get; } = new();

    public DslPluginDescriptor Descriptor { get; } =
        new("test.echo", "1.0.0", DslPluginDescriptor.CurrentContractMajorVersion, ["echo"]);

    public IEnumerable<Old8Lang.Modules.Abstractions.IStandardLibraryModule> Modules =>
        [new TestDslModuleBinding()];

    /// <summary>已创建的求值实例数；用于验证「每次求值创建执行实例」。</summary>
    public int ExecutionCount { get; private set; }

    public IDslPluginExecution CreateExecution()
    {
        ExecutionCount++;
        return new EchoExecution();
    }

    private sealed class EchoExecution : IDslPluginExecution
    {
        public DslPluginResult Execute(DslPluginRequest request) => new(request.Body);
    }
}

/// <summary>
/// 测试插件 2：统计原文，返回领域负载。用于证明核心没有针对首个插件的特例。
/// </summary>
public sealed class StatsDslPluginFactory : IDslPluginFactory
{
    public static StatsDslPluginFactory Instance { get; } = new();

    public DslPluginDescriptor Descriptor { get; } =
        new("test.stats", "1.0.0", DslPluginDescriptor.CurrentContractMajorVersion, ["stats"]);

    public IDslPluginExecution CreateExecution() => new StatsExecution();

    private sealed class StatsExecution : IDslPluginExecution
    {
        public DslPluginResult Execute(DslPluginRequest request) =>
            new(new TestDslPayload(
                request.Body,
                request.Body.Length,
                request.Body.Count(c => c == '\n')));
    }
}

/// <summary>统计插件的领域负载。</summary>
/// <param name="Body">原文。</param>
/// <param name="Length">字符数。</param>
/// <param name="NewlineCount">换行数。</param>
public sealed record TestDslPayload(string Body, int Length, int NewlineCount);

/// <summary>
/// 测试插件 3：按正文指令抛出不同故障，用于验证诊断与错误映射。
/// </summary>
public sealed class DiagnosticsDslPluginFactory : IDslPluginFactory
{
    public static DiagnosticsDslPluginFactory Instance { get; } = new();

    public DslPluginDescriptor Descriptor { get; } =
        new("test.diag", "1.0.0", DslPluginDescriptor.CurrentContractMajorVersion, ["diag"]);

    public IDslPluginExecution CreateExecution() => new DiagnosticsExecution();

    private sealed class DiagnosticsExecution : IDslPluginExecution
    {
        public DslPluginResult Execute(DslPluginRequest request)
        {
            return request.Body.Trim() switch
            {
                "throw:plugin" => throw new DslPluginException(
                    "TEST_DSL_SYNTAX",
                    "插件报告正文第 2 行错误",
                    bodyLine: 2,
                    bodyColumn: 3),
                "throw:clr" => throw new InvalidOperationException("测试插件内部错误"),
                "return:null" => null!,
                var body => new DslPluginResult(body)
            };
        }
    }
}

/// <summary>
/// 测试插件导出的模块：通过普通模块方法消费 <see cref="DslValue"/>。
/// </summary>
public static class TestDslModule
{
    /// <summary>按插件身份解包并返回负载文本。</summary>
    public static string PayloadText(DslValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var payload = value.Unwrap(value.PluginId, value.OwnerKey);
        return payload switch
        {
            string text => text,
            TestDslPayload stats => stats.Body,
            null => "null",
            _ => payload.ToString() ?? ""
        };
    }

    /// <summary>返回包装的插件标识。</summary>
    public static string PluginOf(DslValue value) => value.PluginId;

    /// <summary>返回负载长度；用于验证载荷按记录类型解包。</summary>
    public static int PayloadLength(DslValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Unwrap(value.PluginId, value.OwnerKey) switch
        {
            string text => text.Length,
            TestDslPayload stats => stats.Length,
            null => 0,
            var payload => payload.ToString()?.Length ?? 0
        };
    }

    /// <summary>返回负载类别；用于证明不同插件返回的是各自的领域负载。</summary>
    public static string PayloadKind(DslValue value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Unwrap(value.PluginId, value.OwnerKey) switch
        {
            string => "string",
            TestDslPayload => "stats",
            null => "null",
            var payload => payload.GetType().Name
        };
    }

    /// <summary>原样返回包装值，用于验证跨调用传递。</summary>
    public static DslValue Identity(DslValue value) => value;

    /// <summary>以错误插件身份解包，用于验证所有权校验。</summary>
    public static string UnwrapAsOther(DslValue value) =>
        (string)value.Unwrap("test.other", value.OwnerKey)!;
}

/// <summary>
/// 宿主注册用的测试模块绑定。
/// </summary>
public sealed class TestDslModuleBinding : Old8Lang.Modules.Abstractions.IStandardLibraryModule
{
    public void Register(Old8Lang.Modules.Abstractions.IStandardLibraryRegistry registry)
    {
        registry.Register(new Old8Lang.Modules.Abstractions.StandardLibraryModuleDescriptor(
            "TestDsl",
            "Old8Lang.Tests.Shared",
            [Old8Lang.Modules.Abstractions.StandardLibraryTypeExport.StaticClass(typeof(TestDslModule))]));
    }
}
