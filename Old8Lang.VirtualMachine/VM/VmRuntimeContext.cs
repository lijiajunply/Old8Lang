using Old8Lang.ExternProviders;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.Contracts;
using Old8Lang.TypeSystem;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VM 复用的轻量运行上下文：持有标准库目录、外部提供器注册表与延迟创建的类型注解管理器。
/// </summary>
internal sealed class VmRuntimeContext(StandardLibraryCatalog standardLibraries, string? sourcePath) : IRuntimeContext
{
    private TypeAnnotationManager? _typeSystem;

    public StandardLibraryCatalog StandardLibraries { get; } = standardLibraries;

    public TypeAnnotationManager? TypeSystem => _typeSystem ??= new TypeAnnotationManager(this);

    public IExternProviderRegistry ExternProviders => StandardLibraries.ExternProviders;

    public string SourcePath { get; set; } = sourcePath ?? string.Empty;

    public TextWriter Out => ExecutionOutput.Out;

    public TextWriter Error => ExecutionOutput.Error;

    public CancellationToken CancellationToken { get; set; }
}
