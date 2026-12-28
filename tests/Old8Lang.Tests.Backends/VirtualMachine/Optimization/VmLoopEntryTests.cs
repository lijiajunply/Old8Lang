using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.VM;
using Old8Lang.Error;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

/// <summary>受限循环替换：入口位置、状态延续、错误一致性与安全拒绝。</summary>
public class VmLoopEntryTests
{
    private static VmJitPolicy Osr(int backEdges) =>
        VmTieringHarness.Adaptive(int.MaxValue, backEdges) with { ReplaceLoops = true };

    private static string Loop(string body) => $$"""
        func spin(n:int):int {
            sum:int <- 0
            i:int <- 0
            {{body}}
            return sum
        }
        result <- 0
        """;

    /// <summary>逐一改变达标时刻，使替换发生在循环的每个阶段；任何重放或漏执行都会改变结果。</summary>
    [Theory]
    [InlineData("while i < n { sum <- sum + i * 3; i <- i + 1 }")]
    [InlineData("while i < n { i <- i + 1\n if i % 3 == 0 { continue }\n if i > 40 { break }\n sum <- sum + i }")]
    [InlineData("while i < n { j:int <- 0\n while j < 7 { sum <- sum + i * j; j <- j + 1 }\n i <- i + 1 }")]
    [InlineData("while i < n { i <- i + 1\n if i == 45 { return sum }\n sum <- sum + 1 }")]
    [InlineData("while i < n { sum <- (sum * 31 + i) % 65521; i <- i + 1 }")]
    public void Replacement_ContinuesFromAnyIteration(string body)
    {
        var file = VmTieringHarness.Compile(Loop(body));
        var expected = VmTieringHarness.Start(file, VmJitPolicy.Off).Call(file, "spin", 50);
        for (var threshold = 1; threshold <= 40; threshold++)
        {
            var vm = VmTieringHarness.Start(file, Osr(threshold));
            Assert.Equal(expected, vm.Call(file, "spin", 50));
            Assert.Equal(1, vm.GetJitSnapshot().LoopEntries);
        }
    }

    /// <summary>非溢出的混合类型（整数、浮点、布尔）在替换前后逐阈值结果一致，并核对实际循环入口次数。</summary>
    [Fact]
    public void Replacement_KeepsMixedKinds()
    {
        var file = VmTieringHarness.Compile("""
            func grow(n:int) {
                value <- 1
                scale <- 1.5
                flag <- false
                i:int <- 0
                while i < n {
                    if i < 30 { value <- value * 2 }
                    scale <- value + scale
                    flag <- i % 2 == 0
                    i <- i + 1
                }
                if n == 50 { return scale }
                if n == 51 { return flag }
                return value
            }
            result <- 0
            """);
        int[] thresholds = [1, 29, 30, 31, 32, 33, 45, 50, 51];
        foreach (var count in new[] { 50, 51, 52 })
        {
            var expected = VmTieringHarness.Start(file, VmJitPolicy.Off).Call(file, "grow", count);
            var entries = new List<int>();
            foreach (var threshold in thresholds)
            {
                var vm = VmTieringHarness.Start(file, Osr(threshold));
                Assert.Equal(expected, vm.Call(file, "grow", count));
                var actual = vm.GetJitSnapshot().LoopEntries;
                entries.Add(actual);
                Assert.Equal(threshold <= count ? 1 : 0, actual);
            }

            Assert.Equal(string.Join(',', thresholds.Select(threshold => threshold <= count ? 1 : 0)),
                string.Join(',', entries));
        }
    }

    /// <summary>整数溢出在 Off 与各 OSR 阈值下抛出同样的 OverflowError，且复用虚拟机可继续执行。</summary>
    [Fact]
    public void Replacement_MatchesOverflowAndRecovers()
    {
        var file = VmTieringHarness.Compile("""
            func grow(n:int) {
                value <- 1
                scale <- 1.5
                flag <- false
                i:int <- 0
                while i < n {
                    if i < 40 { value <- value * 2 }
                    scale <- value + scale
                    flag <- i % 2 == 0
                    i <- i + 1
                }
                if n == 50 { return scale }
                if n == 51 { return flag }
                return value
            }
            result <- 0
            """);
        int[] thresholds = [1, 15, 29, 30, 31, 32, 45];
        foreach (var threshold in thresholds)
        {
            var off = VmTieringHarness.Start(file, VmJitPolicy.Off);
            var offFailure = Assert.Throws<OverflowError>(() => off.Call(file, "grow", 50));
            var vm = VmTieringHarness.Start(file, Osr(threshold));
            var failure = Assert.Throws<OverflowError>(() => vm.Call(file, "grow", 50));
            Assert.Equal(OverflowError.ErrorCode, "OVERFLOW_ERROR");
            Assert.Equal(OverflowError.ErrorCode, ((Old8Exception)failure).ErrorCode);
            Assert.Equal(((Old8Exception)offFailure).ErrorCode, ((Old8Exception)failure).ErrorCode);
            Assert.Equal(offFailure.Position.Line, failure.Position.Line);
            Assert.Equal(offFailure.Position.Column, failure.Position.Column);
            Assert.Equal(offFailure.OriginalMessage, failure.OriginalMessage);
            Assert.Contains("整数乘法", failure.OriginalMessage);

            // 溢出发生在第 31 次乘法（i == 30）之前回跳尚未达到阈值时，不能强行要求 OSR。
            var actual = vm.GetJitSnapshot().LoopEntries;
            Assert.Equal(threshold <= 30 ? 1 : 0, actual);

            // 异常离开后虚拟机仍可继续使用，结果与 Off 一致。
            Assert.Equal(off.Call(file, "grow", 5), vm.Call(file, "grow", 5));
        }
    }

    [Theory]
    [InlineData("while i < n { i <- i + 1; sum <- sum + 100 % (30 - i) }")]
    [InlineData("while i < n { i <- i + 1\n if i == 30 { sum <- \"text\" } }")]
    public void ErrorAfterReplacement_MatchesBytecode(string body)
    {
        var file = VmTieringHarness.Compile(Loop(body));
        var replaced = VmTieringHarness.Start(file, Osr(10));
        Assert.Equal(Error(VmTieringHarness.Start(file, VmJitPolicy.Off)), Error(replaced));
        Assert.Equal(1, replaced.GetJitSnapshot().LoopEntries);

        // 异常离开后虚拟机仍可继续使用。
        Assert.Equal(VmTieringHarness.Start(file, VmJitPolicy.Off).Call(file, "spin", 5), replaced.Call(file, "spin", 5));

        string Error(VM vm)
        {
            var failure = Assert.ThrowsAny<Old8Exception>(() => vm.Call(file, "spin", 50));
            return $"{failure.GetType().Name}|{failure.ErrorCode}|{failure.Position}|{failure.OriginalMessage}";
        }
    }

    /// <summary>含副作用或复杂控制流的循环保持字节码，且结果与副作用次数不变。</summary>
    [Theory]
    [InlineData("while i < n { i <- i + 1; touch(); sum <- sum + 1 }")]
    [InlineData("while i < n { i <- i + 1; hits <- hits + 1; sum <- sum + 1 }")]
    [InlineData("while i < n { i <- i + 1\n try { sum <- sum + 1 } finally { hits <- hits + 1 } }")]
    [InlineData("add <- (x:int) -> { return x + sum }\n while i < n { i <- i + 1; sum <- add(1) }")]
    [InlineData("items <- [1, 2, 3]\n while i < n { i <- i + 1; sum <- sum + items[i % 3] }")]
    [InlineData("text <- \"a\"\n while i < n { i <- i + 1; sum <- sum + 1 }")]
    public void UnsafeLoop_StaysInBytecode(string body)
    {
        var file = VmTieringHarness.Compile("hits <- 0\nfunc touch() { hits <- hits + 1 }\n" + Loop(body));
        var reference = VmTieringHarness.Start(file, VmJitPolicy.Off);
        var vm = VmTieringHarness.Start(file, Osr(5));
        Assert.Equal(reference.Call(file, "spin", 50), vm.Call(file, "spin", 50));
        Assert.Equal($"{reference.GetGlobalVariable("hits")}", $"{vm.GetGlobalVariable("hits")}");
        Assert.Equal(0, vm.GetJitSnapshot().LoopEntries);
        Assert.Equal(0, vm.GetJitSnapshot().CompileAttempts);
    }

    [Fact]
    public void AsyncLoop_StaysInBytecode()
    {
        var file = VmTieringHarness.Compile("""
            async func spin(n:int):int {
                i:int <- 0
                while i < n { i <- i + 1 }
                return i
            }
            result <- await spin(50)
            """);
        var vm = VmTieringHarness.Start(file, Osr(5));
        Assert.Equal("50", $"{vm.GetGlobalVariable("result")}");
        Assert.Equal(0, vm.GetJitSnapshot().LoopEntries);
    }

    [Fact]
    public void FailedOrDisabledReplacement_ContinuesInBytecode()
    {
        var file = VmTieringHarness.Compile(Loop("while i < n { sum <- sum + i; i <- i + 1 }"));
        var failing = Osr(5) with { BeforeBuild = static _ => throw new InvalidOperationException("注入") };
        foreach (var (policy, attempts) in new[]
                 {
                     (failing, 1), (Osr(5) with { DenyDynamicCode = true }, 0), (Osr(5) with { ObserveOnly = true }, 0),
                     (Osr(5) with { MaxInstructionsPerBuild = 1 }, 1), (Osr(5) with { ReplaceLoops = false }, 0)
                 })
        {
            var vm = VmTieringHarness.Start(file, policy);
            Assert.Equal(1_225, vm.Call(file, "spin", 50));
            Assert.Equal(attempts, vm.GetJitSnapshot().CompileAttempts);
            Assert.Equal(0, vm.GetJitSnapshot().LoopEntries);
        }

        Assert.False(VmJitPolicy.Default.ReplaceLoops);
        Assert.False(VmJitPolicy.Adaptive.ReplaceLoops);
    }

    [Fact]
    public void RecursiveFrames_KeepTheirOwnLocals()
    {
        var file = VmTieringHarness.Compile("""
            func outer(n:int):int {
                a <- count(n)
                b <- count(n + 1)
                return a * 1000 + b
            }
            func count(n:int):int {
                i:int <- 0
                while i < n { i <- i + 1 }
                return i
            }
            result <- 0
            """);
        var vm = VmTieringHarness.Start(file, Osr(5));
        Assert.Equal(50_051, vm.Call(file, "outer", 50));
        Assert.Equal(1, vm.GetJitSnapshot().LoopEntries);
        Assert.Equal(FunctionTier.Tier1, vm.GetJitSnapshot().Find("count")!.Tier);
    }

    [Fact]
    public void WithSharing_LaterVmsUseWholeFunctionDelegate()
    {
        var file = VmTieringHarness.Compile(Loop("while i < n { sum <- sum + i; i <- i + 1 }"));
        var policy = Osr(5) with { ShareTier1 = true };
        (int Entries, int Attempts, int Adoptions)[] expected = [(1, 1, 0), (0, 1, 0), (0, 0, 1)];
        foreach (var step in expected)
        {
            var vm = VmTieringHarness.Start(file, policy);
            Assert.Equal(1_225, vm.Call(file, "spin", 50));
            var snapshot = vm.GetJitSnapshot();
            Assert.Equal(step, (snapshot.LoopEntries, snapshot.CompileAttempts, snapshot.SharedAdoptions));
        }
    }
}
