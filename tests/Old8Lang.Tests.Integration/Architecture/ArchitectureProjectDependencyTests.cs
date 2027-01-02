using System.Xml.Linq;
using Old8Lang.Ide.Core;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Tests.Integration.Architecture;

/// <summary>
/// 固定阶段 2 开始前的项目引用图，以及阶段 1 partial 执行代码的归档位置。
/// </summary>
public class ArchitectureProjectDependencyTests
{
    [Fact]
    public void Runtime_ReferencesOnlySharedLayers_AndNotOfficialModules()
    {
        var root = RequireRepositoryRoot();
        var references = GetProjectReferences(root, "Old8Lang.Runtime/Old8Lang.Runtime.csproj");

        Assert.Equal(
            [
                "Old8Lang.Concurrency/Old8Lang.Concurrency.csproj",
                "Old8Lang.Core/Old8Lang.Core.csproj",
                "Old8Lang.Modules.Abstractions/Old8Lang.Modules.Abstractions.csproj",
                "Old8Lang.Observability/Old8Lang.Observability.csproj",
                "Old8Lang.ProjectSystem/Old8Lang.ProjectSystem.csproj",
                "Old8Lang.Syntax/Old8Lang.Syntax.csproj"
            ],
            references);

        foreach (var sharedProject in references)
        {
            Assert.DoesNotContain(
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                GetProjectReferences(root, sharedProject));
        }
    }

    [Fact]
    public void Runtime_HasNoPackageReferences_AndDnlibIsRemovedEverywhere()
    {
        var root = RequireRepositoryRoot();
        var runtime = XDocument.Load(Path.Combine(root, "Old8Lang.Runtime", "Old8Lang.Runtime.csproj"));
        Assert.Empty(runtime.Descendants("PackageReference"));

        var packages = XDocument.Load(Path.Combine(root, "Directory.Packages.props"));
        Assert.DoesNotContain(packages.Descendants("PackageVersion"),
            element => element.Attribute("Include")?.Value == "dnlib");

        foreach (var directory in new[] { "apps", "libs", "tests/Old8Lang.Tests.Backends", "tests/Old8Lang.Tests.Conformance",
                     "tests/Old8Lang.Tests.Integration", "tests/Old8Lang.Tests.LanguageServer", "tests/Old8Lang.Tests.Libraries",
                     "tests/Old8Lang.Tests.Parser", "tests/Old8Lang.Tests.Runtime", "tests/Old8Lang.Tests.Shared" })
        {
            var path = Path.Combine(root, directory);
            if (!Directory.Exists(path)) continue;
            foreach (var project in Directory.EnumerateFiles(path, "*.csproj", SearchOption.AllDirectories))
            {
                var text = File.ReadAllText(project);
                Assert.DoesNotContain("Include=\"dnlib\"", text, StringComparison.Ordinal);
            }
        }

        foreach (var project in Directory.EnumerateFiles(root, "*.csproj", SearchOption.TopDirectoryOnly))
        {
            Assert.DoesNotContain("Include=\"dnlib\"", File.ReadAllText(project), StringComparison.Ordinal);
        }

        foreach (var directory in Directory.EnumerateDirectories(root, "Old8Lang.*"))
        {
            foreach (var project in Directory.EnumerateFiles(directory, "*.csproj", SearchOption.TopDirectoryOnly))
            {
                Assert.DoesNotContain("Include=\"dnlib\"", File.ReadAllText(project), StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void VirtualMachineAndCompiler_DoNotReferenceVariateManagerOrScriptRuntimePackages()
    {
        var root = RequireRepositoryRoot();
        foreach (var project in new[] { "Old8Lang.VirtualMachine", "Old8Lang.Compiler" })
        {
            var path = Path.Combine(root, project);
            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") ||
                    file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
                {
                    continue;
                }

                var text = File.ReadAllText(file);
                var relative = Path.GetRelativePath(root, file);
                Assert.False(text.Contains("VariateManager", StringComparison.Ordinal),
                    $"{relative} 不得直接引用 VariateManager");
                Assert.False(text.Contains("using Jint;", StringComparison.Ordinal),
                    $"{relative} 不得直接引用 Jint");
                Assert.False(text.Contains("using Python.Runtime;", StringComparison.Ordinal),
                    $"{relative} 不得直接引用 Python.Runtime");
            }
        }
    }

    [Fact]
    public void OfficialModules_DependOnRuntime_NotTheReverse()
    {
        var root = RequireRepositoryRoot();
        var runtimeReferences = GetProjectReferences(root, "Old8Lang.Runtime/Old8Lang.Runtime.csproj");
        var officialReferences = GetProjectReferences(root, "Old8Lang.Modules.Official/Old8Lang.Modules.Official.csproj");

        Assert.DoesNotContain("Old8Lang.Modules.Official/Old8Lang.Modules.Official.csproj", runtimeReferences);
        Assert.Contains("Old8Lang.Runtime/Old8Lang.Runtime.csproj", officialReferences);
    }

    [Fact]
    public void Syntax_ReferencesOnlyCore_AndNeverRuntime()
    {
        var root = RequireRepositoryRoot();
        var syntaxReferences = GetProjectReferences(root, "Old8Lang.Syntax/Old8Lang.Syntax.csproj");

        Assert.Equal(["Old8Lang.Core/Old8Lang.Core.csproj"], syntaxReferences);
        Assert.DoesNotContain("Old8Lang.Syntax/Old8Lang.Syntax.csproj",
            GetProjectReferences(root, "Old8Lang.Core/Old8Lang.Core.csproj"));
    }

    [Fact]
    public void SyntaxModelEnums_AreDefinedInSyntaxAssembly()
    {
        var syntaxAssembly = typeof(Syntax.LiteralSyntax).Assembly;
        Assert.Same(syntaxAssembly, typeof(AST.Expression.Intermediates.PatternType).Assembly);
        Assert.Same(syntaxAssembly, typeof(AST.Expression.AccessModifierType).Assembly);
        Assert.Same(syntaxAssembly, typeof(AST.Statement.ExternType).Assembly);
        Assert.Same(syntaxAssembly, typeof(AST.Statement.CallingConventionType).Assembly);
        Assert.Same(syntaxAssembly, typeof(AST.Statement.CSharpImportMode).Assembly);
    }

    [Fact]
    public void LegacyPartialExecutionExtensions_AreArchivedOutsideNodes()
    {
        var root = RequireRepositoryRoot();
        var executionRoot = Path.Combine(root, "Old8Lang.Runtime", "Execution");
        var legacyRoot = Path.Combine(executionRoot, "LegacyNodeExtensions");
        var oldNodesRoot = Path.Combine(executionRoot, "Nodes");

        // 全部遗留 *.Split.cs 分片已转为独立扩展/辅助类并清零（28 → 3 → 0），禁止再回退新增。
        var archivedFiles = Directory.EnumerateFiles(legacyRoot, "*.Split.cs", SearchOption.AllDirectories).ToArray();
        Assert.Empty(archivedFiles);
        Assert.Empty(Directory.EnumerateFiles(oldNodesRoot, "*.Split.cs", SearchOption.AllDirectories));

        Assert.All(archivedFiles, file =>
            Assert.Contains($"{Path.DirectorySeparatorChar}LegacyNodeExtensions{Path.DirectorySeparatorChar}", file,
                StringComparison.Ordinal));
    }


    private static readonly IReadOnlyDictionary<string, string[]> AllowedProjectReferences =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["Old8Lang.Analyzers/Old8Lang.Analyzers.csproj"] = [],
            ["Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj"] =
            [
                "Old8Lang.Compiler/Old8Lang.Compiler.csproj",
                "Old8Lang.Hosting/Old8Lang.Hosting.csproj",
                "Old8Lang.Interpreter/Old8Lang.Interpreter.csproj",
                "Old8Lang.Modules.Official/Old8Lang.Modules.Official.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "Old8Lang.VirtualMachine/Old8Lang.VirtualMachine.csproj"
            ],
            ["Old8Lang.CodeGen/Old8Lang.CodeGen.csproj"] = [],
            ["Old8Lang.Compiler/Old8Lang.Compiler.csproj"] = ["Old8Lang.Runtime/Old8Lang.Runtime.csproj"],
            ["Old8Lang.Concurrency/Old8Lang.Concurrency.csproj"] = [],
            ["Old8Lang.Core/Old8Lang.Core.csproj"] = [],
            ["Old8Lang.Hosting/Old8Lang.Hosting.csproj"] =
            [
                "Old8Lang.Compiler/Old8Lang.Compiler.csproj",
                "Old8Lang.Interpreter/Old8Lang.Interpreter.csproj",
                "Old8Lang.Modules.Abstractions/Old8Lang.Modules.Abstractions.csproj",
                "Old8Lang.Observability/Old8Lang.Observability.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "Old8Lang.VirtualMachine/Old8Lang.VirtualMachine.csproj",
                "libs/Old8Lang.GuiLib/Old8Lang.GuiLib.csproj"
            ],
            ["Old8Lang.Ide.Core/Old8Lang.Ide.Core.csproj"] =
            [
                "Old8Lang.ProjectSystem/Old8Lang.ProjectSystem.csproj",
                "Old8Lang.Tooling.Protocol/Old8Lang.Tooling.Protocol.csproj"
            ],
            ["Old8Lang.Interpreter/Old8Lang.Interpreter.csproj"] = ["Old8Lang.Runtime/Old8Lang.Runtime.csproj"],
            ["Old8Lang.LanguageServer/Old8Lang.LanguageServer.csproj"] =
            [
                "Old8Lang.Compiler/Old8Lang.Compiler.csproj",
                "Old8Lang.Hosting/Old8Lang.Hosting.csproj",
                "Old8Lang.Interpreter/Old8Lang.Interpreter.csproj",
                "Old8Lang.Modules.Official/Old8Lang.Modules.Official.csproj",
                "Old8Lang.Observability/Old8Lang.Observability.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "Old8Lang.Tooling.Protocol/Old8Lang.Tooling.Protocol.csproj",
                "Old8Lang.VirtualMachine/Old8Lang.VirtualMachine.csproj",
                "libs/Old8Lang.Extern.Scripting/Old8Lang.Extern.Scripting.csproj",
            ],
            ["Old8Lang.Modules.Abstractions/Old8Lang.Modules.Abstractions.csproj"] = [],
            ["Old8Lang.Modules.Gui/Old8Lang.Modules.Gui.csproj"] =
            [
                "Old8Lang.Modules.Abstractions/Old8Lang.Modules.Abstractions.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "libs/Old8Lang.GuiLib/Old8Lang.GuiLib.csproj"
            ],
            ["Old8Lang.Modules.Official/Old8Lang.Modules.Official.csproj"] =
            [
                "Old8Lang.Modules.Abstractions/Old8Lang.Modules.Abstractions.csproj",
                "Old8Lang.Modules.Gui/Old8Lang.Modules.Gui.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "libs/Old8Lang.DatabaseLib/Old8Lang.DatabaseLib.csproj",
                "libs/Old8Lang.MachineLearningLib/Old8Lang.MachineLearningLib.csproj",
                "libs/Old8Lang.SerializationLib/Old8Lang.SerializationLib.csproj",
                "libs/Old8Lang.NetLib/Old8Lang.NetLib.csproj",
                "libs/Old8LangLib/Old8LangLib.csproj"
            ],
            ["Old8Lang.Observability/Old8Lang.Observability.csproj"] = [],
            ["Old8Lang.ProjectSystem/Old8Lang.ProjectSystem.csproj"] = [],
            ["Old8Lang.Runtime/Old8Lang.Runtime.csproj"] =
            [
                "Old8Lang.Concurrency/Old8Lang.Concurrency.csproj",
                "Old8Lang.Core/Old8Lang.Core.csproj",
                "Old8Lang.Modules.Abstractions/Old8Lang.Modules.Abstractions.csproj",
                "Old8Lang.Observability/Old8Lang.Observability.csproj",
                "Old8Lang.ProjectSystem/Old8Lang.ProjectSystem.csproj",
                "Old8Lang.Syntax/Old8Lang.Syntax.csproj"
            ],
            ["Old8Lang.Syntax/Old8Lang.Syntax.csproj"] = ["Old8Lang.Core/Old8Lang.Core.csproj"],
            ["Old8Lang.Playground.Core/Old8Lang.Playground.Core.csproj"] =
            [
                "Old8Lang.Modules.Gui/Old8Lang.Modules.Gui.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "Old8Lang.VirtualMachine/Old8Lang.VirtualMachine.csproj",
                "libs/Old8Lang.GuiLib.Web/Old8Lang.GuiLib.Web.csproj",
                "libs/Old8LangLib/Old8LangLib.csproj"
            ],
            ["Old8Lang.Tooling.Protocol/Old8Lang.Tooling.Protocol.csproj"] = [],
            ["Old8Lang.VirtualMachine/Old8Lang.VirtualMachine.csproj"] = ["Old8Lang.Runtime/Old8Lang.Runtime.csproj"],
            ["apps/Old8Lang.App/Old8Lang.App.csproj"] =
            [
                "Old8Lang.Compiler/Old8Lang.Compiler.csproj",
                "Old8Lang.Hosting/Old8Lang.Hosting.csproj",
                "Old8Lang.Interpreter/Old8Lang.Interpreter.csproj",
                "Old8Lang.Modules.Official/Old8Lang.Modules.Official.csproj",
                "Old8Lang.Observability/Old8Lang.Observability.csproj",
                "Old8Lang.ProjectSystem/Old8Lang.ProjectSystem.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "Old8Lang.VirtualMachine/Old8Lang.VirtualMachine.csproj",
                "libs/Old8Lang.GuiLib.Avalonia/Old8Lang.GuiLib.Avalonia.csproj",
                "libs/Old8Lang.Extern.Scripting/Old8Lang.Extern.Scripting.csproj",
                "libs/Old8Lang.GuiLib.Web.Local/Old8Lang.GuiLib.Web.Local.csproj",
            ],
            ["apps/Old8Lang.Ide/Old8Lang.Ide.csproj"] =
            [
                "Old8Lang.Ide.Core/Old8Lang.Ide.Core.csproj",
                "Old8Lang.LanguageServer/Old8Lang.LanguageServer.csproj",
                "Old8Lang.Tooling.Protocol/Old8Lang.Tooling.Protocol.csproj",
                "apps/Old8Lang.Tooling.Worker/Old8Lang.Tooling.Worker.csproj"
            ],
            ["apps/Old8Lang.Playground/Old8Lang.Playground.csproj"] = ["Old8Lang.Playground.Core/Old8Lang.Playground.Core.csproj"],
            ["apps/Old8Lang.Tooling.Worker/Old8Lang.Tooling.Worker.csproj"] =
            [
                "Old8Lang.Compiler/Old8Lang.Compiler.csproj",
                "Old8Lang.Hosting/Old8Lang.Hosting.csproj",
                "Old8Lang.Interpreter/Old8Lang.Interpreter.csproj",
                "Old8Lang.Modules.Official/Old8Lang.Modules.Official.csproj",
                "Old8Lang.ProjectSystem/Old8Lang.ProjectSystem.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "Old8Lang.Tooling.Protocol/Old8Lang.Tooling.Protocol.csproj",
                "Old8Lang.VirtualMachine/Old8Lang.VirtualMachine.csproj",
                "libs/Old8Lang.Extern.Scripting/Old8Lang.Extern.Scripting.csproj",
            ],
            ["libs/Old8Lang.DatabaseLib/Old8Lang.DatabaseLib.csproj"] = [],
            ["libs/Old8Lang.Extern.Scripting/Old8Lang.Extern.Scripting.csproj"] = ["Old8Lang.Runtime/Old8Lang.Runtime.csproj"],
            ["libs/Old8Lang.GuiLib/Old8Lang.GuiLib.csproj"] = [],
            ["libs/Old8Lang.GuiLib.Avalonia/Old8Lang.GuiLib.Avalonia.csproj"] = ["libs/Old8Lang.GuiLib/Old8Lang.GuiLib.csproj"],
            ["libs/Old8Lang.GuiLib.Web/Old8Lang.GuiLib.Web.csproj"] = ["libs/Old8Lang.GuiLib/Old8Lang.GuiLib.csproj"],
            ["libs/Old8Lang.GuiLib.Web.Local/Old8Lang.GuiLib.Web.Local.csproj"] =
            [
                "libs/Old8Lang.GuiLib/Old8Lang.GuiLib.csproj",
                "libs/Old8Lang.GuiLib.Web/Old8Lang.GuiLib.Web.csproj"
            ],
            ["libs/Old8Lang.MachineLearningLib/Old8Lang.MachineLearningLib.csproj"] = [],
            ["libs/Old8Lang.NetLib/Old8Lang.NetLib.csproj"] = [],
            ["libs/Old8Lang.SerializationLib/Old8Lang.SerializationLib.csproj"] = [],
            ["libs/Old8Lang.SonqelraDsl/Old8Lang.SonqelraDsl.csproj"] =
            [
                "Old8Lang.Modules.Abstractions/Old8Lang.Modules.Abstractions.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj"
            ],
            ["libs/Old8LangLib/Old8LangLib.csproj"] =
            [
                "Old8Lang.Core/Old8Lang.Core.csproj",
                "libs/Old8Lang.NetLib/Old8Lang.NetLib.csproj"
            ],
            ["tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj"] =
            [
                "Old8Lang.Compiler/Old8Lang.Compiler.csproj",
                "Old8Lang.Core/Old8Lang.Core.csproj",
                "Old8Lang.Hosting/Old8Lang.Hosting.csproj",
                "Old8Lang.Interpreter/Old8Lang.Interpreter.csproj",
                "Old8Lang.Modules.Official/Old8Lang.Modules.Official.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "Old8Lang.Syntax/Old8Lang.Syntax.csproj",
                "Old8Lang.VirtualMachine/Old8Lang.VirtualMachine.csproj",
                "tests/Old8Lang.Tests.Shared/Old8Lang.Tests.Shared.csproj",
                "libs/Old8Lang.Extern.Scripting/Old8Lang.Extern.Scripting.csproj",
            ],
            ["tests/Old8Lang.Tests.Conformance/Old8Lang.Tests.Conformance.csproj"] =
            [
                "Old8Lang.Compiler/Old8Lang.Compiler.csproj",
                "Old8Lang.Core/Old8Lang.Core.csproj",
                "Old8Lang.Hosting/Old8Lang.Hosting.csproj",
                "Old8Lang.Interpreter/Old8Lang.Interpreter.csproj",
                "Old8Lang.Modules.Official/Old8Lang.Modules.Official.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "Old8Lang.Syntax/Old8Lang.Syntax.csproj",
                "Old8Lang.VirtualMachine/Old8Lang.VirtualMachine.csproj",
                "libs/Old8Lang.DatabaseLib/Old8Lang.DatabaseLib.csproj",
                "libs/Old8Lang.GuiLib/Old8Lang.GuiLib.csproj",
                "libs/Old8Lang.MachineLearningLib/Old8Lang.MachineLearningLib.csproj",
                "libs/Old8Lang.NetLib/Old8Lang.NetLib.csproj",
                "libs/Old8Lang.SerializationLib/Old8Lang.SerializationLib.csproj",
                "libs/Old8LangLib/Old8LangLib.csproj",
                "tests/Old8Lang.Tests.Shared/Old8Lang.Tests.Shared.csproj",
                "libs/Old8Lang.Extern.Scripting/Old8Lang.Extern.Scripting.csproj",
            ],
            ["tests/Old8Lang.Tests.Integration/Old8Lang.Tests.Integration.csproj"] =
            [
                "Old8Lang.Analyzers/Old8Lang.Analyzers.csproj",
                "Old8Lang.Benchmarks/Old8Lang.Benchmarks.csproj",
                "Old8Lang.Compiler/Old8Lang.Compiler.csproj",
                "Old8Lang.Concurrency/Old8Lang.Concurrency.csproj",
                "Old8Lang.Core/Old8Lang.Core.csproj",
                "Old8Lang.Hosting/Old8Lang.Hosting.csproj",
                "Old8Lang.Ide.Core/Old8Lang.Ide.Core.csproj",
                "Old8Lang.Interpreter/Old8Lang.Interpreter.csproj",
                "Old8Lang.Modules.Official/Old8Lang.Modules.Official.csproj",
                "Old8Lang.Observability/Old8Lang.Observability.csproj",
                "Old8Lang.Playground.Core/Old8Lang.Playground.Core.csproj",
                "Old8Lang.ProjectSystem/Old8Lang.ProjectSystem.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "Old8Lang.Syntax/Old8Lang.Syntax.csproj",
                "Old8Lang.Tooling.Protocol/Old8Lang.Tooling.Protocol.csproj",
                "Old8Lang.VirtualMachine/Old8Lang.VirtualMachine.csproj",
                "apps/Old8Lang.App/Old8Lang.App.csproj",
                "apps/Old8Lang.Ide/Old8Lang.Ide.csproj",
                "libs/Old8Lang.SonqelraDsl/Old8Lang.SonqelraDsl.csproj",
                "libs/Old8Lang.GuiLib/Old8Lang.GuiLib.csproj",
                "tests/Old8Lang.Tests.Shared/Old8Lang.Tests.Shared.csproj",
                "libs/Old8Lang.Extern.Scripting/Old8Lang.Extern.Scripting.csproj",
                "libs/Old8Lang.GuiLib.Web/Old8Lang.GuiLib.Web.csproj",
                "libs/Old8Lang.GuiLib.Web.Local/Old8Lang.GuiLib.Web.Local.csproj",
            ],
            ["tests/Old8Lang.Tests.LanguageServer/Old8Lang.Tests.LanguageServer.csproj"] =
            [
                "Old8Lang.Core/Old8Lang.Core.csproj",
                "Old8Lang.Hosting/Old8Lang.Hosting.csproj",
                "Old8Lang.Interpreter/Old8Lang.Interpreter.csproj",
                "Old8Lang.LanguageServer/Old8Lang.LanguageServer.csproj",
                "Old8Lang.Modules.Official/Old8Lang.Modules.Official.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "Old8Lang.Syntax/Old8Lang.Syntax.csproj",
                "tests/Old8Lang.Tests.Shared/Old8Lang.Tests.Shared.csproj"
            ],
            ["tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj"] =
            [
                "Old8Lang.Core/Old8Lang.Core.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "Old8Lang.Syntax/Old8Lang.Syntax.csproj",
                "libs/Old8Lang.DatabaseLib/Old8Lang.DatabaseLib.csproj",
                "libs/Old8Lang.GuiLib.Avalonia/Old8Lang.GuiLib.Avalonia.csproj",
                "libs/Old8Lang.GuiLib/Old8Lang.GuiLib.csproj",
                "libs/Old8Lang.MachineLearningLib/Old8Lang.MachineLearningLib.csproj",
                "libs/Old8Lang.NetLib/Old8Lang.NetLib.csproj",
                "libs/Old8Lang.SerializationLib/Old8Lang.SerializationLib.csproj",
                "libs/Old8LangLib/Old8LangLib.csproj",
                "tests/Old8Lang.Tests.Shared/Old8Lang.Tests.Shared.csproj",
                "libs/Old8Lang.GuiLib.Web/Old8Lang.GuiLib.Web.csproj",
                "libs/Old8Lang.GuiLib.Web.Local/Old8Lang.GuiLib.Web.Local.csproj",
            ],
            ["tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj"] =
            [
                "Old8Lang.Core/Old8Lang.Core.csproj",
                "Old8Lang.Syntax/Old8Lang.Syntax.csproj",
                "tests/Old8Lang.Tests.Shared/Old8Lang.Tests.Shared.csproj"
            ],
            ["tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj"] =
            [
                "Old8Lang.Concurrency/Old8Lang.Concurrency.csproj",
                "Old8Lang.Core/Old8Lang.Core.csproj",
                "Old8Lang.Modules.Abstractions/Old8Lang.Modules.Abstractions.csproj",
                "Old8Lang.Observability/Old8Lang.Observability.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj",
                "Old8Lang.Syntax/Old8Lang.Syntax.csproj",
                "tests/Old8Lang.Tests.Shared/Old8Lang.Tests.Shared.csproj"
            ],
            ["tests/Old8Lang.Tests.Shared/Old8Lang.Tests.Shared.csproj"] =
            [
                "Old8Lang.Modules.Abstractions/Old8Lang.Modules.Abstractions.csproj",
                "Old8Lang.Runtime/Old8Lang.Runtime.csproj"
            ]
        };

    [Fact]
    public void AllSolutionProjects_MatchExactAllowedDependencyWhitelist()
    {
        var root = RequireRepositoryRoot();
        var solution = XDocument.Load(Path.Combine(root, "Old8Lang.slnx"));
        var solutionProjects = solution
            .Descendants("Project")
            .Select(element => element.Attribute("Path")?.Value.Replace('\\', '/'))
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Select(path => path!)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(43, solutionProjects.Length);
        Assert.Equal(
            AllowedProjectReferences.Keys.OrderBy(path => path, StringComparer.Ordinal),
            solutionProjects);

        foreach (var (project, expected) in AllowedProjectReferences.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var actual = GetProjectReferences(root, project);
            var wanted = expected.OrderBy(path => path, StringComparer.Ordinal).ToArray();
            Assert.True(wanted.SequenceEqual(actual),
                $"越界依赖 {project}：期望 [{string.Join(", ", wanted)}]，实际 [{string.Join(", ", actual)}]");
        }
    }

    [Fact]
    public void IdeAssemblies_DoNotReferenceExecutionBackendsAstOrSidecarAssemblies()
    {
        var forbidden = new HashSet<string>(StringComparer.Ordinal)
        {
            "Old8Lang.Core", "Old8Lang.Syntax", "Old8Lang.Runtime", "Old8Lang.Interpreter",
            "Old8Lang.Compiler", "Old8Lang.VirtualMachine", "Old8Lang.Hosting",
            "Old8Lang.Modules.Official", "Old8Lang.LanguageServer", "Old8Lang.Tooling.Worker"
        };
        foreach (var assembly in new[] { typeof(MainViewModel).Assembly, typeof(ToolPathsResolver).Assembly })
        {
            var references = assembly.GetReferencedAssemblies().Select(name => name.Name ?? string.Empty).ToArray();
            var violations = references.Where(forbidden.Contains).OrderBy(name => name, StringComparer.Ordinal).ToArray();
            Assert.Empty(violations);
        }
    }

    [Fact]
    public void TestProjects_MatchExactReferenceBoundaries()
    {
        var root = RequireRepositoryRoot();
        var backend = new[]
        {
            "Old8Lang.Interpreter/Old8Lang.Interpreter.csproj",
            "Old8Lang.Compiler/Old8Lang.Compiler.csproj",
            "Old8Lang.VirtualMachine/Old8Lang.VirtualMachine.csproj"
        };
        Assert.DoesNotContain(
            GetProjectReferences(root, "tests/Old8Lang.Tests.Parser/Old8Lang.Tests.Parser.csproj"),
            reference => reference.Contains("Old8Lang.Runtime", StringComparison.Ordinal) || backend.Contains(reference));
        var runtimeRefs = GetProjectReferences(root, "tests/Old8Lang.Tests.Runtime/Old8Lang.Tests.Runtime.csproj");
        Assert.DoesNotContain(backend, reference => runtimeRefs.Contains(reference));
        Assert.DoesNotContain(runtimeRefs, reference =>
            reference is "Old8Lang.Hosting/Old8Lang.Hosting.csproj" or "Old8Lang.Modules.Official/Old8Lang.Modules.Official.csproj");
        var libraryRefs = GetProjectReferences(root, "tests/Old8Lang.Tests.Libraries/Old8Lang.Tests.Libraries.csproj");
        Assert.DoesNotContain(backend, reference => libraryRefs.Contains(reference));
        foreach (var project in AllowedProjectReferences.Keys.Where(path => path.StartsWith("tests/Old8Lang.Tests.", StringComparison.Ordinal)))
        {
            Assert.True(
                AllowedProjectReferences[project].OrderBy(x => x, StringComparer.Ordinal)
                    .SequenceEqual(GetProjectReferences(root, project)),
                $"越界依赖 {project}");
        }
    }

    private static IReadOnlyList<string> GetProjectReferences(string root, string projectRelativePath)
    {
        var projectPath = Path.Combine(root, projectRelativePath);
        var document = XDocument.Load(projectPath);
        return [.. document
            .Descendants("ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(include => !string.IsNullOrWhiteSpace(include))
            // MSBuild 项目文件统一使用 Windows 风格的相对路径；在 Unix 上先规范化分隔符。
            .Select(include => include!.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar))
            .Select(include => Path.GetRelativePath(root, Path.GetFullPath(Path.Combine(Path.GetDirectoryName(projectPath)!, include)))
                .Replace('\\', '/'))
            .OrderBy(path => path, StringComparer.Ordinal)];
    }

    private static string RequireRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Old8Lang.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("找不到 Old8Lang.slnx。");
    }
}
