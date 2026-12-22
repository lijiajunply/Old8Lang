
namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler.Integration;

/// <summary>
/// 2026-11-28 IL 与跨模式缺陷修复回归测试：
/// - 表达式内部 await 提升
/// - IL object 操作数动态算术与循环回写
/// - IL 值类型变量在 catch 中赋异常时保留成功分支值
/// - 三模式线程异常口径统一
/// </summary>
public class IlAndCrossModeDefectsRegressionTests
{
    [Fact]
    public void IlAsync_AwaitInsideComplexExpressions_CompilesAndExecutesCorrectly()
    {
        var code = @"
async func fetch(n:int) -> int {
    await Task.Delay(5)
    return n * 10
}

async func compute() -> int {
    a <- 1 + await fetch(2)
    b <- (await fetch(3)) + (await fetch(4))
    arr <- [await fetch(1), await fetch(2)]
    d <- {""x"": await fetch(5)}
    flag <- true && ((await fetch(1)) == 10)
    if flag {
        return a + b + arr[0] + arr[1] + d[""x""]
    }
    return -1
}

res <- await compute()
Assert.Equal(171, res)
";
        Assert.Null(Record.Exception(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code)));
    }

    [Fact]
    public void IlDynamicArithmetic_ObjectOperandsAndLoopAccumulation_WorkCorrectly()
    {
        var code = @"
func process(v) {
    return v + 1
}

func combine(a, b) {
    return a + b
}

class Calc {
    func mul(a, b) {
        return a * b
    }
}

Assert.Equal(4.5, process(3.5))
Assert.Equal(11, process(10))
Assert.Equal(""ab"", combine(""a"", ""b""))
Assert.Equal(7.5, combine(2.5, 5))

c <- Calc()
Assert.Equal(7.5, c.mul(2.5, 3))

items <- {1, 2, 3, 4, 5}
sum <- 0
for item in items {
    sum <- sum + item
}
Assert.Equal(15, sum)
";
        Assert.Null(Record.Exception(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code)));
    }

    [Fact]
    public void IlCatchAssignment_ValueTypeLocalPreservedOnSuccessAndUpdatedOnCatch()
    {
        var code = @"
func runCase(shouldThrow:bool) -> object {
    x <- 1
    try {
        if shouldThrow {
            throw ""boom""
        }
        x <- x + 41
    } catch (e) {
        x <- e
    }
    return x
}

okVal <- runCase(false)
errVal <- runCase(true)
Assert.Equal(42, okVal)
Assert.Equal(""boom"", errVal)

// 仅在 try 前赋值、catch 内赋异常（try 内不赋值）的值类型变量也必须保留初值
y <- 7
try {
    z <- 1 + 1
} catch (e) {
    y <- e
}
Assert.Equal(7, y)
";
        Assert.Null(Record.Exception(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code)));
    }

    [Fact]
    public void ThreadJoinException_UnifiedAcrossInterpreterIlAndVm()
    {
        var code = @"
func failingTask() -> int {
    throw ""Task failed""
}

t <- spawn(failingTask)
t.Start()

caught <- """"
try {
    t.Join()
} catch (e) {
    caught <- e.ToStr()
}

Assert.Equal(""Task failed"", caught)
";
        // 1. 解释模式
        Assert.Equal("Task failed",
            MigratedConformanceBridge.Interpreter(code + "\nPrintLine(caught)").Trim());

        // 2. IL 模式
        Assert.Null(Record.Exception(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Il, code)));

        // 3. VM 模式
        Assert.Null(Record.Exception(() =>
            MigratedConformanceBridge.ThrowingRun(ExecutionMode.Vm, code)));
    }
}
