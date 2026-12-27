using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Old8Lang.Tests.Conformance.Language.Adjudicated;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Conformance.Combinatorial.Directed;

/// <summary>
/// Proof of the five previously approved pilot histories. These are facility self-tests,
/// not new language obligations or replays. The existing four cases and CMD-025 are not changed.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class DirectedReplayPilotEvidenceTests(ITestOutputHelper output)
{
    private const int Seed = 20261225;
    private const string Adjudication = "changes/2026-12-23-语言契约测试体系/design.md";
    private static readonly ExecutionMode[] Modes = [ExecutionMode.Interpreter, ExecutionMode.Il, ExecutionMode.Vm, ExecutionMode.VmRoundTrip];

    private sealed record Pilot(string LogicalId, ConformanceCase Case, string RulePath, string RuleAnchor, string[] Actions, bool Reused);

    private static Pilot[] Pilots() =>
    [
        new("REPLAY-024-01", Assert.Single(Replay024ConformanceTests.Cases), Adjudication, "| CMD-024 |",
            ["Construct", "ReadInitial", "Begin", "InvalidInfo", "InvalidField", "Finally", "ReadRecovered"], false),
        new("REPLAY-105-01", Assert.Single(Replay105ConformanceTests.Cases), Adjudication, "| CMD-105 |",
            ["Construct", "Begin", "Called", "Complete", "AwaitSuccess", "Fault", "FaultCalled", "Recover"], false),
        new("REPLAY-036-01", Assert.Single(Replay036ConformanceTests.Cases), Adjudication, "| CMD-036 |",
            ["Define", "CatchFirst", "UncaughtSecond"], false),
        new("REPLAY-CLOSURE-01", Assert.Single(ReplayClosureConformanceTests.Cases), "Docs/MODE_SUPPORT.md", "闭包写回外层局部变量",
            ["Construct", "BindReaders", "Assign", "Read", "WriteRead", "Escape", "EscapedWriteRead"], false),
        new("REPLAY-025-01", AdjudicatedOperatorTests.Cases.Single(c => c.CaseId == "CMD-025-REPLAY"), Adjudication, "| CMD-025 |",
            ["Initialize", "Increment", "Read", "Overflow", "Catch", "Finally", "ReadPreserved", "Decrement", "ReadRecovered", "After"], true)
    ];

    private static string Normalize(string value) => value.Replace("\r\n", "\n", StringComparison.Ordinal);
    private static string Sha(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Normalize(value))));
    private static string StableJson<T>(T value) => JsonSerializer.Serialize(value);

    private static string BuildManifest()
    {
        var entries = Pilots().Select(pilot =>
        {
            var rule = Normalize(File.ReadAllText(Path.Combine(ResourceLocator.RepositoryRoot, pilot.RulePath)));
            Assert.Contains(pilot.RuleAnchor, rule, StringComparison.Ordinal);
            Assert.InRange(pilot.Actions.Length, 1, 24);
            Assert.Equal(Modes, pilot.Case.GetTargetModes());
            if (!pilot.Reused)
                Assert.Equal(Seed, pilot.Case.Seed);
            else
                Assert.Equal("CMD-025-REPLAY", pilot.Case.CaseId);
            // Assertions are the existing independently specified observations, never a runtime-derived oracle.
            var observations = Modes.Select(mode =>
            {
                var expected = pilot.Case.GetExpectationFor(mode);
                return new { Mode = mode.ToString(), Outcome = expected.OutcomeKind.ToString(),
                    Stdout = expected.ExpectedStdout, Stderr = expected.ExpectedStderr,
                    Error = expected.Error, CustomVerifierPresent = expected.CustomVerifier is not null };
            }).ToArray();
            return new { pilot.LogicalId, ActualCaseId = pilot.Case.CaseId, pilot.Reused, PilotSeed = Seed,
                CaseSeed = pilot.Case.Seed, pilot.RulePath, pilot.RuleAnchor, RuleSha256 = Sha(rule),
                ActionCount = pilot.Actions.Length, Actions = pilot.Actions, ActionSha256 = Sha(StableJson(pilot.Actions)),
                SourceSha256 = Sha(pilot.Case.SourceCode), OracleSha256 = Sha(StableJson(observations)), Observations = observations };
        }).ToArray();
        Assert.Equal(5, entries.Length);
        Assert.Single(entries, entry => entry.Reused);
        return StableJson(new { SchemaVersion = 1, Scope = "five-pilot-facility-only", Entries = entries });
    }

    [Fact]
    public void PilotManifest_RepeatableAndReferencesExactlyFiveExistingCases()
    {
        var first = BuildManifest();
        Assert.Equal(first, BuildManifest());
        output.WriteLine("DIRECTED_REPLAY_PILOT_MANIFEST {0}", first);
    }

    [Fact]
    public void Shrink_SyntheticHistoryPreservesPrerequisitesAndExactFailureFingerprint()
    {
        foreach (var pilot in Pilots().Where(p => !p.Reused))
        {
            var actions = pilot.Actions;
            // The existing builders/oracles require their entire ordered histories. Keeping
            // every action is honest: this synthetic injection proves no real failure or benefit.
            var fingerprint = new ReplayFailureFingerprint(pilot.LogicalId, Seed, "VmRoundTrip", "Execute", "SyntheticObservationMismatch", 3, "marker");
            var probes = 0;
            bool Valid(IReadOnlyList<string> history) => HasPilotPrerequisites(pilot.LogicalId, history);
            ReplayFailureFingerprint? Probe(IReadOnlyList<string> history)
            {
                Assert.True(Valid(history));
                probes++;
                return fingerprint;
            }
            var first = BoundedReplayShrinker.Minimize(actions, fingerprint, Valid, Probe);
            Assert.Equal(actions, first.Original);
            Assert.Equal(actions, first.Minimal);
            Assert.InRange(first.Attempts.Count, 1, BoundedReplayShrinker.MaximumCandidates);
            Assert.Equal(actions.Length, first.Attempts.Count);
            Assert.Equal(fingerprint, first.Fingerprint);
            Assert.Equal(Seed, first.Fingerprint.Seed);
            Assert.False(first.BudgetExhausted);
            Assert.All(first.Attempts, attempt =>
            {
                Assert.False(Valid(attempt.Actions));
                Assert.Equal("invalid-prerequisite", attempt.Disposition);
                Assert.Null(attempt.Observed);
            });
            Assert.Equal(1, probes);
            for (var index = 0; index < actions.Length; index++)
            {
                var invalid = actions.Where((_, i) => i != index).ToArray();
                Assert.Equal(invalid, first.Attempts[index].Actions);
                Assert.Throws<ArgumentException>(() => BoundedReplayShrinker.Minimize(invalid, fingerprint, Valid, Probe));
            }
            foreach (var invalid in KnownInvalidHistories(pilot.LogicalId))
            {
                Assert.False(Valid(invalid));
                Assert.DoesNotContain(first.Attempts, attempt => attempt.Disposition == "accepted" && attempt.Actions.SequenceEqual(invalid));
                Assert.Throws<ArgumentException>(() => BoundedReplayShrinker.Minimize(invalid, fingerprint, Valid, Probe));
            }
            Assert.Equal(1, probes);
            var second = BoundedReplayShrinker.Minimize(actions, fingerprint, Valid, Probe);
            Assert.Equal(StableJson(first), StableJson(second));
            Assert.Equal(2, probes);
            output.WriteLine("DIRECTED_REPLAY_SYNTHETIC_SHRINK {0}", StableJson(first));
        }
    }

    // Match the count and ordered state transitions of each existing Oracle, rather than
    // just endpoints. This also preserves paired try/finally, task completion/fault bindings,
    // and the closure's return/closing brace before the escaped write.
    private static bool HasPilotPrerequisites(string caseId, IReadOnlyList<string> history) => caseId switch
    {
        "REPLAY-024-01" => history is ["Construct", "ReadInitial", "Begin", "InvalidInfo", "InvalidField", "Finally", "ReadRecovered"],
        "REPLAY-105-01" => history is ["Construct", "Begin", "Called", "Complete", "AwaitSuccess", "Fault", "FaultCalled", "Recover"],
        "REPLAY-036-01" => history is ["Define", "CatchFirst", "UncaughtSecond"],
        "REPLAY-CLOSURE-01" => history is ["Construct", "BindReaders", "Assign", "Read", "WriteRead", "Escape", "EscapedWriteRead"],
        _ => false
    };

    private static string[][] KnownInvalidHistories(string caseId) => caseId switch
    {
        "REPLAY-024-01" => [["Construct", "ReadInitial", "InvalidInfo", "InvalidField", "Finally", "ReadRecovered"]],
        "REPLAY-105-01" =>
        [
            ["Construct", "Begin", "Called", "AwaitSuccess", "Fault", "FaultCalled", "Recover"],
            ["Construct", "Begin", "Recover"]
        ],
        "REPLAY-036-01" => [["CatchFirst", "UncaughtSecond"]],
        "REPLAY-CLOSURE-01" => [["Construct", "BindReaders", "EscapedWriteRead"]],
        _ => throw new ArgumentOutOfRangeException(nameof(caseId))
    };

    [Fact]
    public void Shrink_BudgetCountsInvalidCandidatesAndNeverAcceptsChangedModeOrStage()
    {
        var original = Enumerable.Range(0, 24).Select(i => $"action-{i:D2}").ToArray();
        var fingerprint = new ReplayFailureFingerprint("synthetic-limit", Seed, "Il", "Execute", "SyntheticObservationMismatch", 3, "marker");
        bool Valid(IReadOnlyList<string> history) => history.Contains(original[0], StringComparer.Ordinal);
        ReplayFailureFingerprint? Probe(IReadOnlyList<string> history) => history.Count == original.Length ? fingerprint : fingerprint with { Mode = "Vm", Stage = "Compile" };
        var result = BoundedReplayShrinker.Minimize(original, fingerprint, Valid, Probe);
        Assert.Equal(original, result.Minimal);
        Assert.Equal(BoundedReplayShrinker.MaximumCandidates, result.Attempts.Count);
        Assert.Equal("invalid-prerequisite", result.Attempts[0].Disposition);
        Assert.All(result.Attempts.Skip(1), attempt => Assert.Equal("different-fingerprint", attempt.Disposition));
        Assert.True(result.BudgetExhausted);
        Assert.Throws<ArgumentException>(() => BoundedReplayShrinker.Minimize(original, fingerprint, Valid, _ => null));

        // Change only the seed; all other identity fields and the candidate history stay fixed.
        var changedSeed = fingerprint with { Seed = Seed + 1 };
        var seedResult = BoundedReplayShrinker.Minimize(original, fingerprint, Valid,
            history => history.Count == original.Length ? fingerprint : changedSeed);
        Assert.Equal(original, seedResult.Minimal);
        Assert.Equal(fingerprint, seedResult.Fingerprint);
        Assert.Equal(Seed, seedResult.Fingerprint.Seed);
        Assert.Equal(BoundedReplayShrinker.MaximumCandidates, seedResult.Attempts.Count);
        Assert.Equal("invalid-prerequisite", seedResult.Attempts[0].Disposition);
        Assert.Null(seedResult.Attempts[0].Observed);
        Assert.All(seedResult.Attempts.Skip(1), attempt =>
        {
            Assert.Equal("different-fingerprint", attempt.Disposition);
            Assert.Equal(changedSeed, attempt.Observed);
        });
        Assert.True(seedResult.BudgetExhausted);
        Assert.Throws<ArgumentException>(() => BoundedReplayShrinker.Minimize(original, fingerprint, Valid, _ => changedSeed));
        output.WriteLine("DIRECTED_REPLAY_SYNTHETIC_SEED_REJECTION {0}", StableJson(seedResult));
    }
}

internal sealed record ReplayFailureFingerprint(string CaseId, int Seed, string Mode, string Stage, string Code, int? Line, string Observation);
internal sealed record ReplayShrinkAttempt(string[] Actions, string Disposition, ReplayFailureFingerprint? Observed);
internal sealed record ReplayShrinkEvidence(string[] Original, string[] Minimal, ReplayFailureFingerprint Fingerprint,
    IReadOnlyList<ReplayShrinkAttempt> Attempts, bool BudgetExhausted, string Scope = "synthetic-facility-selftest-or-exact-failure-replay");

/// <summary>Finite one-action deletion with caller-supplied validity and exact observed-failure predicate.</summary>
internal static class BoundedReplayShrinker
{
    public const int MaximumCandidates = 16;

    public static ReplayShrinkEvidence Minimize(IReadOnlyList<string> history, ReplayFailureFingerprint fingerprint,
        Func<IReadOnlyList<string>, bool> valid, Func<IReadOnlyList<string>, ReplayFailureFingerprint?> probe)
    {
        if (history.Count is < 1 or > 24 || !valid(history) || probe(history) != fingerprint)
            throw new ArgumentException("The original bounded history must reproduce the exact failure.", nameof(history));
        var original = history.ToArray();
        var current = original.ToArray();
        var attempts = new List<ReplayShrinkAttempt>();
        var index = 0;
        while (index < current.Length && attempts.Count < MaximumCandidates)
        {
            var candidate = current.Where((_, i) => i != index).ToArray();
            if (candidate.Length == 0 || !valid(candidate))
            {
                attempts.Add(new(candidate, "invalid-prerequisite", null));
                index++;
                continue;
            }
            var observed = probe(candidate);
            if (observed == fingerprint)
            {
                attempts.Add(new(candidate, "accepted", observed));
                current = candidate;
                index = 0;
            }
            else
            {
                attempts.Add(new(candidate, observed is null ? "not-reproduced" : "different-fingerprint", observed));
                index++;
            }
        }
        return new(original, current, fingerprint, attempts, index < current.Length && attempts.Count == MaximumCandidates);
    }
}
