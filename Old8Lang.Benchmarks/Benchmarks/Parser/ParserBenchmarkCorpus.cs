using System.Security.Cryptography;
using System.Text.Json;
using Old8Lang.LangParser;
using LangParserClass = Old8Lang.LangParser.LangParser;

namespace Old8Lang.Benchmarks.Benchmarks.Parser;

/// <summary>
/// Parser 基准的固定输入：108 份成功语料与 27 份分类输入。
/// 读取时逐文件核对清单哈希，任何语料漂移都会在测量前直接失败。
/// </summary>
internal static class ParserBenchmarkCorpus
{
    private const string DifferentialManifestFormat = "parser-differential-manifest v1";
    private const string InputsManifestFormat = "parser-benchmark-inputs v1";

    private static readonly string RepositoryRoot = FindRepositoryRoot();

    private static readonly Lazy<CorpusFile[]> SuccessFiles = new(LoadSuccessCorpusCore);

    private static readonly Lazy<Dictionary<string, BenchmarkInput>> Inputs = new(LoadInputsCore);

    public static IReadOnlyList<CorpusFile> SuccessCorpus => SuccessFiles.Value;

    public static IEnumerable<string> HotspotNames =>
        Inputs.Value.Values
            .Where(i => i.Category != "large-valid")
            .Select(i => i.Name);

    public static IEnumerable<string> LargeValidNames =>
        Inputs.Value.Values
            .Where(i => i.Category == "large-valid")
            .Select(i => i.Name);

    public static string ReadInput(string name)
    {
        if (!Inputs.Value.TryGetValue(name, out var input))
        {
            throw new InvalidOperationException($"基准输入清单中不存在 {name}。");
        }

        return File.ReadAllText(Path.Combine(InputsDirectory, name));
    }

    public static int ParseFullPipeline(string source)
    {
        var (tokens, headers, _) = LangTokenizer.TokenizeWithDirectivesAndDocs(source);
        var parser = new LangParserClass(tokens, headers, source, fileName: null);
        return parser.ParseProgram().Count;
    }

    private static string InputsDirectory =>
        Path.Combine(RepositoryRoot, "tests", "TestFiles", "Performance", "Parser");

    private static string DifferentialManifestPath =>
        Path.Combine(RepositoryRoot, "tests", "TestFiles", "Parser", "Differential", "manifest.json");

    private static string SyntaxDirectory =>
        Path.Combine(RepositoryRoot, "tests", "TestFiles", "Parser", "Syntax");

    private static CorpusFile[] LoadSuccessCorpusCore()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(DifferentialManifestPath));
        var root = document.RootElement;
        RequireFormat(root, "format", DifferentialManifestFormat, DifferentialManifestPath);

        var files = new List<CorpusFile>();
        var successTokens = 0;
        foreach (var entry in root.GetProperty("files").EnumerateArray())
        {
            if (entry.GetProperty("expectedFailure").GetBoolean())
            {
                continue;
            }

            var name = entry.GetProperty("name").GetString()!;
            var path = Path.Combine(SyntaxDirectory, name);
            var bytes = File.ReadAllBytes(path);
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var expectedSha = entry.GetProperty("sha256").GetString()!;
            if (!string.Equals(sha, expectedSha, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"语料 {name} 的哈希与差分清单不一致：{sha} != {expectedSha}。");
            }

            var source = File.ReadAllText(path);
            var (tokens, headers, _) = LangTokenizer.TokenizeWithDirectivesAndDocs(source);
            var expectedTokens = entry.GetProperty("tokens").GetInt32();
            if (tokens.Count != expectedTokens)
            {
                throw new InvalidOperationException(
                    $"语料 {name} 的 Token 数不一致：{tokens.Count} != {expectedTokens}。");
            }

            successTokens += tokens.Count;
            files.Add(new CorpusFile(name, source, tokens, headers));
        }

        var expectedSuccess = root.GetProperty("successCount").GetInt32();
        var expectedSuccessTokens = root.GetProperty("successTokenCount").GetInt32();
        if (files.Count != expectedSuccess || successTokens != expectedSuccessTokens)
        {
            throw new InvalidOperationException(
                $"成功语料统计不一致：{files.Count}/{successTokens} != {expectedSuccess}/{expectedSuccessTokens}。");
        }

        return files.ToArray();
    }

    private static Dictionary<string, BenchmarkInput> LoadInputsCore()
    {
        var manifestPath = Path.Combine(InputsDirectory, "manifest.json");
        using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var root = document.RootElement;
        RequireFormat(root, "format", InputsManifestFormat, manifestPath);

        var result = new Dictionary<string, BenchmarkInput>(StringComparer.Ordinal);
        foreach (var entry in root.GetProperty("files").EnumerateArray())
        {
            var input = new BenchmarkInput(
                entry.GetProperty("name").GetString()!,
                entry.GetProperty("category").GetString()!,
                entry.GetProperty("size").GetInt32(),
                entry.GetProperty("lines").GetInt32(),
                entry.GetProperty("sha256").GetString()!);

            var path = Path.Combine(InputsDirectory, input.Name);
            var bytes = File.ReadAllBytes(path);
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            if (!string.Equals(sha, input.Sha256, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"基准输入 {input.Name} 的哈希与清单不一致。");
            }

            var lineCount = bytes.Count(b => b == (byte)'\n');
            if (lineCount != input.Lines)
            {
                throw new InvalidOperationException(
                    $"基准输入 {input.Name} 的行数不一致：{lineCount} != {input.Lines}。");
            }

            result.Add(input.Name, input);
        }

        return result;
    }

    private static void RequireFormat(JsonElement root, string property, string expected, string path)
    {
        var actual = root.GetProperty(property).GetString();
        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"{path} 的 {property} 应为 {expected}，实际为 {actual}。");
        }
    }

    private static string FindRepositoryRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        {
            var directory = new DirectoryInfo(start);
            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "Old8Lang.slnx")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }
        }

        throw new InvalidOperationException("找不到 Old8Lang.slnx，无法定位 Parser 基准输入。");
    }

    public sealed record CorpusFile(
        string Name,
        string Source,
        List<LangToken> Tokens,
        List<LangToken> Headers);

    private sealed record BenchmarkInput(
        string Name,
        string Category,
        int Size,
        int Lines,
        string Sha256);
}
