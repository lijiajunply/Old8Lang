using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Old8Lang.Tests.Integration.Benchmarks.ScriptInventory;

/// <summary>Exact read-site, manifest and responsible-contract associations. No type-wide corpus exemption.</summary>
internal static class ExternalCorpusContracts
{
    private static readonly IReadOnlyDictionary<string, string> SourceContracts = new Dictionary<string, string>
    {
        ["Old8Lang.Benchmarks/Benchmarks/Parser/ParserBenchmarkCorpus.cs"] = "e0770fac063e6f723a28f3d34418aa25a761ec4d384b61d883b9d8702de4c635",
        ["Old8Lang.Benchmarks/Benchmarks/VM/Base/VMBenchmarkBase.cs"] = "e6f065c5484afb8cefba500c606c8b9ba4da75fb16916197a190cc3c7a48d5a3",
        ["Old8Lang.Benchmarks/Tools/VmHotspotDiagnosticRunner.cs"] = "443f89eae7eeb7f5f8a7dd16b5a1d4f5361a50c0ca9ab91f192d633ebb6833f3",
        ["tests/Old8Lang.Tests.Parser/Differential/ParserDifferentialTests.cs"] = "86c41a186aa43ad50015115e80e36f808e44af10c11da8219ee4b66a13fdbf31",
        ["tests/Old8Lang.Tests.Parser/Differential/ParserBenchmarkInputTests.cs"] = "e07b18789552a4a4e5c43857e09a086be30cdb0055a1a93f883ba333a3ff27e2",
        ["tests/Old8Lang.Tests.Parser/Infrastructure/ParserCorpusCatalog.cs"] = "6abef79337f47883d6e97c89c109e855cf70c94a185aa668d5c360ae272ce161",
    };

    public static IReadOnlyList<string> Validate(string root)
    {
        var problems = new List<string>();
        foreach (var (file, hash) in SourceContracts)
        {
            var full = Path.Combine(root, file);
            if (!File.Exists(full) || BenchmarkScriptParser.Hash(File.ReadAllText(full).Replace("\r\n", "\n", StringComparison.Ordinal).TrimStart('\uFEFF')) != hash)
                problems.Add($"Responsible source contract drift: {file}.");
        }
        ValidateManifest(root, "tests/TestFiles/Parser/Differential/manifest.json", "tests/TestFiles/Parser/Syntax",
            "parser-differential-manifest v1", 140, problems, 60, 80);
        ValidateManifest(root, "tests/TestFiles/Performance/Parser/manifest.json", "tests/TestFiles/Performance/Parser",
            "parser-benchmark-inputs v1", 27, problems);
        return problems;
    }

    public static string? Association(BenchmarkSourceModel model, ExpressionSyntax path)
    {
        if (!MatchesSource(path, "Old8Lang.Benchmarks/Benchmarks/Parser/ParserBenchmarkCorpus.cs")) return null;
        var owner = path.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault();
        if (owner is null || model.DeclaredSymbolOf(owner) is not IMethodSymbol method ||
            method.ContainingType.ToDisplayString() != "Old8Lang.Benchmarks.Benchmarks.Parser.ParserBenchmarkCorpus") return null;
        if (method.Name == "ReadInput" && path.ToString() == "Path.Combine(InputsDirectory, name)")
            return "ParserBenchmarkCorpus.ReadInput";
        if (method.Name == "LoadSuccessCorpusCore" && model.SymbolOf(path) is ILocalSymbol local &&
            ScriptOriginResolver.Declaration<VariableDeclaratorSyntax>(local)?.Initializer?.Value.ToString() == "Path.Combine(SyntaxDirectory, name)")
            return "ParserBenchmarkCorpus.LoadSuccessCorpusCore";
        return null;
    }

    public static bool MatchesSource(SyntaxNode node, string file) =>
        node.SyntaxTree.FilePath == file && SourceContracts.TryGetValue(file, out var hash) &&
        BenchmarkScriptParser.Hash(node.SyntaxTree.GetText().ToString().Replace("\r\n", "\n", StringComparison.Ordinal).TrimStart('\uFEFF')) == hash;

    private static void ValidateManifest(string root, string manifest, string directory, string format, int count,
        List<string> problems, int? successes = null, int? failures = null)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, manifest)));
        var json = document.RootElement;
        var entries = json.GetProperty("files").EnumerateArray().ToArray();
        if (json.GetProperty("format").GetString() != format || entries.Length != count)
            problems.Add($"Manifest shape mismatch: {manifest}.");
        if (successes is { } ok && failures is { } bad &&
            (entries.Count(static item => !item.GetProperty("expectedFailure").GetBoolean()) != ok ||
             entries.Count(static item => item.GetProperty("expectedFailure").GetBoolean()) != bad ||
             json.GetProperty("successCount").GetInt32() != ok || json.GetProperty("failureCount").GetInt32() != bad ||
             json.GetProperty("fileCount").GetInt32() != count))
            problems.Add($"Corpus outcome counts mismatch: {manifest}.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var name = entry.GetProperty("name").GetString();
            if (string.IsNullOrWhiteSpace(name) || Path.GetFileName(name) != name || name.Contains('\\') ||
                !name.EndsWith(".old8", StringComparison.Ordinal) || !names.Add(name))
            {
                problems.Add($"Unknown/ambiguous manifest entry: {manifest}.");
                continue;
            }
            var full = Path.Combine(root, directory, name);
            if (!File.Exists(full)) { problems.Add($"Missing corpus file: {directory}/{name}."); continue; }
            var bytes = File.ReadAllBytes(full);
            if (Convert.ToHexStringLower(SHA256.HashData(bytes)) != entry.GetProperty("sha256").GetString() ||
                string.IsNullOrWhiteSpace(Encoding.UTF8.GetString(bytes)))
                problems.Add($"Empty or changed corpus file: {directory}/{name}.");
            if (entry.TryGetProperty("lines", out var lines) && bytes.Count(static value => value == (byte)'\n') != lines.GetInt32())
                problems.Add($"Corpus line count mismatch: {directory}/{name}.");
        }
        var actual = Directory.EnumerateFiles(Path.Combine(root, directory), "*.old8").Select(Path.GetFileName).OfType<string>();
        if (!names.SetEquals(actual)) problems.Add($"Manifest/file set mismatch: {directory}.");
    }
}
