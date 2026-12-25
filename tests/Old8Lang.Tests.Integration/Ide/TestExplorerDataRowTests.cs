using Old8Lang.Ide.Core.Testing;
using Old8Lang.Ide.Models;
using Old8Lang.Ide.ViewModels;

namespace Old8Lang.Tests.Integration.Ide;

/// <summary>
/// 测试面板中参数化用例的各组数据：挂载、单独运行、过期清理，以及没有 parentCaseId 的旧事件
/// </summary>
public class TestExplorerDataRowTests
{
    [Fact]
    public void FullRun_InsertsDataRowsBelowDeclaration_AndMergesStatus()
    {
        var explorer = CreateExplorer();

        Apply(explorer, null, Data(1, "passed"), Data(2, "failed"), Case("plain", "passed"));

        Assert.Equal(["decl:failed", "decl#1:passed", "decl#2:failed", "plain:passed"], Describe(explorer));
        Assert.Equal("    ↳ adds #1", explorer.TestCases[1].DisplayName);
        Assert.Equal((7, "main.old8"), (explorer.TestCases[1].Line, explorer.TestCases[1].FilePath));
        Assert.Equal(["decl#2"], explorer.FailedTestCaseIds());
    }

    [Fact]
    public void SingleDataRun_UpdatesOnlyThatRow()
    {
        var explorer = CreateExplorer();
        Apply(explorer, null, Data(1, "passed"), Data(2, "failed"), Case("plain", "passed"));

        Apply(explorer, ["decl#2"], Data(2, "passed"));

        Assert.Equal(["decl:failed", "decl#1:passed", "decl#2:passed", "plain:passed"], Describe(explorer));
    }

    [Fact]
    public void CompleteDeclarationRun_RemovesDataThatNoLongerExists()
    {
        var explorer = CreateExplorer();
        Apply(explorer, null, Data(1, "passed"), Data(2, "failed"), Data(3, "passed"), Case("plain", "passed"));

        Apply(explorer, ["decl"], Data(1, "passed"));

        Assert.Equal(["decl:passed", "decl#1:passed", "plain:passed"], Describe(explorer));
    }

    [Fact]
    public void EventsWithoutParent_BehaveAsBefore()
    {
        var explorer = CreateExplorer();

        Apply(explorer, null, Case("decl", "passed"),
            new TestRunEventDto(1, "r", "case", Suite: "math", Case: "loop", CaseId: "runtime:0/1:math/loop",
                Status: "passed", RuntimeDiscovered: true));

        Assert.Equal(["decl:passed", "plain:未运行", "runtime:0/1:math/loop:passed"], Describe(explorer));
        Assert.Equal("loop（运行时发现）", explorer.TestCases[2].DisplayName);
    }

    private static TestExplorerViewModel CreateExplorer()
    {
        var explorer = new TestExplorerViewModel();
        explorer.ReplaceCases(
        [
            new TestCaseRowViewModel { CaseId = "decl", Suite = "math", Name = "adds", FilePath = "main.old8", Line = 7 },
            new TestCaseRowViewModel { CaseId = "plain", Suite = "math", Name = "plain", FilePath = "main.old8", Line = 9 }
        ]);
        return explorer;
    }

    private static TestRunEventDto Data(int index, string status) =>
        new(1, "r", "case", Suite: "math", Case: $"adds #{index}", CaseId: $"decl#{index}", Status: status,
            RuntimeDiscovered: true, ParentCaseId: "decl");

    private static TestRunEventDto Case(string id, string status) =>
        new(1, "r", "case", Suite: "math", Case: id, CaseId: id, Status: status, RuntimeDiscovered: false);

    private static void Apply(TestExplorerViewModel explorer, string[]? filters, params TestRunEventDto[] cases)
    {
        var failed = cases.Count(item => item.Status == "failed");
        TestRunEventDto finish = new(1, "r", "finish", Status: failed > 0 ? "failed" : "passed",
            Total: cases.Length, Passed: cases.Length - failed, Failed: failed);
        explorer.ApplyRunResults([.. cases, finish], filters, "r", "main.old8", failed > 0 ? 1 : 0, out var status);
        Assert.Contains($"{cases.Length - failed}/{cases.Length}", status);
    }

    private static string[] Describe(TestExplorerViewModel explorer) =>
        [.. explorer.TestCases.Select(row => $"{row.CaseId}:{row.Status}")];
}
