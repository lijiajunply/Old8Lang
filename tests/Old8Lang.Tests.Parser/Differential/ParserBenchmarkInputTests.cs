using System.Security.Cryptography;
using System.Text.Json;
using Old8Lang.Tests.Parser.Infrastructure;

namespace Old8Lang.Tests.Parser.Differential;

/// <summary>
/// 固定 Parser 基准输入：哈希、行数与全流程可解析性。
/// 分类输入覆盖调用、声明、赋值、深层表达式、注释密集与长链，按规模递增。
/// </summary>
[Collection("Sequential")]
public class ParserBenchmarkInputTests
{
    private const string InputsFormat = "parser-benchmark-inputs v1";

    [Fact]
    public void BenchmarkInputs_MatchManifestAndParse()
    {
        var directory = Path.Combine(ParserCorpusCatalog.TestFilesRoot, "Performance", "Parser");
        var manifestPath = Path.Combine(directory, "manifest.json");
        using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var root = document.RootElement;
        Assert.Equal(InputsFormat, root.GetProperty("format").GetString());

        var entries = root.GetProperty("files").EnumerateArray().ToList();
        Assert.Equal(27, entries.Count);

        var names = new List<string>(entries.Count);
        foreach (var entry in entries)
        {
            var name = entry.GetProperty("name").GetString()!;
            names.Add(name);

            var path = Path.Combine(directory, name);
            Assert.True(File.Exists(path), $"缺少基准输入 {name}。");
            var bytes = File.ReadAllBytes(path);
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            Assert.True(string.Equals(sha, entry.GetProperty("sha256").GetString(), StringComparison.Ordinal),
                $"{name} 的哈希与清单不一致。");
            Assert.Equal(entry.GetProperty("lines").GetInt32(), bytes.Count(b => b == (byte)'\n'));

            var source = File.ReadAllText(path);
            var record = ParserRecordDumper.BuildRecord(name, source);
            var success = record.Contains("\nresult: ok\n", StringComparison.Ordinal);
            Assert.True(success, $"{name} 全流程解析失败。\n{FirstError(record)}");
        }

        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
        foreach (var expectedPrefix in new[]
                 {
                     "calls-number-", "calls-expr-", "assignments-", "declarations-",
                     "deep-expression-", "chain-", "comments-dense-", "doc-comments-", "large-valid-"
                 })
        {
            Assert.Contains(names, n => n.StartsWith(expectedPrefix, StringComparison.Ordinal));
        }
    }

    private static string FirstError(string record)
    {
        var lines = record.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("error-message: ", StringComparison.Ordinal))
            {
                return lines[i];
            }
        }

        return "无错误信息";
    }
}
