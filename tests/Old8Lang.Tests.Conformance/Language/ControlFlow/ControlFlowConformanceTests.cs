using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 变量与控制流语法族（SYN-CTL-001..007）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class ControlFlowConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-CTL-001-N1",
            FeatureIds = ["SYN-CTL-001"],
            ScenarioIds = ["SYN-CTL-001:normal", "SYN-CTL-001:global_vs_local"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                counter <- 0
                func bump() -> int {
                    counter <- counter + 1
                    return counter
                }
                a <- bump()
                b <- bump()
                func outer() -> int {
                    local <- 1
                    func inner() -> int {
                        local <- local + 10
                        return local
                    }
                    r <- inner()
                    return r + local
                }
                o <- outer()
                PrintLine($"{a},{b},{counter},{o}")
                """,
            ObservedGlobals = ["counter", "o"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "1,2,2,22\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["counter"] = ObservedValue.Int(2),
                    ["o"] = ObservedValue.Int(22)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-001-E1",
            FeatureIds = ["SYN-CTL-001"],
            ScenarioIds = ["SYN-CTL-001:undeclared_var_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                PrintLine(missingVar)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "NAME_ERROR",
                messageContains: ["missingVar"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "CompilerException",
                    messageContains: ["missingVar"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-N1",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioIds = ["SYN-CTL-002:normal", "SYN-CTL-002:del_and_rebind"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                _ <- 41
                v <- 10
                alias <- v
                del v
                v <- 20
                PrintLine($"{alias},{v}")
                """,
            ObservedGlobals = ["alias", "v"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "10,20\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["alias"] = ObservedValue.Int(10),
                    ["v"] = ObservedValue.Int(20)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-E1",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioIds = ["SYN-CTL-002:read_after_del_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                tmp <- 1
                del tmp
                PrintLine(tmp)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "VARIABLE_DELETED_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-003-N1",
            FeatureIds = ["SYN-CTL-003"],
            ScenarioIds = ["SYN-CTL-003:normal", "SYN-CTL-003:elif_chain", "SYN-CTL-003:nested_if"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func classify(n:int) -> string {
                    if n < 0 {
                        return "neg"
                    } elif n == 0 {
                        return "zero"
                    } else {
                        return "pos"
                    }
                }
                r <- classify(-2) + "," + classify(0) + "," + classify(3)
                nested <- "outer"
                if true {
                    if true { nested <- "inner1" } else { nested <- "inner2" }
                }
                PrintLine($"{r},{nested}")
                """,
            ObservedGlobals = ["r", "nested"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "neg,zero,pos,inner1\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r"] = ObservedValue.String("neg,zero,pos"),
                    ["nested"] = ObservedValue.String("inner1")
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-004-N1",
            FeatureIds = ["SYN-CTL-004"],
            ScenarioIds = ["SYN-CTL-004:normal", "SYN-CTL-004:zero_one_many_iterations", "SYN-CTL-004:nested_loops"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                score <- 0
                for i <- 1, i <= 5, i++ {
                    score <- score + i
                }
                w <- 0
                while w < 3 {
                    w <- w + 1
                }
                zero <- 0
                for i <- 1, i < 1, i++ { zero <- 1 }
                desc <- 0
                for i <- 3, i > 0, i-- { desc <- desc + i }
                nested <- 0
                for i <- 1, i <= 2, i++ {
                    for j <- 1, j <= 2, j++ { nested <- nested + 1 }
                }
                PrintLine($"{score},{w},{zero},{desc},{nested}")
                """,
            ObservedGlobals = ["score", "nested"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "15,3,0,6,4\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["score"] = ObservedValue.Int(15),
                    ["nested"] = ObservedValue.Int(4)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-005-N1",
            FeatureIds = ["SYN-CTL-005"],
            ScenarioIds = ["SYN-CTL-005:normal", "SYN-CTL-005:empty_source", "SYN-CTL-005:dict_key_value_destructure", "SYN-CTL-005:string_iteration", "SYN-CTL-005:discard_loop_var", "SYN-CTL-005:range_fast_path_and_char_range"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                items <- [10, 20]
                lst <- {30, 40}
                total <- 0
                for item in items { total <- total + item }
                for item in lst { total <- total + item }
                for item in [1~3] { total <- total + item }
                chars <- ""
                for ch in "ab" { chars <- chars + ch }
                dict <- {"a": 1, "b": 2}
                pairSum <- 0
                keyText <- ""
                for k, val in dict {
                    pairSum <- pairSum + val
                    keyText <- keyText + k
                }
                single <- ""
                for pair in dict { single <- single + pair[0] }
                discardCount <- 0
                for _ in items { discardCount <- discardCount + 1 }
                emptyCount <- 0
                for item in [] { emptyCount <- emptyCount + 1 }
                PrintLine($"{total},{chars},{pairSum},{keyText},{single},{discardCount},{emptyCount}")
                """,
            ObservedGlobals = ["total", "discardCount"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "106,ab,3,ab,ab,2,0\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["total"] = ObservedValue.Int(106),
                    ["discardCount"] = ObservedValue.Int(2)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-006-N1",
            FeatureIds = ["SYN-CTL-006"],
            ScenarioIds = ["SYN-CTL-006:normal", "SYN-CTL-006:default_fallback", "SYN-CTL-006:no_match_no_default", "SYN-CTL-006:string_and_int_cases"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func sw(n:int) -> string {
                    res <- ""
                    switch n {
                        case 1 { res <- "one" }
                        case 2 { res <- "two" }
                        default { res <- "other" }
                    }
                    return res
                }
                s <- ""
                switch "hi" {
                    case "yo" { s <- "no" }
                    case "hi" { s <- "yes" }
                    default { s <- "d" }
                }
                kept <- "keep"
                switch 7 {
                    case 1 { kept <- "one" }
                }
                PrintLine($"{sw(2)},{sw(9)},{s},{kept}")
                """,
            ObservedGlobals = ["s", "kept"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "two,other,yes,keep\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["s"] = ObservedValue.String("yes"),
                    ["kept"] = ObservedValue.String("keep")
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-007-N1",
            FeatureIds = ["SYN-CTL-007"],
            ScenarioIds = ["SYN-CTL-007:normal", "SYN-CTL-007:nested_loop_targeting", "SYN-CTL-007:void_vs_value_return"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                log <- {}
                for i <- 1, i <= 5, i++ {
                    if i == 4 { break }
                    if i % 2 == 0 { continue }
                    log.Add(i)
                }
                sum <- 0
                for i <- 1, i <= 3, i++ {
                    for j <- 1, j <= 3, j++ {
                        if j == 2 { break }
                        sum <- sum + i * 10 + j
                    }
                }
                func noop() -> void { return }
                func val() -> int { return 7 }
                noop()
                PrintLine($"{log.Count()},{log[0]},{log[1]},{sum},{val()}")
                """,
            ObservedGlobals = ["log", "sum"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "2,1,3,63,7\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["log"] = ObservedValue.List(ObservedValue.Int(1), ObservedValue.Int(3)),
                    ["sum"] = ObservedValue.Int(63)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-001-N2",
            FeatureIds = ["SYN-CTL-001"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-CTL-001:shadowing_and_writeback"],
            SourceCode = """
                x <- 1
                func shadowParam(x:int) -> int {
                    x <- 9
                    return x
                }
                r <- shadowParam(5)
                g <- 0
                func writeGlobal() -> void {
                    g <- g + 1
                }
                writeGlobal()
                writeGlobal()
                PrintLine($"{r},{x},{g}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "9,1,2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-001-E2",
            FeatureIds = ["SYN-CTL-001"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-CTL-001:const_readonly_negative"],
            SourceCode = """
                c: const <- 1
                c <- 2
                PrintLine(c.ToString())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["不能修改 const 变量"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // VM 以 VmException 报告只读写入，不带语言错误码。
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    exceptionTypeName: "VmException",
                    messageContains: ["不能修改 const 变量"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-N2",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-CTL-002:discard_eval_once"],
            SourceCode = """
                n <- 0
                func f() -> int {
                    n <- n + 1
                    return 9
                }
                _ <- f()
                PrintLine(n.ToString())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-N3",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-CTL-002:del_clears_annotation"],
            SourceCode = """
                x: int <- 1
                del x
                x <- "s"
                PrintLine(x)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "s\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-E2",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-CTL-002:typed_discard_negative_syntax"],
            SourceCode = """
                _: int <- 5
                PrintLine("ok")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR",
                messageContains: ["弃元"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-E3",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-CTL-002:del_locked_const_builtin_negative"],
            SourceCode = """
                k: const <- 5
                del k
                PrintLine("ok")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                messageContains: ["只读变量"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // IL 在编译期检查删除目标并抛宿主 CompilerException。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "CompilerException",
                    messageContains: ["只读变量"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                // VM 在字节码生成期检查删除目标（错误码一致，阶段提前到 Compile）。
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["只读变量"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-004-N2",
            FeatureIds = ["SYN-CTL-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-CTL-004:loop_var_scope_and_closure"],
            SourceCode = """
                fs <- {}
                for i <- 1, i <= 3, i++ {
                    fs.Add((x:int) -> x + i)
                }
                PrintLine(fs[0](0).ToString() + "," + fs[1](0).ToString() + "," + fs[2](0).ToString())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,2,3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-004-N3",
            FeatureIds = ["SYN-CTL-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-CTL-004:break_continue_return"],
            SourceCode = """
                sum <- 0
                for i <- 1, i <= 6, i++ {
                    if i == 5 { break }
                    if i % 2 == 0 { continue }
                    sum <- sum + i
                }
                func r() -> int { return 42 }
                PrintLine($"{sum},{r()}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "4,42\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-005-N2",
            FeatureIds = ["SYN-CTL-005"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-CTL-005:range_fast_path_and_char_range"],
            SourceCode = """
                s <- ""
                for c in ['a'~'c'] {
                    s <- s + c
                }
                PrintLine(s)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "abc\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-006-N2",
            FeatureIds = ["SYN-CTL-006"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-CTL-006:nested_switch"],
            SourceCode = """
                r <- ""
                switch 1 {
                    case 1 {
                        switch 2 {
                            case 2 { r <- "in2" }
                            default { r <- "inD" }
                        }
                    }
                    default { r <- "outD" }
                }
                PrintLine(r)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "in2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-003-N2",
            FeatureIds = ["SYN-CTL-003"],
            ScenarioIds = ["SYN-CTL-003:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                x <- 10
                res <- "unchanged"
                if x > 5 {
                }
                if x < 5 {
                } else {
                }
                a <- 5
                b <- 10
                c <- 15
                r1 <- false
                if a < b and b < c {
                    r1 <- true
                }
                r2 <- ""
                if not (a > b) {
                    r2 <- "yes"
                } else {
                    r2 <- "no"
                }
                arr <- [1, 2, 3]
                r3 <- false
                if arr[1] == 2 {
                    r3 <- true
                }
                s <- "abc"
                r4 <- false
                if s == "abc" {
                    r4 <- true
                }
                total <- 0
                for i <- 1, i <= 4, i++ {
                    if i % 2 == 0 {
                        total <- total + i
                    }
                }
                PrintLine(res + "|" + r1.ToStr() + "," + r2 + "," + r3.ToStr() + "," + r4.ToStr() + "|" + total.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "unchanged|true,yes,true,true|6\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-005-N3",
            FeatureIds = ["SYN-CTL-005"],
            ScenarioIds = ["SYN-CTL-005:range_fast_path_and_char_range"],
            ScenarioKind = ScenarioKind.Boundary,
            // 区间端点的空区间与单元素区间：起止相等迭代一次，起大于止不迭代。
            SourceCode = """
                r1 <- 0
                for x in [0~-1] {
                    r1 <- r1 + x
                }
                r2 <- 0
                for x in [5~5] {
                    r2 <- r2 + 1
                }
                r3 <- 0
                for x in [10~5] {
                    r3 <- r3 + 1
                }
                PrintLine("range=" + r1.ToStr() + "," + r2.ToStr() + "," + r3.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "range=-1,1,6\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-003-N3",
            FeatureIds = ["SYN-CTL-003", "SYN-CTL-006"],
            ScenarioIds = ["SYN-CTL-003:empty_bodies", "SYN-CTL-006:default_fallback"],
            ScenarioKind = ScenarioKind.Normal,
            // 空 if/while 分支、仅 default 的 switch、空类体与空函数体均可正常执行。
            SourceCode = """
                class EmptyClass {
                }
                func emptyFn() -> void {
                }
                if false {
                }
                while false {
                }
                sw <- 99
                switch sw {
                    default {
                        r4 <- "def"
                    }
                }
                obj <- EmptyClass()
                emptyFn()
                PrintLine("empty=" + r4 + "," + (obj != null).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "empty=def,true\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ControlFlowContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ControlFlowSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
