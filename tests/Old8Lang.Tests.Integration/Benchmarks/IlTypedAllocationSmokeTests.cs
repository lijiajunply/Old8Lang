using Old8Lang.AST.Expression;
using Old8Lang.Benchmarks.Benchmarks.CrossMode;
using Old8Lang.Compiler;
using Old8Lang.Interpreter;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Integration.Benchmarks;

/// <summary>
/// IL 强类型特化六个核心场景的粗分配预算，脚本与预期值直接取自跨模式基准目录。
/// </summary>
/// <remarks>
/// 基线为提交 aeaf559de 的 <c>--il-steady</c> 三次测量（Release，macOS Arm64，.NET 10），三次分配完全相同。
/// 预算只拦截数量级退化，不替代方案 A1~A3 的验收上限（4 KB、40 B/对象、C# 对照的 1.1 倍），后者仍由基准判定。
/// 除 ArithmeticLoop 外，预算都低于关闭特化时的分配，因此整体退回动态形态会使用例失败；
/// ArithmeticLoop 的动态形态同样不按迭代分配，预算只能发现新增的逐次装箱。
/// </remarks>
[Collection("Sequential")]
[Trait("Category", "PerformanceSmoke")]
public class IlTypedAllocationSmokeTests(ITestOutputHelper output)
{
    private const int WarmupIterations = 10;
    private const int MeasureIterations = 5;

    [Theory]
    [InlineData("ArithmeticLoop_50k", 16_000)] // 2,000 B；动态形态 1,800 B
    [InlineData("FunctionCall_8Args_30k", 16_000)] // 2,000 B；动态形态 26,161,800 B
    [InlineData("ObjectFieldAndMethod_20k", 16_000)] // 2,096 B；动态形态 5,442,544 B
    [InlineData("PolymorphicDispatch_10k", 16_000)] // 2,144 B；动态形态 11,763,160 B
    [InlineData("ObjectCreateAndField_10k", 2_000_000)] // 402,064 B；动态形态 11,121,864 B
    [InlineData("CollectionList_10k", 1_500_000)] // 504,456 B；动态形态 2,184,256 B，5 倍预算会漏掉退回动态
    public void CoreScenario_StaysWithinAllocationBudget(string name, long budget)
    {
        var scenario = CrossModeScenarioCatalog.GetCoreScenarios().Single(item => item.Name == name);

        var typed = MeasureAllocation(scenario, typedLowering: true);
        var dynamic = MeasureAllocation(scenario, typedLowering: false);

        output.WriteLine($"{name}: 特化 {typed:N0} B，动态 {dynamic:N0} B，预算 {budget:N0} B");
        Assert.True(typed < budget, $"{name} 分配 {typed:N0} B，预算 {budget:N0} B");
    }

    /// <summary>
    /// 对象创建场景按方案 A2 的 40 B/对象核对整次执行的分配，不扣除固定开销；
    /// 循环次数翻倍后的增量单独给出每个对象的大小，避免固定开销变化掩盖对象布局退化。
    /// </summary>
    [Fact]
    public void ObjectCreateAndField_StaysWithinFortyBytesPerObject()
    {
        const string loop = "runPoints(10000)";
        var scenario = CrossModeScenarioCatalog.GetCoreScenarios().Single(item => item.Name == "ObjectCreateAndField_10k");
        Assert.Equal(2, scenario.SourceCode.Split(loop).Length);
        var doubled = scenario with
        {
            SourceCode = scenario.SourceCode.Replace(loop, "runPoints(20000)", StringComparison.Ordinal),
            ExpectedResult = 200_010_000L
        };

        var total = MeasureAllocation(scenario, typedLowering: true);
        var perObject = (MeasureAllocation(doubled, typedLowering: true) - total) / 10_000.0;

        output.WriteLine($"整次执行 {total:N0} B，每个对象 {perObject:F2} B");
        Assert.True(total <= 40L * scenario.OperationsCount, $"整次执行分配 {total:N0} B，上限 400,000 B");
        Assert.InRange(perObject, 1, 39);
    }

    /// <summary>每次执行都核对结果；取多次执行的最小分配，排除一次性初始化，保留每次都发生的退化。</summary>
    private static long MeasureAllocation(CrossModeScenario scenario, bool typedLowering)
    {
        var interpreter = new LangInterpreter();
        var execute = Compiler.Compiler.Compile(
            interpreter.Build(scenario.SourceCode), $"{scenario.Name}.old8", interpreter,
            new CompilationOptions(UseCache: false, UseDiskCache: false, EnableTypedLowering: typedLowering));
        var result = new LangId(scenario.ResultVariable);

        var minimum = long.MaxValue;
        for (var index = 0; index < WarmupIterations + MeasureIterations; index++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            execute();
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(scenario.ExpectedResult, CrossModeScenarioCatalog.ConvertToInt64(interpreter.Manager.GetValue(result)));
            if (index >= WarmupIterations) minimum = Math.Min(minimum, allocated);
        }

        return minimum;
    }
}
