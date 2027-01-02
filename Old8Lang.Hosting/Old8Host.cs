using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Modules.Abstractions;
using Old8Lang.Compiler;
using Old8Lang.ExternProviders;
using Old8Lang.Interpreter;
using Old8Lang.Profiler;
using Old8Lang.Bytecode;
using Old8Lang.Runtime.Dsl;
using Old8Lang.GuiLib;

namespace Old8Lang.Hosting;

/// <summary>
/// 构建一个隔离的 Old8Lang 宿主运行时。
/// </summary>
public sealed class Old8HostBuilder : IStandardLibraryRegistry
{
    private readonly ExternProviderRegistry _externProviders = new();
    private readonly StandardLibraryCatalog _catalog;
    private readonly DslPluginDirectory _dslPlugins = new();
    private IGuiDesktop? _guiDesktop;

    /// <summary>
    /// 组合根构造时显式注册默认的执行后端。
    /// </summary>
    public Old8HostBuilder()
    {
        _catalog = new StandardLibraryCatalog(_externProviders);
        InterpreterBackend.Register();
        CompilerBackend.Register();
        BytecodeBackend.VirtualMachineBackend.Register();
    }

    /// <summary>
    /// 此宿主收集的外部语言提供者注册表。
    /// </summary>
    public IExternProviderRegistry ExternProviders => _externProviders;

    /// <summary>
    /// 显式向此宿主装配外部语言提供者（如 Python / JavaScript 脚本支持）。
    /// 注册只对由此构建器生成的宿主可见，并随 <see cref="Old8Host.InstallAsDefault"/> 安装为进程默认。
    /// </summary>
    /// <param name="configure">对注册表进行装配的回调。</param>
    /// <returns>当前构建器。</returns>
    public Old8HostBuilder UseExternProviders(Action<IExternProviderRegistry> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(_externProviders);
        return this;
    }

    /// <summary>
    /// 注册一个标准库模块。
    /// </summary>
    /// <param name="module">模块实现。</param>
    /// <returns>当前构建器。</returns>
    public Old8HostBuilder Register(IStandardLibraryModule module)
    {
        _catalog.Register(module);
        return this;
    }

    /// <inheritdoc />
    public void Register(StandardLibraryModuleDescriptor descriptor)
    {
        _catalog.Register(descriptor);
    }

    /// <summary>
    /// 注册一个 DSL 插件工厂；插件只对由此构建器生成的宿主可见。
    /// </summary>
    /// <param name="factory">插件工厂。</param>
    /// <returns>当前构建器。</returns>
    public Old8HostBuilder RegisterDsl(IDslPluginFactory factory)
    {
        _dslPlugins.Register(factory);
        if (factory is IDslPluginModuleProvider provider)
        {
            foreach (var module in provider.Modules)
            {
                _catalog.Register(module);
            }
        }

        return this;
    }

    /// <summary>
    /// 为此宿主提供 Gui 桌面实现；未注册时 Gui.Run 会给出缺失适配器的明确提示。
    /// </summary>
    /// <param name="desktop">桌面适配器实现。</param>
    /// <returns>当前构建器。</returns>
    public Old8HostBuilder UseGuiDesktop(IGuiDesktop desktop)
    {
        ArgumentNullException.ThrowIfNull(desktop);
        _guiDesktop = desktop;
        return this;
    }

    /// <summary>
    /// 生成宿主实例。
    /// </summary>
    /// <returns>包含独立模块目录与冻结插件目录的宿主。</returns>
    public Old8Host Build()
    {
        var host = new Old8Host(_catalog, _dslPlugins.Freeze());
        if (_guiDesktop is not null)
        {
            GuiDesktopRegistry.Register(_catalog, _guiDesktop);
        }

        return host;
    }
}

/// <summary>
/// Old8Lang 的宿主级运行时状态。
/// </summary>
public sealed class Old8Host
{
    internal Old8Host(StandardLibraryCatalog standardLibraries, DslPluginDirectory dslPlugins)
    {
        StandardLibraries = standardLibraries;
        DslPlugins = dslPlugins;
    }

    /// <summary>
    /// 此宿主注册的标准库目录。
    /// </summary>
    public StandardLibraryCatalog StandardLibraries { get; }

    /// <summary>
    /// 此宿主注册的 DSL 插件目录（已冻结）。
    /// </summary>
    public DslPluginDirectory DslPlugins { get; }

    /// <summary>
    /// 此宿主装配的外部语言提供者注册表。
    /// </summary>
    public IExternProviderRegistry ExternProviders => StandardLibraries.ExternProviders;

    /// <summary>
    /// 执行宿主注册的外部资源清理钩子（如关闭 Python 运行时）。
    /// </summary>
    public void ShutdownExterns() => ExternProviders.ShutdownAll();

    /// <summary>
    /// 将此宿主安装为当前进程默认宿主，供 CLI 和尚未完成上下文注入的执行路径使用。
    /// </summary>
    public void InstallAsDefault()
    {
        StandardLibraryRegistry.SetDefaultCatalog(StandardLibraries);
        DslPluginRegistry.SetDefaultDirectory(DslPlugins);
        ExternProviderRegistry.SetDefault(ExternProviders);
    }

    /// <summary>
    /// 创建使用此 Host 模块目录的解释器。
    /// </summary>
    /// <param name="performanceMonitor">可选性能监控器。</param>
    /// <returns>隔离的解释器实例。</returns>
    public LangInterpreter CreateInterpreter(IPerformanceMonitor? performanceMonitor = null)
    {
        return new LangInterpreter(performanceMonitor, StandardLibraries, DslPlugins);
    }

    /// <summary>
    /// 创建使用此 Host 模块目录的字节码编译器。
    /// </summary>
    /// <returns>字节码编译器。</returns>
    public BytecodeCompiler CreateBytecodeCompiler()
    {
        return new BytecodeCompiler(StandardLibraries) { DslPlugins = DslPlugins };
    }

    /// <summary>
    /// 创建使用此 Host 模块目录的虚拟机。
    /// </summary>
    /// <param name="bytecodeFile">待执行的字节码文件。</param>
    /// <param name="baseDirectory">模块解析基目录。</param>
    /// <returns>虚拟机实例。</returns>
    public Bytecode.VM.VirtualMachine CreateVirtualMachine(BytecodeFile bytecodeFile, string? baseDirectory = null)
        => new(bytecodeFile, baseDirectory, StandardLibraries, DslPlugins);
}
