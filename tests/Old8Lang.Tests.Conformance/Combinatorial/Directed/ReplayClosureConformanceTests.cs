namespace Old8Lang.Tests.Conformance.Combinatorial.Directed;

/// <summary>固定历史：共享绑定在直接赋值和外层退出后仍保持同一身份。</summary>
[Trait("Category", "Conformance")]
public class ReplayClosureConformanceTests
{
    private const int Seed = 20261225;
    private const string CaseId = "REPLAY-CLOSURE-01";
    private enum ActionKind { Construct, BindReaders, Assign, Read, WriteRead, Escape, EscapedWriteRead }
    private static readonly ActionKind[] History =
        [ActionKind.Construct, ActionKind.BindReaders, ActionKind.Assign, ActionKind.Read,
         ActionKind.WriteRead, ActionKind.Escape, ActionKind.EscapedWriteRead];

    public static IReadOnlyList<ConformanceCase> Cases { get; } = [BuildCase()];
    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    private static ConformanceCase BuildCase() => Contract.Ok(CaseId, "SYN-FN-003:writeback_local_and_global",
        Render(History), Oracle(History)) with { Seed = Seed };

    private static string Render(IEnumerable<ActionKind> actions) => string.Join("\n", actions.Select(action => action switch
    {
        ActionKind.Construct => "func make():object {\n    x:int <- 1",
        ActionKind.BindReaders => """
                read <- () -> x
                write <- (delta:int) -> { x <- x + delta; return x }
            """,
        ActionKind.Assign => "    x <- 10",
        ActionKind.Read => "    PrintLine(read())",
        ActionKind.WriteRead => "    write(2)\n    PrintLine(read())",
        ActionKind.Escape => "    return {read, write}\n}",
        ActionKind.EscapedWriteRead => """
            pair <- make()
            read <- pair[0]
            write <- pair[1]
            write(3)
            PrintLine(read())
            """,
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    }));

    private static string Oracle(IReadOnlyList<ActionKind> actions)
    {
        if (actions.Count is not 7)
            throw new InvalidOperationException("REPLAY-CLOSURE 动作历史不完整。");
        Dictionary<int, int> bindings = [];
        const int bindingId = 1;
        var readId = 0;
        var writeId = 0;
        List<int> output = [];
        var state = 0;
        foreach (var action in actions)
        {
            switch (state, action)
            {
                case (0, ActionKind.Construct): bindings.Add(bindingId, 1); break;
                case (1, ActionKind.BindReaders): readId = writeId = bindingId; break;
                case (2, ActionKind.Assign): bindings[bindingId] = 10; break;
                case (3, ActionKind.Read): output.Add(bindings[readId]); break;
                case (4, ActionKind.WriteRead):
                    bindings[writeId] += 2;
                    output.Add(bindings[readId]);
                    break;
                case (5, ActionKind.Escape): break;
                case (6, ActionKind.EscapedWriteRead):
                    bindings[writeId] += 3;
                    output.Add(bindings[readId]);
                    break;
                default: throw new InvalidOperationException("REPLAY-CLOSURE 前置条件不成立。");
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
