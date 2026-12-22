using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Old8Lang.LangParser;

namespace Old8Lang.Tests.Parser.Infrastructure;

/// <summary>
/// 固定 Parser 差分语料：枚举、哈希与基线计数。
/// 语料与金标准都直接从仓库工作树读取，避免输出目录副本与工作树短暂不一致。
/// </summary>
internal static class ParserCorpusCatalog
{
    public const string ManifestFormat = "parser-differential-manifest v1";
    public const string BaselineCommit = "670bab13";
    public const string SyntaxRelativeDirectory = "Parser/Syntax";
    public const string DifferentialRelativeDirectory = "Parser/Differential";
    public const string RecordsRelativeDirectory = "Parser/Differential/records";

    public const int ExpectedFileCount = 140;
    public const int ExpectedSuccessCount = 111;
    public const int ExpectedSuccessTokenCount = 20197;
    public const int ExpectedFailureCount = 29;

    public static string TestFilesRoot => Path.Combine(ResourceLocator.RepositoryRoot, "tests", "TestFiles");

    public static string SyntaxDirectory => Path.Combine(TestFilesRoot, "Parser", "Syntax");

    public static string DifferentialDirectory => Path.Combine(TestFilesRoot, "Parser", "Differential");

    public static string RecordsDirectory => Path.Combine(DifferentialDirectory, "records");

    public static string ManifestPath => Path.Combine(DifferentialDirectory, "manifest.json");

    /// <summary>与历史 runner 一致：去掉尾部空白后最后一行是 error 视为期望失败。</summary>
    public static bool IsExpectedFailure(string source) =>
        source.TrimEnd().EndsWith("error", StringComparison.OrdinalIgnoreCase);

    public static string ReadSource(string fullPath) => File.ReadAllText(fullPath, Encoding.UTF8);

    public static IReadOnlyList<string> ListSyntaxFiles()
    {
        var names = Directory
            .EnumerateFiles(SyntaxDirectory, "*.old8", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .OfType<string>()
            .ToList();
        names.Sort(StringComparer.Ordinal);
        return names;
    }

    public static List<ParserCorpusFile> LoadSyntaxCorpus()
    {
        var files = new List<ParserCorpusFile>(ExpectedFileCount);
        foreach (var name in ListSyntaxFiles())
        {
            var fullPath = Path.Combine(SyntaxDirectory, name);
            var bytes = File.ReadAllBytes(fullPath);
            var source = ReadSource(fullPath);
            files.Add(new ParserCorpusFile(
                name,
                source,
                IsExpectedFailure(source),
                Convert.ToHexStringLower(SHA256.HashData(bytes)),
                TryCountTokens(source)));
        }

        return files;
    }

    public static int CountTokensOrThrow(string source) =>
        LangTokenizer.TokenizeWithDirectivesAndDocs(source).tokens.Count;

    private static int TryCountTokens(string source)
    {
        try
        {
            return CountTokensOrThrow(source);
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return -1;
        }
    }

    public static (int Total, int Successes, int SuccessTokens, int Failures) Summarize(IEnumerable<ParserCorpusFile> files)
    {
        var total = 0;
        var successes = 0;
        var successTokens = 0;
        var failures = 0;
        foreach (var file in files)
        {
            total++;
            if (file.ExpectedFailure)
            {
                failures++;
            }
            else
            {
                successes++;
                if (file.TokenCount > 0)
                {
                    successTokens += file.TokenCount;
                }
            }
        }

        return (total, successes, successTokens, failures);
    }

    public static string RecordPathFor(string fileName) =>
        Path.Combine(RecordsDirectory, fileName + ".txt");

    public static string BuildManifestJson(IReadOnlyList<ParserCorpusFile> files)
    {
        var (total, successes, successTokens, failures) = Summarize(files);
        var payload = new
        {
            format = ManifestFormat,
            @baseline = BaselineCommit,
            corpus = SyntaxRelativeDirectory,
            fileCount = total,
            successCount = successes,
            successTokenCount = successTokens,
            failureCount = failures,
            files = files.Select(f => new
            {
                name = f.Name,
                sha256 = f.Sha256,
                expectedFailure = f.ExpectedFailure,
                tokens = f.TokenCount
            }).ToArray()
        };
        return JsonSerializer.Serialize(payload, new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        }) + "\n";
    }

    public static ParserDifferentialManifest LoadManifest()
    {
        if (!File.Exists(ManifestPath))
        {
            throw new FileNotFoundException(
                $"缺少 Parser 差分清单 {ManifestPath}；请以 O8_PARSER_GOLDEN_REGEN=1 运行差分再生成。");
        }

        var manifest = JsonSerializer.Deserialize<ParserDifferentialManifest>(
            File.ReadAllText(ManifestPath, Encoding.UTF8),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        if (manifest is null)
        {
            throw new InvalidOperationException($"无法解析 Parser 差分清单 {ManifestPath}。");
        }

        return manifest;
    }
}

internal sealed record ParserCorpusFile(
    string Name,
    string Source,
    bool ExpectedFailure,
    string Sha256,
    int TokenCount);

internal sealed class ParserDifferentialManifest
{
    public string Format { get; set; } = "";
    public string Baseline { get; set; } = "";
    public string Corpus { get; set; } = "";
    public int FileCount { get; set; }
    public int SuccessCount { get; set; }
    public int SuccessTokenCount { get; set; }
    public int FailureCount { get; set; }
    public List<ParserDifferentialFileEntry> Files { get; set; } = [];
}

internal sealed class ParserDifferentialFileEntry
{
    public string Name { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public bool ExpectedFailure { get; set; }
    public int Tokens { get; set; }
}
