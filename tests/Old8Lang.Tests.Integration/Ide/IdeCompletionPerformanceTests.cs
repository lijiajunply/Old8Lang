using System.Diagnostics;
using Old8Lang.Ide.Core.Lsp;
using Old8Lang.Ide.Core.Ui;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Integration.Ide;

public class IdeCompletionPerformanceTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Category", "PerformanceSmoke")]
    public void LocalCompletionFilterOrderAndHistoryHotPathP95StaysWithinSmokeBudget()
    {
        var items = Enumerable.Range(0, 1500).Select(index => new LspCompletionItem(
            Label: $"candidate{index}",
            Kind: index % 40 == 0 ? 15 : index % 4 == 0 ? 6 : 3,
            Detail: $"local candidate {index}",
            InsertText: $"candidate{index}",
            InsertTextFormat: 1,
            SortText: $"{10 + index % 6 * 10:D3}_{index:D4}_candidate{index}",
            FilterText: $"candidate{index}")).ToList();
        var history = new CompletionHistoryPreference();
        history.SetEnabled(true);
        history.SetScope("/performance/workspace");
        for (var accepted = 0; accepted < 32; accepted++)
        {
            history.Record(CompletionHistoryPreference.BuildKey($"candidate{accepted}", $"local candidate {accepted}"));
        }

        void RunOneFilter()
        {
            var filtered = CompletionCandidatePolicy.Filter(items, includeSnippets: false);
            var ordered = CompletionItemOrdering.Order(filtered);
            var accumulatedPriority = 0d;
            foreach (var item in ordered)
            {
                accumulatedPriority += history.PriorityFor(
                    CompletionHistoryPreference.BuildKey(item.Label, item.Detail));
            }

            Assert.NotEmpty(ordered);
            Assert.True(accumulatedPriority >= 0);
        }

        for (var warmup = 0; warmup < 20; warmup++)
        {
            RunOneFilter();
        }

        const int iterations = 200;
        var samples = new double[iterations];
        for (var iteration = 0; iteration < iterations; iteration++)
        {
            var start = Stopwatch.GetTimestamp();
            RunOneFilter();
            samples[iteration] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        Array.Sort(samples);
        var p50 = samples[iterations / 2];
        var p95 = samples[(int)Math.Ceiling(iterations * 0.95) - 1];
        var max = samples[^1];
        output.WriteLine(
            "1500-item local completion filter/order/history: P50={0:F3}ms P95={1:F3}ms max={2:F3}ms",
            p50,
            p95,
            max);
        Assert.True(p95 <= 160, $"P95 本地补全过滤耗时 {p95:F3}ms 超过 160ms 冒烟预算。");
    }
}
