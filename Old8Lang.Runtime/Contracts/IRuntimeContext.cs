using Old8Lang.ExternProviders;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.TypeSystem;

namespace Old8Lang.Runtime.Contracts;

/// <summary>
/// 执行后端共享的轻量运行上下文契约。
/// VM 持有复用实例，解释器由 <c>VariateManager</c> 直接实现，IL 产物只经本接口访问宿主能力。
/// </summary>
public interface IRuntimeContext
{
    /// <summary>宿主提供的标准库模块目录。</summary>
    StandardLibraryCatalog StandardLibraries { get; }

    /// <summary>类型注解管理器（延迟解析，可能为空）。</summary>
    TypeAnnotationManager? TypeSystem { get; }

    /// <summary>外部语言提供者注册表。</summary>
    IExternProviderRegistry ExternProviders => StandardLibraries.ExternProviders;

    /// <summary>关联的解释器宿主（纯 VM/无解释器上下文为 null）。</summary>
    ILangInterpreter? Interpreter => null;

    /// <summary>当前执行上下文可见的 DSL 插件目录。</summary>
    Dsl.DslPluginDirectory DslPlugins => Dsl.DslPluginDirectory.Empty;

    /// <summary>当前源文件路径（用于相对模块/资源解析与诊断）。</summary>
    string SourcePath { get; }

    /// <summary>标准输出。</summary>
    TextWriter Out { get; }

    /// <summary>标准错误输出。</summary>
    TextWriter Error { get; }

    /// <summary>当前执行的取消令牌。</summary>
    CancellationToken CancellationToken { get; }
}
