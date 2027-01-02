using System.Reflection;
using Old8Lang.Hosting;
using Old8Lang.Modules.Official;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Playground.Core;

namespace Old8Lang.Tests.Integration.Architecture;

/// <summary>
/// Playground 是独立于 <c>Old8Lang.Hosting</c> 的组合根：不得带入 IL 编译器、解释器后端、脚本外部库与官方扩展库，
/// 开放的模块必须与官方绑定保持一致。
/// </summary>
public class PlaygroundBoundaryTests
{
    [Fact]
    public void PlaygroundCore_TransitiveReferences_ExcludeCompilerHostingAndExtensionLibraries()
    {
        var reachable = ReachableOld8Assemblies(typeof(PlaygroundRunner).Assembly);

        Assert.Contains("Old8Lang.VirtualMachine", reachable);
        Assert.Contains("Old8Lang.Modules.Gui", reachable);
        Assert.Contains("Old8Lang.GuiLib", reachable);
        Assert.Contains("Old8Lang.GuiLib.Web", reachable);
        string[] forbidden =
        [
            "Old8Lang.Compiler", "Old8Lang.Hosting", "Old8Lang.Modules.Official",
            "Old8Lang.Interpreter", "Old8Lang.Extern.Scripting",
            "Old8Lang.GuiLib.Web.Local", "Old8Lang.GuiLib.Avalonia",
            "Old8Lang.NetLib", "Old8Lang.DatabaseLib", "Old8Lang.MachineLearningLib", "Old8Lang.SerializationLib"
        ];
        Assert.Empty(forbidden.Intersect(reachable, StringComparer.Ordinal));
    }

    [Fact]
    public void PlaygroundModules_MatchOfficialBindings()
    {
        var builder = new Old8HostBuilder();
        OfficialModules.RegisterAll(builder);
        var official = builder.Build().StandardLibraries;
        var playground = PlaygroundModules.CreateCatalog();

        Assert.Equal(PlaygroundModules.Names, playground.GetAllLibraryNames().Order(StringComparer.Ordinal));
        foreach (var name in PlaygroundModules.Names)
            Assert.Equal(Describe(official, name), Describe(playground, name));
    }

    private static string Describe(StandardLibraryCatalog catalog, string name)
    {
        var info = catalog.GetLibraryInfo(name);
        Assert.NotNull(info);
        var types = (info.TypeConfigs ?? []).Select(config =>
            $"{config.Type.FullName}|{config.ImportStaticMembers}|{config.UseNativeStaticAny}");
        return $"{info.AssemblyName}: {string.Join(", ", types)} {info.SourceCode}";
    }

    private static HashSet<string> ReachableOld8Assemblies(Assembly root)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        Queue<Assembly> pending = new([root]);
        while (pending.TryDequeue(out var assembly))
        {
            foreach (var reference in assembly.GetReferencedAssemblies())
            {
                if (reference.Name is { } name && name.StartsWith("Old8", StringComparison.Ordinal) && seen.Add(name))
                    pending.Enqueue(Assembly.Load(reference));
            }
        }

        return seen;
    }
}
