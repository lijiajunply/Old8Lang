using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 模式匹配、推导式、LINQ 查询与同步生成器语法族（SYN-PAT-001..006）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class PatternQueryConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-PAT-001-N1",
            FeatureIds = ["SYN-PAT-001"],
            ScenarioIds = ["SYN-PAT-001:normal", "SYN-PAT-001:guard_true_false"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func bucket(v) -> string {
                    return match v {
                        case "hi" -> "greeting"
                        case s:string -> "str:" + s
                        case 0 -> "zero"
                        case [1~3] -> "small"
                        default -> "other"
                    }
                }
                func size(v:int) -> string {
                    return match v {
                        case n:int if n > 100 -> "big"
                        case n:int -> "int"
                        default -> "other"
                    }
                }
                b0 <- bucket(0)
                b2 <- bucket(2)
                b7 <- bucket(7)
                bhi <- bucket("hi")
                byo <- bucket("yo")
                s500 <- size(500)
                s50 <- size(50)
                PrintLine($"{b0},{b2},{b7},{bhi},{byo},{s500},{s50}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "zero,small,other,greeting,str:yo,big,int\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-002-N1",
            FeatureIds = ["SYN-PAT-002"],
            ScenarioIds = ["SYN-PAT-002:normal", "SYN-PAT-002:empty_and_rest_list", "SYN-PAT-002:missing_object_member_no_match", "SYN-PAT-002:guard_with_structural_pattern"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Person {
                    public name:string
                    public age:int
                }
                func classify(v) -> string {
                    return match v {
                        case [] -> "empty"
                        case [only] -> "one:" + only.ToStr()
                        case [head, ..tail] -> "head:" + head.ToStr() + "/" + tail.Count().ToStr()
                        case (a, b) -> "tuple:" + (a + b).ToStr()
                        case {name: n, age: a} if a >= 18 -> "adult:" + n
                        case {name: n} -> "minor:" + n
                        default -> "other"
                    }
                }
                p1 <- Person()
                p1.name <- "Ann"
                p1.age <- 20
                p2 <- Person()
                p2.name <- "Bob"
                p2.age <- 10
                r0 <- classify([])
                r1 <- classify([9])
                r2 <- classify([1, 2, 3])
                r3 <- classify((3, 4))
                r4 <- classify(p1)
                r5 <- classify(p2)
                r6 <- classify({"age": 5})
                PrintLine($"{r0},{r1},{r2},{r3},{r4},{r5},{r6}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "empty,one:9,head:1/2,tuple:7,adult:Ann,minor:Bob,other\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-003-N1",
            FeatureIds = ["SYN-PAT-003"],
            ScenarioIds = ["SYN-PAT-003:normal", "SYN-PAT-003:empty_source", "SYN-PAT-003:multi_for_and_filter", "SYN-PAT-003:nested_comprehension", "SYN-PAT-003:eager_side_effect_order"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                nums <- [1, 2, 3, 4]
                a <- [x * 2 for x in nums if x % 2 == 0]
                empty <- [x for x in []]
                multi <- [x * 10 + y for x in [1, 2] for y in [3, 4] if x + y >= 5]
                nested <- [[y for y in [1, 2]] for x in [0, 1]]
                side <- 0
                func tick() {
                    side <- side + 1
                    return side
                }
                eager <- [tick() for x in [1, 2, 3]]
                PrintLine($"{a.Length},{a[0]},{a[1]}|{empty.Length}|{multi.Length},{multi[0]},{multi[2]}|{nested.Length},{nested[1][1]}|{side},{eager[2]}")
                """,
            ObservedGlobals = ["a", "multi"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "2,4,8|0|3,14,24|2,2|3,3\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.List(ObservedValue.Int(4), ObservedValue.Int(8)),
                    ["multi"] = ObservedValue.List(ObservedValue.Int(14), ObservedValue.Int(23), ObservedValue.Int(24))
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-004-N1",
            FeatureIds = ["SYN-PAT-004"],
            ScenarioIds = ["SYN-PAT-004:normal", "SYN-PAT-004:repeatable_vs_single_shot_source", "SYN-PAT-004:late_binding_closure_writeback"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                calls <- 0
                func big() {
                    calls <- calls + 1
                    return [1, 2, 3]
                }
                seq <- (x * 2 for x in big() if x != 2)
                createdCalls <- calls
                vals <- ToList(seq)
                afterCalls <- calls
                factor <- 10
                seq2 <- (x * factor for x in [1, 2])
                factor <- 100
                res2 <- ToList(seq2)
                again <- ToList(seq)
                PrintLine($"{createdCalls},{afterCalls},{vals[0]},{vals[1]},{vals.Length},{res2[0]},{res2[1]},{again.Length},{again[1]}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,1,2,6,2,100,200,2,6\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-004-E1",
            FeatureIds = ["SYN-PAT-004"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                func gen() {
                    for i in [1, 2] {
                        yield i
                    }
                }
                g <- gen()
                seq <- (x for x in g)
                first <- ToList(seq)
                second <- ToList(seq)
                PrintLine($"{first.Length},{second.Length}")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                messageContains: ["单次来源"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-005-N1",
            FeatureIds = ["SYN-PAT-005"],
            ScenarioIds = ["SYN-PAT-005:normal", "SYN-PAT-005:empty_source", "SYN-PAT-005:where_orderby_select", "SYN-PAT-005:group_by_and_into", "SYN-PAT-005:let_binding"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                nums <- {5, 1, 4, 2, 3}
                res <- from x in nums
                       let sq <- x * x
                       where x > 2
                       orderby x ascending
                       select sq
                keys <- from n in {1, 2, 3, 4, 5, 6}
                        where n > 1
                        group n by n % 3 into g
                        orderby g["Key"] ascending
                        select g["Key"]
                gc <- from n in {1, 2, 3, 4, 5, 6}
                      group n by n % 3 into g
                      orderby g["Key"] ascending
                      select g["Values"].Count()
                joined <- from c in {1, 2, 3}
                          join i in {1, 1, 2, 2, 2, 3} on c == i
                          select c
                empty <- from x in {}
                         where x > 0
                         select x
                PrintLine($"{res.Count()},{res[0]},{res[2]}|{keys.Count()},{keys[0]},{keys[2]}|{gc.Count()},{gc[0]},{gc[1]},{gc[2]}|{joined.Count()},{joined[0]},{joined[5]}|{empty.Count()}")
                """,
            ObservedGlobals = ["res", "empty"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "3,9,25|3,0,2|3,2,2,2|6,1,3|0\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["res"] = ObservedValue.List(ObservedValue.Int(9), ObservedValue.Int(16), ObservedValue.Int(25)),
                    ["empty"] = ObservedValue.List()
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-006-N1",
            FeatureIds = ["SYN-PAT-006"],
            ScenarioIds = ["SYN-PAT-006:normal", "SYN-PAT-006:for_in_inside_generator", "SYN-PAT-006:early_break_finally_using_cleanup"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                func genNumbers(n:int) {
                    i <- 1
                    while i <= n {
                        yield i * 10
                        i <- i + 1
                    }
                }
                collected <- {}
                for v in genNumbers(5) {
                    collected.Add(v)
                    if v == 30 { break }
                }
                func genNested() {
                    for i <- 1, i <= 2, i++ {
                        for j <- 1, j <= 2, j++ {
                            yield i * 10 + j
                        }
                    }
                }
                inner <- ToList(genNested())
                trace <- {}
                func withCleanup() {
                    try {
                        yield 1
                        yield 2
                    } finally {
                        trace.Add("fin")
                    }
                }
                partial <- {}
                for v in withCleanup() {
                    partial.Add(v)
                    break
                }
                PrintLine($"{collected.Count()},{collected[2]},{inner.Length},{inner[3]},{partial.Count()},{trace.Count()},{trace[0]}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "3,30,4,22,1,1,fin\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-001-N2",
            FeatureIds = ["SYN-PAT-001"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-PAT-001:first_match_order"],
            SourceCode = """
                func f(v) -> string {
                    return match v {
                        case 1 -> "one"
                        case n:int if n > 10 -> "big"
                        case n:int -> "int"
                        default -> "other"
                    }
                }
                PrintLine(f(1) + "," + f(50) + "," + f(5))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "one,big,int\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-002-N2",
            FeatureIds = ["SYN-PAT-002"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-PAT-002:nested_patterns"],
            SourceCode = """
                r1 <- match [[1, 2], [3, 4]] {
                    case [[a, b], [c, d]] -> a + b + c + d
                    default -> -1
                }
                r2 <- match {"pts": [1, 2]} {
                    case {pts: [a, b]} -> a * 10 + b
                    default -> -2
                }
                PrintLine($"{r1},{r2}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "10,12\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-004-N2",
            FeatureIds = ["SYN-PAT-004"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-PAT-004:zero_pull_on_creation"],
            SourceCode = """
                calls <- 0
                func tick() { calls <- calls + 1; return true }
                seq <- (x for x in [1, 2, 3] if tick())
                c0 <- calls
                n <- ToList(seq).Length
                c1 <- calls
                PrintLine($"{c0},{n},{c1}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "0,3,3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-004-N3",
            FeatureIds = ["SYN-PAT-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-PAT-004:nested_and_generator_source"],
            SourceCode = """
                inner <- [x for x in [1, 2, 3]]
                seq <- (y * 10 for y in inner if y > 1)
                func gen() { yield 1; yield 2; yield 3 }
                seq2 <- (x * 2 for x in gen() if x > 1)
                r <- ToList(seq2)
                PrintLine(ToList(seq)[0].ToStr() + "," + inner.Count().ToStr() + "," + r.Length.ToStr() + "," + r[0].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "20,3,2,4\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-004-D1",
            FeatureIds = ["SYN-PAT-004"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-PAT-004:early_exit_cleanup"],
            SourceCode = """
                trace <- {}
                func src() {
                    try {
                        yield 1
                        yield 2
                        yield 3
                    } finally {
                        trace.Add("fin")
                    }
                }
                seq <- (x for x in src())
                for v in seq {
                    if v == 2 { break }
                }
                PrintLine(trace.Count().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // 解释器在惰性推导式提前退出时不执行来源生成器的 finally。
                [ExecutionMode.Interpreter] = ModeExpectation.Success(
                    stdout: "0\n",
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-005-N2",
            FeatureIds = ["SYN-PAT-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-PAT-005:join_and_group_join"],
            SourceCode = """
                r <- from a in {1, 2, 3}
                     join b in {1, 2, 3, 4} on a == b % 2 into g
                     select a * 10 + g.Length
                joined <- from c in {1, 2, 3}
                          join i in {1, 1, 2, 2, 2, 3} on c == i
                          select c
                PrintLine(joined.Count().ToStr() + "," + r.Count().ToStr() + "," + r[0].ToStr() + "," + r[1].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "6,3,12,20\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // IL 的 group join 分组对象不暴露 Length/Count 成员（编译期检查）。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["Length"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-006-N2",
            FeatureIds = ["SYN-PAT-006"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-PAT-006:lazy_step_by_step"],
            SourceCode = """
                trace <- {}
                func g() {
                    trace.Add("a")
                    yield 1
                    trace.Add("b")
                    yield 2
                    trace.Add("c")
                    yield 3
                }
                for v in g() {
                    if v == 2 { break }
                }
                PrintLine(trace.Count().ToStr() + "," + trace[1])
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2,b\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-006-E1",
            FeatureIds = ["SYN-PAT-006"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-PAT-006:single_consumption"],
            SourceCode = """
                func g() { yield 1; yield 2 }
                it <- g()
                a <- ToList(it).Length
                b <- ToList(it)
                PrintLine($"{a},{b.Length}")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                messageContains: ["单次来源"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-001-N3",
            FeatureIds = ["SYN-PAT-001"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-PAT-001:normal"],
            SourceCode = """
                enum Color { Red <- 0, Green <- 1, Blue <- 2 }
                m1 <- match Color.Red {
                    case 0 -> "red"
                    case 1 -> "green"
                    case _ -> "unknown"
                }
                m2 <- match 3.14 {
                    case 3.14 -> "pi"
                    case _ -> "not pi"
                }
                m3 <- match 'a' {
                    case 'a' -> "alpha"
                    case _ -> "unknown"
                }
                func pick(v) -> string {
                    return match v {
                        case "hi" -> "greeting"
                        case 'a' -> "char a"
                        case _ -> "other"
                    }
                }
                m4 <- pick("hi")
                m5 <- match 5 {
                    case 1 -> match 1 {
                        case 0 -> "inner_zero"
                        case _ -> "inner_other"
                    }
                    case 2 -> "two"
                    case _ -> "outer_other"
                }
                PrintLine(m1 + "|" + m2 + "|" + m3 + "|" + m4 + "|" + m5)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "red|pi|alpha|greeting|outer_other\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-003-N2",
            FeatureIds = ["SYN-PAT-003"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-PAT-003:normal"],
            SourceCode = """
                func square(x: int) -> int {
                    return x * x
                }
                c1 <- [c for c in "hello"]
                c2 <- [c.ToUpper() for c in "hi"]
                c3 <- [square(x) for x in [1~3]]
                c4 <- [x % 2 == 0 ? x : -x for x in [1~4]]
                c5 <- [x for x in [1~10] if x > 100]
                c6 <- [(x, y) for x in [1~2] for y in [1~2]]
                c7 <- [x for x in [5]]
                PrintLine(c1.Length.ToStr() + "," + c1[0].ToStr() + "|" + c2.Length.ToStr() + "," + c2[0].ToStr() + "," + c2[1].ToStr() + "|" + c3[2].ToStr() + "|" + c4[0].ToStr() + "," + c4[1].ToStr() + "|" + c5.Length.ToStr() + "|" + c6.Length.ToStr() + "," + c6[3][0].ToStr() + "," + c6[3][1].ToStr() + "|" + c7[0].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "5,h|2,H,I|9|-1,2|0|4,2,2|5\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-005-N3",
            FeatureIds = ["SYN-PAT-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds =
            [
                "SYN-PAT-005:normal", "SYN-PAT-005:where_orderby_select",
                "SYN-PAT-005:group_by_and_into", "SYN-PAT-005:join_and_group_join", "SYN-PAT-005:let_binding"
            ],
            SourceCode = """
                nums <- {5, 2, 8, 1, 9, 3, 7, 4, 6}
                desc <- from x in nums where x > 4 orderby x descending select x
                multi <- from x in nums let parity <- x % 2 where x > 1 orderby parity ascending, x descending select x + parity
                cont <- from x in {1,2,3} select x * 2 into doubled where doubled > 4 select doubled + 1
                outerY <- 999
                contShadow <- from x in {1,2,3} select x + 10 into outerY select outerY * 2
                outerAfter <- outerY
                groupProj <- from x in {1,2,3,4} group x * 10 by x % 2
                gpCount <- groupProj.Count()
                gpOdd <- groupProj[0]["Values"]
                pipeline <- from n in {1,2,3,4,5,6,7,8,9} where n > 2 group n by n % 3 into g where g["Values"].Count() >= 2 orderby g["Key"] ascending select g["Key"]
                multiJoin <- from x in {1,2} join y in {1,1,2} on x == y join z in {1,2} on y == z where z > 0 select y
                outerLet <- 99
                shadowLet <- from x in {1,2,3} let outerLet <- x * 2 select outerLet
                outerLetAfter <- outerLet
                PrintLine($"{desc.Count()}|{multi.Count()}|{cont.Count()},{cont[0]}|{contShadow.Count()},{outerAfter}|{gpCount},{gpOdd.Count()}|{pipeline.Count()},{pipeline[0]}|{multiJoin.Count()}|{shadowLet.Count()},{outerLetAfter}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "5|8|1,7|3,999|2,2|3,0|3|3,99\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-005-N4",
            FeatureIds = ["SYN-PAT-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-PAT-005:normal", "SYN-PAT-005:empty_source", "SYN-PAT-005:where_orderby_select"],
            SourceCode = """
                single <- from x in {42} select x * 2
                none <- from x in {1,2,3} where false select x
                allQ <- from x in {1,2,3} where true select x
                dups <- from x in {1,2,2,3,3,3,4} where x > 2 select x
                neg <- from x in {-5,-3,-1,2,4} where x < 0 select x * -1
                zero <- from x in {-2,-1,0,1,2} where x >= 0 select x
                many <- from x in [1~1000] where x % 100 == 0 select x
                constQ <- from x in {1,2,3} select 42
                letChain <- from x in {1,2,3} let a <- x * 2 let b <- a * 2 let c <- b * 2 let d <- c * 2 select d
                multiWhere <- from x in [1~10] where x > 3 where x < 8 select x
                x <- 999
                shadowQ <- from x in {1,2,3} select x
                checkX <- x
                stable <- from x in {3,1,5,2} orderby x % 2 select x
                PrintLine($"{single[0]}|{none.Count()},{allQ.Count()}|{dups.Count()},{dups[0]},{dups[3]}|{neg[0]},{neg[2]}|{zero[0]},{zero[2]}|{many.Count()},{many[0]},{many[9]}|{constQ[0]},{constQ[2]}|{letChain[0]},{letChain[2]}|{multiWhere.Count()},{multiWhere[0]},{multiWhere[3]}|{shadowQ.Count()},{checkX}|{stable[0]},{stable[1]},{stable[2]},{stable[3]}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "84|0,3|4,3,4|5,1|0,2|10,100,1000|42,42|16,48|4,4,7|3,999|2,3,1,5\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-005-E1",
            FeatureIds = ["SYN-PAT-005"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-PAT-005:normal"],
            SourceCode = """
                n <- 42
                r <- from x in n select x
                PrintLine(r.Count())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                messageContains: ["IEnumerable"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // IL 在运行期判定 LINQ 数据源，错误文本与解释器不同。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["可枚举集合"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                // VM 以字节码迭代错误报告不可枚举数据源。
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "TYPE_ERROR",
                    messageContains: ["不可迭代"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-005-E2",
            FeatureIds = ["SYN-PAT-005"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-PAT-005:normal"],
            SourceCode = """
                nums <- {1, 2, 3}
                r <- from x in nums where undefinedVar > 5 select x
                PrintLine(r.Count())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "NAME_ERROR",
                messageContains: ["undefinedVar"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // IL 在编译期做名称解析。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "CompilerException",
                    messageContains: ["未声明"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-002-N3",
            FeatureIds = ["SYN-PAT-002"],
            ScenarioIds = ["SYN-PAT-002:normal", "SYN-PAT-002:nested_patterns"],
            ScenarioKind = ScenarioKind.Normal,
            // 三元与四元元组解构匹配：逐位绑定、字面量匹配与通配符在各模式一致。
            SourceCode = """
                r3 <- match (1, 2, 3) {
                    case (x, y, z) -> x + y * 10 + z * 100
                    case _ -> -1
                }
                r4 <- match (10, 20, 30, 40) {
                    case (10, a, _, b) -> a + b
                    case _ -> -1
                }
                PrintLine(r3.ToStr() + "," + r4.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "321,60\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-003-N3",
            FeatureIds = ["SYN-PAT-003"],
            ScenarioIds = ["SYN-PAT-003:normal", "SYN-PAT-003:nested_comprehension"],
            ScenarioKind = ScenarioKind.Normal,
            // 嵌套推导式保留二维结构，推导式作为调用实参时长度正确。
            SourceCode = """
                r <- [[y for y in [1, 2]] for x in [1, 2]]
                n <- [x + 1 for x in [1, 2, 3]].Length
                PrintLine(r.Length.ToStr() + "," + r[0].Length.ToStr() + "," + r[0][0].ToStr() + "," + r[0][1].ToStr() + "," + r[1][0].ToStr() + "," + r[1][1].ToStr() + "|" + n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2,2,1,2,1,2|3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-006-N3",
            FeatureIds = ["SYN-PAT-006"],
            ScenarioIds = ["SYN-PAT-006:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func infiniteCounter() {
                    i <- 1
                    while true {
                        yield i
                        i <- i + 1
                        if i > 10 {
                            break
                        }
                    }
                }

                func fibGen() {
                    a <- 0
                    b <- 1
                    i <- 0
                    while i < 10 {
                        yield a
                        next <- a + b
                        a <- b
                        b <- next
                        i <- i + 1
                    }
                }

                func stateGen() {
                    state <- 1
                    iteration <- 0
                    while iteration < 4 {
                        if state % 2 == 0 {
                            yield state * 2
                        } else {
                            yield state + 10
                        }
                        state <- state + state
                        iteration <- iteration + 1
                    }
                }

                count <- 0
                for value in infiniteCounter() {
                    count <- count + 1
                }
                fibs <- {}
                for f in fibGen() {
                    fibs.Add(f)
                }
                states <- {}
                for s in stateGen() {
                    states.Add(s)
                }
                PrintLine(count.ToStr() + "|" + fibs.Join(",") + "|" + states.Join(","))

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "10|0,1,1,2,3,5,8,13,21,34|11,4,8,16\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-006-N4",
            FeatureIds = ["SYN-PAT-006"],
            ScenarioIds = ["SYN-PAT-006:normal"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                func resilientGenerator() {
                    for i in [1~5] {
                        try {
                            if i == 3 {
                                invalid <- null + 1
                            }
                            yield i
                        } catch {
                            yield -1
                        }
                    }
                }

                func generatorWithReturn() {
                    sum <- 0
                    for i in [1~5] {
                        yield i
                        sum <- sum + i
                    }
                    return sum
                }

                recovered <- {}
                for value in resilientGenerator() {
                    recovered.Add(value)
                }
                gen <- generatorWithReturn()
                yieldCount <- 0
                for value in gen {
                    yieldCount <- yieldCount + 1
                }
                PrintLine(recovered.Join(",") + "|" + yieldCount.ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,2,-1,4,5|5\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-006-N5",
            FeatureIds = ["SYN-PAT-006"],
            ScenarioIds = ["SYN-PAT-006:cleanup_all_exit_paths", "SYN-PAT-006:nested_reverse_cleanup", "SYN-PAT-006:cleanup_exception"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                cleanups <- {}
                func gen() {
                    try {
                        yield 1
                        yield 2
                    } finally {
                        cleanups.Add("c")
                    }
                }
                total <- 0
                for v in gen() { total <- total + v }
                n1 <- cleanups.Count()
                for v in gen() { break }
                n2 <- cleanups.Count()
                func takeFirst() -> int {
                    for v in gen() { return v }
                    return 0
                }
                t <- takeFirst()
                n3 <- cleanups.Count()
                caught <- 0
                try {
                    for v in gen() { throw "boom" }
                } catch (e) {
                    caught <- 1
                }
                n4 <- cleanups.Count()
                func bad() {
                    try {
                        yield 1
                        throw "inner"
                    } finally {
                        cleanups.Add("bad")
                    }
                }
                caught2 <- 0
                try {
                    for v in bad() { }
                } catch (e) {
                    caught2 <- 1
                }
                n5 <- cleanups.Count()
                seen <- 0
                for v in gen() {
                    if v == 1 { continue }
                    seen <- seen + 1
                }
                n6 <- cleanups.Count()
                func inner() {
                    try {
                        yield 1
                        yield 2
                    } finally {
                        cleanups.Add("inner")
                    }
                }
                func outer() {
                    try {
                        for v in inner() { yield v }
                    } finally {
                        cleanups.Add("outer")
                    }
                }
                for v in outer() { break }
                n7 <- cleanups.Count()
                tail <- cleanups[n7 - 2] + "," + cleanups[n7 - 1]
                func genBadCleanup() {
                    try {
                        yield 1
                    } finally {
                        throw "cleanup-error"
                    }
                }
                caught3 <- ""
                try {
                    for v in genBadCleanup() { break }
                } catch (e) {
                    caught3 <- e.ToStr()
                }
                PrintLine(total.ToStr() + "," + n1.ToStr() + "," + n2.ToStr() + "," + t.ToStr() + "," + n3.ToStr() + "," + caught.ToStr() + "," + n4.ToStr() + "," + caught2.ToStr() + "," + n5.ToStr() + "," + seen.ToStr() + "," + n6.ToStr() + "," + n7.ToStr() + "," + tail + "," + caught3)

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "3,1,2,1,3,1,4,1,5,1,6,8,inner,outer,cleanup-error\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-006-N6",
            FeatureIds = ["SYN-PAT-006"],
            ScenarioIds = ["SYN-PAT-006:body_forin_resume", "SYN-PAT-006:recreate_after_break"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func src() {
                    for i in [1, 2, 3, 4, 5] {
                        yield i
                    }
                }
                total <- 0
                count <- 0
                for v in src() {
                    total <- total + v
                    count <- count + 1
                }
                first <- 0
                for v in src() {
                    first <- v
                    break
                }
                count2 <- 0
                for v in src() {
                    count2 <- count2 + 1
                }
                PrintLine(total.ToStr() + "," + count.ToStr() + "," + first.ToStr() + "," + count2.ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "15,5,1,5\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-003-N4",
            FeatureIds = ["SYN-PAT-003"],
            ScenarioIds = ["SYN-PAT-003:outer_variable_capture", "SYN-PAT-003:multi_level_filters", "SYN-PAT-003:result_as_value", "SYN-PAT-003:string_source", "SYN-PAT-003:empty_source"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                n <- 3
                a <- [x * n for x in [1, 2]]
                b <- [x * y for x in [1, 2, 3] if x > 1 for y in [10, 20] if y > 15]
                c <- [x + 1 for x in [1, 2, 3]][2]
                d <- [ch for ch in "abc"]
                e <- [x for x in []]
                PrintLine(a.ToStr() + "|" + b.ToStr() + "|" + c.ToStr() + "|" + d.Length.ToStr() + "," + d[1] + "|" + e.Length.ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "[3, 6]|[40, 60]|4|3,b|0\n")
        },
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void PatternQueryContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void PatternQuerySuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
