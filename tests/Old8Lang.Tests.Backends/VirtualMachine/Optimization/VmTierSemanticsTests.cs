using Old8Lang.Bytecode.VM;

namespace Old8Lang.Tests.Backends.VirtualMachine.Optimization;

/// <summary>以不使用编译委托的字节码执行为参照，核对各策略的可观察行为。</summary>
public class VmTierSemanticsTests
{
    public static TheoryData<string> CaseNames => [.. Cases.Keys];

    private static readonly Dictionary<string, string> Cases = new(StringComparer.Ordinal)
    {
        ["直接调用0到8参数"] = $$"""
            {{string.Join('\n', Enumerable.Range(0, 9).Select(DirectCallee))}}
            func run(n:int):int {
                sum:int <- 0
                i:int <- 0
                while i < n {
                    sum <- sum + {{string.Join(" + ", Enumerable.Range(0, 9).Select(DirectCall))}}
                    i <- i + 1
                }
                return sum
            }
            k:int <- 0
            result <- 0
            while k < 6 {
                result <- result + run(5)
                k <- k + 1
            }
            """,
        ["全局名称重绑定"] = """
            adder <- (x:int) -> { return x + 1 }
            other <- (x:int) -> { return x * 10 }
            func run(n:int):int {
                sum:int <- 0
                i:int <- 0
                while i < n {
                    sum <- sum + adder(i)
                    i <- i + 1
                }
                return sum
            }
            k:int <- 0
            while k < 5 { PrintLine(run(4)); k <- k + 1 }
            adder <- other
            result <- run(4) + run(4)
            """,
        ["闭包写回"] = """
            func make():int {
                c:int <- 0
                inc <- (d:int) -> {
                    c <- c + d
                    return c
                }
                i:int <- 0
                while i < 6 { inc(i); i <- i + 1 }
                return c
            }
            result <- make() + make() + make() + make()
            """,
        ["整数溢出"] = """
            func grow(x:int):int {
                x <- x * 2
                return x
            }
            v:int <- 1
            result <- 0
            i:int <- 0
            while i < 40 { v <- grow(v); result <- i; i <- i + 1 }
            """,
        ["参数类型错误"] = """
            func inner(x:int):int {
                r:int <- 0
                k:int <- 0
                while k < 2 { r <- r + x; k <- k + 1 }
                return r
            }
            func outer(flag:int):int {
                PrintLine(flag)
                values:list <- {1, 2, 3, 4, "bad"}
                return inner(values[flag])
            }
            result <- 0
            i:int <- 0
            while i < 5 { result <- outer(i); i <- i + 1 }
            """,
        ["返回类型错误"] = """
            func pick(i:int):int {
                values:list <- {1, 2, 3, 4, "bad"}
                return values[i]
            }
            func outer(i:int):int { return pick(i) }
            result <- 0
            i:int <- 0
            while i < 5 { result <- outer(i); PrintLine(i); i <- i + 1 }
            """,
        ["业务异常与副作用次数"] = """
            hits:int <- 0
            func boom(x:int):int {
                hits <- hits + 1
                if x > 3 { throw "stop" }
                return x
            }
            func outer(x:int):int {
                before:int <- hits
                r:int <- boom(x)
                return r + before
            }
            i:int <- 0
            total:int <- 0
            while i < 8 {
                try { total <- total + outer(i) } catch e { PrintLine("caught", i) }
                i <- i + 1
            }
            result <- hits * 1000 + total
            """,
        ["规约"] = """
            func checked(x:int):int
                requires { x < 4 }
                ensures { result >= x }
            {
                return x + 1
            }
            func outer(x:int):int { return checked(x) }
            result <- 0
            i:int <- 0
            while i < 5 { result <- outer(i); i <- i + 1 }
            """,
        ["规约方法"] = """
            class Gate {
                public func pass(x:int):int
                    requires { x < 4 }
                {
                    return x + 1
                }
            }
            func outer(x:int):int {
                g <- Gate()
                return g.pass(x)
            }
            result <- 0
            i:int <- 0
            while i < 5 { result <- outer(i); i <- i + 1 }
            """,
        ["类型不变量"] = """
            class Level {
                private v:int <- 0
                invariant { this.v < 4 }
                public func raise():int {
                    this.v <- this.v + 1
                    return this.v
                }
            }
            func bump(l:Level):int { return l.raise() }
            func fresh():int {
                l <- Level()
                l.raise()
                l.raise()
                l.raise()
                return l.raise()
            }
            l:Level <- Level()
            result <- 0
            i:int <- 0
            while i < 3 { result <- bump(l); i <- i + 1 }
            i <- 0
            while i < 3 {
                try { fresh() } catch e { result <- result + 10 }
                i <- i + 1
            }
            """,
        ["具名函数重绑定"] = """
            func small(x:int):int {
                r:int <- 0
                turn:int <- 0
                while turn < 2 { r <- r + x; turn <- turn + 1 }
                return r
            }
            func large(x:int):int {
                r:int <- 0
                turn:int <- 0
                while turn < 9 { r <- r + x; turn <- turn + 1 }
                return r
            }
            func run(n:int):int {
                s:int <- 0
                i:int <- 0
                while i < n { s <- s + small(i); i <- i + 1 }
                return s
            }
            k:int <- 0
            while k < 5 { PrintLine(run(4)); k <- k + 1 }
            small <- large
            result <- run(4) * 1000 + run(4)
            """,
        ["函数类型形参与可空形参"] = """
            func apply(f:(int) -> int, x:int):int {
                g <- f
                return g(x)
            }
            func label(s:string, n:int?):string {
                if n == null { return s }
                return s + n.ToStr()
            }
            func run(i:int):string {
                a:int <- apply((x:int) -> { return x + 1 }, i)
                return label("v", a) + label("w", null)
            }
            result <- ""
            i:int <- 0
            while i < 5 { result <- result + run(i); i <- i + 1 }
            result <- result + label(1, 2)
            """,
        ["形参函数签名附着到实参"] = """
            func apply(f:(int) -> int, bad:int):int {
                total:int <- 0
                left:int <- 2
                while left > 0 { total <- total + f(left); left <- left - 1 }
                while bad == 1 { return f("text") }
                return total
            }
            func run(bad:int):int { return apply((x) -> { return 1 }, bad) }
            result <- 0
            i:int <- 0
            while i < 5 { result <- result + run(0); i <- i + 1 }
            run(1)
            """,
        ["递归"] = """
            func fib(n:int):int {
                if n < 2 { return n }
                return fib(n - 1) + fib(n - 2)
            }
            result <- fib(12)
            """,
        ["互递归"] = """
            func even(n:int):int {
                while n == 0 { return 1 }
                return odd(n - 1)
            }
            func odd(n:int):int {
                while n == 0 { return 0 }
                return even(n - 1)
            }
            result <- even(20) * 10 + odd(20)
            """,
        ["覆盖与重载"] = """
            class Base {
                public func tag(x:int):string { return "base-int" }
                public func tag(x:string):string { return "base-string" }
                public func name():string { return "base" }
            }
            class Derived : Base {
                public func name():string { return "derived" }
            }
            func describe(o:Base, i:int):string {
                if i % 2 == 0 { return o.name() + o.tag(i) }
                return o.name() + o.tag("s")
            }
            b:Base <- Base()
            d:Base <- Derived()
            result <- ""
            i:int <- 0
            while i < 6 {
                result <- result + describe(b, i) + describe(d, i)
                i <- i + 1
            }
            """,
        ["私有方法越权"] = """
            class Safe {
                private func secret():int { return 7 }
                public func open():int { return this.secret() }
            }
            func inside(s:Safe):int { return s.open() }
            func outside(x:int, s:Safe):int { return s.secret() }
            s:Safe <- Safe()
            i:int <- 0
            result <- 0
            while i < 5 { result <- result + inside(s); i <- i + 1 }
            i <- 0
            while i < 5 {
                try { outside(1, s) } catch e { result <- result + 100 }
                i <- i + 1
            }
            outside(1, s)
            """,
        ["接收者由单态变多态再恢复"] = $$"""
            {{string.Join('\n', Enumerable.Range(0, 6).Select(k => $$"""
                class T{{k}} {
                    public seen:int <- 0
                    public func hit(x:int):int {
                        this.seen <- this.seen + 1
                        return x + {{k}}
                    }
                }
                """))}}
            evaluations:int <- 0
            func arg(x:int):int { evaluations <- evaluations + 1; return x }
            func drive(items:list, n:int, spread:int):int {
                sum:int <- 0
                i:int <- 0
                while i < n {
                    target <- items[i % spread]
                    sum <- sum + target.hit(arg(i))
                    i <- i + 1
                }
                return sum
            }
            items:list <- {T0(), T1(), T2(), T3(), T4(), T5()}
            result <- ""
            k:int <- 0
            phases:list <- {1, 1, 2, 6, 6, 1, 1}
            while k < 7 {
                result <- result + drive(items, 12, phases[k]).ToStr() + ","
                k <- k + 1
            }
            result <- result + evaluations.ToStr() + "," + items[0].seen.ToStr() + "," + items[5].seen.ToStr()
            """,
        ["方法内抛错不重放"] = """
            class Meter {
                public count:int <- 0
                public func step(limit:int):int {
                    this.count <- this.count + 1
                    if this.count > limit { throw "limit" }
                    return this.count
                }
            }
            func drive(m:Meter, limit:int):int { return m.step(limit) }
            m:Meter <- Meter()
            i:int <- 0
            caught:int <- 0
            while i < 10 {
                try { drive(m, 6) } catch e { caught <- caught + 1 }
                i <- i + 1
            }
            result <- m.count * 100 + caught
            """,
        ["循环内finally与continue"] = """
            func scan(n:int):int {
                cleanups:int <- 0
                sum:int <- 0
                i:int <- 0
                while i < n {
                    i <- i + 1
                    try {
                        if i % 3 == 0 { continue }
                        sum <- sum + i
                    } finally {
                        cleanups <- cleanups + 1
                    }
                }
                return sum * 100 + cleanups
            }
            result <- 0
            k:int <- 0
            while k < 5 { result <- result + scan(7); k <- k + 1 }
            """
    };

    /// <summary>由解释器独立核对过的期望：<c>result</c> 终值，出错时附错误码。</summary>
    private static readonly Dictionary<string, string> Expected = new(StringComparer.Ordinal)
    {
        ["直接调用0到8参数"] = "6540",
        ["全局名称重绑定"] = "120",
        ["闭包写回"] = "60",
        ["整数溢出"] = "29|OVERFLOW_ERROR",
        ["参数类型错误"] = "8|TYPE_ERROR",
        ["返回类型错误"] = "4|TYPE_ERROR",
        ["业务异常与副作用次数"] = "8012",
        ["规约"] = "4|PRECONDITION_ERROR",
        ["规约方法"] = "4|PRECONDITION_ERROR",
        ["类型不变量"] = "33",
        ["具名函数重绑定"] = "12012",
        ["函数类型形参与可空形参"] = "v1wv2wv3wv4wv5w|TYPE_ERROR",
        ["形参函数签名附着到实参"] = "10|TYPE_ERROR",
        ["递归"] = "144",
        ["互递归"] = "10",
        ["覆盖与重载"] = string.Concat(Enumerable.Repeat(
            "basebase-intderivedbase-intbasebase-stringderivedbase-string", 3)),
        ["私有方法越权"] = "535|ACCESS_VIOLATION_ERROR",
        ["接收者由单态变多态再恢复"] = "66,66,72,96,96,66,66,84,58,4",
        ["方法内抛错不重放"] = "1004",
        ["循环内finally与continue"] = "9535"
    };

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void EveryPolicy_MatchesPlainBytecode(string name)
    {
        var file = VmTieringHarness.Compile(Cases[name]);
        var expected = VmTieringHarness.Observe(VmTieringHarness.RoundTrip(file), VmJitPolicy.Off);
        var errorCode = expected.Error.Split('|').ElementAtOrDefault(1);
        Assert.Equal(Expected[name], errorCode is null ? expected.Result : $"{expected.Result}|{errorCode}");
        (string Name, VmJitPolicy Policy)[] policies =
        [
            ("eager", VmJitPolicy.Eager),
            ("adaptive 1", VmTieringHarness.Adaptive(1)),
            ("adaptive 2", VmTieringHarness.Adaptive(2)),
            ("adaptive 3/4", VmTieringHarness.Adaptive(3, 4)),
            ("tier 2", VmTieringHarness.Adaptive(1) with
            {
                Specialize = true, SpecializationMinSamples = 2, SpecializationWindow = 2,
                SpecializationCooldown = 2, GuardFailureWindow = 4, GuardFailureLimit = 2
            })
        ];
        Assert.All(policies, policy =>
            Assert.Equal(expected, VmTieringHarness.Observe(VmTieringHarness.RoundTrip(file), policy.Policy)));
    }

    private static string DirectCallee(int count)
    {
        var parameters = string.Join(", ", Enumerable.Range(0, count).Select(static i => $"p{i}:int"));
        var sum = string.Concat(Enumerable.Range(0, count).Select(static i => $" + p{i}"));
        // 循环体阻止内联，保证走直接调用路径。
        return $$"""
            func f{{count}}({{parameters}}):int {
                r:int <- 0
                j:int <- 0
                while j < 2 { r <- r + 1{{sum}}; j <- j + 1 }
                return r
            }
            """;
    }

    private static string DirectCall(int count) =>
        $"f{count}({string.Join(", ", Enumerable.Range(0, count).Select(static i => i == 0 ? "i" : i.ToString(System.Globalization.CultureInfo.InvariantCulture)))})";
}
