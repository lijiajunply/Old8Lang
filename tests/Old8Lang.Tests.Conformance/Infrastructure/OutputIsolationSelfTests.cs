using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 实例级输出隔离回归：TestOutput 重复绑定幂等，VariateManager.Output 为实例状态。
/// </summary>
public class OutputIsolationSelfTests
{
    [Fact]
    public void Differential_PreservesBusinessTimestampsAndIds()
    {
        const string time = "2026-12-28 18:55:48.573";
        const string id = "b7aabec0-08b7-4504-b641-c572917f90c3";
        const string business = $"时间: {time}\n请求ID: {id}";
        const string diagnostic = $"\u001b[34m时间:\u001b[0m {time}\n\u001b[34m请求ID:\u001b[0m {id}";
        Assert.Equal($"{business}\n#", TypedLoweringDifferential.StableStderr($"{business}\n{diagnostic}"));
        Assert.Equal(diagnostic + " suffix", TypedLoweringDifferential.StableStderr(diagnostic + " suffix"));
    }

    [Fact]
    public void TestOutput_SetOutSameWriterTwice_DoesNotResetToConsole()
    {
        var original = TestOutput.Out;
        using var writer = new StringWriter();
        try
        {
            TestOutput.SetOut(writer);
            TestOutput.SetOut(writer);
            Assert.Same(writer, TestOutput.Out);
            ExecutionOutput.Write("instance");
            Assert.Equal("instance", writer.ToString());
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        Assert.Same(original, TestOutput.Out);
    }

    [Fact]
    public void VariateManager_TwoInstances_OutputIsIsolated()
    {
        using var first = new StringWriter();
        using var second = new StringWriter();
        var firstManager = new VariateManager { Output = first };
        var secondManager = new VariateManager { Output = second };

        Assert.Same(first, firstManager.Output);
        Assert.Same(second, secondManager.Output);

        firstManager.Output.Write("first");
        secondManager.Output.Write("second");
        Assert.Equal("first", first.ToString());
        Assert.Equal("second", second.ToString());
    }
}
