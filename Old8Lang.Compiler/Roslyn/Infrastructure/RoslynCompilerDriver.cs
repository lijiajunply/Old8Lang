using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Old8Lang.Error;

namespace Old8Lang.Compiler.Roslyn.Infrastructure;

/// <summary>Roslyn 编译结果。</summary>
public sealed record RoslynCompilationResult(
    byte[] PeBytes,
    byte[]? PdbBytes,
    string Source,
    ImmutableArray<Diagnostic> Diagnostics)
{
    public bool Success => Diagnostics.All(static d => d.Severity != DiagnosticSeverity.Error);
}

/// <summary>Roslyn 内存编译驱动：解析 C# 源码、绑定引用池并输出 PE/PDB 字节。</summary>
public static class RoslynCompilerDriver
{
    private static readonly CSharpParseOptions ParseOptions =
        new(LanguageVersion.CSharp14, DocumentationMode.None, SourceCodeKind.Regular);

    public static RoslynCompilationResult Compile(
        string source,
        string assemblyName,
        OutputKind outputKind = OutputKind.DynamicallyLinkedLibrary,
        OptimizationLevel optimizationLevel = OptimizationLevel.Release,
        IEnumerable<string>? extraReferences = null,
        string? sourcePath = null,
        bool emitPdb = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyName);

        var syntaxTree = CSharpSyntaxTree.ParseText(
            source,
            ParseOptions,
            path: sourcePath ?? "Old8Lang.Generated.cs",
            encoding: Encoding.UTF8);

        var compilationOptions = new CSharpCompilationOptions(
                outputKind: outputKind,
                optimizationLevel: optimizationLevel,
                allowUnsafe: false,
                nullableContextOptions: NullableContextOptions.Enable,
                deterministic: true,
                concurrentBuild: true)
            .WithGeneralDiagnosticOption(ReportDiagnostic.Default);

        var compilation = CSharpCompilation.Create(
            assemblyName,
            [syntaxTree],
            RoslynReferenceCache.GetReferences(extraReferences),
            compilationOptions);

        using var peStream = new MemoryStream();
        using var pdbStream = emitPdb ? new MemoryStream() : null;
        var emitOptions = new EmitOptions(
            debugInformationFormat: DebugInformationFormat.PortablePdb,
            pdbFilePath: emitPdb ? assemblyName + ".pdb" : null);
        var emitResult = compilation.Emit(peStream, pdbStream, options: emitOptions);

        var diagnostics = emitResult.Diagnostics;
        if (!emitResult.Success)
        {
            var errors = diagnostics
                .Where(static d => d.Severity == DiagnosticSeverity.Error)
                .ToArray();
            var first = errors.FirstOrDefault();
            var mapped = first?.Location.GetMappedLineSpan() ?? default;
            var line = mapped.IsValid && mapped.StartLinePosition.Line >= 0
                ? mapped.StartLinePosition.Line + 1
                : 1;
            var column = mapped.IsValid ? mapped.StartLinePosition.Character : 0;
            var file = mapped.IsValid && !string.IsNullOrEmpty(mapped.Path) ? mapped.Path : null;
            var message = string.Join("; ", errors.Select(static d => d.GetMessage()));
            throw new CompilerException($"ROSLYN_COMPILE_ERROR: {message}", new SourcePosition(line, column, file));
        }

        return new RoslynCompilationResult(
            peStream.ToArray(),
            pdbStream?.ToArray(),
            source,
            diagnostics);
    }

    public static string FormatDiagnostics(ImmutableArray<Diagnostic> diagnostics) =>
        string.Join(Environment.NewLine, diagnostics.Select(static d => d.ToString()));
}
