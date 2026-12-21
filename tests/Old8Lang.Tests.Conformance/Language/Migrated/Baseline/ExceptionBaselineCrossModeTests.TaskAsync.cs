namespace Old8Lang.Tests.Conformance.Language.Migrated.Baseline;

public partial class ExceptionBaselineCrossModeTests
{
    [Fact]
    public void TaskWhenAll_InsideAsyncFunction_CancelAndAggregate_PerMode()
    {
        const string code = """
            async func collectMulti() -> int {
                try {
                    await Task.WhenAll({Task.FromException("a"), Task.FromException("b")})
                    return -1
                } catch (AggregateError e) {
                    return e.Count
                }
            }
            async func collectCancel() -> int {
                c <- TaskCompletionSource()
                c.SetCanceled()
                try {
                    await Task.WhenAll({c.Task})
                    return -1
                } catch (e) {
                    PrintLine("inner-cancel:" + typeof(e) + ":" + e.ErrorCode)
                    return 0
                }
            }
            async func mixedSlots() -> int {
                r <- await Task.WhenAll({Task.FromResult(10), Task.Run(() -> 20)})
                PrintLine("mixed:" + r.ToStr())
                return r.Count()
            }
            PrintLine("multi:" + await collectMulti())
            PrintLine("cancel:" + await collectCancel())
            PrintLine("mixed-count:" + await mixedSlots())
            """;

        const string expected = """
            multi:2
            inner-cancel:OperationCancelledError:OPERATION_CANCELLED_ERROR
            cancel:0
            mixed:[10, 20]
            mixed-count:2
            """;

        AssertAllModes(expected, code);
    }
}