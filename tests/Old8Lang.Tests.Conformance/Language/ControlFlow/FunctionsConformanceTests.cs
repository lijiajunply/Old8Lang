using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;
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
                }),
            ProcessStateCleanup = () =>
            {
                InstanceMethodRegistry.Instance.UnregisterExtensionMethods(typeof(IntLangValue));
                InstanceMethodRegistry.Instance.UnregisterExtensionMethods(typeof(StringLangValue));
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-006-N3",
            FeatureIds = ["SYN-FN-006"],
            ScenarioIds = ["SYN-FN-006:method_resolution_precedence"],
            ScenarioKind = ScenarioKind.Normal,
            // Grammar §5.6：扩展方法优先级低于类型自身定义的方法，
            // 同名扩展不得覆盖内置原生方法；没有同名原生方法时扩展仍可调用。
            SourceCode = """
                extension string {
                    func ToStr() -> string {
                        return "ext"
                    }
                    func shout() -> string {
                        return this + "!"
                    }
                }
                a <- "x"
                PrintLine(a.ToStr() + "," + "hi".shout())
                """,
            ObservedGlobals = ["a"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "x,hi!\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.String("x")
                }),
            ProcessStateCleanup = () =>
                InstanceMethodRegistry.Instance.UnregisterExtensionMethods(typeof(StringLangValue))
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
            CaseId = "SYN-FN-003-N4",
            FeatureIds = ["SYN-FN-003"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-FN-003:normal", "SYN-FN-003:writeback_local_and_global"],
            SourceCode = """
                class Counter {
                    private count
                    func init() {
                        this.count <- 0
                    }
                    func createIncrementer() -> function {
                        return () -> {
                            this.count <- this.count + 1
                            return this.count
                        }
                    }
                    func getCount() -> int { return this.count }
                }
                counter <- Counter()
                incrementer <- counter.createIncrementer()
                a <- incrementer()
                b <- incrementer()
                c <- counter.getCount()
                PrintLine($"{a},{b},{c}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,2,2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-003-N5",
            FeatureIds = ["SYN-FN-003"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-FN-003:normal", "SYN-FN-003:read_capture"],
            SourceCode = """
                scale <- 3
                func namedScale(x:int) -> int { return x * scale }
                func applyTyped(f:(int) -> int, x:int) -> int { return f(x) }
                func wrapTyped(f:(int) -> int, bias:int) -> function { return (x:int) -> f(x) + bias }
                func wrapUntyped(f:function, bias:int) -> function { return (x:int) -> f(x) + bias }
                offset <- 4
                addOffset <- (x:int) -> x + offset
                a <- applyTyped(addOffset, 10)
                b <- applyTyped(namedScale, 10)
                w1 <- wrapTyped(addOffset, 1)
                w2 <- wrapUntyped(namedScale, 2)
                PrintLine($"{a},{b},{w1(10)},{w2(10)}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "14,30,15,32\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-003-N6",
            FeatureIds = ["SYN-FN-003"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-FN-003:normal", "SYN-FN-003:read_capture", "SYN-FN-003:writeback_local_and_global"],
            SourceCode = """
                total <- 10
                func readTotal() -> int { return total }
                func makeUpdater(step:int) -> function {
                    return (times:int) -> {
                        total <- total + step * times
                        return total
                    }
                }
                func makeNestedReader() -> function {
                    return () -> (delta:int) -> total + delta
                }
                inc2 <- makeUpdater(2)
                a <- inc2(3)
                b <- readTotal()
                total <- 100
                reader <- makeNestedReader()()
                c <- reader(5)
                d <- inc2(2)
                e <- readTotal()
                PrintLine($"{a},{b},{c},{d},{e}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "16,16,105,104,104\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-003-N7",
            FeatureIds = ["SYN-FN-003"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-FN-003:normal", "SYN-FN-003:read_capture"],
            SourceCode = """
                func map(list:list, transform:function) -> list {
                    result <- {}
                    i <- 0
                    while i < list.Count() {
                        result.Add(transform(list[i]))
                        i <- i + 1
                    }
                    return result
                }
                func createMapper(factor:int) -> function {
                    return (input:list) -> map(input, (x:int) -> x * factor)
                }
                func createArrayProcessor() -> function {
                    return (input:array) -> {
                        result <- {}
                        i <- 0
                        while i < input.Length {
                            value <- input[i]
                            if value > 0 {
                                result.Add(value * 2)
                            }
                            i <- i + 1
                        }
                        return result
                    }
                }
                doubler <- createMapper(2)
                tripler <- createMapper(3)
                input <- {1, 2, 3, 4}
                r1 <- doubler(input)
                r2 <- tripler(input)
                processor <- createArrayProcessor()
                r3 <- processor([1, -2, 3, -4, 5])
                PrintLine($"{r1},{r2},{r3}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "[2, 4, 6, 8],[3, 6, 9, 12],[2, 6, 10]\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-003-N8",
            FeatureIds = ["SYN-FN-003"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-FN-003:normal", "SYN-FN-003:read_capture", "SYN-FN-003:nested_closure_isolation"],
            SourceCode = """
                prefix <- "Hello"
                func createGreeter() -> function {
                    return (name:string) -> prefix + ", " + name
                }
                greeter <- createGreeter()
                s1 <- greeter("Alice")
                debugMode <- true
                func createLogger() -> function {
                    return (message:string) -> {
                        if debugMode { return "[DEBUG] " + message }
                        return message
                    }
                }
                logger <- createLogger()
                s2 <- logger("Test message")
                config <- {"prefix": "Mr", "suffix": "Jr"}
                func createNameFormatter() -> function {
                    return (first:string, last:string) -> config["prefix"] + ". " + first + " " + last + " " + config["suffix"]
                }
                formatter <- createNameFormatter()
                s3 <- formatter("John", "Doe")
                factors <- [2, 3, 5]
                func createArrayMultiplier() -> function {
                    return (x:int) -> {
                        result <- x
                        for factor in factors {
                            result <- result * factor
                        }
                        return result
                    }
                }
                mult <- createArrayMultiplier()
                n1 <- mult(1)
                outer <- 10
                func createOuter() -> function {
                    middle <- 5
                    return () -> {
                        inner <- 2
                        return () -> outer + middle + inner
                    }
                }
                nested <- createOuter()()
                n2 <- nested()
                func add(a:int, b:int) -> int { return a + b }
                func createAdder() -> function {
                    return (x:int) -> add(x, 10)
                }
                adder <- createAdder()
                n3 <- adder(5)
                threshold <- 50
                func createThresholdChecker() -> function {
                    return (value:int) -> {
                        if value > threshold { return "above threshold" }
                        else if value == threshold { return "at threshold" }
                        return "below threshold"
                    }
                }
                checker <- createThresholdChecker()
                s4 <- checker(60)
                s5 <- checker(50)
                s6 <- checker(40)
                func createRecursiveCounter() -> function {
                    counter <- 0
                    func recursive(currentCounter:int) -> int {
                        if currentCounter < 5 {
                            return recursive(currentCounter + 1)
                        }
                        return currentCounter
                    }
                    return () -> recursive(counter)
                }
                n4 <- createRecursiveCounter()()
                person <- {"name": "Alice", "age": 25}
                func createPersonInfo() -> function {
                    return () -> person["name"] + " is " + person["age"].ToStr() + " years old"
                }
                s7 <- createPersonInfo()()
                logMessages <- {}
                func logMessage(message:string) -> string {
                    logMessages.Add(message)
                    return "Logged: " + message
                }
                s8 <- logMessage("First message")
                s9 <- logMessage("Second message")
                logCount <- len(logMessages)
                state <- 0
                func createStateModifier() -> tuple {
                    func increment() -> int {
                        state <- state + 1
                        return state
                    }
                    func decrement() -> int {
                        state <- state - 1
                        return state
                    }
                    return (increment, decrement)
                }
                operations <- createStateModifier()
                incrementer <- operations[0]
                decrementer <- operations[1]
                t1 <- incrementer()
                t2 <- incrementer()
                t3 <- decrementer()
                t4 <- incrementer()
                PrintLine($"{s1}|{s2}|{s3}|{n1}|{n2}|{n3}|{s4}|{s5}|{s6}|{n4}|{s7}|{s8}|{s9}|{logCount}|{t1}{t2}{t3}{t4}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "Hello, Alice|[DEBUG] Test message|Mr. John Doe Jr|30|17|15|above threshold|at threshold|below threshold|5|Alice is 25 years old|Logged: First message|Logged: Second message|2|1212\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-003-N9",
            FeatureIds = ["SYN-FN-003"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-FN-003:normal", "SYN-FN-003:read_capture", "SYN-FN-003:writeback_local_and_global", "SYN-FN-003:loop_capture_per_iteration"],
            SourceCode = """
                func buildC() -> string {
                    fs <- {}
                    for i <- 0, i < 3, i++ {
                        fs.Add(() -> i)
                    }
                    out <- ""
                    for f in fs {
                        out <- out + f().ToStr()
                    }
                    return out
                }
                a <- buildC()
                func buildForIn() -> string {
                    fs <- {}
                    for i in [0~2] {
                        fs.Add(() -> i)
                    }
                    out <- ""
                    for f in fs {
                        out <- out + f().ToStr()
                    }
                    return out
                }
                b <- buildForIn()
                fs2 <- {}
                for i in [0~2] {
                    fs2.Add(() -> i)
                }
                c <- ""
                for f in fs2 {
                    c <- c + f().ToStr()
                }
                fs3 <- {}
                for i <- 0, i < 3, i++ {
                    fs3.Add(() -> i)
                }
                d <- ""
                for f in fs3 {
                    d <- d + f().ToStr()
                }
                func make() -> int {
                    cc <- 0
                    read <- () -> cc
                    cc <- 99
                    return read()
                }
                e <- make()
                func makeCounter() -> function {
                    n <- 0
                    return () -> {
                        n <- n + 1
                        return n
                    }
                }
                counter <- makeCounter()
                f1 <- counter()
                f2 <- counter()
                func makePair() -> object {
                    c2 <- 0
                    inc <- () -> { c2 <- c2 + 1 }
                    read2 <- () -> c2
                    inc()
                    inc()
                    inc()
                    return read2()
                }
                g <- makePair()
                func outerRead() -> int {
                    base <- 100
                    func inner() -> int { return base + 1 }
                    return inner()
                }
                h <- outerRead()
                func outerWrite() -> int {
                    total <- 0
                    func bump() -> int {
                        total <- total + 10
                        return total
                    }
                    bump()
                    bump()
                    return total
                }
                i2 <- outerWrite()
                func outerShare() -> int {
                    total <- 0
                    func addTen() { total <- total + 10 }
                    func addFive() { total <- total + 5 }
                    addTen()
                    addFive()
                    readL <- () -> total
                    return readL()
                }
                j <- outerShare()
                func outerMixed() -> int {
                    total <- 0
                    inc <- () -> { total <- total + 1 }
                    func bump() { total <- total + 10 }
                    inc()
                    bump()
                    return total
                }
                k <- outerMixed()
                level1 <- 1
                func createLevel1() -> function {
                    level2 <- 10
                    return () -> {
                        func createLevel2() -> function {
                            level3 <- 100
                            return () -> level1 + level2 + level3
                        }
                        return createLevel2()
                    }
                }
                l1 <- createLevel1()()
                l <- l1()
                func getOperation(op:string) -> function {
                    if op == "double" { return (x:int) -> x * 2 }
                    return (x:int) -> x * 3
                }
                doubler <- getOperation("double")
                tripler <- getOperation("triple")
                m1 <- doubler(5)
                m2 <- tripler(5)
                func runIndex() -> int {
                    calls:list <- {0}
                    next <- () -> { calls[0] <- calls[0] + 1; return calls[0] }
                    next()
                    next()
                    return calls[0]
                }
                n <- runIndex()
                func runKey() -> int {
                    calls:list <- {0}
                    key:int <- 0
                    set <- () -> { calls[key] <- 9 }
                    set()
                    return calls[0]
                }
                o <- runKey()
                func runNestedKey() -> int {
                    calls:list <- {{0}}
                    key:int <- 0
                    set <- () -> { calls[0][key] <- 9 }
                    set()
                    return calls[0][0]
                }
                p <- runNestedKey()
                PrintLine($"{a}|{b}|{c}|{d}|{e}|{f1}{f2}|{g}|{h}|{i2}|{j}|{k}|{l}|{m1}{m2}|{n}|{o}|{p}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "012|012|012|012|99|12|3|101|20|15|11|111|1015|2|9|9\n")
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
            CommonExpectation = ModeExpectation.Success(stdout: "1\n"),
            ProcessStateCleanup = () =>
                InstanceMethodRegistry.Instance.UnregisterExtensionMethods(typeof(ListLangValue))
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-N2",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:normal", "SYN-FN-001:named_and_default_args", "SYN-FN-001:params_varargs"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func toggle(value:bool, invert: true) -> bool {
                    if invert {
                        return not value
                    }
                    return value
                }
                func multiply(x:double, y: 2.5) -> double {
                    return x * y
                }
                func create(x: 1, y: 2, z: 3) -> int {
                    return x + y + z
                }
                func partial(a:int, b: 10, c: 20, d: 30) -> int {
                    return a + b + c + d
                }
                func format(prefix:string, params args:array<string>) -> string {
                    result:string <- prefix
                    for arg in args {
                        result <- result + "_" + arg
                    }
                    return result
                }
                func getCount(params items:array<int>) -> int {
                    return len(items)
                }
                counter <- 0
                func increment<T>(value:T) -> void {
                    counter <- counter + 1
                }
                increment<int>(1)
                increment<string>("test")
                increment<double>(3.14)
                PrintLine(toggle(false).ToStr() + "|" + multiply(4.0).ToStr() + "|" + create().ToStr() + "|" + partial(1).ToStr() + "," + partial(1, 15).ToStr() + "," + partial(1, 15, 25).ToStr() + "," + partial(1, 15, 25, 35).ToStr() + "|" + format("start") + "|" + format("start", "a", "b", "c") + "|" + getCount(10, 20, 30).ToStr() + "|" + counter.ToStr())
                """,
            ObservedGlobals = ["counter"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "true|10|6|61,66,71,76|start|start_a_b_c|3|3\n",
                globals: new Dictionary<string, ObservedValue> { ["counter"] = ObservedValue.Int(3) })
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-N3",
            FeatureIds = ["SYN-FN-002"],
            ScenarioIds = ["SYN-FN-002:normal", "SYN-FN-002:expr_and_block_body"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                multiply <- (x:int, y:int):int -> { return x * y }
                andOperation <- (a:bool, b:bool) -> a and b
                orOperation <- (a:bool, b:bool) -> a or b
                notOperation <- (a:bool) -> not a
                formatNumber <- (num:int, prefix:string, suffix:string) -> prefix + num.ToStr() + suffix
                r1 <- multiply(6, 7)
                r2 <- andOperation(true, false)
                r3 <- orOperation(true, false)
                r4 <- notOperation(true)
                r5 <- formatNumber(42, "Number: ", "!")
                PrintLine(r1.ToStr() + "," + r2.ToStr() + "," + r3.ToStr() + "," + r4.ToStr() + "," + r5)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "42,false,true,false,Number: 42!\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-D1",
            FeatureIds = ["SYN-FN-002"],
            ScenarioIds = ["SYN-FN-002:expr_and_block_body"],
            ScenarioKind = ScenarioKind.Difference,
            // IL 要求 lambda 参数显式注解（MODE_SUPPORT 已知限制第 1 条），-f/-vm 接受省略注解的条件表达式体。
            SourceCode = """
                absoluteValue <- (x) -> if x >= 0 then x else -x
                PrintLine("abs=" + absoluteValue(10).ToStr() + "," + absoluteValue(-10).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "abs=10,10\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "COMPILER_ERROR",
                    messageContains: ["缺少类型注解"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-005-N5",
            FeatureIds = ["SYN-FN-005"],
            ScenarioIds = ["SYN-FN-005:normal", "SYN-FN-005:explicit_type_args", "SYN-FN-005:inferred_type_args"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func makePair<K, V>(key:K, value:V) -> string {
                    return key.ToStr() + ":" + value.ToStr()
                }
                func combine<A, B, C>(a:A, b:B, c:C) -> string {
                    return a.ToStr() + "-" + b.ToStr() + "-" + c.ToStr()
                }
                func getFirst<T>(array:array<T>) -> T? {
                    if array.Length == 0 {
                        return null
                    }
                    return array[0]
                }
                func getLast<T>(array:array<T>) -> T? {
                    if array.Length == 0 {
                        return null
                    }
                    return array[array.Length - 1]
                }
                func swap<T>(a:T, b:T) -> list<T> {
                    return {b, a}
                }
                func createTriple<T>(first:T, second:T, third:T) -> array<T> {
                    return [first, second, third]
                }
                func pipe<T, U, V>(value:T, first:function, second:function) -> V {
                    return second(first(value))
                }
                add5 <- (x:int) -> x + 5
                multiply2 <- (x:int) -> x * 2
                a <- makePair<string, int>("age", 25)
                b <- combine<int, string, double>(1, "two", 3.0)
                intArray <- [1, 2, 3, 4, 5]
                stringArray <- ["a", "b", "c"]
                emptyArray <- []
                c <- getFirst<int>(intArray)
                d <- getLast<int>(intArray)
                e <- getFirst<string>(stringArray)
                f <- getLast<string>(stringArray)
                g <- getFirst<int>(emptyArray)
                h <- getLast<int>(emptyArray)
                i2 <- swap(10, 20)
                j <- swap("a", "b")
                k <- createTriple(1, 2, 3)
                l <- createTriple("x", "y", "z")
                m <- pipe<int, int, int>(10, add5, multiply2)
                PrintLine(a + "|" + b + "|" + c.ToStr() + "," + d.ToStr() + "," + e + "," + f + "," + g.ToStr() + "," + h.ToStr() + "|" + i2.ToStr() + "," + j.ToStr() + "," + k.ToStr() + "," + l.ToStr() + "|" + m.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "age:25|1-two-3|1,5,a,c,null,null|[20, 10],[\"b\", \"a\"],[1, 2, 3],[\"x\", \"y\", \"z\"]|30\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-N4",
            FeatureIds = ["SYN-FN-002"],
            ScenarioIds = ["SYN-FN-002:normal", "SYN-FN-002:expr_and_block_body"],
            ScenarioKind = ScenarioKind.Normal,
            // 字面量立即调用：带注解与省略注解两种写法三模式一致。
            SourceCode = """
                r1 <- ((x:int) -> x * x + 2 * x + 1)(5)
                r2 <- ((x) -> x + 1)(5)
                PrintLine("imm=" + r1.ToStr() + "," + r2.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "imm=36,6\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-N3",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:normal", "SYN-FN-001:named_and_default_args"],
            ScenarioKind = ScenarioKind.Normal,
            // 类方法支持位置/命名/默认/弃元参数，静态与实例方法参数解析一致。
            SourceCode = """
                class C {
                    static func add(a, b) {
                        return b + 1
                    }

                    static func typed(a:int, b:int) -> int {
                        return a * 10 + b
                    }

                    static func withDefault(a:int, b: 7) -> int {
                        return a * 10 + b
                    }

                    static func discard(a:int, _:int, c:int) -> int {
                        return a + c
                    }

                    static func refParam(s:string) -> string {
                        return s + "!"
                    }

                    func scaled(a:int, b: 3) -> int {
                        return a * b
                    }
                }

                c <- C()
                PrintLine(C.add(1, 2).ToStr() + "," + C.typed(1, 2).ToStr() + "," + C.typed(b: 2, a: 1).ToStr())
                PrintLine(C.withDefault(1).ToStr() + "," + C.withDefault(1, 3).ToStr() + "," + C.withDefault(b: 3, a: 1).ToStr())
                PrintLine(C.discard(4, 99, 5).ToStr() + "," + C.refParam("hi"))
                PrintLine(c.scaled(1).ToStr() + "," + c.scaled(4).ToStr() + "," + c.scaled(b: 7, a: 3).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "3,12,12\n17,13,13\n9,hi!\n3,12,21\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-N4",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:normal"],
            ScenarioKind = ScenarioKind.Normal,
            // 对形参做算术自增必须写回形参本身，返回值反映循环结束状态。
            SourceCode = """
                func count(i:int) -> int {
                    while i < 3 {
                        i <- i + 1
                    }
                    return i
                }

                PrintLine(count(0).ToStr() + "," + count(-10).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "3,3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-N5",
            FeatureIds = ["SYN-FN-002"],
            ScenarioIds = ["SYN-FN-002:normal", "SYN-FN-002:higher_order_pass_return"],
            ScenarioKind = ScenarioKind.Normal,
            // lambda 形参与外层同名变量互不污染；函数可接收并调用 lambda。
            SourceCode = """
                b <- {12, 123, 1231}
                b.Add(2)
                func getLen() -> int {
                    return b.Count()
                }
                func apply(f:function, x:int, y:int) -> int {
                    return f(x, y)
                }
                r1 <- getLen()
                r2 <- apply((c, b) -> c + b, 5, 2)
                fn <- (c:int, b:int) -> c + b
                r3 <- fn(4, 5)
                PrintLine(r1.ToStr() + "," + r2.ToStr() + "," + r3.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "4,7,9\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-003-N10",
            FeatureIds = ["SYN-FN-003"],
            ScenarioIds = ["SYN-FN-003:param_capture", "SYN-FN-003:nested_closure_isolation"],
            ScenarioKind = ScenarioKind.Normal,
            // 内层形参与外层同名局部/字段同名时，内层按自身形参处理且不继承外层注解。
            SourceCode = """
                func getNull() -> object {
                    return null
                }

                func outer() -> string {
                    x:int <- 5
                    func inner(x: object) -> string {
                        x <- getNull()
                        return "named-ok"
                    }
                    f <- (x: object) -> {
                        x <- getNull()
                        return "lambda-ok"
                    }
                    return inner("s") + "," + f("hi")
                }
                r1 <- outer()

                class Box {
                    get <- "ok"
                }

                func wrap(b: object) -> object {
                    func get() -> object {
                        return b.get
                    }
                    return get()
                }
                r2 <- wrap(Box())
                PrintLine(r1 + "|" + r2)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "named-ok,lambda-ok|ok\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-005-N6",
            FeatureIds = ["SYN-FN-005"],
            ScenarioIds = ["SYN-FN-005:normal", "SYN-FN-005:inferred_type_args"],
            ScenarioKind = ScenarioKind.Normal,
            // 嵌套的隐式泛型实参推导：wrap(identity(x)) 在三种模式一致。
            SourceCode = """
                func identity<T>(value:T) -> T {
                    return value
                }

                func wrap<T>(value:T) -> T {
                    return value
                }

                PrintLine(wrap(identity(42)).ToStr() + "," + wrap(identity("hi")))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "42,hi\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-005-N8",
            FeatureIds = ["SYN-FN-005"],
            ScenarioIds = ["SYN-FN-005:nullable_type_param", "SYN-FN-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Person {
                    public name:string
                    public age:int

                    func init(n:string, a:int) -> void {
                        this.name <- n
                        this.age <- a
                    }

                    func toString() -> string {
                        return this.name + "(" + this.age.ToStr() + ")"
                    }
                }

                func getValue<T?>(value:T?) -> string {
                    if value == null {
                        return "null"
                    } else {
                        return value.ToStr()
                    }
                }

                func processString<T?>(value:T?) -> string {
                    if value == null {
                        return "empty"
                    } else {
                        return value.ToStr()
                    }
                }

                func getOrDefault<T?>(value:T?, defaultValue:T) -> T {
                    if value == null {
                        return defaultValue
                    } else {
                        return value
                    }
                }

                func describePerson<T?>(person:T?) -> string {
                    if person == null {
                        return "No person"
                    } else {
                        return person.toString()
                    }
                }

                func findFirst<T?>(items:list, predicate:any) -> T? {
                    for item in items {
                        if predicate(item) {
                            return item
                        }
                    }
                    return null
                }

                func identity<T?>(value:T?) -> T? {
                    return value
                }

                PrintLine(getValue<int?>(null) + "," + getValue<int?>(42))
                PrintLine(processString<string?>(null) + "," + processString<string?>("hello"))
                PrintLine(getOrDefault<int?>(null, 0).ToStr() + "," + getOrDefault<int?>(42, 0).ToStr() + "," + getOrDefault<string?>(null, "default") + "," + getOrDefault<string?>("test", "default"))
                p1 <- Person("Alice", 30)
                PrintLine(describePerson<Person?>(p1) + "|" + describePerson<Person?>(null))
                numbers <- {1, 2, 3, 4, 5}
                found <- findFirst<int?>(numbers, (n:int) -> n > 3)
                missing <- findFirst<int?>(numbers, (n:int) -> n > 10)
                PrintLine(found.ToStr() + "," + (missing == null).ToStr())
                PrintLine(identity<int?>(456).ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "null,42\nempty,hello\n0,42,default,test\nAlice(30)|No person\n4,true\n456\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-005-N9",
            FeatureIds = ["SYN-FN-005"],
            ScenarioIds = ["SYN-FN-005:constraint_satisfaction_and_failure", "SYN-FN-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class MyClass {
                    public value:int

                    func init() -> void {
                        this.value <- 0
                    }
                }

                class RefContainer<T: class> {
                    public value:T

                    func init(v:T) -> void {
                        this.value <- v
                    }

                    func getValue() -> T {
                        return this.value
                    }
                }

                class ValueHolder<T: struct> {
                    public value:T

                    func init(v:T) -> void {
                        this.value <- v
                    }

                    func getValue() -> T {
                        return this.value
                    }
                }

                class Container<T: class> {
                    public value:T

                    func init(v:T) -> void {
                        this.value <- v
                    }

                    func getValue() -> T {
                        return this.value
                    }
                }

                class Wrapper<T: struct> {
                    public value:T

                    func init(v:T) -> void {
                        this.value <- v
                    }

                    func getValue() -> T {
                        return this.value
                    }
                }

                func createInstance<T: new()>(defaultValue:T) -> T {
                    return defaultValue
                }

                func processNew<T>(value:T) -> T where T: new() {
                    return value
                }

                func processRef<T: class>(item:T) -> T {
                    return item
                }

                func handleRef<T>(item:T) -> T where T: class {
                    return item
                }

                func processValue<T: struct>(item:T) -> T {
                    return item
                }

                func handleValue<T>(item:T) -> T where T: struct {
                    return item
                }

                func create<T: class & new()>(item:T) -> T {
                    return item
                }

                func processMulti<T>(value:T) -> T where T: class {
                    return value
                }

                func combine<T: struct, U: class>(value:T, text:U) -> string {
                    return text + ": " + value.ToStr()
                }

                a <- createInstance<int>(42)
                b <- processNew<double>(3.14)
                c <- processRef<string>("hello")
                d <- RefContainer<string>("test")
                e <- handleRef<string>("world")
                f <- processValue<int>(100)
                g <- ValueHolder<double>(2.5)
                h <- handleValue<bool>(true)
                obj <- MyClass()
                i <- create<MyClass>(obj)
                j <- processMulti<string>("multi")
                k <- Container<string>("test")
                l <- Wrapper<int>(999)
                m <- combine<int, string>(42, "Number")

                PrintLine(a.ToStr() + "," + b.ToStr() + "," + c + "," + d.getValue() + "," + e + "," + f.ToStr() + "," + g.getValue().ToStr() + "," + h.ToStr())
                PrintLine(i.value.ToStr() + "," + j + "," + k.getValue() + "," + l.getValue().ToStr() + "," + m)

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "42,3.14,hello,test,world,100,2.5,true\n0,multi,test,999,Number: 42\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-005-N10",
            FeatureIds = ["SYN-FN-005"],
            ScenarioIds = ["SYN-FN-005:constraint_satisfaction_and_failure", "SYN-FN-005:explicit_type_args"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func createInstance<T: new()>(defaultValue:T) -> T {
                    return defaultValue
                }
                func processRef<T: class>(item:T) -> T {
                    return item
                }
                func processValue<T: struct>(item:T) -> T {
                    return item
                }
                func processNew<T>(value:T) -> T where T: new() {
                    return value
                }
                func handleRef<T>(item:T) -> T where T: class {
                    return item
                }
                func handleValue<T>(item:T) -> T where T: struct {
                    return item
                }
                a <- createInstance<int>(42)
                b <- processRef<string>("hello")
                c <- processValue<int>(100)
                d <- processNew<double>(3.14)
                e <- handleRef<string>("world")
                f <- handleValue<bool>(true)
                PrintLine($"{a},{b},{c}|{d},{e},{f}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "42,hello,100|3.14,world,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-004-N4",
            FeatureIds = ["SYN-FN-004"],
            ScenarioIds = ["SYN-FN-004:normal", "SYN-FN-004:parameterized_decorator", "SYN-FN-004:stacked_order"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func identity(f:object) -> object { return f }
                @identity
                func test(x:int) -> int { return x * 2 }
                func double(f:object) -> object {
                    wrapper <- (x:int) -> {
                        result <- f(x)
                        return result * 2
                    }
                    return wrapper
                }
                @double
                func getValue1(x:int) -> int { return x }
                func multiply(factor:int) -> object {
                    return (f:object) -> {
                        wrapper <- (x:int) -> {
                            result <- f(x)
                            return result * factor
                        }
                        return wrapper
                    }
                }
                @multiply(factor: 3)
                func getValue2(x:int) -> int { return x }
                func addOne(f:object) -> object {
                    wrapper <- (x:int) -> {
                        result <- f(x)
                        return result + 1
                    }
                    return wrapper
                }
                @double
                @addOne
                func getValue3(x:int) -> int { return x }
                func add1(f) { return (x:int) -> f(x) + 1 }
                func add2(f) { return (x:int) -> f(x) + 2 }
                func add3(f) { return (x:int) -> f(x) + 3 }
                func add4(f) { return (x:int) -> f(x) + 4 }
                func add5(f) { return (x:int) -> f(x) + 5 }
                @add5
                @add4
                @add3
                @add2
                @add1
                func getValue4(x:int) -> int { return x }
                func log(f:object) -> object {
                    wrapper <- (a:int, b:int) -> {
                        result <- f(a, b)
                        return result
                    }
                    return wrapper
                }
                @log
                func add(a:int, b:int) -> int { return a + b }
                func noParamDecorator(f:object) -> object {
                    wrapper <- () -> {
                        result <- f()
                        return result + 10
                    }
                    return wrapper
                }
                @noParamDecorator
                func getValue5() -> int { return 32 }
                func stringify(f:object) -> object {
                    wrapper <- (x:int) -> {
                        result <- f(x)
                        return result.ToStr() + "!"
                    }
                    return wrapper
                }
                @stringify
                func getValue6(x:int) -> int { return x * 2 }
                multiplier <- 10
                func useMultiplier(f:object) -> object {
                    wrapper <- (x:int) -> {
                        result <- f(x)
                        return result * multiplier
                    }
                    return wrapper
                }
                @useMultiplier
                func getValue7(x:int) -> int { return x }
                @identity
                func factorial(n:int) -> int {
                    if n <= 1 { return 1 }
                    return n * factorial(n - 1)
                }
                func twice(f:object) -> object { return (x:int) -> f(x) * 2 }
                @twice
                func getValue8(x:int) -> int { return x }
                func caller(x:int) -> int { return getValue8(x) + 1 }
                func doubleF(f:object) -> object { return (x:int) -> f(x) * 2 }
                func tripleF(f:object) -> object { return (x:int) -> f(x) * 3 }
                @doubleF
                func func1(x:int) -> int { return x }
                @tripleF
                func func2(x:int) -> int { return x }
                callCount <- 0
                func cache(f:object) -> object {
                    cacheDict <- dict()
                    wrapper <- (n:int) -> {
                        key <- n.ToStr()
                        if cacheDict.ContainsKey(key) { return cacheDict[key] }
                        callCount <- callCount + 1
                        result <- f(n)
                        cacheDict[key] <- result
                        return result
                    }
                    return wrapper
                }
                @cache
                func expensiveOp(n:int) -> int { return n * n }
                @twice
                func decorated(x:int) -> int { return x }
                func applyIt(f:object, v:int) -> int { return f(v) }
                ref1 <- decorated
                PrintLine(test(5).ToStr() + "|" + getValue1(5).ToStr() + "|" + getValue2(5).ToStr() + "|" + getValue3(5).ToStr() + "|" + getValue4(0).ToStr())
                PrintLine(add(3, 5).ToStr() + "|" + getValue5().ToStr() + "|" + getValue6(5) + "|" + getValue7(5).ToStr() + "|" + factorial(5).ToStr())
                PrintLine(caller(5).ToStr() + "|" + (func1(5) + func2(5)).ToStr() + "|" + applyIt(decorated, 5).ToStr() + "|" + ref1(4).ToStr())
                ca <- expensiveOp(5)
                cb <- expensiveOp(5)
                cc <- expensiveOp(10)
                PrintLine(callCount.ToStr() + ":" + ca.ToStr() + "," + cb.ToStr() + "," + cc.ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "10|10|15|12|15\n8|42|10!|50|120\n11|25|10|8\n2:25,25,100\n"),
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-004-N5",
            FeatureIds = ["SYN-FN-004"],
            ScenarioIds = ["SYN-FN-004:async_decorator"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func asyncTwice(f:object) -> object {
                    return async (x:int) -> {
                        v <- await f(x)
                        return v * 2
                    }
                }
                @asyncTwice
                async func fetch(x:int) -> int { return x + 1 }
                PrintLine((await fetch(10)).ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "22\n"),
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-N5",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:normal", "SYN-FN-001:named_and_default_args"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func greet(name:string, age:int, message:string) -> string {
                    return message + ", " + name + "! Age: " + age.ToStr()
                }
                func calculate(x:int, y:int, operation:string) -> int {
                    if operation == "add" { return x + y }
                    elif operation == "mul" { return x * y }
                    return x / y
                }
                func display(title:string, width: 800, height: 600) -> string {
                    return title + ": " + width.ToStr() + "x" + height.ToStr()
                }
                func compute(a:int, b:int, c:int) -> int { return a + b * c }
                func tw(n:int) -> int { return n * 2 }
                func add(x:int, y:int) -> int { return x + y }
                func concat(first:string, second:string, sep:string) -> string { return first + sep + second }
                func check(a:bool, b:bool, c:bool) -> string {
                    if a && b && c { return "all true" }
                    elif a || b || c { return "some true" }
                    return "all false"
                }
                func calcD(x:double, y:double, z:double) -> double { return x * y + z }
                func power(base:int, exp:int) -> int {
                    if exp == 0 { return 1 }
                    return base * power(base: base, exp: exp - 1)
                }
                func sum5(a:int, b:int, c:int, d:int, e:int) -> int { return a + b + c + d + e }
                func multiply(a:int, b:int) -> int { return a * b }
                func complex(p:int, q:int, r:int) -> int { return add(x: multiply(a: p, b: q), y: r) }
                class Calculator {
                    func compute(x:int, y:int, op:string) -> int {
                        if op == "add" { return x + y }
                        return x * y
                    }
                }
                r01 <- greet(name: "Bob", age: 30, message: "Hi")
                r02 <- greet("Charlie", age: 35, message: "Good morning")
                r03 <- calculate(operation: "mul", y: 3, x: 7)
                r04 <- display(title: "Window", height: 1080)
                r05 <- display(height: 720, width: 1280, title: "HD Window")
                x <- 10
                y <- 5
                r06 <- compute(a: x + 5, b: y * 2, c: 3)
                r07 <- add(x: tw(5), y: tw(10))
                r08 <- concat(sep: " - ", second: "World", first: "Hello")
                r09 <- check(a: true, b: true, c: true)
                r10 <- check(c: false, a: true, b: false)
                r11 <- check(b: false, c: false, a: false)
                r12 <- calcD(z: 1.5, x: 2.5, y: 3.0)
                mult <- (m:int, n:int) -> m * n
                r13 <- mult(n: 7, m: 6)
                func applyOp(x:int, y:int, operation:function) -> int { return operation(x, y) }
                adder <- (a:int, b:int) -> a + b
                r14 <- applyOp(operation: adder, y: 20, x: 10)
                calc <- Calculator()
                r15 <- calc.compute(op: "add", y: 15, x: 25)
                r16 <- power(exp: 3, base: 2)
                r17 <- tw(n: 21)
                r18 <- sum5(e: 5, d: 4, c: 3, b: 2, a: 1)
                r19 <- complex(r: 10, p: 2, q: 3)
                PrintLine(r01 + "|" + r02 + "|" + r03.ToStr() + "|" + r04 + "|" + r05)
                PrintLine(r06.ToStr() + "|" + r07.ToStr() + "|" + r08 + "|" + r09 + "," + r10 + "," + r11 + "|" + r12.ToStr())
                PrintLine(r13.ToStr() + "|" + r14.ToStr() + "|" + r15.ToStr() + "|" + r16.ToStr() + "|" + r17.ToStr() + "|" + r18.ToStr() + "|" + r19.ToStr())
                func emptyCall() -> int { return 42 }
                func defaultsOnly(a: 1, b: 2, c: 3) -> int { return a + b + c }
                func mixedReq(a:int, b: 10, c: 20) -> int { return a + b + c }
                func doubleIt(value:int) -> int { return value * 2 }
                func addVars(a:int, b:int) -> int { return a + b }
                func nullCheck(value) -> string {
                    if value == null { return "null" }
                    return "not null"
                }
                r20 <- emptyCall()
                r21 <- defaultsOnly()
                r22 <- mixedReq(a: 5)
                localValue <- 10
                r24 <- doubleIt(value: 5)
                vx <- 10
                vy <- 20
                r25 <- addVars(b: vy, a: vx)
                r26 <- nullCheck(value: null)
                PrintLine(r20.ToStr() + "|" + r21.ToStr() + "|" + r22.ToStr() + "|" + r24.ToStr() + "|" + r25.ToStr() + "|" + r26)

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "Hi, Bob! Age: 30|Good morning, Charlie! Age: 35|21|Window: 800x1080|HD Window: 1280x720\n45|30|Hello - World|all true,some true,all false|9\n42|30|40|8|42|15|16\n42|6|35|10|30|null\n"),
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-E3",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:missing_extra_duplicate_arg_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                func test(a:int, b:int) -> int { return a + b }
                PrintLine(test(a: 1, invalid: 2).ToStr())

                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ARGUMENT_ERROR",
                messageContains: ["参数错误", "没有名为", "invalid"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "ARGUMENT_ERROR",
                    messageContains: ["参数错误", "没有名为", "invalid"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            },
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-N6",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:normal"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                func readGlobal() -> int { return globalValue + 1 }
                func writeGlobal() -> void { globalValue <- globalValue + 10 }
                func readLater() -> int { return laterValue * 2 }
                func readText() -> string { return textGlobal }
                func readDouble() -> double { return doubleGlobal + 1.5 }
                globalValue <- 5
                laterValue <- 7
                textGlobal <- "hello"
                doubleGlobal <- 12.5
                a <- readGlobal()
                writeGlobal()
                b <- globalValue
                c <- readLater()
                d <- readText()
                e <- readDouble()
                counter <- 0
                for loopVar <- 1, loopVar <= 5, loopVar++ { counter <- counter + loopVar }
                class Holder {
                    func readIt() -> int { return globalValue }
                    func writeIt() -> void { globalValue <- 42 }
                }
                h <- Holder()
                f1 <- h.readIt()
                h.writeIt()
                g <- globalValue
                func shadow(globalValue:int) -> int { return globalValue * 2 }
                f2 <- shadow(3)
                lambdaSees <- () -> {
                    localVal <- 1
                    inner <- () -> localVal + laterValue
                    laterValue <- 10
                    return inner()
                }
                f3 <- lambdaSees()
                PrintLine(a.ToStr() + "|" + b.ToStr() + "|" + c.ToStr() + "|" + d + "|" + e.ToStr() + "|" + counter.ToStr())
                PrintLine(f1.ToStr() + "|" + g.ToStr() + "|" + f2.ToStr() + "|" + f3.ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "6|15|14|hello|14|15\n15|42|6|11\n"),
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-004-N6",
            FeatureIds = ["SYN-FN-004"],
            ScenarioIds = ["SYN-FN-004:async_decorator", "SYN-FN-004:stacked_order"],
            ScenarioKind = ScenarioKind.Normal,
            IncludeVmRoundTrip = true,
            SourceCode = """
                func addOne(f) {
                    return async (x:int) -> {
                        v <- await f(x)
                        return v + 1
                    }
                }

                func scale(factor:int) {
                    return (f) -> async (x:int) -> {
                        v <- await f(x)
                        return v * factor
                    }
                }

                @addOne
                @scale(3)
                async func compute(x:int) -> int {
                    await Task.Delay(5)
                    return x + 2
                }

                result <- await compute(4)
                PrintLine(result.ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "19\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-E4",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:parameter_type_mismatch_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                func addOne(x:int) -> int {
                    return x + 1
                }
                res <- addOne("hello")
                PrintLine(res)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["参数 'x' 类型不匹配"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-003-N-ESCAPE",
            FeatureIds = ["SYN-FN-003"],
            ScenarioIds = ["SYN-FN-003:escaping_named_closure"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                func makeCounter(seed: int) -> object {
                    count <- seed
                    func bump() -> int {
                        count <- count + 1
                        return count
                    }
                    return bump
                }
                f <- makeCounter(10)
                PrintLine(f().ToStr())
                PrintLine(f().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "11\n12\n")
        },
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
