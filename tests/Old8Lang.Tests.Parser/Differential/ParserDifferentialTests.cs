using System.Text;

namespace Old8Lang.Tests.Parser.Differential;

/// <summary>
/// 原版与候选版的逐文件差分保护。金标准由基线版本生成，任何 Token、AST、位置或诊断
/// 的变化都必须在这里先失败；只有显式设置 O8_PARSER_GOLDEN_REGEN=1 才会重写金标准。
/// </summary>
public class ParserDifferentialTests
{
    private const string RegenEnvironmentVariable = "O8_PARSER_GOLDEN_REGEN";

    private static readonly Lazy<List<ParserCorpusFile>> Corpus = new(ParserCorpusCatalog.LoadSyntaxCorpus);

    [Fact]
    public void Corpus_MatchesFixedBaselineCountsAndHashes()
    {
        var files = Corpus.Value;
        var (total, successes, successTokens, failures) = ParserCorpusCatalog.Summarize(files);

        Assert.Equal(ParserCorpusCatalog.ExpectedFileCount, total);
        Assert.Equal(ParserCorpusCatalog.ExpectedSuccessCount, successes);
        Assert.Equal(ParserCorpusCatalog.ExpectedSuccessTokenCount, successTokens);
        Assert.Equal(ParserCorpusCatalog.ExpectedFailureCount, failures);

        var manifest = ParserCorpusCatalog.LoadManifest();
        Assert.Equal(ParserCorpusCatalog.ManifestFormat, manifest.Format);
        Assert.Equal(ParserCorpusCatalog.BaselineCommit, manifest.Baseline);
        Assert.Equal(total, manifest.FileCount);
        Assert.Equal(successes, manifest.SuccessCount);
        Assert.Equal(successTokens, manifest.SuccessTokenCount);
        Assert.Equal(failures, manifest.FailureCount);
        Assert.Equal(files.Count, manifest.Files.Count);

        for (var i = 0; i < files.Count; i++)
        {
            var actual = files[i];
            var expected = manifest.Files[i];
            Assert.Equal(expected.Name, actual.Name);
            Assert.Equal(expected.Sha256, actual.Sha256);
            Assert.Equal(expected.ExpectedFailure, actual.ExpectedFailure);
            Assert.Equal(expected.Tokens, actual.TokenCount);
        }
    }

    [Fact]
    public void Corpus_ExpectedOutcomeMatchesBaseline()
    {
        var failures = new List<string>();
        foreach (var file in Corpus.Value)
        {
            var record = ParserRecordDumper.BuildRecord(file.Name, file.Source);
            if (IsIntentionalLocalClassRejection(file.Name, record))
                continue;
            var isError = record.Contains("\nresult: error\n", StringComparison.Ordinal);
            if (file.ExpectedFailure && !isError)
            {
                failures.Add($"{file.Name}: 期望失败但解析成功");
            }
            else if (!file.ExpectedFailure && !record.Contains("\nresult: ok\n", StringComparison.Ordinal))
            {
                failures.Add($"{file.Name}: 期望成功但解析失败（{ExtractErrorLine(record)}）");
            }
        }

        Assert.Empty(failures);
    }

    [Fact]
    public void Records_MatchBaselineGoldens()
    {
        if (IsRegenerationRequested())
        {
            return;
        }

        var mismatches = new List<string>();
        foreach (var file in Corpus.Value)
        {
            var goldenPath = ParserCorpusCatalog.RecordPathFor(file.Name);
            if (!File.Exists(goldenPath))
            {
                mismatches.Add($"{file.Name}: 缺少金标准记录 {goldenPath}");
                continue;
            }

            var expected = File.ReadAllText(goldenPath, Encoding.UTF8);
            var actual = ParserRecordDumper.BuildRecord(file.Name, file.Source);
            if (IsIntentionalLocalClassRejection(file.Name, actual))
            {
                var boundary = expected.IndexOf("tokens-after:", StringComparison.Ordinal);
                if (boundary >= 0 && actual.StartsWith(expected[..boundary], StringComparison.Ordinal))
                    continue;
            }
            if (IsIntentionalLogicalPrecedenceChange(file.Name, expected, actual))
                continue;
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(actual)));
                mismatches.Add($"{file.Name} ({hash}):\n{ParserRecordDiff.Describe(expected, actual)}");
            }

            if (mismatches.Count >= 10)
            {
                mismatches.Add("……其余差异省略");
                break;
            }
        }

        if (mismatches.Count > 0)
            Assert.Fail(string.Join("\n", mismatches));
    }

    private static bool IsIntentionalLocalClassRejection(string name, string record) =>
        name == "test_nested_structures.old8" &&
        record.Contains("\nresult: error\nerror-type: Old8Lang.Error.SyntaxError\nerror-code: SYNTAX_ERROR\nerror-line: 124\n", StringComparison.Ordinal) &&
        record.Contains("类声明不能放在函数、方法或 lambda 内", StringComparison.Ordinal);

    // 历史记录保持不变；只接受这两份语料在 CMD-028 后的完整新记录，词法部分仍须与旧记录一致。
    private static bool IsIntentionalLogicalPrecedenceChange(string name, string expected, string actual)
    {
        var expectedHash = name switch
        {
            "test_complex_expressions.old8" => "8B66FF0C2C8114895C79B0DFE32F1CB51F977CB1798B043B203DA0E469CC71AA",
            "test_extreme_values.old8" => "8BA230E32265887D0DBA2752C75A1EBC0AD6EDEF7D59E7AB2B571AD8BF240965",
            _ => null
        };
        var boundary = expected.IndexOf("ast:\n", StringComparison.Ordinal);
        return expectedHash is not null && boundary >= 0 && actual.StartsWith(expected[..boundary], StringComparison.Ordinal) &&
               Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(actual))) == expectedHash;
    }

    [Fact]
    public void Records_AreDeterministicWithinProcess()
    {
        var files = Corpus.Value;
        var samples = new List<ParserCorpusFile>
        {
            files.First(f => !f.ExpectedFailure),
            files.First(f => f.ExpectedFailure),
            files.OrderByDescending(f => f.Source.Length).First()
        };

        foreach (var file in samples)
        {
            var first = ParserRecordDumper.BuildRecord(file.Name, file.Source);
            var second = ParserRecordDumper.BuildRecord(file.Name, file.Source);
            Assert.Equal(second, first);
        }
    }

    [Fact]
    public void Comparator_DetectsPositionPerturbation()
    {
        var sample = Corpus.Value.First(f => !f.ExpectedFailure && f.Source.Length > 64);
        var record = ParserRecordDumper.BuildRecord(sample.Name, sample.Source);
        var astStart = record.IndexOf("ast:\n", StringComparison.Ordinal);
        Assert.True(astStart >= 0);

        var positionIndex = FindPosition(record, astStart);
        Assert.True(positionIndex.ColumnStart >= 0);

        var (lineText, column, columnStart, columnLength) = positionIndex;
        var mutated = record[..columnStart] +
                      (column + 1).ToString() +
                      record[(columnStart + columnLength)..];
        Assert.NotEqual(record, mutated);

        var description = ParserRecordDiff.Describe(record, mutated);
        Assert.Contains("首个差异在第", description);
        Assert.Contains($"@{lineText}:{column}", description);
    }

    [Fact]
    public void Comparator_DetectsErrorCodePerturbation()
    {
        var sample = Corpus.Value.First(f => f.ExpectedFailure);
        var record = ParserRecordDumper.BuildRecord(sample.Name, sample.Source);
        var marker = "error-code: ";
        var index = record.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(index >= 0);

        var valueStart = index + marker.Length;
        var valueEnd = record.IndexOf('\n', valueStart);
        var mutated = record[..valueStart] + "PERTURBED" + record[valueEnd..];
        Assert.NotEqual(record, mutated);

        var description = ParserRecordDiff.Describe(record, mutated);
        Assert.Contains("首个差异在第", description);
        Assert.Contains("PERTURBED", description);
    }

    [Fact]
    public void SuccessfulParses_DoNotMutateTokens()
    {
        foreach (var file in Corpus.Value)
        {
            var record = ParserRecordDumper.BuildRecord(file.Name, file.Source);
            if (!record.Contains("\nresult: ok\n", StringComparison.Ordinal))
            {
                continue;
            }

            Assert.Equal(
                ExtractTokenSection(record, "token: "),
                ExtractTokenSection(record, "token-after: "));
        }
    }

    [Fact]
    public void RegenerateBaselineGoldens_WhenExplicitlyRequested()
    {
        if (!IsRegenerationRequested())
        {
            Assert.False(IsRegenerationRequested());
            return;
        }

        var files = Corpus.Value;
        Directory.CreateDirectory(ParserCorpusCatalog.RecordsDirectory);

        var expectedNames = files
            .Select(f => f.Name + ".txt")
            .ToHashSet(StringComparer.Ordinal);
        foreach (var stale in Directory.EnumerateFiles(ParserCorpusCatalog.RecordsDirectory, "*.txt"))
        {
            if (!expectedNames.Contains(Path.GetFileName(stale)))
            {
                File.Delete(stale);
            }
        }

        var utf8 = new UTF8Encoding(false);
        foreach (var file in files)
        {
            var record = ParserRecordDumper.BuildRecord(file.Name, file.Source);
            File.WriteAllText(ParserCorpusCatalog.RecordPathFor(file.Name), record, utf8);
        }

        File.WriteAllText(
            ParserCorpusCatalog.ManifestPath,
            ParserCorpusCatalog.BuildManifestJson(files),
            utf8);
        Assert.True(IsRegenerationRequested());
        Assert.NotEmpty(files);
    }

    private static string ExtractTokenSection(string record, string prefix)
    {
        var sb = new StringBuilder();
        foreach (var line in record.Split('\n'))
        {
            if (line.StartsWith(prefix, StringComparison.Ordinal))
            {
                sb.Append(line[prefix.Length..]).Append('\n');
            }
        }

        return sb.ToString();
    }

    private static bool IsRegenerationRequested() =>
        string.Equals(Environment.GetEnvironmentVariable(RegenEnvironmentVariable), "1", StringComparison.Ordinal);

    private static (string LineText, int Column, int ColumnStart, int ColumnLength) FindPosition(
        string record,
        int start)
    {
        for (var i = start; i + 2 < record.Length; i++)
        {
            if (record[i] != '@' || !char.IsDigit(record[i + 1]))
            {
                continue;
            }

            var lineEnd = i + 1;
            while (lineEnd < record.Length && char.IsDigit(record[lineEnd]))
            {
                lineEnd++;
            }

            if (lineEnd + 1 >= record.Length || record[lineEnd] != ':' || !char.IsDigit(record[lineEnd + 1]))
            {
                continue;
            }

            var columnEnd = lineEnd + 1;
            while (columnEnd < record.Length && char.IsDigit(record[columnEnd]))
            {
                columnEnd++;
            }

            var columnText = record[(lineEnd + 1)..columnEnd];
            if (!int.TryParse(columnText, out var column))
            {
                continue;
            }

            return (record[(i + 1)..lineEnd], column, lineEnd + 1, columnEnd - (lineEnd + 1));
        }

        return ("", -1, -1, -1);
    }

    private static string ExtractErrorLine(string record)
    {
        foreach (var line in record.Split('\n'))
        {
            if (line.StartsWith("error-message: ", StringComparison.Ordinal))
            {
                return line;
            }
        }

        return "无诊断信息";
    }
}
