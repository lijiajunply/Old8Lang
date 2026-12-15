using Old8Lang.AST.Expression.StaticValues;

namespace Old8Lang.Tests.Runtime.Testing;

[Collection("Sequential")]
public class TestRunnerExecutionHooksTests
{
    [Fact]
    public void RunAll_WithoutFilter_RunsAllRegisteredCasesAndReportsEvents()
    {
        TestRunner.Clear();
        var registered = new List<string>();
        var completed = new List<(string Suite, string Case, bool Passed)>();
        try
        {
            TestRunner.TestRegistered = (suite, test) => registered.Add($"{suite.Name}/{test.Name}#{test.Order}");
            TestRunner.TestCompleted = (suite, test, result) => completed.Add((suite.Name, test.Name, result.Passed));

            TestRunner.Describe("suite", () =>
            {
                TestRunner.It("first", () => { });
                TestRunner.Test("second", () => { });
            });

            var results = TestRunner.RunAll();

            Assert.Equal(2, results.Count);
            Assert.All(results, result => Assert.True(result.Passed));
            Assert.Equal(["suite/first#0", "suite/second#1"], registered);
            Assert.Equal(2, completed.Count);
            Assert.Equal(("suite", "first", true), completed[0]);
            Assert.Equal(("suite", "second", true), completed[1]);
            Assert.Equal("suite", results[0].SuiteName);
            Assert.Equal("first", results[0].CaseName);
            Assert.Equal(0, results[0].SuiteOrder);
            Assert.Equal(1, results[1].CaseOrder);
        }
        finally
        {
            TestRunner.Filter = null;
            TestRunner.TestRegistered = null;
            TestRunner.TestCompleted = null;
            TestRunner.Clear();
        }
    }

    [Fact]
    public void RunAll_WithFilter_OnlyExecutesSelectedCasesAndReturnsSelectedResults()
    {
        TestRunner.Clear();
        var executed = new List<string>();
        try
        {
            TestRunner.Describe("suite", () =>
            {
                TestRunner.It("first", () => executed.Add("first"));
                TestRunner.It("second", () => executed.Add("second"));
                TestRunner.It("third", () => executed.Add("third"));
            });

            TestRunner.Filter = (_, test) => test.Name == "second";
            var results = TestRunner.RunAll();

            var only = Assert.Single(results);
            Assert.Equal("second", only.CaseName);
            Assert.Equal(["second"], executed);

            // 清除筛选后恢复正常的 RunAll 行为
            TestRunner.Filter = null;
            executed.Clear();
            var all = TestRunner.RunAll();
            Assert.Equal(3, all.Count);
            Assert.Equal(["first", "second", "third"], executed);
        }
        finally
        {
            TestRunner.Filter = null;
            TestRunner.TestRegistered = null;
            TestRunner.TestCompleted = null;
            TestRunner.Clear();
        }
    }
}
