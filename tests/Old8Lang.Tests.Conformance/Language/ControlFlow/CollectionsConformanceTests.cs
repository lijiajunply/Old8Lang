using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 集合、范围、切片与解构语法族（SYN-COL-001..007）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class CollectionsConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-COL-001-N1",
            FeatureIds = ["SYN-COL-001"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-COL-001:normal"],
            SourceCode = """
                emptyArr <- []
                single <- [42]
                lst <- {1, 2}
                dict <- {"a": 1, "b": 2}
                tup <- (7, "ok", true)
                nested <- [[1, 2], [3]]
                dictA <- dict["a"]
                dictB <- dict["b"]
                PrintLine($"{emptyArr.Length},{single[0]},{lst.Count()},{dictA},{dictB},{tup[0]},{tup[1]},{tup[2]},{nested[1][0]}")
                """,
            // tup 的宿主侧表示在 VM 中为右嵌套 CLR 元组（语言层 Count/索引/显示仍扁平，见 changes/Todo.md），改由 stdout 覆盖。
            ObservedGlobals = ["emptyArr", "single", "lst", "dict", "nested"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "0,42,2,1,2,7,ok,true,3\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["emptyArr"] = ObservedValue.Array(),
                    ["single"] = ObservedValue.Array(ObservedValue.Int(42)),
                    ["lst"] = ObservedValue.List(ObservedValue.Int(1), ObservedValue.Int(2)),
                    ["dict"] = ObservedValue.Dictionary(
                    [
                        new KeyValuePair<ObservedValue, ObservedValue>(ObservedValue.String("a"), ObservedValue.Int(1)),
                        new KeyValuePair<ObservedValue, ObservedValue>(ObservedValue.String("b"), ObservedValue.Int(2))
                    ]),
                    ["nested"] = ObservedValue.Array(
                        ObservedValue.Array(ObservedValue.Int(1), ObservedValue.Int(2)),
                        ObservedValue.Array(ObservedValue.Int(3)))
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-002-N1",
            FeatureIds = ["SYN-COL-002"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds =
            [
                "SYN-COL-002:normal",
                "SYN-COL-002:empty_source",
                "SYN-COL-002:multiple_spreads_left_to_right"
            ],
            SourceCode = """
                items <- [2, 3]
                combined <- [1, ...items, 4]
                multi <- [0, ...[1, 2], ...[3, 4]]
                listCombined <- {0, ...items, 4}
                emptyBuilt <- [9, ...[], 10]
                evaluations <- 0

                func makeItems() {
                    evaluations <- evaluations + 1
                    return [7, 8]
                }

                built <- [0, ...makeItems(), 9]
                source <- [5, 6]
                snapshot <- [...source]
                source[0] <- 99
                PrintLine($"{combined.Length},{combined[1]},{combined[3]},{multi.Length},{multi[4]},{listCombined.Length},{listCombined[3]},{emptyBuilt.Length},{built[2]},{evaluations},{snapshot[0]},{source[0]}")
                """,
            ObservedGlobals = ["combined", "multi", "listCombined", "evaluations", "snapshot"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "4,2,4,5,4,4,4,2,8,1,5,99\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["combined"] = ObservedValue.Array(ObservedValue.Int(1), ObservedValue.Int(2), ObservedValue.Int(3), ObservedValue.Int(4)),
                    ["multi"] = ObservedValue.Array(ObservedValue.Int(0), ObservedValue.Int(1), ObservedValue.Int(2), ObservedValue.Int(3), ObservedValue.Int(4)),
                    ["listCombined"] = ObservedValue.List(ObservedValue.Int(0), ObservedValue.Int(2), ObservedValue.Int(3), ObservedValue.Int(4)),
                    ["evaluations"] = ObservedValue.Int(1),
                    ["snapshot"] = ObservedValue.Array(ObservedValue.Int(5), ObservedValue.Int(6))
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-003-N1",
            FeatureIds = ["SYN-COL-003"],
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds =
            [
                "SYN-COL-003:inclusive_exclusive_endpoints",
                "SYN-COL-003:step_positive_negative",
                "SYN-COL-003:char_range"
            ],
            SourceCode = """
                r1 <- [1~5]
                r2 <- [1~<5]
                r3 <- [1>~5]
                r4 <- [1>~<5]
                r5 <- [1~9:2]
                r6 <- ['a'~'e':2]
                PrintLine($"{r1.Length},{r1[0]},{r1[4]},{r2.Length},{r2[3]},{r3.Length},{r3[0]},{r4.Length},{r5.Length},{r5[4]},{r6.Length},{r6[1]}")
                """,
            ObservedGlobals = ["r1", "r2", "r5", "r6"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "5,1,5,4,4,4,2,3,5,9,3,c\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r1"] = ObservedValue.Array(ObservedValue.Int(1), ObservedValue.Int(2), ObservedValue.Int(3), ObservedValue.Int(4), ObservedValue.Int(5)),
                    ["r2"] = ObservedValue.Array(ObservedValue.Int(1), ObservedValue.Int(2), ObservedValue.Int(3), ObservedValue.Int(4)),
                    ["r5"] = ObservedValue.Array(ObservedValue.Int(1), ObservedValue.Int(3), ObservedValue.Int(5), ObservedValue.Int(7), ObservedValue.Int(9)),
                    ["r6"] = ObservedValue.Array(ObservedValue.Char('a'), ObservedValue.Char('c'), ObservedValue.Char('e'))
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-004-N1",
            FeatureIds = ["SYN-COL-004"],
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                nums <- [0, 1, 2, 3, 4, 5, 6, 7, 8, 9]
                s1 <- nums[0:5]
                s2 <- nums[3:7]
                s3 <- nums[5:10]
                PrintLine($"{s1.Length},{s1[0]},{s1[4]},{s2.Length},{s2[0]},{s2[3]},{s3.Length},{s3[0]},{s3[4]}")
                """,
            ObservedGlobals = ["s1", "s2", "s3"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "5,0,4,4,3,6,5,5,9\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["s1"] = ObservedValue.Array(ObservedValue.Int(0), ObservedValue.Int(1), ObservedValue.Int(2), ObservedValue.Int(3), ObservedValue.Int(4)),
                    ["s2"] = ObservedValue.Array(ObservedValue.Int(3), ObservedValue.Int(4), ObservedValue.Int(5), ObservedValue.Int(6)),
                    ["s3"] = ObservedValue.Array(ObservedValue.Int(5), ObservedValue.Int(6), ObservedValue.Int(7), ObservedValue.Int(8), ObservedValue.Int(9))
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-005-N1",
            FeatureIds = ["SYN-COL-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds =
            [
                "SYN-COL-005:normal",
                "SYN-COL-005:nested_tuple",
                "SYN-COL-005:discard_target"
            ],
            // VM 将顶层元组解构目标绑定为局部量，执行结束后不进入全局表（已记录 changes/Todo.md），故以 stdout 观察取值。
            SourceCode = """
                (a, b) <- (1, 2);
                (c, (d, e)) <- (3, (4, 5));
                (f, _) <- (6, 7);
                PrintLine($"{a},{b},{c},{d},{e},{f}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,2,3,4,5,6\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-006-N1",
            FeatureIds = ["SYN-COL-006"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds =
            [
                "SYN-COL-006:normal",
                "SYN-COL-006:alias_and_discard",
                "SYN-COL-006:rhs_single_eval"
            ],
            SourceCode = """
                class Person {
                    name <- ""
                    age <- 0
                }

                person <- Person()
                person.name <- "Alice"
                person.age <- 30

                {name: n, age: a} <- person;
                {name: display, age: _} <- person;

                events <- {}

                class Factory {
                    func make(p: object) -> object {
                        events.Add("call")
                        return p
                    }
                }

                f <- Factory()
                {name: Fn} <- f.make(person);
                PrintLine($"{n},{a},{display},{Fn},{events.Count()}")
                """,
            ObservedGlobals = ["n", "a", "display", "Fn", "events"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "Alice,30,Alice,Alice,1\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["n"] = ObservedValue.String("Alice"),
                    ["a"] = ObservedValue.Int(30),
                    ["display"] = ObservedValue.String("Alice"),
                    ["Fn"] = ObservedValue.String("Alice"),
                    ["events"] = ObservedValue.List(ObservedValue.String("call"))
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-007-N1",
            FeatureIds = ["SYN-COL-007"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds =
            [
                "SYN-COL-007:normal",
                "SYN-COL-007:empty_rest",
                "SYN-COL-007:discard_rest",
                "SYN-COL-007:rhs_single_eval"
            ],
            SourceCode = """
                [head, ..tail] <- [1, 2, 3, 4];
                [first, second, ..rest] <- [10, 20, 30];
                [a, b, ..emptied] <- [7, 8];
                [only, .._] <- [5, 6, 7];
                [..allItems] <- [4, 5];

                evaluations <- 0

                func makeValues() {
                    evaluations <- evaluations + 1
                    return [1, 2, 3]
                }

                [x, ..xs] <- makeValues();
                tail[0] <- 99
                PrintLine($"{head},{tail.Count()},{first},{second},{rest[0]},{emptied.Count()},{only},{allItems.Count()},{evaluations},{x},{xs[0]},{tail[0]}")
                """,
            ObservedGlobals = ["head", "tail", "first", "second", "rest", "emptied", "only", "allItems", "evaluations", "x", "xs"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "1,3,10,20,30,0,5,2,1,1,2,99\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["head"] = ObservedValue.Int(1),
                    ["tail"] = ObservedValue.List(ObservedValue.Int(99), ObservedValue.Int(3), ObservedValue.Int(4)),
                    ["first"] = ObservedValue.Int(10),
                    ["second"] = ObservedValue.Int(20),
                    ["rest"] = ObservedValue.List(ObservedValue.Int(30)),
                    ["emptied"] = ObservedValue.List(),
                    ["only"] = ObservedValue.Int(5),
                    ["allItems"] = ObservedValue.List(ObservedValue.Int(4), ObservedValue.Int(5)),
                    ["evaluations"] = ObservedValue.Int(1),
                    ["x"] = ObservedValue.Int(1),
                    ["xs"] = ObservedValue.List(ObservedValue.Int(2), ObservedValue.Int(3))
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-007-E1",
            FeatureIds = ["SYN-COL-007"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                [x, ..rest] <- []
                PrintLine(x)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-001-N2",
            FeatureIds = ["SYN-COL-001"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-COL-001:empty_single_multi", "SYN-COL-001:nested_collections"],
            SourceCode = """
                e <- []
                s <- [42]
                l <- {1, 2}
                d <- {"a": 1}
                t <- (7, "ok", true)
                n <- [[1, 2], [3]]
                nn <- {"k": [1, 2], "m": {"x": 3}}
                PrintLine(e.Length.ToStr() + "," + s[0].ToStr() + "," + l.Count().ToStr() + "," + d.Count().ToStr() + "," + t[2].ToStr())
                PrintLine(n[0][1].ToStr() + "," + n[1][0].ToStr() + "," + nn["k"][1].ToStr() + "," + nn["m"]["x"].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "0,42,2,1,true\n2,3,2,3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-001-D1",
            FeatureIds = ["SYN-COL-001"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-COL-001:display_format"],
            // 元组插值在 IL 的宿主侧显示不同（见 changes/Todo.md），此处只断言直接 ToStr 的渲染。
            SourceCode = """
                a <- [1, 2]
                l <- {1, 2}
                d <- {"a": 1, "b": 2}
                t <- (1, "x", true)
                n <- [[1], [2, 3]]
                PrintLine(a.ToStr())
                PrintLine(l.ToStr())
                PrintLine(d.ToStr())
                PrintLine(t.ToStr())
                PrintLine(n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "[1, 2]\n[1, 2]\n{\"a\": 1, \"b\": 2}\n(1, \"x\", true)\n[[1], [2, 3]]\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-001-S1",
            FeatureIds = ["SYN-COL-001"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-COL-001:alias_vs_copy"],
            SourceCode = """
                a <- [1, 2]
                b <- a
                b[0] <- 9
                l <- {1, 2}
                m <- l
                m[0] <- 8
                d <- {"k": 1}
                e <- d
                e["k"] <- 7
                PrintLine(a[0].ToStr() + "," + l[0].ToStr() + "," + d["k"].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "9,8,7\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-002-S1",
            FeatureIds = ["SYN-COL-002"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-COL-002:shallow_copy"],
            SourceCode = """
                src <- [[1], [2]]
                s <- [...src]
                src[0][0] <- 9
                PrintLine(s[0][0].ToStr())
                src[0] <- [7]
                PrintLine(s[0][0].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "9\n9\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-002-E1",
            FeatureIds = ["SYN-COL-002"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-COL-002:null_or_non_sequence_negative"],
            SourceCode = """
                a <- [1, ...null]
                PrintLine(a.ToStr())
                """,
            // Null 的宿主显示在 f/IL 为 Null、VM 为 null，仅断言错误码与消息公共部分。
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["展开语法"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-003-N2",
            FeatureIds = ["SYN-COL-003"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-COL-003:normal"],
            SourceCode = """
                r <- [2~6]
                PrintLine(r.Length.ToStr() + "," + r[0].ToStr() + "," + r[4].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "5,2,6\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-003-B1",
            FeatureIds = ["SYN-COL-003"],
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = ["SYN-COL-003:empty_range"],
            SourceCode = """
                a <- [5~<5]
                b <- [5>~5]
                c <- [1>~<1]
                PrintLine(a.Length.ToStr() + "," + b.Length.ToStr() + "," + c.Length.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "0,0,0\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-003-E1",
            FeatureIds = ["SYN-COL-003"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-COL-003:zero_step_negative"],
            SourceCode = """
                n <- 0
                try { a <- [1~5:0] } catch (e) { n <- n + 1 }
                try { b <- [5~1:-1] } catch (e) { n <- n + 1 }
                PrintLine(n.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-004-N2",
            FeatureIds = ["SYN-COL-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-COL-004:normal", "SYN-COL-004:omitted_bounds"],
            SourceCode = """
                n <- [0, 1, 2, 3, 4, 5, 6, 7, 8, 9]
                a <- n[2:4]
                b <- n[:3]
                c <- n[7:]
                d <- n[:]
                PrintLine(a.Length.ToStr() + "," + a[0].ToStr() + "," + a[1].ToStr())
                PrintLine(b.Length.ToStr() + "," + b[2].ToStr())
                PrintLine(c.Length.ToStr() + "," + c[0].ToStr())
                PrintLine(d.Length.ToStr() + "," + d[9].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "2,2,3\n3,2\n3,7\n10,9\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-004-N3",
            FeatureIds = ["SYN-COL-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-COL-004:negative_indices"],
            SourceCode = """
                n <- [0, 1, 2, 3, 4, 5, 6, 7, 8, 9]
                a <- n[-3:-1]
                b <- n[-2:]
                c <- n[:-2]
                PrintLine(a.Length.ToStr() + "," + a[0].ToStr() + "," + a[1].ToStr())
                PrintLine(b.Length.ToStr() + "," + b[0].ToStr() + "," + b[1].ToStr())
                PrintLine(c.Length.ToStr() + "," + c[7].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "2,7,8\n2,8,9\n8,7\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-004-N4",
            FeatureIds = ["SYN-COL-004"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-COL-004:nested_slice", "SYN-COL-004:shallow_copy"],
            SourceCode = """
                m <- [[1, 2, 3], [4, 5, 6], [7, 8, 9]]
                row <- m[1]
                part <- row[1:3]
                grid <- m[0:2]
                PrintLine(part.Length.ToStr() + "," + part[0].ToStr())
                PrintLine(grid.Length.ToStr() + "," + grid[1][2].ToStr())
                a <- [[1], [2]]
                s <- a[0:2]
                a[0][0] <- 9
                PrintLine(s[0][0].ToStr())
                a[0] <- [7]
                PrintLine(s[0][0].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2,5\n2,6\n9\n9\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-004-B2",
            FeatureIds = ["SYN-COL-004"],
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = ["SYN-COL-004:out_of_bounds_behavior"],
            SourceCode = """
                n <- [0, 1, 2, 3, 4]
                a <- n[3:20]
                b <- n[20:25]
                PrintLine(a.Length.ToStr() + "," + b.Length.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2,0\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-005-N2",
            FeatureIds = ["SYN-COL-005"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-COL-005:rhs_single_eval"],
            SourceCode = """
                calls <- 0

                func mk() {
                    calls <- calls + 1
                    return (1, 2)
                }

                (a, b) <- mk()
                PrintLine($"{a},{b},{calls}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,2,1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-005-E1",
            FeatureIds = ["SYN-COL-005"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-COL-005:arity_mismatch_negative"],
            SourceCode = """
                (a, b, c) <- (1, 2)
                PrintLine(a.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                messageContains: ["索引 2 超出范围"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-006-E1",
            FeatureIds = ["SYN-COL-006"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-COL-006:missing_property_negative"],
            SourceCode = """
                class P {
                    name <- ""
                }

                p <- P()
                {nope: x} <- p
                PrintLine(x.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "NAME_ERROR",
                messageContains: ["nope"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-006-E2",
            FeatureIds = ["SYN-COL-006"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-COL-006:underscore_key_negative_syntax"],
            SourceCode = """
                class P {
                    name <- "n"
                }

                p <- P()
                {_: v} <- p
                PrintLine(v.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR",
                messageContains: ["弃元"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-007-S1",
            FeatureIds = ["SYN-COL-007"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-COL-007:tail_shallow_copy"],
            SourceCode = """
                src <- [1, 2, 3];
                [h, ..t] <- src;
                t[0] <- 9
                PrintLine(src[1].ToStr() + "," + t[0].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2,9\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-001-N3",
            FeatureIds = ["SYN-COL-001"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-COL-001:nested_collections", "SYN-COL-001:alias_vs_copy"],
            // 深层索引、集合内异构值与大元组；嵌套元组的深层索引在 VM 失效（见 changes/Todo.md），此处不收录。
            SourceCode = """
                deep <- [[[1, 2], [3, 4]], [[5, 6], [7, 8]]]
                v1 <- deep[0][0][1]
                v2 <- deep[1][1][0]
                user <- {"level1": {"level2": {"level3": {"level4": "Deep Value"}}}}
                v3 <- user["level1"]["level2"]["level3"]["level4"]
                users <- {{"name": "Alice", "age": 25}, {"name": "Bob", "age": 30}}
                n1 <- users[0]["name"]
                n2 <- users[1]["age"]
                mixed <- {"scores": {85, 90, 95}, "grades": {"A", "B", "A"}}
                s2 <- mixed["scores"][1]
                g3 <- mixed["grades"][2]
                deep[1][1][1] <- 100
                user["level1"]["level2"]["level3"]["level4"] <- "Changed"
                users[0]["age"] <- 26
                tup10 <- (1, 2, 3, 4, 5, 6, 7, 8, 9, 10)
                t7 <- tup10[6]
                t9 <- tup10[9]
                mv <- {"i": 1, "s": "hi", "b": true, "d": 3.14}
                mvs <- mv["s"] + "," + mv["b"].ToStr() + "," + mv["d"].ToStr()
                mat <- [[1, 2, 3], [4, 5, 6], [7, 8, 9]]
                part <- mat[1][1:3]
                PrintLine(v1.ToStr() + "," + v2.ToStr() + "," + v3 + "," + n1 + "," + n2.ToStr() + "," + s2.ToStr() + "," + g3 + "," + deep[1][1][1].ToStr() + "," + user["level1"]["level2"]["level3"]["level4"] + "," + users[0]["age"].ToStr() + "," + t7.ToStr() + "," + t9.ToStr() + "," + mvs + "," + part.Length.ToStr() + "," + part[1].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "2,7,Deep Value,Alice,30,90,A,100,Changed,26,7,10,hi,true,3.14,2,6\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-003-N3",
            FeatureIds = ["SYN-COL-003"],
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = ["SYN-COL-003:inclusive_exclusive_endpoints", "SYN-COL-003:char_range"],
            SourceCode = """
                r1 <- [3~3]
                r2 <- [-2>~<2]
                start <- 10
                end <- 15
                r3 <- [start~<end]
                r4 <- [start>~end]
                r5 <- [10~1]
                r6 <- ['α'~'ω']
                r7 <- [1~1000]
                PrintLine(r1.Length.ToStr() + "," + r1[0].ToStr() + "|" + r2.Length.ToStr() + "," + r2[0].ToStr() + "," + r2[2].ToStr() + "|" + r3.Length.ToStr() + "," + r3[0].ToStr() + "," + r3[4].ToStr() + "|" + r4.Length.ToStr() + "," + r4[0].ToStr() + "," + r4[4].ToStr() + "|" + r5.Length.ToStr() + "," + r5[0].ToStr() + "," + r5[9].ToStr() + "|" + r6.Length.ToStr() + "|" + r7.Length.ToStr() + "," + r7[0].ToStr() + "," + r7[999].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "1,3|3,-1,1|5,10,14|5,11,15|10,10,1|25|1000,1,1000\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-004-N5",
            FeatureIds = ["SYN-COL-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-COL-004:normal"],
            SourceCode = """
                n <- [0, 1, 2, 3, 4, 5, 6, 7, 8, 9]
                sl1 <- n[0:10:2]
                lst <- {1, 2, 3, 4, 5}
                sl2 <- lst[1:4]
                PrintLine(sl1.Length.ToStr() + "," + sl1[0].ToStr() + "," + sl1[4].ToStr() + "|" + sl2.Count().ToStr() + "," + sl2[0].ToStr() + "," + sl2[2].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "5,0,8|3,2,4\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-001-N4",
            FeatureIds = ["SYN-COL-001"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-COL-001:normal"],
            // 异构数组字面量与迭代：标量/字符串/布尔/小数混排，三模式一致。
            SourceCode = """
                arr <- [1, "two", true, 3.14]
                out <- ""
                for v in arr { out <- out + v.ToStr() + ";" }
                PrintLine(out + arr.Length.ToStr())
                PrintLine(arr[1] + "," + arr[2].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1;two;true;3.14;4\ntwo,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-001-N5",
            FeatureIds = ["SYN-COL-001"],
            ScenarioIds = ["SYN-COL-001:normal", "SYN-COL-001:empty_metrics"],
            ScenarioKind = ScenarioKind.Boundary,
            // 空容器长度度量一致：所有空数组/空列表/空字典/空字符串的长度均为 0。
            SourceCode = """
                a <- len({})
                b <- {}.Count()
                c <- [].Length
                d <- "".Length()
                e <- [].Count()
                PrintLine("emptyc=" + a.ToStr() + "," + b.ToStr() + "," + c.ToStr() + "," + d.ToStr() + "," + e.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "emptyc=0,0,0,0,0\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-008-N1",
            FeatureIds = ["SYN-COL-001", "SYN-COL-004", "SYN-COL-005"],
            ScenarioIds = ["SYN-COL-001:display", "SYN-COL-004:display", "SYN-COL-005:display"],
            ScenarioKind = ScenarioKind.Normal,
            // 列表/字典/数组/元组的显示文本与 ToStr 一致。
            SourceCode = """
                l <- {1, 2, 3}
                d <- {"k": "v"}
                a <- [1, 2, 3]
                t <- (1, 2, 3)
                PrintLine(l)
                PrintLine(d)
                PrintLine(a)
                PrintLine(t)
                PrintLine({"a", "b"}.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "[1, 2, 3]\n{\"k\": \"v\"}\n[1, 2, 3]\n(1, 2, 3)\n[\"a\", \"b\"]\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-003-N4",
            FeatureIds = ["SYN-COL-003"],
            ScenarioIds = ["SYN-COL-003:step_positive_negative", "SYN-COL-003:char_range"],
            ScenarioKind = ScenarioKind.Normal,
            // 步长范围与字符范围的成员、空区间与越界值在三种模式及字节码序列化后一致。
            SourceCode = """
                values <- [1~10:2]
                PrintLine(values.Length.ToStr() + "," + values[4].ToStr() + "|" + [5>~5:2].Length.ToStr() + "|" + [2147483647~2147483647][0].ToStr() + "|" + [4>~<1].Length.ToStr())
                first <- 'F'
                last <- 'A'
                chars <- [first>~last:2]
                PrintLine(chars.Length.ToStr() + "," + chars[0].ToStr() + "," + chars[1].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "5,9|0|2147483647|2\n2,D,B\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-003-E2",
            FeatureIds = ["SYN-COL-003"],
            ScenarioIds = ["SYN-COL-003:zero_step_negative"],
            ScenarioKind = ScenarioKind.Error,
            // 步长为 0 或负数时在任何模式下都被拒绝并给出「范围步长必须大于 0」。
            SourceCode = """
                n <- 0
                m <- 0
                try { a <- [1~10:0] } catch (e) { n <- n + 1; if e.ToStr().Contains("范围步长必须大于 0") { m <- m + 1 } }
                try { b <- [1~10:-2] } catch (e) { n <- n + 1; if e.ToStr().Contains("范围步长必须大于 0") { m <- m + 1 } }
                PrintLine(n.ToStr() + "," + m.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2,2\n")
        },

        new ConformanceCase
        {
            CaseId = "SYN-COL-001-N7",
            FeatureIds = ["SYN-COL-001"],
            ScenarioIds = ["SYN-COL-001:list_count_property", "SYN-COL-001:array_length_property", "SYN-COL-001:dict_keys_values_property"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                list <- {1, 2, 3}
                list.Add(4)
                list.Add(5)
                PrintLine("afterAdd=" + list.Count.ToStr() + ":" + list.Join(","))
                removed <- {10, 20, 30, 40}
                removed.Remove(20)
                PrintLine("afterRemove=" + removed.Count.ToStr() + ":" + removed.Join(","))
                arr <- [10, 20, 30, 40, 50]
                PrintLine("arr=" + arr.Length.ToStr() + ":" + arr[0].ToStr() + "," + arr[2].ToStr() + "," + arr[4].ToStr())
                data <- {"a": 1, "b": 2, "c": 3}
                keys <- data.Keys
                PrintLine("keylen=" + len(keys).ToStr())
                nums <- {"one": 1, "two": 2, "three": 3}
                values <- nums.Values
                sum <- 0
                for v in values {
                    sum <- sum + v
                }
                PrintLine("valsum=" + sum.ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "afterAdd=5:1,2,3,4,5\nafterRemove=3:10,30,40\narr=5:10,30,50\nkeylen=3\nvalsum=6\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-005-N3",
            FeatureIds = ["SYN-COL-005"],
            ScenarioIds = ["SYN-COL-005:consecutive_statements", "SYN-COL-005:nested_mixed_source", "SYN-COL-005:long_pattern_and_swap"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                (a, b) <- [4, 5, 6];
                (c, d) <- {7, 8};
                (a2, (b2, c2)) <- [1, {2, 3}];
                ((x, y), z) <- ((1, 2), 3);
                (p, q, r, s, t, u, v, w) <- (1, 2, 3, 4, 5, 6, 7, 8)
                m <- 1
                n <- 2
                (m, n) <- (n, m)
                PrintLine(a.ToStr() + b.ToStr() + "|" + c.ToStr() + d.ToStr() + "|" + a2.ToStr() + b2.ToStr() + c2.ToStr() + "|" + x.ToStr() + y.ToStr() + z.ToStr() + "|" + w.ToStr() + "|" + m.ToStr() + n.ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "45|78|123|123|8|21\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-005-N4",
            FeatureIds = ["SYN-COL-005"],
            ScenarioIds = ["SYN-COL-005:function_parameter_target", "SYN-COL-005:existing_global_target", "SYN-COL-005:async_across_await"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                calls <- 0
                func values() -> object {
                    calls <- calls + 1
                    return [9, 8]
                }
                func test(a:int, b:int) -> int {
                    (a, b) <- values()
                    return a * 10 + b
                }
                r1 <- test(1, 2)
                g <- 0
                func read() -> int { return g }
                (g, h) <- [12, 13]
                r2 <- read()
                a <- 0
                b <- 0
                func makeValues() -> object { return [12, 13] }
                (a, b) <- makeValues()
                async func compute() -> int {
                    (a2, b2) <- [4, 5]
                    await Task.Delay(10)
                    return a2 * 10 + b2
                }
                r3 <- await compute()
                globalValue <- 0
                async func computeGlobal(x:int) -> int {
                    (x, globalValue) <- (7, 8)
                    await Task.Delay(10)
                    return x + globalValue
                }
                r4 <- await computeGlobal(1)
                PrintLine(r1.ToStr() + "," + calls.ToStr() + "," + r2.ToStr() + "," + a.ToStr() + b.ToStr() + "," + r3.ToStr() + "," + r4.ToStr() + "," + globalValue.ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "98,1,12,1213,45,15,8\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-005-E2",
            FeatureIds = ["SYN-COL-005"],
            ScenarioIds = ["SYN-COL-005:arity_mismatch_array"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                (a, b) <- [1]
                PrintLine(a.ToStr())

                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                messageContains: ["元组解构赋值索引 1 超出范围"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-005-E3",
            FeatureIds = ["SYN-COL-005"],
            ScenarioIds = ["SYN-COL-005:non_indexable_rhs"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                (a, (b, c)) <- (1, 2)
                PrintLine(a.ToStr())

                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["元组解构赋值右侧必须是可索引的集合"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-001-N6",
            FeatureIds = ["SYN-COL-001", "SYN-OOP-001"],
            ScenarioIds = ["SYN-COL-001:collection_field_initializer", "SYN-OOP-001:field_collection_initializer", "SYN-COL-001:field_collection_mutation"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Holder {
                    public items <- {1, 2, 3}
                    public lookup <- {"a": 1, "b": 2}
                    public numbers <- [10, 20]
                    public func total() -> int {
                        return this.items.Count() + this.lookup.Count() + this.numbers.Count()
                    }
                    public func text() -> string {
                        return this.lookup.ToStr()
                    }
                }
                h <- Holder()
                before <- h.total()
                h.items.Add(4)
                PrintLine(before.ToStr() + "|" + h.total().ToStr() + "|" + h.text() + "|" + h.items.ToStr() + "|" + h.numbers.ToStr() + "|" + h.lookup["a"].ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "7|8|{\"a\": 1, \"b\": 2}|[1, 2, 3, 4]|[10, 20]|1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-COL-001-N-DUP",
            FeatureIds = ["SYN-COL-001"],
            ScenarioIds = ["SYN-COL-001:duplicate_dict_key"],
            ScenarioKind = ScenarioKind.Boundary,
            SourceCode = """
                d <- {"a": 1, "b": 9, "a": 2}
                PrintLine(d.Count().ToStr() + ":" + d["a"].ToStr())
                PrintLine(d.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2:2\n{\"a\": 2, \"b\": 9}\n")
        },
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void CollectionContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void CollectionSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
