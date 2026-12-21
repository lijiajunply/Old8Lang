namespace Old8Lang.Tests.Conformance.Language.Migrated.Baseline;

public partial class ExceptionBaselineCrossModeTests
{
    [Fact]
    [Trait("Category", "Performance")]
    public void TaskWhenAll_LargeSlotCollection_PreservesOrder_PerMode()
    {
        const string code = """
            srcs <- {}
            for i in [0~<256] {
                srcs.Add(Task.FromException("e" + i.ToStr()))
            }
            try {
                await Task.WhenAll(srcs)
                PrintLine("perf-multi-wrong")
            } catch (AggregateError e) {
                PrintLine("perf-multi:" + e.Count.ToStr())
                PrintLine("perf-first:" + e.Errors[0].ToStr())
                PrintLine("perf-last:" + e.Errors[255].ToStr())
            }
            oks <- {}
            for i in [0~<256] {
                oks.Add(Task.FromResult(i))
            }
            r <- await Task.WhenAll(oks)
            PrintLine("perf-ok:" + r.Count().ToStr() + ":" + r[0].ToStr() + ":" + r[255].ToStr())
            """;

        const string expected = """
            perf-multi:256
            perf-first:e0
            perf-last:e255
            perf-ok:256:0:255
            """;

        AssertAllModes(expected, code);
    }
}