using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 运算符与访问语法族（SYN-OP-001..009）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class OperatorsConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-N1",
            FeatureIds = ["SYN-OP-001"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                a <- 2 + 3 * 4
                b <- (2 + 3) * 4
                c <- 7 / 3
                d <- 7 % 3
                e <- 2.0 ^ 3
                f <- 2.0 ^ 2.0 ^ 3.0
                g <- -5
                h <- 7.0 / 2
                PrintLine($"{a},{b},{c},{d},{e},{f},{g},{h}")
                """,
            ObservedGlobals = ["a", "b", "c", "d", "e", "f", "g", "h"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "14,20,2,1,8,256,-5,3.5\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.Int(14),
                    ["b"] = ObservedValue.Int(20),
                    ["c"] = ObservedValue.Int(2),
                    ["d"] = ObservedValue.Int(1),
                    ["e"] = ObservedValue.Double(8.0),
                    ["f"] = ObservedValue.Double(256.0),
                    ["g"] = ObservedValue.Int(-5),
                    ["h"] = ObservedValue.Double(3.5)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-E1",
            FeatureIds = ["SYN-OP-001"],
            ScenarioIds = ["SYN-OP-001:div_mod_zero_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                x <- 10
                y <- 0
                z <- x / y
                PrintLine(z)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ZERO_DIVISION_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-002-N1",
            FeatureIds = ["SYN-OP-002"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                r1 <- 3 < 5
                r2 <- 5 >= 5
                r3 <- "ell" in "hello"
                r4 <- 2 in {1, 2, 3}
                r5 <- "a" in {"a": 1}
                r6 <- 42 is int
                r7 <- "s" is string
                r8 <- 3.5 is double
                PrintLine($"{r1},{r2},{r3},{r4},{r5},{r6},{r7},{r8}")
                """,
            ObservedGlobals = ["r1", "r6", "r8"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "true,true,true,true,true,true,true,true\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r1"] = ObservedValue.Bool(true),
                    ["r6"] = ObservedValue.Bool(true),
                    ["r8"] = ObservedValue.Bool(true)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-003-N1",
            FeatureIds = ["SYN-OP-003"],
            ScenarioIds = ["SYN-OP-003:short_circuit_side_effect"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                calls <- 0

                func bump() -> bool {
                    calls <- calls + 1
                    return true
                }

                a <- false && bump()
                b <- true || bump()
                c <- not false
                d <- 1 < 2 and 2 < 3
                PrintLine($"{calls},{a},{b},{c},{d}")
                """,
            ObservedGlobals = ["calls", "a", "b", "c", "d"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "0,false,true,true,true\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["calls"] = ObservedValue.Int(0),
                    ["a"] = ObservedValue.Bool(false),
                    ["b"] = ObservedValue.Bool(true),
                    ["c"] = ObservedValue.Bool(true),
                    ["d"] = ObservedValue.Bool(true)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-004-N1",
            FeatureIds = ["SYN-OP-004"],
            ScenarioIds = ["SYN-OP-004:normal", "SYN-OP-004:side_effect"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                i <- 5
                i++
                afterInc <- i
                i--
                afterDec <- i
                PrintLine($"{afterInc},{afterDec}")
                """,
            ObservedGlobals = ["afterInc", "afterDec"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "6,5\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["afterInc"] = ObservedValue.Int(6),
                    ["afterDec"] = ObservedValue.Int(5)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-005-N1",
            FeatureIds = ["SYN-OP-005"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                a <- 10 > 5 ? "big" : "small"
                b <- 3 > 5 ? "big" : "small"
                n <- 7
                c <- n % 2 == 0 ? (n > 6 ? "even-large" : "even") : "odd"
                PrintLine($"{a},{b},{c}")
                """,
            ObservedGlobals = ["a", "b", "c"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "big,small,odd\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.String("big"),
                    ["b"] = ObservedValue.String("small"),
                    ["c"] = ObservedValue.String("odd")
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-006-N1",
            FeatureIds = ["SYN-OP-006"],
            ScenarioIds = ["SYN-OP-006:lazy_rhs_side_effect"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                calls <- 0

                func fallback() -> string {
                    calls <- calls + 1
                    return "fb"
                }

                present <- "ok"
                missing <- null
                a <- present ?? fallback()
                b <- missing ?? fallback()
                PrintLine($"{a},{b},{calls}")
                """,
            ObservedGlobals = ["a", "b", "calls"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "ok,fb,1\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.String("ok"),
                    ["b"] = ObservedValue.String("fb"),
                    ["calls"] = ObservedValue.Int(1)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-007-N1",
            FeatureIds = ["SYN-OP-007"],
            ScenarioIds = ["SYN-OP-007:null_short_circuit", "SYN-OP-007:args_not_eval_on_null"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                class User {
                    public name:string

                    func init(n:string) -> void {
                        this.name <- n
                    }

                    public func greet(x:string) -> string {
                        return "hi-" + x
                    }
                }

                u <- User("ann")
                missing <- null
                calls <- 0

                func arg() -> string {
                    calls <- calls + 1
                    return "x"
                }

                n1 <- u.name
                g1 <- u.greet("bob")
                n2 <- missing?.name
                n3 <- missing?.greet(arg())
                n4 <- u?.name
                PrintLine($"{n1},{g1},{n2},{n3},{n4},{calls}")
                """,
            ObservedGlobals = ["n1", "g1", "n2", "n3", "n4", "calls"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "ann,hi-bob,null,null,ann,0\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["n1"] = ObservedValue.String("ann"),
                    ["g1"] = ObservedValue.String("hi-bob"),
                    ["n2"] = ObservedValue.Null(),
                    ["n3"] = ObservedValue.Null(),
                    ["n4"] = ObservedValue.String("ann"),
                    ["calls"] = ObservedValue.Int(0)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-008-N1",
            FeatureIds = ["SYN-OP-008"],
            ScenarioIds = ["SYN-OP-008:negative_index"],
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                arr <- [10, 20, 30]
                first <- arr[0]
                last <- arr[-1]
                arr[1] <- 200
                mid <- arr[1]

                lst <- {1, 2, 3}
                lst[0] <- 9
                lstFirst <- lst[0]

                d <- {"a": 1}
                d["b"] <- 2
                dv <- d["b"]
                PrintLine($"{first},{last},{mid},{lstFirst},{dv}")
                """,
            ObservedGlobals = ["first", "last", "arr", "lst", "dv"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "10,30,200,9,2\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["first"] = ObservedValue.Int(10),
                    ["last"] = ObservedValue.Int(30),
                    ["arr"] = ObservedValue.Array(ObservedValue.Int(10), ObservedValue.Int(200), ObservedValue.Int(30)),
                    ["lst"] = ObservedValue.List(ObservedValue.Int(9), ObservedValue.Int(2), ObservedValue.Int(3)),
                    ["dv"] = ObservedValue.Int(2)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-008-E1",
            FeatureIds = ["SYN-OP-008"],
            ScenarioIds = ["SYN-OP-008:out_of_bounds_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                a <- [1, 2, 3]
                x <- a[10]
                PrintLine(x)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INDEX_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-009-N1",
            FeatureIds = ["SYN-OP-009"],
            ScenarioIds = ["SYN-OP-009:single_eval_lhs_first", "SYN-OP-009:named_default_args"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                leftHits <- 0

                func twice(x:int) -> int {
                    return x * 2
                }

                func add(a:int, b:int) -> int {
                    return a + b
                }

                func left() -> int {
                    leftHits <- leftHits + 1
                    return 5
                }

                r1 <- 5 |> twice
                r2 <- 5 |> add(3)
                r3 <- 5 |> add(b: 3)
                r4 <- 5 |> twice |> twice
                r5 <- 1 + 2 |> twice
                r6 <- left() |> twice
                PrintLine($"{r1},{r2},{r3},{r4},{r5},{r6},{leftHits}")
                """,
            ObservedGlobals = ["r1", "r2", "r3", "r4", "r5", "r6", "leftHits"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "10,8,8,20,6,10,1\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r1"] = ObservedValue.Int(10),
                    ["r2"] = ObservedValue.Int(8),
                    ["r3"] = ObservedValue.Int(8),
                    ["r4"] = ObservedValue.Int(20),
                    ["r5"] = ObservedValue.Int(6),
                    ["r6"] = ObservedValue.Int(10),
                    ["leftHits"] = ObservedValue.Int(1)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-P1",
            FeatureIds = ["SYN-OP-001"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-001:precedence_associativity"],
            SourceCode = """
                a <- 2 + 3 * 4
                b <- 100 / 10 / 2
                c <- 10 - 3 - 2
                d <- 2.0 ^ 3.0 ^ 2.0
                e <- -2.0 ^ 2.0
                f <- 2 * 3 % 4
                PrintLine($"{a},{b},{c},{d},{e},{f}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "14,5,5,512,4,2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-T1",
            FeatureIds = ["SYN-OP-001"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-001:type_combinations"],
            SourceCode = """
                a <- 1 + 2.5
                b <- "a" + "b"
                c <- 2 * 1.5
                d <- 5 - 2.0
                e <- "ab" + 1
                PrintLine($"{a},{b},{c},{d}")
                PrintLine(e)
                PrintLine((a is double).ToStr() + "," + (c is double).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "3.5,ab,3,3\nab1\ntrue,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-D1",
            FeatureIds = ["SYN-OP-001"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-001:div_mod_zero_negative"],
            SourceCode = """
                a <- -7 / 2
                b <- -7 % 2
                c <- 7 % -2
                d <- -7.5 / 2.5
                e <- 7.0 % 2.0
                PrintLine($"{a},{b},{c},{d},{e}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "-3,-1,1,-3,1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-O1",
            FeatureIds = ["SYN-OP-001"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-001:int32_overflow_diff"],
            SourceCode = """
                a <- 2147483647
                b <- a + 1
                PrintLine(b.ToStr())
                PrintLine((b is double).ToStr() + "," + (b is int).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2147483648\ntrue,false\n"),
            // 已知差异（MODE_SUPPORT 已知限制）：解释器/VM 溢出提升，IL 32 位 unchecked 回绕；
            // VM 提升后的数值既不满足 is double 也不满足 is int。
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.Success(
                    stdout: "-2147483648\nfalse,true\n",
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "2147483648\nfalse,false\n",
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-C1",
            FeatureIds = ["SYN-OP-001"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-001:collection_concat"],
            SourceCode = """
                xa <- [1, 2]
                xb <- {1, 2}
                a <- xa + [3, 4]
                b <- xb + {3}
                PrintLine(a.ToStr())
                PrintLine(b.ToStr())
                PrintLine(xa.ToStr() + "|" + xb.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "[1, 2, 3, 4]\n[1, 2, 3]\n[1, 2]|[1, 2]\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-002-T1",
            FeatureIds = ["SYN-OP-002"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-002:type_combinations"],
            SourceCode = """
                r1 <- 1 == 1.0
                r2 <- 1 != 2
                r3 <- "1" == 1
                r4 <- null == null
                r5 <- true == true
                r6 <- 2.5 < 3
                PrintLine($"{r1},{r2},{r3},{r4},{r5},{r6}")
                """,
            ObservedGlobals = ["r1", "r3", "r4"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "true,true,false,true,true,true\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r1"] = ObservedValue.Bool(true),
                    ["r3"] = ObservedValue.Bool(false),
                    ["r4"] = ObservedValue.Bool(true)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-002-I1",
            FeatureIds = ["SYN-OP-002"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-002:in_collection_dict_string"],
            SourceCode = """
                r1 <- 2 in [1, 2, 3]
                r2 <- "b" in {"a": 1, "b": 2}
                r3 <- "ell" in "hello"
                r4 <- !(9 in [1, 2])
                PrintLine($"{r1},{r2},{r3},{r4}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "true,true,true,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-002-S1",
            FeatureIds = ["SYN-OP-002"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-002:is_type_narrowing"],
            SourceCode = """
                x <- 42
                s <- "str"
                r1 <- x is int
                r2 <- x is string
                r3 <- s is string
                PrintLine($"{r1},{r2},{r3}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "true,false,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-002-E1",
            FeatureIds = ["SYN-OP-002"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-OP-002:chained_comparison_negative"],
            SourceCode = """
                r <- 1 < 2 < 3
                PrintLine(r.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // IL 在编译期做布尔比较检查，报同一错误码但阶段为 Compile。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-003-N2",
            FeatureIds = ["SYN-OP-003"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-003:normal"],
            SourceCode = """
                a <- true && false
                b <- true || false
                c <- true xor false
                d <- not false
                e <- !true
                f <- true and false
                g <- false or true
                PrintLine($"{a},{b},{c},{d},{e},{f},{g}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "false,true,true,true,false,false,true\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // 已知缺陷（changes/Todo.md）：VM `true xor false` 返回 false。
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "false,true,false,true,false,false,true\n",
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-003-P1",
            FeatureIds = ["SYN-OP-003"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-003:precedence_associativity"],
            SourceCode = """
                a <- true || false && false
                b <- false && true || true
                c <- not true && false
                p <- 1 + 2 * 3 == 7 && true
                PrintLine($"{a},{b},{c},{p}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "false,true,false,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-003-E1",
            FeatureIds = ["SYN-OP-003"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-OP-003:non_bool_negative"],
            SourceCode = """
                r <- 1 && true
                PrintLine(r.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "TYPE_ERROR",
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "TYPE_ERROR",
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-005-T1",
            FeatureIds = ["SYN-OP-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-005:nested_ternary"],
            SourceCode = """
                a <- true ? false ? 1 : 2 : 3
                b <- false ? 1 : true ? 2 : 3
                PrintLine($"{a},{b}")
                """,
            ObservedGlobals = ["a", "b"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "2,2\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.Int(2),
                    ["b"] = ObservedValue.Int(2)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-005-L1",
            FeatureIds = ["SYN-OP-005"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-OP-005:branch_lazy_side_effect"],
            SourceCode = """
                calls <- 0

                func bump() -> int {
                    calls <- calls + 1
                    return calls
                }

                a <- true ? 10 : bump()
                b <- false ? bump() : 20
                PrintLine($"{a},{b},{calls}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "10,20,0\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-005-M1",
            FeatureIds = ["SYN-OP-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-005:mixed_branch_types"],
            SourceCode = """
                a <- true ? 1 : "x"
                b <- false ? 1 : "x"
                PrintLine(a.ToStr() + "|" + b.ToStr())
                PrintLine((a is int).ToStr() + "," + (b is string).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1|x\ntrue,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-006-N2",
            FeatureIds = ["SYN-OP-006"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-006:normal"],
            SourceCode = """
                a <- 5 ?? 9
                b <- null ?? 9
                PrintLine($"{a},{b}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "5,9\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-006-S1",
            FeatureIds = ["SYN-OP-006"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-OP-006:single_eval_lhs"],
            SourceCode = """
                calls <- 0

                func lhs() -> string {
                    calls <- calls + 1
                    return "v"
                }

                r <- lhs() ?? "fb"
                PrintLine($"{r},{calls}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "v,1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-006-F1",
            FeatureIds = ["SYN-OP-006"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-006:falsy_non_null_preserved"],
            SourceCode = """
                a <- 0 ?? 5
                b <- "" ?? "x"
                c <- false ?? true
                PrintLine($"{a}|{b}|{c}")
                """,
            ObservedGlobals = ["a", "c"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "0||false\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.Int(0),
                    ["c"] = ObservedValue.Bool(false)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-006-A1",
            FeatureIds = ["SYN-OP-006"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-006:left_associative"],
            SourceCode = """
                a <- null ?? null ?? 3
                b <- 10 ?? null ?? 2
                PrintLine($"{a},{b}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "3,10\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-006-Y1",
            FeatureIds = ["SYN-OP-006"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-006:nullable_value_type"],
            SourceCode = """
                x:int? <- null
                y <- x ?? 7
                PrintLine(y.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "7\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-007-N2",
            FeatureIds = ["SYN-OP-007"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-007:normal"],
            SourceCode = """
                class User {
                    public name:string

                    func init(n:string) -> void {
                        this.name <- n
                    }

                    public func greet(x:string) -> string {
                        return "hi-" + x
                    }
                }

                u <- User("ann")
                a <- u.name
                b <- u.greet("bob")
                PrintLine($"{a},{b}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "ann,hi-bob\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-007-S1",
            FeatureIds = ["SYN-OP-007"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-OP-007:single_eval_receiver"],
            SourceCode = """
                class User {
                    public name:string

                    func init(n:string) -> void {
                        this.name <- n
                    }
                }

                calls <- 0

                func recv() -> User {
                    calls <- calls + 1
                    return User("a")
                }

                r <- recv()?.name
                PrintLine($"{r},{calls}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "a,1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-007-E1",
            FeatureIds = ["SYN-OP-007"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-OP-007:missing_member_negative"],
            SourceCode = """
                class User {
                    public name:string

                    func init(n:string) -> void {
                        this.name <- n
                    }
                }

                u <- User("ann")
                x <- u.nope
                PrintLine(x.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ATTRIBUTE_ERROR",
                messageContains: ["nope"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // 已知差异（MODE_SUPPORT 已知限制）：IL 在编译期报 INVALID_OPERATION_ERROR。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["nope"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-007-E2",
            FeatureIds = ["SYN-OP-007"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-OP-007:underscore_member_negative_syntax"],
            SourceCode = """
                class User {
                    public name:string

                    func init(n:string) -> void {
                        this.name <- n
                    }
                }

                u <- User("ann")
                x <- u._x
                PrintLine(x.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ATTRIBUTE_ERROR",
                messageContains: ["_x"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // 下划线成员并非语法错误：三模式都按「成员不存在」拒绝，IL 在编译期报不同错误码。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["_x"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-008-N2",
            FeatureIds = ["SYN-OP-008"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-008:normal"],
            SourceCode = """
                arr <- [1, 2, 3]
                d <- {"k": 10}
                lst <- {4, 5}
                a <- arr[0]
                b <- d["k"]
                c <- lst[1]
                PrintLine($"{a},{b},{c}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,10,5\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-008-E2",
            FeatureIds = ["SYN-OP-008"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-OP-008:dict_missing_key_error"],
            SourceCode = """
                d <- {"a": 1}
                x <- d["zzz"]
                PrintLine(x.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "KEY_ERROR",
                messageContains: ["zzz"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-008-S1",
            FeatureIds = ["SYN-OP-008"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-008:string_tuple_index"],
            SourceCode = """
                s <- "hello"
                c1 <- s[0]
                c2 <- s[-1]
                t <- (1, 2, 3)
                tv <- t[0]
                PrintLine($"{c1},{c2},{tv}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "h,o,1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-009-N2",
            FeatureIds = ["SYN-OP-009"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-009:normal"],
            SourceCode = """
                func twice(x:int) -> int {
                    return x * 2
                }

                r <- 5 |> twice
                PrintLine(r.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "10\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-009-C1",
            FeatureIds = ["SYN-OP-009"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-009:chained_left_assoc"],
            SourceCode = """
                func twice(x:int) -> int {
                    return x * 2
                }

                func inc(x:int) -> int {
                    return x + 1
                }

                r <- 5 |> twice |> inc |> twice
                PrintLine(r.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "22\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-009-D1",
            FeatureIds = ["SYN-OP-009"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-009:func_ref_and_call_and_dot_chain"],
            SourceCode = """
                class Calc {
                    public func twice(x:int) -> int {
                        return x * 2
                    }
                }

                func add(a:int, b:int) -> int {
                    return a + b
                }

                c <- Calc()
                a <- 5 |> c.twice
                b <- 5 |> add(3)
                PrintLine($"{a},{b}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "10,8\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-009-E1",
            FeatureIds = ["SYN-OP-009"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OP-009:error_short_circuit_args"],
            SourceCode = """
                calls <- 0

                func arg() -> int {
                    calls <- calls + 1
                    return 1
                }

                func bomb() -> int {
                    x <- 1 / 0
                    return x
                }

                func add(a:int, b:int) -> int {
                    return a + b
                }

                n <- 0
                try {
                    r <- bomb() |> add(arg())
                } catch (e) {
                    n <- n + 1
                }
                PrintLine($"{n},{calls}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,0\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-009-E2",
            FeatureIds = ["SYN-OP-009"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-OP-009:invalid_target_negative_syntax"],
            SourceCode = """
                r <- 5 |> 3
                PrintLine(r.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR",
                messageContains: ["管道右侧"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-008-N3",
            FeatureIds = ["SYN-OP-008"],
            ScenarioIds = ["SYN-OP-008:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                arr <- [1, 2, 3]
                arr[1] <- "hello"
                first <- arr[0]
                third <- arr[2]
                mixed <- [1, "x", true]
                mixed[0] <- 2.5
                PrintLine(arr[1] + "|" + first.ToStr() + "," + third.ToStr() + "|" + mixed[0].ToStr() + "," + mixed[1] + "," + mixed[2].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "hello|1,3|2.5,x,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-N2",
            FeatureIds = ["SYN-OP-001"],
            ScenarioIds = ["SYN-OP-001:normal"],
            ScenarioKind = ScenarioKind.Normal,
            // 数字与字符串混排的拼接顺序与显示：数值先按数值运算，再与字符串拼接。
            SourceCode = """
                a <- 5 + 2.5 + "10"
                b <- "x" + 5
                c <- 1 + 2 + "z"
                PrintLine(a + "|" + b + "|" + c)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "7.510|x5|3z\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-N3",
            FeatureIds = ["SYN-OP-001"],
            ScenarioKind = ScenarioKind.Normal,
            // 幂的零底/零次约定与 double 溢出显示。
            SourceCode = """
                p1 <- 0 ^ 5
                p2 <- 5 ^ 0
                p3 <- 0 ^ 0
                p4 <- 2.0 ^ 10.0
                inf <- 1.7976931348623157e308 * 10
                PrintLine(p1.ToStr() + "," + p2.ToStr() + "," + p3.ToStr() + "," + p4.ToStr() + "," + inf.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "0,1,1,1024,Infinity\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-E2",
            FeatureIds = ["SYN-OP-001"],
            ScenarioIds = ["SYN-OP-001:div_mod_zero_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                PrintLine("before")
                r <- 10 % 0
                PrintLine(r)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ZERO_DIVISION_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-N4",
            FeatureIds = ["SYN-OP-001"],
            ScenarioKind = ScenarioKind.SideEffect,
            // 非法操作数必须抛语言错误并可被 try/catch 捕获，而不是产生宿主垃圾值。
            SourceCode = """
                r1 <- ""
                r2 <- ""
                try { r1 <- [] * 2 } catch (e1) { r1 <- "mul:err" }
                try { n <- null; r2 <- n + 5 } catch (e2) { r2 <- "nulladd:err" }
                PrintLine(r1 + ";" + r2 + ";")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "mul:err;nulladd:err;\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-008-N4",
            FeatureIds = ["SYN-OP-008"],
            ScenarioIds = ["SYN-OP-008:normal"],
            ScenarioKind = ScenarioKind.SideEffect,
            // 空字符串/空数组/空列表的越界访问均抛语言错误，可被 try/catch 捕获。
            SourceCode = """
                s <- ""
                arr <- []
                li <- {}
                m1 <- ""
                m2 <- ""
                m3 <- ""
                try { q1 <- s[0] } catch (e1) { m1 <- "s:err" }
                try { q2 <- arr[0] } catch (e2) { m2 <- "a:err" }
                try { q3 <- li["k"] } catch (e3) { m3 <- "l:err" }
                PrintLine(m1 + ";" + m2 + ";" + m3 + ";")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "s:err;a:err;l:err;\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-006-N3",
            FeatureIds = ["SYN-OP-006"],
            ScenarioIds = ["SYN-OP-006:normal", "SYN-OP-006:nullable_value_type"],
            ScenarioKind = ScenarioKind.Normal,
            // object 返回 null 后接空值合并：同步与 async 两条路径都落到回退值。
            SourceCode = """
                func syncNull() -> object {
                    return null
                }

                async func asyncNull() -> object {
                    return null
                }

                a <- syncNull() ?? "fallback"
                b <- (await asyncNull()) ?? "fallback"
                PrintLine(a + "," + b)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "fallback,fallback\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-006-N4",
            FeatureIds = ["SYN-OP-006", "SYN-OP-007"],
            ScenarioIds = ["SYN-OP-006:lazy_rhs_side_effect"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                seq <- [0]

                async func step(tag) -> string {
                    seq[0] <- seq[0] + 1
                    return tag
                }

                async func boom() -> int {
                    x <- 1 / 0
                    return x
                }

                async func choose() -> int {
                    value <- 1 ?? await boom()
                    return value
                }

                class User {
                    func one(a) {
                        return a
                    }

                    func greet(a) {
                        return "user" + a
                    }
                }

                async func safeOne(candidate) -> string {
                    return candidate?.one(await step("arg")) ?? "none"
                }

                v1 <- await choose()
                r1 <- await safeOne(null)
                s1 <- seq[0]
                r2 <- await safeOne(User())
                s2 <- seq[0]

                g <- null

                async func setG() {
                    g <- "changed"
                    return "fallback"
                }

                async func coalesceGlobal() {
                    return g ?? await setG()
                }

                r3 <- await coalesceGlobal()
                gval <- g

                target <- User()

                async func wipeTarget(tag) {
                    target <- null
                    return tag
                }

                async func callTarget() {
                    return target?.greet(await wipeTarget("!"))
                }

                r4 <- await callTarget()
                tval <- target
                noneval <- target?.one("x") ?? "none"
                PrintLine($"{v1},{r1},{s1},{r2},{s2},{r3},{gval},{r4},{noneval}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,none,0,arg,1,fallback,changed,user!,none\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-007-N3",
            FeatureIds = ["SYN-OP-007", "SYN-FN-002"],
            ScenarioIds = ["SYN-OP-007:chained_receiver_single_eval", "SYN-OP-007:function_return_chaining", "SYN-OP-007:fluent_receiver_and_static_factory", "SYN-OP-007:indexed_member_chaining", "SYN-FN-002:returned_closure_chain"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                class Factory {
                    public calls:int <- 0
                    func get() -> list {
                        this.calls <- this.calls + 1
                        return {1, 2, 3, 4}
                    }
                }
                f <- Factory()
                count <- f.get().FindAll((x:int) -> x % 2 == 0).Count()
                values <- {1, 2, 3, 4}
                s1 <- values.FindAll((x:int) -> x % 2 == 0).Count().ToStr()
                calls <- 0
                func makeNums() -> list {
                    calls <- calls + 1
                    return {1, 2, 3, 4, 5}
                }
                r <- makeNums().Map((x:int) -> x * 2).Filter((x:int) -> x > 4).Count().ToStr()
                PrintLine(count.ToStr() + "," + f.calls.ToStr() + "," + s1 + "," + r + "," + calls.ToStr())
                class Leaf {
                    public label:string
                    func init(l:string) -> void { this.label <- l }
                    func getLabel() -> string { return this.label }
                }
                class Builder {
                    public total:int <- 0
                    public calls:int <- 0
                    func add(n:int) -> Builder {
                        this.total <- this.total + n
                        return this
                    }
                    func selfCall() -> int {
                        return this.add(5).add(10).total
                    }
                    func makeLeaf() -> Leaf {
                        this.calls <- this.calls + 1
                        return Leaf("  hello  ")
                    }
                    public static func create() -> Builder {
                        return Builder()
                    }
                }
                b <- Builder()
                r1 <- b.add(1).add(2).add(3).total
                r2 <- b.selfCall()
                r3 <- b.makeLeaf().getLabel().Trim().ToUpper()
                r4 <- Builder.create().add(7).add(8).total
                PrintLine(r1.ToStr() + "," + r2.ToStr() + "," + r3 + "," + b.calls.ToStr() + "," + r4.ToStr())
                simple <- {1, 2, 3}.Count().ToStr()
                func makeText() -> string {
                    return "  abc  "
                }
                func makeMap() -> dict {
                    return {"items": {10, 20, 30}}
                }
                func makeAdder(a:int) -> function {
                    return (b:int) -> (c:int) -> a + b + c
                }
                PrintLine(simple + "," + makeText().Trim().ToUpper() + "," + makeMap()["items"].Count().ToStr() + "," + makeMap()["items"][1].ToStr() + "," + makeAdder(10)(20)(30).ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2,1,2,3,1\n6,21,HELLO,1,15\n3,ABC,3,20,60\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-007-N4",
            FeatureIds = ["SYN-OP-007"],
            ScenarioIds = ["SYN-OP-007:null_receiver_catchable"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                m1 <- ""
                m2 <- ""
                m3 <- ""
                m4 <- ""
                try { x <- null; v <- x.name } catch (e) { m1 <- "member" }
                try { x <- null; v <- x.nope() } catch (e) { m2 <- "method" }
                try { x <- null; v <- x[0] } catch (e) { m3 <- "index" }
                try { x <- null; v <- x * 2 } catch (e) { m4 <- "arith" }
                PrintLine(m1 + "," + m2 + "," + m3 + "," + m4)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "member,method,index,arith\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-008-N5",
            FeatureIds = ["SYN-OP-008"],
            ScenarioIds = ["SYN-OP-008:out_of_bounds_collection_matrix"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                m1 <- ""
                m2 <- ""
                m3 <- ""
                m4 <- ""
                m5 <- ""
                m6 <- ""
                try { a <- [1,2,3]; v <- a[5] } catch (e) { m1 <- "arr+" }
                try { a <- [1,2,3]; v <- a[-4] } catch (e) { m2 <- "arr-" }
                try { l <- {10,20}; v <- l[2] } catch (e) { m3 <- "list+" }
                try { l <- {10,20}; v <- l[-3] } catch (e) { m4 <- "list-" }
                try { s <- "abc"; v <- s[5] } catch (e) { m5 <- "str+" }
                try { s <- "abc"; v <- s[-4] } catch (e) { m6 <- "str-" }
                PrintLine(m1 + "," + m2 + "," + m3 + "," + m4 + "," + m5 + "," + m6)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "arr+,arr-,list+,list-,str+,str-\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-008-E3",
            FeatureIds = ["SYN-OP-008"],
            ScenarioIds = ["SYN-OP-008:negative_index_message"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                arr <- [1, 2, 3]
                v <- arr[-5]
                PrintLine(v)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INDEX_ERROR",
                messageContains: ["-5"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-N5",
            FeatureIds = ["SYN-OP-001"],
            ScenarioIds = ["SYN-OP-001:floating_point_precision"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                a <- 0.1 + 0.2
                b <- 0.3
                c <- a == b
                d <- 1.0 / 3.0
                e <- 10 % 3
                PrintLine($"{a},{b},{c},{d},{e}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "0.30000000000000004,0.3,false,0.3333333333333333,1\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "0.30000000000000004,0.3,true,0.3333333333333333,1\n",
                    differenceDocAnchor: "changes/Todo.md")
            }
        },
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void OperatorContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void OperatorSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
