using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 把每个 CaseId × Mode 的判定结果追加到本轮 JSONL 证据文件。
/// 环境变量：O8_CONFORMANCE_RUN_ID（固定本轮 runId）、O8_CONFORMANCE_EVIDENCE_FILE（文件或目录）。
/// </summary>
public static class EvidenceRecorder
{
    private static readonly object WriteGate = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static readonly Lazy<string> RunIdLazy = new(() =>
    {
        var configured = System.Environment.GetEnvironmentVariable("O8_CONFORMANCE_RUN_ID");
        return string.IsNullOrWhiteSpace(configured)
            ? $"{DateTime.UtcNow:yyyyMMddTHHmmssZ}-{Guid.NewGuid().ToString("N")[..8]}"
            : configured.Trim();
    });

    private static readonly Lazy<string> CatalogVersionLazy = new(ComputeCatalogVersion);

    private static readonly Lazy<string> OutputPathLazy = new(ResolveOutputPath);

    public static string RunId => RunIdLazy.Value;

    public static string CatalogVersion => CatalogVersionLazy.Value;

    public static string OutputPath => OutputPathLazy.Value;

    public static void Record(ConformanceReport report, string? postconditionError = null)
    {
        var lines = new List<string>(report.ModeResults.Count);
        var timestamp = DateTimeOffset.UtcNow;

        foreach (var modeResult in report.ModeResults)
        {
            var record = new
            {
                runId = RunId,
                timestampUtc = timestamp,
                caseId = report.Case.CaseId,
                scenarioIds = report.Case.ResolveScenarioIds(),
                featureIds = report.Case.FeatureIds,
                apiIds = report.Case.ApiIds,
                mode = modeResult.Mode.ToString(),
                modeOutcome = (postconditionError is null
                    ? ResolveModeOutcome(report, modeResult)
                    : ConformanceOutcome.Failed).ToString(),
                postconditionsPassed = postconditionError is null,
                postconditionError,
                modePassed = modeResult.Passed,
                caseOutcome = report.Outcome.ToString(),
                executionStatus = modeResult.Execution.Status.ToString(),
                actualStage = modeResult.Execution.ActualStage.ToString(),
                failureReasons = modeResult.FailureReasons,
                assertions = modeResult.Assertions.Select(assertion => new
                {
                    assertionId = assertion.AssertionId,
                    status = assertion.Status.ToString(),
                    stage = assertion.Stage.ToString(),
                    expected = assertion.Expected,
                    actual = assertion.Actual,
                    detail = assertion.Detail
                }),
                crossModeDiscrepancies = report.Discrepancies
                    .Select(discrepancy =>
                        $"[{discrepancy.LeftMode} vs {discrepancy.RightMode}] ({discrepancy.Dimension}): {discrepancy.Detail}")
                    .ToArray(),
                knownDefectLink = report.Case.DefectLinkFor(modeResult.Mode),
                awaitingDefect = report.Case.AwaitingByMode.GetValueOrDefault(modeResult.Mode),
                openQuestion = report.Case.OpenQuestion,
                policy = report.Case.Policy.ToString(),
                catalogVersion = CatalogVersion,
                durationMs = (long)modeResult.Execution.Duration.TotalMilliseconds
            };

            lines.Add(JsonSerializer.Serialize(record, JsonOptions));
        }

        Append(lines);
    }

    /// <summary>命令行契约的证据：字段与执行模式证据相同，模式记为 <see cref="CliContract.Mode"/>。</summary>
    public static void RecordCli(CliContract contract, IReadOnlyList<AssertionResult> assertions, TimeSpan duration)
    {
        var passed = assertions.All(assertion => assertion.Status == AssertionStatus.Passed);
        var outcome = (passed ? ConformanceOutcome.Passed : ConformanceOutcome.Failed).ToString();
        Append([JsonSerializer.Serialize(new
        {
            runId = RunId,
            timestampUtc = DateTimeOffset.UtcNow,
            caseId = contract.CaseId,
            scenarioIds = contract.ScenarioIds,
            featureIds = contract.EntryIds.Where(id => !id.StartsWith("API-", StringComparison.Ordinal)),
            apiIds = contract.EntryIds.Where(id => id.StartsWith("API-", StringComparison.Ordinal)),
            mode = CliContract.Mode,
            modeOutcome = outcome,
            postconditionsPassed = true,
            modePassed = passed,
            caseOutcome = outcome,
            executionStatus = ExecutionStatus.Succeeded.ToString(),
            actualStage = ExecutionStage.Observe.ToString(),
            failureReasons = assertions.Where(assertion => assertion.Detail is not null).Select(assertion => assertion.Detail),
            assertions = assertions.Select(assertion => new
            {
                assertionId = assertion.AssertionId,
                status = assertion.Status.ToString(),
                stage = assertion.Stage.ToString(),
                expected = assertion.Expected,
                actual = assertion.Actual,
                detail = assertion.Detail
            }),
            crossModeDiscrepancies = Array.Empty<string>(),
            policy = ExecutionPolicy.FullRegression.ToString(),
            catalogVersion = CatalogVersion,
            durationMs = (long)duration.TotalMilliseconds
        }, JsonOptions)]);
    }

    private static void Append(IReadOnlyList<string> lines)
    {
        lock (WriteGate)
        {
            var directory = Path.GetDirectoryName(OutputPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.AppendAllLines(OutputPath, lines);
        }
    }

    private static ConformanceOutcome ResolveModeOutcome(
        ConformanceReport report,
        ModeEvaluationResult modeResult)
    {
        if (report.IsSkippedEnvironment)
        {
            return ConformanceOutcome.SkippedEnvironment;
        }

        if (modeResult.Execution.Status == ExecutionStatus.Blocked)
        {
            return ConformanceOutcome.Blocked;
        }

        if (report.Case.IsAwaitingIn(modeResult.Mode))
        {
            return ConformanceOutcome.AwaitingBaseline;
        }

        if (report.Case.DefectLinkFor(modeResult.Mode) is not null)
        {
            return modeResult.Passed
                ? ConformanceOutcome.KnownDefectRecovered
                : ConformanceOutcome.KnownFailure;
        }

        return !modeResult.Passed ? ConformanceOutcome.Failed
            : report.Case.OpenQuestion is not null ? ConformanceOutcome.Undecided
            : ConformanceOutcome.Passed;
    }

    private static string ResolveOutputPath()
    {
        var configured = System.Environment.GetEnvironmentVariable("O8_CONFORMANCE_EVIDENCE_FILE");
        var repoRoot = LocateRepoRoot();

        if (!string.IsNullOrWhiteSpace(configured))
        {
            var full = Path.GetFullPath(Path.Combine(repoRoot, configured.Trim()));
            return full.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)
                ? full
                : Path.Combine(full, $"{RunId}.jsonl");
        }

        return Path.Combine(repoRoot, "TestResults", "conformance-evidence", $"{RunId}.jsonl");
    }

    private static string LocateRepoRoot()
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

        return Directory.GetCurrentDirectory();
    }

    private static string ComputeCatalogVersion()
    {
        var catalogDirectory = LocateCatalogDirectory();
        if (catalogDirectory is null)
        {
            return "unknown";
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var fileName in new[] { "syntax-catalog.json", "api-catalog.json" })
        {
            var path = Path.Combine(catalogDirectory, fileName);
            if (!File.Exists(path))
            {
                continue;
            }

            hash.AppendData(Encoding.UTF8.GetBytes(fileName));
            hash.AppendData(File.ReadAllBytes(path));
        }

        return Convert.ToHexString(hash.GetHashAndReset())[..16].ToLowerInvariant();
    }

    private static string? LocateCatalogDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var sharedCatalog = Path.Combine(dir.FullName, "tests", "Catalog");
            if (Directory.Exists(sharedCatalog))
            {
                return sharedCatalog;
            }

            var candidate = Path.Combine(dir.FullName, "Old8Lang.Tests", "Conformance", "Catalog");
            if (Directory.Exists(candidate))
            {
                return candidate;
            }

            var directCandidate = Path.Combine(dir.FullName, "Conformance", "Catalog");
            if (Directory.Exists(directCandidate))
            {
                return directCandidate;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
