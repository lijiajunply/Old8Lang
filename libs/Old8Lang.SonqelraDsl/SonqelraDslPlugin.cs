using Old8Lang.Modules.Abstractions;
using Old8Lang.Runtime.Dsl;

namespace Old8Lang.SonqelraDsl;

/// <summary>
/// Sonqelra 适配插件的稳定标识。
/// </summary>
public static class SonqelraDslPlugin
{
    /// <summary>插件标识。</summary>
    public const string PluginId = "sonqelra";

    /// <summary>DSL 标识。</summary>
    public const string DslId = "se";

    /// <summary>实现版本。</summary>
    public const string ImplementationVersion = "0.1.0";
}

/// <summary>
/// Sonqelra 原文 DSL 的插件入口。
/// </summary>
/// <remarks>
/// 通过反射调用 Sonqelra.Lang，不在编译期引用相邻仓库；运行时程序集由宿主从插件包目录解析。
/// </remarks>
public sealed class SonqelraDslPluginFactory : IDslPluginFactory, IDslPluginModuleProvider, IDslLanguageService
{
    /// <inheritdoc />
    public DslPluginDescriptor Descriptor { get; } = new(
        SonqelraDslPlugin.PluginId,
        SonqelraDslPlugin.ImplementationVersion,
        DslPluginDescriptor.CurrentContractMajorVersion,
        [SonqelraDslPlugin.DslId]);

    /// <inheritdoc />
    public IEnumerable<IStandardLibraryModule> Modules => [new SonqelraDslModuleBinding()];

    /// <inheritdoc />
    public IDslPluginExecution CreateExecution() => new SonqelraDslExecution();

    /// <summary>
    /// 编译但不执行导出计划：编译只读取正文与导入的文件。编译器遇到第一个错误就停止，因此最多返回一个问题
    /// </summary>
    public IReadOnlyList<DslTextDiagnostic> Analyze(DslTextDocument document, CancellationToken token)
    {
        try
        {
            SonqelraBridge.Instance.Compile(new DslPluginRequest(
                document.DslId, document.Text, document.SourceFile, default, document.SourceDirectory));
            return [];
        }
        catch (DslPluginException ex)
        {
            var message = ex.RelatedFile is null
                ? ex.Message
                : $"{Path.GetFileName(ex.RelatedFile)}({ex.RelatedLine},{ex.RelatedColumn + 1}): {ex.Message}";
            return [new DslTextDiagnostic(ex.Code, message, new DslTextPosition(ex.BodyLine ?? 1, ex.BodyColumn ?? 0))];
        }
    }

    private sealed class SonqelraDslExecution : IDslPluginExecution
    {
        public DslPluginResult Execute(DslPluginRequest request) =>
            new(SonqelraBridge.Instance.Compile(request));
    }
}

/// <summary>
/// 把 Sonqelra 模块注册到宿主标准库目录。
/// </summary>
public sealed class SonqelraDslModuleBinding : IStandardLibraryModule
{
    /// <inheritdoc />
    public void Register(IStandardLibraryRegistry registry)
    {
        registry.Register(new StandardLibraryModuleDescriptor(
            "Sonqelra",
            typeof(SonqelraDslModule).Assembly.GetName().Name ?? "Old8Lang.SonqelraDsl",
            [StandardLibraryTypeExport.StaticClass(typeof(SonqelraDslModule))]));
    }
}
