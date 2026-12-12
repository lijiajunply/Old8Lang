using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 函数、Lambda、闭包、装饰器、泛型与扩展方法语法族（SYN-FN-001..006）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class FunctionsConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-N1",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:normal", "SYN-FN-001:named_and_default_args", "SYN-FN-001:params_varargs", "SYN-FN-001:discard_param", "SYN-FN-001:recursion"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func greet(name:string, prefix: "Hi") -> string {
                    return prefix + ", " + name
                }
                func sum(params nums:array<int>) -> int {
                    total <- 0
                    for n in nums { total <- total + n }
                    return total
                }
                func keepSecond(_:int, b:int) -> int { return b }
                func fact(n:int) -> int {
                    if n <= 1 { return 1 }
                    return n * fact(n - 1)
                }
                a <- greet("Alice")
                b <- greet(prefix: "Hello", name: "Bob")
                c <- sum()
                d <- sum(1, 2, 3, 4)
                e <- keepSecond(111, 22)
                f <- fact(5)
                PrintLine($"{a}|{b}|{c}|{d}|{e}|{f}")
                """,
            ObservedGlobals = ["a", "f"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "Hi, Alice|Hello, Bob|0|10|22|120\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.String("Hi, Alice"),
                    ["f"] = ObservedValue.Int(120)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-E1",
            FeatureIds = ["SYN-FN-001"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                func broken(a:int {
                    return a
                }
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-N1",
            FeatureIds = ["SYN-FN-002"],
            ScenarioIds = ["SYN-FN-002:normal", "SYN-FN-002:expr_and_block_body", "SYN-FN-002:higher_order_pass_return"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                twice <- (n:int) -> n * 2
                add <- (a:int, b:int) -> { return a + b }
                apply <- (f:object, x:int) -> f(x)
                r1 <- twice(21)
                r2 <- apply(twice, 5)
                r3 <- apply((n:int) -> n + 1, 9)
                s <- add(a: 2, b: 3)
                PrintLine($"{r1},{r2},{r3},{s}")
                """,
            ObservedGlobals = ["r1", "s"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "42,10,10,5\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r1"] = ObservedValue.Int(42),
                    ["s"] = ObservedValue.Int(5)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-003-CAPTURE-REGRESSION",
            FeatureIds = ["SYN-FN-003"],
            ScenarioIds = ["SYN-FN-003:read_capture"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func makeAdder(n:int) -> function {
                    return (x:int) -> x + n
                }
                add5 <- makeAdder(5)
                result <- add5(10)
                """,
            ObservedGlobals = ["result"],
            CommonExpectation = ModeExpectation.Success(
                globals: new Dictionary<string, ObservedValue>
                {
                    ["result"] = ObservedValue.Int(15)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-003-N1",
            FeatureIds = ["SYN-FN-003"],
            ScenarioIds = ["SYN-FN-003:normal", "SYN-FN-003:read_capture", "SYN-FN-003:param_capture"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                func makeCounter(start:int) -> object {
                    count <- start
                    return () -> {
                        count <- count + 1
                        return count
                    }
                }
                counter <- makeCounter(10)
                a <- counter()
                b <- counter()
                other <- makeCounter(100)
                c <- other()
                func paramCapture(seed:int) -> object {
                    return (delta:int) -> seed + delta
                }
                addSeed <- paramCapture(7)
                d <- addSeed(3)
                PrintLine($"{a},{b},{c},{d}")
                """,
            ObservedGlobals = ["a", "b", "c", "d"],
            CommonExpectation = ModeExpectation.Success(stdout: "11,12,101,10\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-004-N1",
            FeatureIds = ["SYN-FN-004"],
            ScenarioIds = ["SYN-FN-004:normal", "SYN-FN-004:parameterized_decorator", "SYN-FN-004:stacked_order"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func multiply(factor) {
                    return (f) -> {
                        return (x) -> {
                            return f(x) * factor
                        }
                    }
                }
                func plusOne(f) {
                    return (x) -> f(x) + 1
                }
                @multiply(factor: 3)
                @plusOne
                func value(x:int) -> int { return x }
                r <- value(5)
                PrintLine(r)
                """,
            ObservedGlobals = ["r"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "18\n",
                globals: new Dictionary<string, ObservedValue> { ["r"] = ObservedValue.Int(18) })
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-005-N1",
            FeatureIds = ["SYN-FN-005"],
            ScenarioIds = ["SYN-FN-005:normal", "SYN-FN-005:explicit_type_args", "SYN-FN-005:inferred_type_args"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func identity<T>(value: T) -> T { return value }
                func firstOf<T>(items:list<T>) -> T { return items[0] }
                a <- identity(42)
                b <- identity("ok")
                c <- identity<int>(7)
                d <- firstOf<int>({1, 2, 3})
                PrintLine($"{a},{b},{c},{d}")
                """,
            ObservedGlobals = ["a", "b", "d"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "42,ok,7,1\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.Int(42),
                    ["b"] = ObservedValue.String("ok"),
                    ["d"] = ObservedValue.Int(1)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-006-N1",
            FeatureIds = ["SYN-FN-006"],
            ScenarioIds = ["SYN-FN-006:normal", "SYN-FN-006:builtin_and_user_type"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                extension int {
                    func doubled() -> int {
                        return this * 2
                    }
                }
                extension string {
                    func shout() -> string {
                        return this + "!"
                    }
                }
                a <- 21
                b <- "hi"
                PrintLine($"{a.doubled()},{b.shout()}")
                """,
            ObservedGlobals = ["a", "b"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "42,hi!\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.Int(21),
                    ["b"] = ObservedValue.String("hi")
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-E2",
            FeatureIds = ["SYN-FN-001"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-FN-001:missing_extra_duplicate_arg_negative"],
            // 缺参报错三模式错误码一致，消息措辞不同，仅断言公共片段；多传/重名参数的差异见 changes/Todo.md。
            SourceCode = """
                func greet(name:string) -> string { return "Hi " + name }
                PrintLine(greet())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ARGUMENT_ERROR",
                messageContains: ["参数错误", "greet"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // IL 在编译期校验实参数量（错误码一致，阶段提前到 Compile）。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "ARGUMENT_ERROR",
                    messageContains: ["参数错误", "greet"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-N2",
            FeatureIds = ["SYN-FN-002"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-FN-002:discard_param"],
            SourceCode = """
                p <- (_, _) -> 42
                q <- (_:int) -> 41
                PrintLine(p(1, 2).ToStr() + "," + q(9).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "42,41\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-003-N2",
            FeatureIds = ["SYN-FN-003"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-FN-003:nested_closure_isolation"],
            SourceCode = """
                func outer() -> object {
                    a <- 1
                    return (b:int) -> {
                        return (c:int) -> a + b + c
                    }
                }
                f1 <- outer()
                g1 <- f1(10)
                g2 <- f1(20)
                PrintLine(g1(100).ToStr() + "," + g2(100).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "111,121\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-003-N3",
            FeatureIds = ["SYN-FN-003"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-FN-003:writeback_local_and_global", "SYN-FN-003:loop_capture_per_iteration"],
            SourceCode = """
                g <- 0
                func bumpGlobal() -> object {
                    return () -> {
                        g <- g + 1
                        return g
                    }
                }
                f <- bumpGlobal()
                a <- f()
                b <- f()
                fs <- {}
                for i <- 1, i <= 2, i++ {
                    fs.Add((x:int) -> x + i)
                }
                PrintLine($"{a},{b},{g},{fs[0](0)},{fs[1](0)}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,2,2,1,2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-004-N2",
            FeatureIds = ["SYN-FN-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-FN-004:return_type_transform"],
            SourceCode = """
                func tag(f) {
                    return (x:int) -> "v:" + f(x).ToStr()
                }
                @tag
                func num(x:int) -> int { return x + 1 }
                PrintLine(num(2))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "v:3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-004-N3",
            FeatureIds = ["SYN-FN-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-FN-004:async_decorator"],
            SourceCode = """
                func identity(f) { return f }
                @identity
                async func af(x:int) -> int { return x + 1 }
                PrintLine((await af(2)).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-005-N2",
            FeatureIds = ["SYN-FN-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-FN-005:nullable_type_param"],
            SourceCode = """
                func maybe<T>(v: T?) -> T? { return v }
                a <- maybe<int>(5)
                PrintLine(a.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "5\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-005-N3",
            FeatureIds = ["SYN-FN-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-FN-005:constraint_satisfaction_and_failure"],
            // 仅覆盖约束满足路径；违反约束的错误形态三模式不一致（见 changes/Todo.md）。
            SourceCode = """
                class C {
                    x <- 7
                }
                func passRef<T>(v:T) -> T where T: class {
                    return v
                }
                func passVal<T>(v:T) -> T where T: struct {
                    return v
                }
                c <- passRef<C>(C())
                PrintLine(c.x.ToStr() + "," + passVal<int>(5).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "7,5\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-005-N4",
            FeatureIds = ["SYN-FN-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-FN-005:forwarding_type_param"],
            SourceCode = """
                func firstOf<T>(items:list<T>) -> T { return items[0] }
                func wrap<T>(items:list<T>) -> T { return firstOf<T>(items) }
                PrintLine(wrap<int>({4, 5}).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "4\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-006-N2",
            FeatureIds = ["SYN-FN-006"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-FN-006:generic_extension_with_constraints"],
            SourceCode = """
                extension list<T: struct> {
                    func firstOr(fallback: T) -> T {
                        if this.Count() == 0 { return fallback }
                        return this[0]
                    }
                }
                PrintLine({1, 2}.firstOr(9).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void FunctionContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void FunctionSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
