using Old8Lang.Modules.Abstractions;

namespace Old8Lang.Tests.Conformance.Combinatorial.Directed;

/// <summary>CMD-105：真实 CLR Task 的离线成功、失败与恢复历史（固定种子 20261225）。</summary>
[Trait("Category", "Conformance")]
public class Replay105ConformanceTests
{
    private const int Seed = 20261225;
    private const string CaseId = "REPLAY-105-01";
    private const int CompletionValue = 7;
    private const string FaultMessage = "pilot-fault";
    private enum ActionKind { Construct, Begin, Called, Complete, AwaitSuccess, Fault, FaultCalled, Recover }
    private static readonly ActionKind[] History =
    [
        ActionKind.Construct, ActionKind.Begin, ActionKind.Called, ActionKind.Complete,
        ActionKind.AwaitSuccess, ActionKind.Fault, ActionKind.FaultCalled, ActionKind.Recover
    ];

    public static IReadOnlyList<ConformanceCase> Cases { get; } = [BuildCase()];
    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    private static ConformanceCase BuildCase() => Contract.Ok(CaseId,
        "SYN-ERR-004:try_catch_finally_using_await", Render(History), Oracle(History)) with
    {
        Seed = Seed,
        HostModules = [new StandardLibraryModuleDescriptor("ReplayTask", typeof(ReplayTaskProbe).Assembly.GetName().Name!,
            [StandardLibraryTypeExport.NormalClass(typeof(ReplayTaskProbe))])]
    };

    private static string Render(IEnumerable<ActionKind> history) => string.Join("\n", history.Select(action => action switch
    {
        ActionKind.Construct => """
            import "ReplayTask"
            probe <- ReplayTask.ReplayTaskProbe()
            """,
        ActionKind.Begin => "held <- probe.Begin()",
        ActionKind.Called => "PrintLine(\"called\")",
        ActionKind.Complete => "probe.Complete(7)",
        ActionKind.AwaitSuccess => "PrintLine(await held)",
        ActionKind.Fault => "fault <- probe.Fault()",
        ActionKind.FaultCalled => "PrintLine(\"fault-called\")",
        ActionKind.Recover => """
            try {
                accepted <- await fault
                PrintLine("unexpected-success")
            } catch e {
                PrintLine(typeof(e))
                PrintLine(e.ErrorCode)
                PrintLine(e.Message)
            } finally {
                PrintLine("finally")
            }
            PrintLine("after")
            """,
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    }));

    // 独立状态转换来自 CMD-105 的书面裁定，而不是被测语言或后端的结果。
    private static string Oracle(IReadOnlyList<ActionKind> history)
    {
        if (history.Count is not 8)
            throw new InvalidOperationException("REPLAY-105 动作历史超出范围。");
        List<string> output = [];
        var state = 0;
        foreach (var action in history)
        {
            switch (state, action)
            {
                case (0, ActionKind.Construct):
                case (1, ActionKind.Begin):
                    break;
                case (2, ActionKind.Called): output.Add("called"); break;
                case (3, ActionKind.Complete): break;
                case (4, ActionKind.AwaitSuccess): output.Add("7"); break;
                case (5, ActionKind.Fault): break;
                case (6, ActionKind.FaultCalled): output.Add("fault-called"); break;
                case (7, ActionKind.Recover):
                    output.AddRange(["HttpRequestException", "RUNTIME_ERROR", "pilot-fault", "finally", "after"]);
                    break;
                default: throw new InvalidOperationException("REPLAY-105 前置条件不成立。");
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
        var diagnostic = DefaultSyntaxGateChecker.Instance.CheckSyntax(caseDef);
        Assert.Null(diagnostic);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>每模式新建实际 CLR 对象；未完成的任务只能由脚本显式完成，无网络或计时竞速。</summary>
    public sealed class ReplayTaskProbe
    {
        private readonly TaskCompletionSource<int> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private bool _begun;

        public Task<int> Begin()
        {
            if (_begun)
                throw new InvalidOperationException("Task already begun.");
            _begun = true;
            return _completion.Task;
        }

        public void Complete(int value)
        {
            if (!_begun || value != CompletionValue || !_completion.TrySetResult(value))
                throw new InvalidOperationException("Task completion is out of order.");
        }

        public Task<int> Fault()
        {
            if (!_completion.Task.IsCompletedSuccessfully)
                throw new InvalidOperationException("Fault must follow completed success.");
            return Task.FromException<int>(new HttpRequestException(FaultMessage));
        }
    }
}
