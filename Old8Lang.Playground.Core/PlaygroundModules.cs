using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Modules.Abstractions;
using Old8LangLib;

namespace Old8Lang.Playground.Core;

/// <summary>
/// Playground 开放的标准库模块。
/// </summary>
/// <remarks>
/// 官方组合根会带入 IL 编译器、解释器后端与官方扩展库，因此这里单独登记。名称、绑定类型和语言源码必须与官方模块一致，由边界测试保证。
/// 不含 <c>Vector</c>：普通 CLR 类的加载需要程序集文件路径，浏览器中没有。
/// </remarks>
public static class PlaygroundModules
{
    private const string AssemblyName = "Old8LangLib";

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

    private static readonly StandardLibraryModuleDescriptor[] Descriptors =
    [
        Static("Crypto", typeof(CryptoLib)),
        Static("Csv", typeof(Csv)),
        new("Gui", "Old8Lang.Modules.Gui", [StandardLibraryTypeExport.StaticClass(typeof(Old8Lang.Modules.Gui.Gui))]),
        Static("Math", typeof(MathLib)),
        Static("Regex", typeof(RegexLib)),
        new("Scope", AssemblyName, [], SourceCode: ScopeExtensionSource),
        Static("TemplateEngine", typeof(TemplateEngine)),
        Static("Time", typeof(Time)),
    ];

    /// <summary>可导入的模块名，按字母顺序排列。</summary>
    public static IReadOnlyList<string> Names { get; } = [.. Descriptors.Select(descriptor => descriptor.Name)];

    /// <summary>创建只含开放模块的独立目录，不影响进程默认目录。</summary>
    public static StandardLibraryCatalog CreateCatalog()
    {
        var catalog = new StandardLibraryCatalog();
        foreach (var descriptor in Descriptors)
            catalog.Register(descriptor);
        return catalog;
    }

    private static StandardLibraryModuleDescriptor Static(string name, Type type) =>
        new(name, AssemblyName, [StandardLibraryTypeExport.StaticClass(type)]);
}
