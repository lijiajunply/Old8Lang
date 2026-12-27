namespace Old8Lang.Tests.Conformance.Combinatorial.Directed;

/// <summary>固定历史：两次除零的来源位置不随调用点改变。</summary>
[Trait("Category", "Conformance")]
public class Replay036ConformanceTests
{
    private const int Seed = 20261225;
    private const string CaseId = "REPLAY-036-01";
    private enum ActionKind { Define, CatchFirst, UncaughtSecond }
    private static readonly ActionKind[] History = [ActionKind.Define, ActionKind.CatchFirst, ActionKind.UncaughtSecond];

    public static IReadOnlyList<ConformanceCase> Cases { get; } = [BuildCase()];
    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    private static ConformanceCase BuildCase()
    {
        var source = Render(History);
        var line = ErrorLine(source);
        var stdout = Oracle(History, line);
        var testCase = Contract.Error(CaseId, "SYN-OP-001:div_mod_zero_negative", source, "ZERO_DIVISION_ERROR", line);
        return testCase with
        {
            Seed = Seed,
            CommonExpectation = testCase.CommonExpectation with
            {
                CustomVerifier = result => string.Equals(result.Stdout, stdout, StringComparison.Ordinal)
                    ? null
                    : $"Expected partial stdout [{stdout}], observed [{result.Stdout}]."
            }
        };
    }

    private static string Render(IEnumerable<ActionKind> actions) => string.Join("\n", actions.Select(action => action switch
    {
        ActionKind.Define => """
            func divide(n:int):int {
                // The error belongs to the body, not its callers.
                return 1 / n
            }
            """,
        ActionKind.CatchFirst => """
            try {
                divide(0)
            } catch e {
                PrintLine(e.ErrorCode)
                PrintLine(e.Line)
            }
            """,
        ActionKind.UncaughtSecond => "divide(0)",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    }));

    private static int ErrorLine(string source)
    {
        var lines = source.Split('\n');
        var index = Array.FindIndex(lines, line => line.Trim() == "return 1 / n");
        if (index != 2 || lines.Count(line => line.Trim() == "return 1 / n") != 1)
            throw new InvalidOperationException("REPLAY-036 源码位置变化。");
        return index + 1;
    }

    private static string Oracle(IReadOnlyList<ActionKind> actions, int line)
    {
        if (actions.Count is not 3 || actions[0] != ActionKind.Define ||
            actions[1] != ActionKind.CatchFirst || actions[2] != ActionKind.UncaughtSecond)
            throw new InvalidOperationException("REPLAY-036 前置条件不成立。");
        return $"ZERO_DIVISION_ERROR\n{line}\n";
    }

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Replay(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(CaseId, caseId);
        Assert.Equal(Seed, caseDef.Seed);
        var regenerated = BuildCase();
        Assert.Equal(regenerated.SourceCode, caseDef.SourceCode);
        Assert.Equal(3, ErrorLine(caseDef.SourceCode));
        var verifier = Assert.IsType<Func<ModeExecutionResult, string?>>(caseDef.CommonExpectation.CustomVerifier);
        foreach (var mode in caseDef.GetTargetModes())
        {
            var sample = new ModeExecutionResult
            {
                CaseId = CaseId, Mode = mode, Status = ExecutionStatus.LanguageError,
                ActualStage = ExecutionStage.Execute, Stdout = Oracle(History, 3)
            };
            Assert.Null(verifier(sample));
            Assert.NotNull(verifier(sample with { Stdout = "ZERO_DIVISION_ERROR\n6\n" }));
        }
        ExecutionMode[] expectedModes = [ExecutionMode.Interpreter, ExecutionMode.Il, ExecutionMode.Vm, ExecutionMode.VmRoundTrip];
        Assert.Equal(expectedModes, caseDef.GetTargetModes());
        Assert.Null(DefaultSyntaxGateChecker.Instance.CheckSyntax(caseDef));
        ConformanceHarness.Verify(caseDef);
    }
}
