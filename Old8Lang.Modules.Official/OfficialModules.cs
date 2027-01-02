using Old8Lang.DatabaseLib;
using Old8Lang.MachineLearningLib;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Modules.Abstractions;
using Old8Lang.NetLib;
using Old8Lang.SerializationLib;
using Old8LangLib;

namespace Old8Lang.Modules.Official;

/// <summary>
/// 官方发行版随附的标准库模块集合。
/// </summary>
public static class OfficialModules
{
    private static readonly IStandardLibraryModule Module = new OfficialStandardLibraryModule();

    /// <summary>
    /// 官方按需作用域扩展模块（<c>import "Scope"</c>）的语言源码：
    /// 只提供显式回调的 <c>Let</c>/<c>Also</c>；<c>Apply</c>/<c>Run</c> 按设计暂缓。
    /// </summary>
    private const string ScopeExtensionSource = """
        extension object {
            func Let(f) {
                return f(this)
            }

            func Also(f) {
                f(this)
                return this
            }
        }
        """;

    /// <summary>
    /// 向当前进程的默认运行时注册全部官方模块。
    /// 可重复调用；重复注册相同模块不会改变已注册的描述。
    /// </summary>
    /// <remarks>
    /// 这是兼容入口，会修改进程级默认目录。嵌入式宿主应改用
    /// <see cref="RegisterAll(IStandardLibraryRegistry)"/> 只注册到自己的目录。
    /// </remarks>
    public static void RegisterAll()
    {
        StandardLibraryRegistry.Register(Module);
    }

    /// <summary>
    /// 向指定注册表注册全部官方模块。
    /// </summary>
    /// <param name="registry">宿主提供的模块注册表。</param>
    public static void RegisterAll(IStandardLibraryRegistry registry)
    {
        Module.Register(registry);
    }

    private sealed class OfficialStandardLibraryModule : IStandardLibraryModule
    {
        public void Register(IStandardLibraryRegistry registry)
        {
            registry.Register(new StandardLibraryModuleDescriptor("OS", "Old8LangLib",
                [StandardLibraryTypeExport.StaticClass(typeof(OS))]));
            registry.Register(new StandardLibraryModuleDescriptor("File", "Old8LangLib",
                [StandardLibraryTypeExport.StaticClass(typeof(FileLib))]));
            registry.Register(new StandardLibraryModuleDescriptor("Terminal", "Old8LangLib",
                [StandardLibraryTypeExport.StaticClass(typeof(Terminal))]));
            registry.Register(new StandardLibraryModuleDescriptor("Time", "Old8LangLib",
                [StandardLibraryTypeExport.StaticClass(typeof(Time))]));
            registry.Register(new StandardLibraryModuleDescriptor("Math", "Old8LangLib",
                [StandardLibraryTypeExport.StaticClass(typeof(MathLib))]));
            registry.Register(new StandardLibraryModuleDescriptor("Crypto", "Old8LangLib",
                [StandardLibraryTypeExport.StaticClass(typeof(CryptoLib))]));
            registry.Register(new StandardLibraryModuleDescriptor("Csv", "Old8LangLib",
                [StandardLibraryTypeExport.StaticClass(typeof(Csv))]));
            registry.Register(new StandardLibraryModuleDescriptor("Vector", "Old8LangLib",
            [
                StandardLibraryTypeExport.NormalClass(typeof(Vector2)),
                StandardLibraryTypeExport.NormalClass(typeof(Vector3)),
                StandardLibraryTypeExport.NormalClass(typeof(Vector4)),
                StandardLibraryTypeExport.NormalClass(typeof(VectorN))
            ]));
            registry.Register(new StandardLibraryModuleDescriptor("Regex", "Old8LangLib",
                [StandardLibraryTypeExport.StaticClass(typeof(RegexLib))]));
            registry.Register(new StandardLibraryModuleDescriptor("Path", "Old8LangLib",
                [StandardLibraryTypeExport.StaticClass(typeof(PathLib))]));
            registry.Register(new StandardLibraryModuleDescriptor("Log", "Old8Lang.Modules.Official",
                [StandardLibraryTypeExport.StaticClass(typeof(LogLib))]));
            registry.Register(new StandardLibraryModuleDescriptor("Args", "Old8LangLib",
                [StandardLibraryTypeExport.StaticClass(typeof(ArgsLib))]));
            registry.Register(new StandardLibraryModuleDescriptor("ColorfulTerminal", "Old8LangLib",
                [StandardLibraryTypeExport.StaticClass(typeof(ColorfulTerminal))]));
            registry.Register(new StandardLibraryModuleDescriptor("TemplateEngine", "Old8LangLib",
                [StandardLibraryTypeExport.StaticClass(typeof(TemplateEngine))]));
            registry.Register(new StandardLibraryModuleDescriptor("Net", "Old8Lang.NetLib",
            [
                StandardLibraryTypeExport.NormalClass(typeof(SocketClient)),
                StandardLibraryTypeExport.NormalClass(typeof(HttpWebClient)),
                StandardLibraryTypeExport.NormalClass(typeof(MqttClientWrapper)),
                StandardLibraryTypeExport.NormalClass(typeof(WebSocketClient)),
                StandardLibraryTypeExport.NormalClass(typeof(WebApiClient)),
                StandardLibraryTypeExport.NormalClass(typeof(WebApiServer)),
                StandardLibraryTypeExport.NormalClass(typeof(WebApiResponse))
            ]));
            registry.Register(new StandardLibraryModuleDescriptor("MachineLearning", "Old8Lang.MachineLearningLib",
                [StandardLibraryTypeExport.StaticClass(typeof(MachineLearningLibBinding))]));
            registry.Register(new StandardLibraryModuleDescriptor("Serialization", "Old8Lang.SerializationLib",
                [StandardLibraryTypeExport.StaticClass(typeof(SerializationModule))]));
            registry.Register(new StandardLibraryModuleDescriptor("Database", "Old8Lang.DatabaseLib",
            [
                StandardLibraryTypeExport.StaticClass(typeof(DatabaseLibBinding)),
                StandardLibraryTypeExport.StaticClass(typeof(DatabaseTableModule))
            ]));
            registry.Register(new StandardLibraryModuleDescriptor("Gui", "Old8Lang.Modules.Gui",
                [StandardLibraryTypeExport.StaticClass(typeof(Old8Lang.Modules.Gui.Gui))]));
            registry.Register(new StandardLibraryModuleDescriptor("Scope", "Old8LangLib",
                [], SourceCode: ScopeExtensionSource));
        }
    }
}
