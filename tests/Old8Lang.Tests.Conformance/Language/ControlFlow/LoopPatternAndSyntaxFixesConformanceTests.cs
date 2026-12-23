namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

/// <summary>
/// 语法精简与循环模式回归契约：对象属性/getter、循环作用域与闭包、跨模块 union 身份、
/// 字符模式、默认值动态性、新增捕获头与 mixin 继承约束。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class LoopPatternAndSyntaxFixesConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-CTL-005-LOOP-OBJ-PROP",
            FeatureIds = ["SYN-CTL-005"],
            ScenarioIds = ["SYN-CTL-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Rect {
                    public w:int <- 3
                    public h:int <- 4
                    public area:int -> this.w * this.h
                }
                total <- 0
                for {area: a, missing: m} in [Rect()] {
                    total <- total + 100
                }
                for {area: a} in [Rect()] {
                    total <- total + a
                }
                PrintLine(total.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "12\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-005-LOOP-GETTER-ERROR",
            FeatureIds = ["SYN-CTL-005"],
            ScenarioIds = ["SYN-CTL-005:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class Boom {
                    public x:int {
                        get { throw ValueError("getter_boom") }
                    }
                }
                for {x: v} in [Boom()] {
                    PrintLine("hit")
                }
                PrintLine("after")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                messageContains: ["getter_boom"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-005-LOOP-SHADOW-CLOSURE",
            FeatureIds = ["SYN-CTL-005"],
            ScenarioIds = ["SYN-CTL-005:normal"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                func shadow() {
                    n <- 999
                    for n:int in [1, 2] {
                        PrintLine(n.ToString())
                    }
                    for n in [1, 2] if n > 0 {
                        PrintLine(n.ToString())
                    }
                    PrintLine(n.ToString())
                }
                func closures() {
                    fns <- {}
                    for n:int in [1, 2, 3] {
                        fns.Add(() -> n)
                    }
                    for fn in fns {
                        PrintLine(fn().ToString())
                    }
                }
                func whileClosures() {
                    fns <- {}
                    words <- {"a", "b", ""}
                    idx <- 0
                    func next():string {
                        v <- words[idx]
                        idx <- idx + 1
                        return v
                    }
                    while next() is line:string and line != "" {
                        fns.Add(() -> line)
                    }
                    for fn in fns {
                        PrintLine(fn())
                    }
                }
                shadow()
                closures()
                whileClosures()
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "1\n2\n1\n2\n999\n1\n2\n3\na\nb\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-005-LOOP-UNION-IDENTITY",
            FeatureIds = ["SYN-CTL-005"],
            ScenarioIds = ["SYN-CTL-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SupportFiles = new Dictionary<string, string>
            {
                ["loop_union_a.old8"] = """
                    union Box { Val(x:int) }
                    func makeA():Box -> Box.Val(1)
                    """,
                ["loop_union_b.old8"] = """
                    union Box { Val(x:int) }
                    func makeB():Box -> Box.Val(2)
                    """
            },
            SourceCode = """
                import "loop_union_a" as A
                import "loop_union_b" as B
                sum <- 0
                for A.Box.Val(x) in [A.makeA(), B.makeB()] {
                    sum <- sum + x
                }
                PrintLine(sum.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-005-LOOP-CHAR-PATTERN",
            FeatureIds = ["SYN-CTL-005"],
            ScenarioIds = ["SYN-CTL-005:range_fast_path_and_char_range"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                c1 <- 0
                for ['a'~'c'] in ['a', 'b', 'z'] { c1 <- c1 + 1 }
                c2 <- 0
                for 'a' in ['a', 'b'] { c2 <- c2 + 1 }
                PrintLine(c1.ToStr() + "," + c2.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "2,1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-005-LOOP-NONBOOL-GUARD-ERR",
            FeatureIds = ["SYN-CTL-005"],
            ScenarioIds = ["SYN-CTL-005:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                for n in [1, 2] if 123 { PrintLine(n) }
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-PAT-002-NESTED-LOOKAHEAD",
            FeatureIds = ["SYN-PAT-002"],
            ScenarioIds = ["SYN-PAT-002:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                r1 <- 0
                for [x:int, ..rest] in [[1, 2], [3, 4]] { r1 <- r1 + x }
                r2 <- 0
                for [(a, b), ..rest] in [[(1, 2), (3, 4)]] { r2 <- r2 + a + b }
                union LocalResult { Ok(x:int) Err(msg:string) }
                r3 <- 0
                for [LocalResult.Ok(x), ..rest] in [[LocalResult.Ok(5), LocalResult.Err("e")]] { r3 <- r3 + x }
                d <- {"k": "ok", "v": 1}
                r4 <- switch d { case {k: "ok", v: n} -> n default -> 0 }
                r5 <- switch 5 { case _ if 5 > 3 -> "big" default -> "small" }
                r6 <- switch 1 { case _ if 1 > 3 -> "big" default -> "small" }
                PrintLine($"{r1},{r2},{r3},{r4},{r5},{r6}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "4,3,5,1,big,small\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-005-LOOP-PRIVATE-PROPERTY-ERR",
            FeatureIds = ["SYN-CTL-005"],
            ScenarioIds = ["SYN-CTL-005:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class Secret {
                    private x:int -> 42
                }
                for {x: v} in [Secret()] {
                    PrintLine(v.ToStr())
                }
                PrintLine("after")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ACCESS_VIOLATION_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-005-LOOP-PRIVATE-FIELD-ERR",
            FeatureIds = ["SYN-CTL-005"],
            ScenarioIds = ["SYN-CTL-005:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class Secret {
                    private x:int <- 42
                }
                for {x: v} in [Secret()] {
                    PrintLine(v.ToStr())
                }
                PrintLine("after")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ACCESS_VIOLATION_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-DEFAULT-DYNAMIC",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:normal", "SYN-FN-001:named_and_default_args"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func auto(port <- 8080):string -> port.ToStr()
                func typed(port:int <- 8080):string -> port.ToStr()
                PrintLine(auto() + "," + auto("auto") + "," + typed() + "," + typed(9000))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "8080,auto,8080,9000\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-DEFAULT-ANNOTATION-ERR",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                func typed(port:int <- 8080):void {
                    PrintLine(port.ToStr())
                }
                typed("auto")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-ERR-001-CATCH-TYPE-NO-BIND",
            FeatureIds = ["SYN-ERR-001"],
            ScenarioIds = ["SYN-ERR-001:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                e <- "outer"
                try {
                    throw ValueError("boom")
                } catch :ValueError {
                    PrintLine("caught:" + e)
                }
                try {
                    throw ValueError("named")
                } catch err:ValueError {
                    PrintLine("named:" + err.Message)
                }
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "caught:outer\nnamed:named\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-MIXIN-CLASS-BASE-ERR",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class Base {}
                mixin M : Base {}
                PrintLine("after")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["mixin"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    messageContains: ["mixin"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    messageContains: ["mixin"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-ARROW-TYPE-NONFUNC-ERR",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:normal"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                func apply(f:(int)->int):void { PrintLine(f) }
                apply(42)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void LoopPatternAndSyntaxContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void LoopPatternAndSyntaxSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
