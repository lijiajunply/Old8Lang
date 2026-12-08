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
        }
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
