
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// T35：连续元组解构与跨行调用边界的三模式执行回归。
/// </summary>
public class TupleAssignmentLineBoundaryCrossModeTests
{
    private static string CaptureOutput(string code, string mode)
    {
        return MigratedConformanceBridge.RunModeByName(code, mode).Trim();
    }

    [Fact]
    public void ConsecutiveTupleDestructuringAndCrossLineCalls_AllModes()
    {
        const string code = """
            func combine(a, b) -> int {
                return a + b
            }
            payload <- (1, 2)
            (a, b) <- payload
            // comment between statements
            (c, d) <- (3, 4)
            sum <- combine(
                a,
                combine(10, 20)
            )
            PrintLine("vals:" + a.ToStr() + ":" + b.ToStr() + ":" + c.ToStr() + ":" + d.ToStr() + ":" + sum.ToStr())
            """;

        foreach (var mode in new[] { "interpreter", "il", "vm" })
        {
            Assert.Equal("vals:1:2:3:4:31", CaptureOutput(code, mode));
        }
    }
}
