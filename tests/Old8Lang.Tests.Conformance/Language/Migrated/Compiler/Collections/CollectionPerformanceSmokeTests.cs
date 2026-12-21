using System.Diagnostics;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Collections;

// Baselines: change test.md §10/§13, Release, Apple M4, .NET 10.
// Five to ten times the stable allocation baseline; time limits are deliberately coarse.
[Trait("Category", "PerformanceSmoke")]
public class CollectionPerformanceSmokeTests(ITestOutputHelper output)
{
    /// <summary>
    /// 时间断言只做「停滞/算法级退化」的上限保护：实测最慢一条约 18 ms，
    /// 高负载（并行构建、CI 共享机器）下单次墙钟可放大一个数量级，250 ms 曾误报。
    /// 取 2000 ms（约 100 倍实测）：仍能拦住 O(n²) 等数量级退化，又不随负载抖动。
    /// </summary>
    private const int TimeLimitMs = 2_000;
    private const string ListCode = """
        func runList(n:int) -> int {
            items:list <- {}
            i:int <- 0
            while i < n { items.Add(i); i <- i + 1 }
            sum:int <- 0
            j:int <- 0
            while j < n { sum <- sum + items[j]; j <- j + 1 }
            return sum
        }
        result:int <- runList(10000)
        """;

    private const string ClosureCode = """
        func makeAdder(baseVal:int) -> object {
            return (x:int) -> { return x + baseVal }
        }
        func runClosures(n:int) -> int {
            sum:int <- 0
            i:int <- 0
            while i < n {
                fn <- makeAdder(i)
                sum <- sum + fn(1)
                i <- i + 1
            }
            return sum
        }
        result:int <- runClosures(10000)
        """;

    [Theory]
    [InlineData(false, 3_750_000)] // IL: 745,032 B
    [InlineData(true, 2_050_000)] // VM: 404,616 B
    public void ListBuildAndIndex_StaysWithinAllocationBudget(bool vm, long budget) =>
        Measure(ListCode, vm, 49_995_000, budget);

    [Theory]
    [InlineData(false, 16_000_000)] // IL creation retains dynamic escape/boxing costs.
    [InlineData(true, 7_250_000)] // VM: 1,440,736 B; no pooling of escaping closures.
    public void EscapingClosureCreateAndCall_StaysWithinAllocationBudget(bool vm, long budget) =>
        Measure(ClosureCode, vm, 50_005_000, budget);

    [Theory]
    [InlineData(false, 20_000_000)] // IL: 3,973,936 B
    [InlineData(true, 4_350_000)] // VM: 860,864 B
    public void ObjectAggregate_StaysWithinAllocationBudget(bool vm, long budget) =>
        Measure("""
            class Order {
                public amount:int <- 0
                public discount:int <- 0
                func init(a:int, d:int) -> void { this.amount <- a; this.discount <- d }
                public func net() -> int {
                    if this.amount > 50 { return this.amount - this.discount }
                    return this.amount
                }
            }
            func runOrders(n:int) -> int {
                orders:list <- {}
                i:int <- 0
                while i < n {
                    o:Order <- Order((i % 100) + 1, 5)
                    orders.Add(o)
                    i <- i + 1
                }
                total:int <- 0
                j:int <- 0
                while j < n {
                    cur:Order <- orders[j]
                    total <- total + cur.net()
                    j <- j + 1
                }
                return total
            }
            result:int <- runOrders(5000)
            """, vm, 240_000, budget);

    private void Measure(string code, bool vm, int expected, long budget)
    {
        Action execute;
        Func<int> result;
        if (vm)
        {
            var bytecode = VirtualMachine.CompileHelper.CompileToBytecode(code);
            var engine = new Old8Lang.Bytecode.VM.VirtualMachine(bytecode);
            execute = () => engine.Execute();
            result = () => Convert.ToInt32(engine.GetGlobalVariable("result"));
        }
        else
        {
            var interpreter = new LangInterpreter();
            execute = Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "round2_smoke.old8", interpreter);
            result = () => Assert.IsType<IntLangValue>(interpreter.Manager.GetValue(new LangId("result"))).Value;
        }
        for (int i = 0; i < 10; i++) execute();
        long before = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        execute();
        double ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(expected, result());
        output.WriteLine($"{(vm ? "VM" : "IL")}: {ms:F3} ms / {bytes} B; budget {budget} B");
        Assert.True(bytes < budget, $"Allocated {bytes} B, budget {budget} B");
        Assert.True(ms < TimeLimitMs, $"Execution {ms:F3} ms exceeds coarse {TimeLimitMs} ms limit");
    }
}
