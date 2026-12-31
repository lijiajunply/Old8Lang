using System.Collections.Immutable;
using Old8Lang.Analyzers;

namespace Old8Lang.Tests.Integration.Architecture;

public class DefaultStandardLibraryMutationAnalyzerTests
{
    private const string Id = DefaultStandardLibraryMutationAnalyzer.DiagnosticId;

    private const string Stub = """
        using System;

        @NS@ Old8Lang.Modules.Official
        {
            public static class OfficialModules
            {
                public static void RegisterAll() { }
                public static void RegisterAll(object registry) { }
            }
        }

        @NS@ Old8Lang.ModuleSystem.StandardLibrary
        {
            public class StandardLibraryCatalog
            {
                public void Register(object descriptor) { }
            }

            public interface IStandardLibraryModule { }
            public class StubModule : IStandardLibraryModule { }
            public class StandardLibraryModuleDescriptor { }

            public static class StandardLibraryRegistry
            {
                public static StandardLibraryCatalog DefaultCatalog { get; } = new StandardLibraryCatalog();
                public static void Register(IStandardLibraryModule module) { }
                public static void Register(StandardLibraryModuleDescriptor descriptor) { }
                public static void SetDefaultCatalog(StandardLibraryCatalog catalog) { }
            }
        }

        @NS@ TestApp
        {
            using Old8Lang.Modules.Official;
            using Old8Lang.ModuleSystem.StandardLibrary;

            public class Caller
            {
                public void Run()
                {
                    BODY
                }
            }
        }
        """;

    private static async Task<ImmutableArray<Microsoft.CodeAnalysis.Diagnostic>> AnalyzeAsync(
        string body,
        string assemblyName)
    {
        var source = Stub.Replace("@NS@", "namespace", StringComparison.Ordinal)
            .Replace("BODY", body, StringComparison.Ordinal);
        var diagnostics = await AnalyzerTestHarness.AnalyzeAsync(
            source,
            new DefaultStandardLibraryMutationAnalyzer(),
            assemblyName,
            "/repo/TestApp/Caller.cs");
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == "AD0001");
        return diagnostics;
    }

    [Theory]
    [InlineData("OfficialModules.RegisterAll();")]
    [InlineData("StandardLibraryRegistry.SetDefaultCatalog(new StandardLibraryCatalog());")]
    [InlineData("StandardLibraryRegistry.Register(new StandardLibraryModuleDescriptor());")]
    [InlineData("StandardLibraryRegistry.Register(new StubModule());")]
    public async Task NonCompositionRootMutation_ReportsDiagnostic(string body)
    {
        var diagnostics = await AnalyzeAsync(body, "Old8Lang.App");
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == Id);
    }

    [Theory]
    [InlineData("Old8Lang.App")]
    [InlineData("Old8Lang.Interpreter")]
    [InlineData("Old8Lang.Tests.Runtime")]
    [InlineData("Old8Lang.Tests.Integration")]
    public async Task TestProjectsAreNotExempt(string assemblyName)
    {
        var diagnostics = await AnalyzeAsync("StandardLibraryRegistry.SetDefaultCatalog(new StandardLibraryCatalog());", assemblyName);
        Assert.Contains(diagnostics, diagnostic => diagnostic.Id == Id);
    }

    [Theory]
    [InlineData("Old8Lang.Hosting")]
    [InlineData("Old8Lang.Modules.Official")]
    [InlineData("Old8Lang.Runtime")]
    public async Task CompositionRoots_AreAllowed(string assemblyName)
    {
        var diagnostics = await AnalyzeAsync(
            "OfficialModules.RegisterAll(); StandardLibraryRegistry.SetDefaultCatalog(new StandardLibraryCatalog());",
            assemblyName);
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == Id);
    }

    [Theory]
    [InlineData("OfficialModules.RegisterAll(new object());")]
    [InlineData("var c = new StandardLibraryCatalog(); c.Register(new StandardLibraryModuleDescriptor());")]
    [InlineData("var c = StandardLibraryRegistry.DefaultCatalog;")]
    public async Task AllowedOverloadOrInstanceCatalog_DoesNotReport(string body)
    {
        var diagnostics = await AnalyzeAsync(body, "Old8Lang.App");
        Assert.DoesNotContain(diagnostics, diagnostic => diagnostic.Id == Id);
    }
}
