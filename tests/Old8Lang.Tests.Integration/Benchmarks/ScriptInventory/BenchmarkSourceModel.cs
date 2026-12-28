using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;

/// <summary>基准源码的语义模型：直接编译仓库现有 .cs，不复制也不维护第二份脚本清单。</summary>
internal sealed class BenchmarkSourceModel
{
    private const string AssemblyName = "Old8Lang.Benchmarks";

    /// <summary>与项目 ImplicitUsings 及 csproj 的 Using 项一致。</summary>
    private const string ImplicitUsings = $$"""
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        global using Old8Lang.Benchmarks;
        {{"namespace Old8Lang.Benchmarks { }"}}
        """;

    private static readonly Lazy<MetadataReference[]> References = new(LoadReferences);

    private readonly CSharpCompilation _compilation;
    private readonly Dictionary<SyntaxTree, SemanticModel> _models = [];
    private readonly ILookup<string, IdentifierNameSyntax> _identifiers;

    private BenchmarkSourceModel(CSharpCompilation compilation, IReadOnlyList<SyntaxTree> trees)
    {
        _compilation = compilation;
        Trees = trees;
        _identifiers = Nodes<IdentifierNameSyntax>().ToLookup(static item => item.Identifier.ValueText, StringComparer.Ordinal);
    }

    /// <summary>参与扫描的源码树（不含补入的全局 using）。</summary>
    public IReadOnlyList<SyntaxTree> Trees { get; }

    public static BenchmarkSourceModel LoadRepository(string repositoryRoot)
    {
        var directory = Path.Combine(repositoryRoot, "Old8Lang.Benchmarks");
        var sources = Directory.EnumerateFiles(directory, "*.cs", SearchOption.AllDirectories)
            .Select(path => (Relative: Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/'), Full: path))
            .Where(static item => !item.Relative.Split('/').Any(static part => part is "bin" or "obj"))
            .OrderBy(static item => item.Relative, StringComparer.Ordinal)
            .Select(static item => (item.Relative, File.ReadAllText(item.Full)));
        return Create(sources);
    }

    public static BenchmarkSourceModel Create(IEnumerable<(string Path, string Text)> sources)
    {
        var options = new CSharpParseOptions(LanguageVersion.CSharp14)
            .WithPreprocessorSymbols("NET", "NET10_0", "NET10_0_OR_GREATER", "TRACE", "RELEASE");
        // 基准清单的 ID 与哈希必须跨平台一致：解析前统一行尾，避免 Windows CRLF 改变 SpanStart 与文本哈希。
        SyntaxTree[] trees = [.. sources.Select(item =>
            CSharpSyntaxTree.ParseText(item.Text.Replace("\r\n", "\n").Replace('\r', '\n'), options, item.Path))];
        var hasEntryPoint = trees.Any(static tree => tree.GetRoot().ChildNodes().OfType<GlobalStatementSyntax>().Any());
        var kind = hasEntryPoint ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary;
        var compilation = CSharpCompilation.Create(
            AssemblyName,
            [.. trees, CSharpSyntaxTree.ParseText(ImplicitUsings, options, "ImplicitUsings.g.cs")],
            References.Value,
            new CSharpCompilationOptions(kind, nullableContextOptions: NullableContextOptions.Enable));
        return new BenchmarkSourceModel(compilation, trees);
    }

    /// <summary>编译错误会让符号解析静默缺失，因此必须先确认为空。</summary>
    public IReadOnlyList<string> CompilationErrors =>
        [.. _compilation.GetDiagnostics()
            .Where(static item => item.Severity == DiagnosticSeverity.Error)
            .Select(static item => item.ToString())];

    public ISymbol? SymbolOf(SyntaxNode node)
    {
        var info = ModelOf(node).GetSymbolInfo(node);
        return info.Symbol ?? (info.CandidateSymbols.Length == 1 ? info.CandidateSymbols[0] : null);
    }

    public ISymbol? DeclaredSymbolOf(SyntaxNode node) => ModelOf(node).GetDeclaredSymbol(node);

    public ITypeSymbol? TypeOf(ExpressionSyntax node) => ModelOf(node).GetTypeInfo(node).Type;

    public Optional<object?> ConstantOf(ExpressionSyntax node) => ModelOf(node).GetConstantValue(node);

    public IEnumerable<T> Nodes<T>() where T : SyntaxNode =>
        Trees.SelectMany(static tree => tree.GetRoot().DescendantNodes().OfType<T>());

    /// <summary>源码中对该符号的全部标识符引用。</summary>
    public IEnumerable<IdentifierNameSyntax> ReferencesTo(ISymbol symbol) =>
        _identifiers[symbol.Name].Where(item =>
            SymbolEqualityComparer.Default.Equals(SymbolOf(item)?.OriginalDefinition, symbol.OriginalDefinition));

    public bool IsSource(ISymbol symbol) =>
        SymbolEqualityComparer.Default.Equals(symbol.ContainingAssembly, _compilation.Assembly);

    /// <summary>Reflect only an image emitted from these exact source trees, never a previous build's generators.</summary>
    public System.Reflection.Assembly EmitSourceAssembly()
    {
        using var image = new MemoryStream();
        var result = _compilation.Emit(image);
        if (!result.Success)
        {
            throw new InvalidOperationException("Source image emission failed: " +
                string.Join(Environment.NewLine, result.Diagnostics.Where(static item => item.Severity == DiagnosticSeverity.Error)));
        }

        return System.Reflection.Assembly.Load(image.ToArray());
    }

    /// <summary>把调用实参对应到形参；未显式传入的形参不出现在结果中。</summary>
    public Dictionary<IParameterSymbol, ExpressionSyntax> MapArguments(
        BaseArgumentListSyntax? arguments, IMethodSymbol method)
    {
        var result = new Dictionary<IParameterSymbol, ExpressionSyntax>(SymbolEqualityComparer.Default);
        if (arguments is null)
        {
            return result;
        }

        for (var index = 0; index < arguments.Arguments.Count; index++)
        {
            var argument = arguments.Arguments[index];
            var parameter = argument.NameColon is { } name
                ? method.Parameters.FirstOrDefault(item => item.Name == name.Name.Identifier.ValueText)
                : index < method.Parameters.Length ? method.Parameters[index] : null;
            if (parameter is not null)
            {
                result.TryAdd(parameter, argument.Expression);
            }
        }

        return result;
    }

    public static string Location(SyntaxNode node) =>
        $"{node.SyntaxTree.FilePath}:{node.GetLocation().GetLineSpan().StartLinePosition.Line + 1}";

    public static string Position(SyntaxNode node)
    {
        var position = node.GetLocation().GetLineSpan().StartLinePosition;
        return $"{node.SyntaxTree.FilePath}:{position.Line + 1}:{position.Character + 1}@{node.SpanStart}";
    }

    /// <summary>“类型.成员”形式的归属，用于稳定的来源 ID 与登记键。</summary>
    public static string MemberName(SyntaxNode node)
    {
        var type = node.AncestorsAndSelf().OfType<BaseTypeDeclarationSyntax>().FirstOrDefault()?.Identifier.ValueText ?? "?";
        var member = node.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstOrDefault(static item => item is not BaseTypeDeclarationSyntax);
        var name = member switch
        {
            MethodDeclarationSyntax method => method.Identifier.ValueText,
            PropertyDeclarationSyntax property => property.Identifier.ValueText,
            FieldDeclarationSyntax field => field.Declaration.Variables[0].Identifier.ValueText,
            ConstructorDeclarationSyntax => ".ctor",
            _ => "?"
        };
        return $"{type}.{name}";
    }

    public static string KeyOf(IMethodSymbol method) => $"{method.ContainingType.Name}.{method.Name}";

    private SemanticModel ModelOf(SyntaxNode node)
    {
        if (!_models.TryGetValue(node.SyntaxTree, out var model))
        {
            model = _compilation.GetSemanticModel(node.SyntaxTree);
            _models.Add(node.SyntaxTree, model);
        }

        return model;
    }

    private static MetadataReference[] LoadReferences()
    {
        var trusted = (string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")
                      ?? throw new InvalidOperationException("缺少 TRUSTED_PLATFORM_ASSEMBLIES，无法编译基准源码。");
        return
        [
            .. trusted.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Where(static path => !string.Equals(
                    Path.GetFileNameWithoutExtension(path), AssemblyName, StringComparison.OrdinalIgnoreCase))
                .Select(static path => MetadataReference.CreateFromFile(path))
        ];
    }
}
