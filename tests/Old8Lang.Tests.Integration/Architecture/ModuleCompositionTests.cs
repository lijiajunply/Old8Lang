using Old8Lang.Interpreter;
using Old8Lang.Hosting;
using Old8Lang.Bytecode;
using Old8Lang.Concurrency;
using Old8Lang.Profiler;
using Old8Lang.ProjectManagement;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Modules.Official;

namespace Old8Lang.Tests.Integration.Architecture;

/// <summary>
/// 验证核心与官方扩展模块之间的依赖边界。
/// </summary>
public class ModuleCompositionTests
{
    [Fact]
    public void SourceContracts_AreProvidedByCoreAssembly()
    {
        Assert.Equal("Old8Lang.Core", typeof(SourcePosition).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(LangInfo).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(Old8Lang.Error.CompilerException).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(Old8Lang.Error.SourceContextWindow).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(Old8Lang.Error.Old8Exception).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(Old8Lang.Error.SyntaxError).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(LangParser.LangTokenType).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(LangParser.PreprocessorSymbols).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(LangParser.PreprocessorTokenizer).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(LangParser.LangTokenizer).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(LangParser.Core.TokenIndexCache).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(LangParser.ParserHelpers.ExpectHelper).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(LangParser.DocCommentParser).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(AST.DocCommentInfo).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(LangParser.Core.ParserContext).Assembly.GetName().Name);
        Assert.Equal("Old8Lang.Core", typeof(FileHeaderDirectives).Assembly.GetName().Name);
    }

    [Fact]
    public void OfficialModules_AreRegisteredByTheHostCompositionRoot()
    {
        var expectedNames = new[]
        {
            "OS", "File", "Terminal", "Time", "Math", "Crypto", "Csv", "Vector", "Regex",
            "ColorfulTerminal", "TemplateEngine", "Net", "MachineLearning", "Serialization", "Database"
        };

        foreach (var name in expectedNames)
        {
            Assert.Equal(true, StandardLibraryRegistry.IsStandardLibrary(name));
        }
    }

    [Fact]
    public void CoreAssembly_DoesNotReferenceOfficialExtensionAssemblies()
    {
        Assert.Equal("Old8Lang.Runtime", typeof(VariateManager).Assembly.GetName().Name);

        var references = typeof(VariateManager).Assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .ToHashSet(StringComparer.Ordinal);

        var extensions = new[]
        {
            "Old8LangLib", "Old8Lang.NetLib", "Old8Lang.DatabaseLib",
            "Old8Lang.MachineLearningLib", "Old8Lang.SerializationLib"
        };

        foreach (var extension in extensions)
        {
            Assert.DoesNotContain(extension, references);
        }
    }

    [Fact]
    public void ConcurrencyResources_AreProvidedByDedicatedAssembly()
    {
        Assert.Equal("Old8Lang.Concurrency", typeof(ResourceManager).Assembly.GetName().Name);
        Assert.NotEqual(typeof(LangInterpreter).Assembly, typeof(ResourceManager).Assembly);
    }

    [Fact]
    public void Observability_IsIndependentFromRuntime()
    {
        Assert.Equal("Old8Lang.Observability", typeof(PerformanceMonitor).Assembly.GetName().Name);
        Assert.DoesNotContain("Old8Lang.Runtime", typeof(PerformanceMonitor).Assembly
            .GetReferencedAssemblies().Select(reference => reference.Name));
    }

    [Fact]
    public void ProjectConfiguration_IsIndependentFromRuntime()
    {
        Assert.Equal("Old8Lang.ProjectSystem", typeof(ProjectConfig).Assembly.GetName().Name);
        Assert.DoesNotContain("Old8Lang.Runtime", typeof(ProjectConfig).Assembly
            .GetReferencedAssemblies().Select(reference => reference.Name));
    }

    [Fact]
    public void Hosts_KeepModuleCatalogsIsolatedUntilExplicitlyInstalled()
    {
        var firstBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(firstBuilder);
        var first = firstBuilder.Build();
        var second = new Old8HostBuilder().Build();

        Assert.Equal(true, first.StandardLibraries.IsStandardLibrary("Database"));
        Assert.Equal(false, second.StandardLibraries.IsStandardLibrary("Database"));
    }

    [Fact]
    public void HostCreatedInterpreter_UsesItsOwnModuleCatalog()
    {
        var configuredBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(configuredBuilder);
        var configuredInterpreter = configuredBuilder.Build().CreateInterpreter();
        var emptyInterpreter = new Old8HostBuilder().Build().CreateInterpreter();

        Assert.Equal(true, configuredInterpreter.Manager.StandardLibraries.IsStandardLibrary("Math"));
        Assert.Equal(false, emptyInterpreter.Manager.StandardLibraries.IsStandardLibrary("Math"));
    }

    [Fact]
    public void HostCreatedVmTools_UseItsOwnModuleCatalog()
    {
        var configuredBuilder = new Old8HostBuilder();
        OfficialModules.RegisterAll(configuredBuilder);
        var configuredHost = configuredBuilder.Build();
        var emptyHost = new Old8HostBuilder().Build();

        Assert.Equal(true, configuredHost.CreateBytecodeCompiler().StandardLibraries.IsStandardLibrary("Math"));
        Assert.Equal(false, emptyHost.CreateBytecodeCompiler().StandardLibraries.IsStandardLibrary("Math"));
        Assert.Equal(true, configuredHost.CreateVirtualMachine(new BytecodeFile()).StandardLibraries.IsStandardLibrary("Math"));
        Assert.Equal(false, emptyHost.CreateVirtualMachine(new BytecodeFile()).StandardLibraries.IsStandardLibrary("Math"));
    }
}
