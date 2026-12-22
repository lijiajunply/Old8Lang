using System.Diagnostics;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Performance;

/// <summary>
/// T18 深递归用例的受控执行体：在显式栈容量的专用线程上运行 deep(120)。
///
/// 实测（macOS arm64，net10.0）：深度 120 需要超过 1MB、不超过 2MB 的线程栈
/// （256KB/512KB/1MB 均栈溢出，2MB/4MB/8MB/16MB 正常，耗时约 27–36ms）。
/// xUnit 工作线程默认栈约 1MB，会直接栈溢出并终止测试宿主，因此：
/// 1. 本用例按性能档运行，自身固定用 16MB 专用线程（实测下限的 8 倍）；
/// 2. 性能用例 <c>VMEdgePerformanceTests.Edge_DeepRecursion_CompletesAndReturnsExpected</c>
///    还会把本用例放到独立子进程执行，父测试只断言子进程退出码，避免宿主崩溃。
/// 本隔离只修测试执行边界，不代表 VM 引擎已降低每语言调用的栈开销。
/// </summary>
[Trait("Category", "Performance")]
public class VmDeepRecursionChildTests
{
    internal const int DedicatedStackBytes = 16 * 1024 * 1024;
    internal const int RecursionDepth = 120;

    internal const string SourceCode = """
        func deep(n:int) -> int {
            if n <= 0 {
                return 0
            }
            return 1 + deep(n - 1)
        }

        result <- deep(120)
        """;

    [Fact]
    public void DeepRecursion_OnDedicatedStackThread_ReturnsExpectedUnderThreshold()
    {
        object? result = null;
        Exception? failure = null;
        var elapsed = TimeSpan.Zero;

        var thread = new Thread(() =>
        {
            try
            {
                var sw = Stopwatch.StartNew();
                var bytecodeFile = CompileHelper.CompileToBytecode(SourceCode);
                var vm = new VM(bytecodeFile);
                vm.Execute();
                sw.Stop();
                elapsed = sw.Elapsed;
                result = vm.GetGlobalVariable("result");
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                failure = ex;
            }
        }, DedicatedStackBytes);

        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)),
            $"深度 {RecursionDepth} 的递归在 {DedicatedStackBytes / 1024 / 1024}MB 专用栈线程上超时");

        Assert.Null(failure);
        Assert.Equal(RecursionDepth, GetIntValue(result));
        Assert.True(elapsed.TotalSeconds < 3,
            $"Deep recursion took {elapsed.TotalSeconds:F2}s, expected < 3s");
    }

    private static int GetIntValue(object? value)
    {
        return value switch
        {
            int i => i,
            long l => (int)l,
            AST.Expression.Value.IntLangValue ilv => ilv.Value,
            _ => Convert.ToInt32(value)
        };
    }
}
