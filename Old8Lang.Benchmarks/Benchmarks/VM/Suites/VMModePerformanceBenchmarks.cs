using BenchmarkDotNet.Attributes;
using Old8Lang.Benchmarks.Benchmarks.VM.Base;
using Old8Lang.Bytecode;

namespace Old8Lang.Benchmarks.Benchmarks.VM.Suites;

/// <summary>
/// VM 模式性能基准
/// </summary>
public class VMModePerformanceBenchmarks : VMBenchmarkBase
{
    private const string ArithmeticLoopCode = @"
sum <- 0
for i <- 0, i < 50000, i <- i + 1 {
    sum <- sum + i
}
";

    private const string DenseFunctionCallCode = @"
func add(a:int, b:int) -> int {
    return a + b
}

sum <- 0
for i <- 0, i < 30000, i <- i + 1 {
    sum <- add(sum, i)
}
";

    private const string DefaultAndNamedArgsCode = @"
func format(name:string, age:int, prefix: ""User"") -> string {
    return prefix + "":"" + name + "":"" + age.ToStr()
}

result <- """"
for i <- 0, i < 10000, i <- i + 1 {
    result <- format(age: i, name: ""A"", prefix: ""U"")
}
";

    private const string ObjectFieldAndMethodCallCode = @"
class Counter {
    public value:int <- 0
    public func add(delta:int) -> int {
        this.value <- this.value + delta
        return this.value
    }
}

func run(n:int) -> int {
    c <- Counter()
    i <- 0
    while i < n {
        c.add(1)
        i <- i + 1
    }
    return c.value
}

result <- run(20000)
";

    private BytecodeFile _arithmeticLoopBytecode = null!;
    private BytecodeFile _denseFunctionCallBytecode = null!;
    private BytecodeFile _defaultAndNamedArgsBytecode = null!;
    private BytecodeFile _objectFieldAndMethodCallBytecode = null!;

    [GlobalSetup]
    public void Setup()
    {
        _arithmeticLoopBytecode = CompileToBytecode(ArithmeticLoopCode);
        _denseFunctionCallBytecode = CompileToBytecode(DenseFunctionCallCode);
        _defaultAndNamedArgsBytecode = CompileToBytecode(DefaultAndNamedArgsCode);
        _objectFieldAndMethodCallBytecode = CompileToBytecode(ObjectFieldAndMethodCallCode);
    }

    [Benchmark(Description = "VM_ArithmeticLoop", Baseline = true)]
    public long ArithmeticLoop()
    {
        return ExecuteAndAssertGlobalInt(_arithmeticLoopBytecode, "sum", 1_249_975_000L);
    }

    [Benchmark(Description = "VM_DenseFunctionCall")]
    public long DenseFunctionCall()
    {
        return ExecuteAndAssertGlobalInt(_denseFunctionCallBytecode, "sum", 449_985_000L);
    }

    [Benchmark(Description = "VM_DefaultAndNamedArgs")]
    public void DefaultAndNamedArgs()
    {
        ExecuteBytecode(_defaultAndNamedArgsBytecode);
    }

    [Benchmark(Description = "VM_ObjectFieldAndMethodCall")]
    public long ObjectFieldAndMethodCall()
    {
        return ExecuteAndAssertGlobalInt(_objectFieldAndMethodCallBytecode, "result", 20_000L);
    }
}
