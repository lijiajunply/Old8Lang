using System.Text;
using Old8Lang.Benchmarks.Benchmarks.CrossMode;

namespace Old8Lang.Benchmarks.Benchmarks.VM.Tiering;

/// <summary>分层策略测量负载：<see cref="Entry"/> 可在同一虚拟机内以 <see cref="Argument"/> 反复调用。</summary>
/// <param name="Holdout">保留验证负载，不得用于选择阈值。</param>
internal sealed record VmTieringScenario(
    string Name,
    string Source,
    string Entry,
    int Argument,
    long Expected,
    bool Holdout = false);

/// <summary>VM 分层策略的调参负载与保留负载。</summary>
internal static class VmTieringScenarioCatalog
{
    public static IReadOnlyList<VmTieringScenario> All { get; } = [.. BuildAll()];

    private static IEnumerable<VmTieringScenario> BuildAll()
    {
        yield return Loop("ArithmeticLoop_10", 10);
        yield return Loop("ArithmeticLoop_50k", 50_000);
        yield return FromCrossMode("FunctionCall_8Args_30k", "runCalls", 30_000);
        yield return FromCrossMode("ObjectFieldAndMethod_20k", "runObj", 20_000);
        yield return FromCrossMode("PolymorphicDispatch_10k", "runPoly", 10_000);
        yield return SmallCalls(10);
        yield return SmallCalls(40);
        foreach (var types in (int[])[1, 2, 4, 5, 8, 16])
        {
            yield return Polymorphic(types);
        }

        yield return MonomorphicInlined();

        yield return FromCrossMode("ObjectCreateAndField_10k", "runPoints", 10_000, holdout: true);
        yield return FromCrossMode("CollectionList_10k", "runList", 10_000, holdout: true);
        yield return Loop("SingleLongLoop_1M", 60_000, repeat: 16, holdout: true);
        yield return ClosureWriteBack();
        yield return ExceptionDense();
        yield return FunctionFanOut();
        yield return ReceiverPhases();
    }

    private static VmTieringScenario Loop(string name, int n, int repeat = 1, bool holdout = false)
    {
        // repeat > 1 时用外层循环放大迭代总数，保证累加值不越过 Int32。
        var source = $$"""
            func sumLoop(n:int):int {
                total:int <- 0
                round:int <- 0
                while round < {{repeat}} {
                    sum:int <- 0
                    i:int <- 0
                    while i < n {
                        sum <- sum + i
                        i <- i + 1
                    }
                    total <- sum
                    round <- round + 1
                }
                return total
            }
            result:int <- sumLoop({{n}})
            """;
        if (repeat == 1)
        {
            source = $$"""
                func sumLoop(n:int):int {
                    sum:int <- 0
                    i:int <- 0
                    while i < n {
                        sum <- sum + i
                        i <- i + 1
                    }
                    return sum
                }
                result:int <- sumLoop({{n}})
                """;
        }

        return new VmTieringScenario(name, source, "sumLoop", n, (long)n * (n - 1) / 2, holdout);
    }

    private static VmTieringScenario FromCrossMode(string name, string entry, int argument, bool holdout = false)
    {
        var scenario = CrossModeScenarioCatalog.GetCoreScenarios().Single(candidate => candidate.Name == name);
        return new VmTieringScenario(name, scenario.SourceCode, entry, argument, scenario.ExpectedResult, holdout);
    }

    private static VmTieringScenario SmallCalls(int calls) => new(
        $"SmallCalls_{calls}",
        $$"""
        func step(a:int, b:int):int {
            r:int <- a
            j:int <- 0
            while j < 3 {
                r <- r + b
                j <- j + 1
            }
            return r
        }
        func runSmall(n:int):int {
            sum:int <- 0
            i:int <- 0
            while i < n {
                sum <- step(sum, i)
                i <- i + 1
            }
            return sum
        }
        result:int <- runSmall({{calls}})
        """,
        "runSmall",
        calls,
        3L * calls * (calls - 1) / 2);

    private static VmTieringScenario Polymorphic(int types)
    {
        const int iterations = 9_600;
        var source = new StringBuilder("""
            class Shape {
                public func score(x:int):int {
                    return x
                }
            }

            """);
        var build = new StringBuilder();
        for (var k = 0; k < types; k++)
        {
            source.AppendLine($$"""
                class K{{k}} : Shape {
                    public func score(x:int):int {
                        return x + {{k}}
                    }
                }
                """);
            build.AppendLine($"    items.Add(K{k}())");
        }

        source.AppendLine($$"""
            func runMany(n:int):int {
                items:list <- {}
            {{build}}
                sum:int <- 0
                i:int <- 0
                while i < n {
                    s <- items[i % {{types}}]
                    sum <- sum + s.score(i)
                    i <- i + 1
                }
                return sum
            }
            result:int <- runMany({{iterations}})
            """);
        long expected = 0;
        for (var i = 0; i < iterations; i++)
        {
            expected += i + i % types;
        }

        return new VmTieringScenario($"Polymorphic_{types}Types", source.ToString(), "runMany", iterations, expected);
    }

    /// <summary>
    /// 与 Polymorphic_1Types 同算法，但接收者类型可静态得知而走现有带保护内联；
    /// 两者之差即按反馈做单态特化的收益上限。
    /// </summary>
    private static VmTieringScenario MonomorphicInlined() => new(
        "Monomorphic_StaticInline",
        """
        class K0 {
            public func score(x:int):int {
                return x + 0
            }
        }
        func runMany(n:int):int {
            items:list <- {}
            items.Add(K0())
            k <- K0()
            sum:int <- 0
            i:int <- 0
            while i < n {
                s <- items[i % 1]
                sum <- sum + k.score(i)
                i <- i + 1
            }
            return sum
        }
        result:int <- runMany(9600)
        """,
        "runMany",
        9_600,
        9_600L * 9_599 / 2);

    private static VmTieringScenario ClosureWriteBack() => new(
        "ClosureWriteBack_10k",
        """
        func runCounter(n:int):int {
            count:int <- 0
            bump <- (d:int) -> {
                count <- count + d
                return count
            }
            i:int <- 0
            while i < n {
                bump(2)
                i <- i + 1
            }
            return count
        }
        result:int <- runCounter(10000)
        """,
        "runCounter",
        10_000,
        20_000,
        Holdout: true);

    private static VmTieringScenario ExceptionDense() => new(
        "ExceptionDense_1k",
        """
        func guard(x:int):int {
            try {
                if x % 2 == 0 {
                    throw "even"
                }
                return 1
            } catch e {
                return 2
            }
        }
        func runGuard(n:int):int {
            sum:int <- 0
            i:int <- 0
            while i < n {
                sum <- sum + guard(i)
                i <- i + 1
            }
            return sum
        }
        result:int <- runGuard(1000)
        """,
        "runGuard",
        1_000,
        1_500,
        Holdout: true);

    private static VmTieringScenario FunctionFanOut()
    {
        const int functions = 12;
        const int iterations = 600;
        var source = new StringBuilder();
        var calls = new StringBuilder();
        for (var k = 0; k < functions; k++)
        {
            source.AppendLine($$"""
                func leaf{{k}}(x:int):int {
                    acc:int <- x
                    j:int <- 0
                    while j < 2 {
                        acc <- acc + {{k}}
                        j <- j + 1
                    }
                    return acc
                }
                """);
            calls.AppendLine($"        sum <- sum + leaf{k}(i)");
        }

        source.AppendLine($$"""
            func runFan(n:int):int {
                sum:int <- 0
                i:int <- 0
                while i < n {
            {{calls}}
                    i <- i + 1
                }
                return sum
            }
            result:int <- runFan({{iterations}})
            """);
        long expected = 0;
        for (var i = 0; i < iterations; i++)
        {
            for (var k = 0; k < functions; k++)
            {
                expected += i + 2 * k;
            }
        }

        return new VmTieringScenario("FunctionFanOut_12x600", source.ToString(), "runFan", iterations, expected,
            Holdout: true);
    }

    private static VmTieringScenario ReceiverPhases()
    {
        const int iterations = 9_000;
        long expected = 0;
        for (var i = 0; i < iterations; i++)
        {
            expected += i + i / 1_000 % 3;
        }

        return new VmTieringScenario(
            "ReceiverPhases_9k",
            """
            class A { public func score(x:int):int { return x } }
            class B { public func score(x:int):int { return x + 1 } }
            class C { public func score(x:int):int { return x + 2 } }
            func runPhases(n:int):int {
                items:list <- {}
                items.Add(A())
                items.Add(B())
                items.Add(C())
                sum:int <- 0
                i:int <- 0
                left:int <- 1000
                which:int <- 0
                while i < n {
                    s <- items[which % 3]
                    sum <- sum + s.score(i)
                    i <- i + 1
                    left <- left - 1
                    if left == 0 {
                        left <- 1000
                        which <- which + 1
                    }
                }
                return sum
            }
            result:int <- runPhases(9000)
            """,
            "runPhases",
            iterations,
            expected,
            Holdout: true);
    }
}
