namespace Old8Lang.Tests.Conformance.Combinatorial.Directed;

/// <summary>固定历史：不同原生非法调用后，合法对象必须保持可用。</summary>
[Trait("Category", "Conformance")]
public class Replay024ConformanceTests
{
    private const int Seed = 20261225;
    private const string CaseId = "REPLAY-024-01";
    private enum ActionKind { Construct, ReadInitial, Begin, InvalidInfo, InvalidField, Finally, ReadRecovered }
    private static readonly ActionKind[] History =
        [ActionKind.Construct, ActionKind.ReadInitial, ActionKind.Begin, ActionKind.InvalidInfo,
         ActionKind.InvalidField, ActionKind.Finally, ActionKind.ReadRecovered];

    public static IReadOnlyList<ConformanceCase> Cases { get; } = [BuildCase()];
    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    private static ConformanceCase BuildCase() => Contract.Ok(CaseId, "API-GLB-092:invalid_args_negative",
        Render(History), Oracle(History)).Also("API-GLB-100:invalid_args_negative") with { Seed = Seed };

    private static string Render(IEnumerable<ActionKind> actions) => string.Join("\n", actions.Select(action => action switch
    {
        ActionKind.Construct => "class P { x <- 7 }\np <- P()",
        ActionKind.ReadInitial => "PrintLine(GetField(p, \"x\"))",
        ActionKind.Begin => "count <- 0\ntry {",
        ActionKind.InvalidInfo => """
            try { GetClassInfo(5) } catch e:InvalidOperationError {
                PrintLine(e.ErrorCode)
                count <- count + 1
            }
            """,
        ActionKind.InvalidField => """
            try { GetField(5, "x") } catch e:InvalidOperationError {
                PrintLine(e.ErrorCode)
                count <- count + 1
            }
            """,
        ActionKind.Finally => "} finally { PrintLine(\"finally\") }\nPrintLine(count)",
        ActionKind.ReadRecovered => "PrintLine(GetField(p, \"x\"))\nPrintLine(\"after\")",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    }));

    private static string Oracle(IReadOnlyList<ActionKind> actions)
    {
        if (actions.Count is not 7)
            throw new InvalidOperationException("REPLAY-024 动作历史不完整。");
        var field = 0;
        var failures = 0;
        List<string> output = [];
        var state = 0;
        foreach (var action in actions)
        {
            switch (state, action)
            {
                case (0, ActionKind.Construct): field = 7; break;
                case (1, ActionKind.ReadInitial): output.Add(field.ToString(System.Globalization.CultureInfo.InvariantCulture)); break;
                case (2, ActionKind.Begin): break;
                case (3, ActionKind.InvalidInfo):
                case (4, ActionKind.InvalidField):
                    failures++;
                    output.Add("INVALID_OPERATION_ERROR");
                    break;
                case (5, ActionKind.Finally):
                    output.Add("finally");
                    output.Add(failures.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    break;
                case (6, ActionKind.ReadRecovered):
                    output.Add(field.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    output.Add("after");
                    break;
                default: throw new InvalidOperationException("REPLAY-024 前置条件不成立。");
            }
            state++;
        }
        return string.Join("\n", output) + "\n";
    }

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Replay(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(CaseId, caseId);
        Assert.Equal(Seed, caseDef.Seed);
        var regenerated = BuildCase();
        Assert.Equal(regenerated.SourceCode, caseDef.SourceCode);
        Assert.Equal(regenerated.CommonExpectation.ExpectedStdout, caseDef.CommonExpectation.ExpectedStdout);
        ExecutionMode[] expectedModes = [ExecutionMode.Interpreter, ExecutionMode.Il, ExecutionMode.Vm, ExecutionMode.VmRoundTrip];
        Assert.Equal(expectedModes, caseDef.GetTargetModes());
        Assert.Null(DefaultSyntaxGateChecker.Instance.CheckSyntax(caseDef));
        ConformanceHarness.Verify(caseDef);
    }
}
