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
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-N4",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioIds = ["SYN-CTL-002:del_and_rebind", "SYN-CTL-002:del_clears_annotation"],
            ScenarioKind = ScenarioKind.Normal,
            // del 之后再写入无注解的 null：局部与提升为全局槽位的变量都接受。
            SourceCode = """
                func getNull() -> object {
                    return null
                }

                func tLocal() -> string {
                    x:int <- 5
                    del x
                    x <- getNull()
                    return x ?? "was-null"
                }
                r1 <- tLocal()

                func readG2() -> object {
                    return g2
                }

                g2:int <- 5
                del g2
                g2 <- getNull()
                PrintLine(r1 + "," + (readG2() ?? "was-null").ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "was-null,was-null\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-N5",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioIds = ["SYN-CTL-002:del_clears_annotation"],
            ScenarioKind = ScenarioKind.Normal,
            // 顶层 del 不清除闭包捕获的同名局部注解；del 后换类型重声明按新注解放行。
            SourceCode = """
                func getNull() -> object {
                    return null
                }

                x:int <- 1
                del x

                func outer() -> string {
                    x:int <- 10
                    f <- () -> { x <- getNull() }
                    try {
                        f()
                        return "ACCEPTED-BUG"
                    } catch (e) {
                        return "REJECTED:" + x.ToStr()
                    }
                }

                r1 <- outer()

                g:int <- 5

                func readG() -> object {
                    return g
                }

                del g
                g:string <- "hi"
                g <- getNull()
                r2 <- readG() ?? "was-null"
                PrintLine(r1 + "," + r2.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "REJECTED:10,was-null\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-E4",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioIds = ["SYN-CTL-002:del_clears_annotation"],
            ScenarioKind = ScenarioKind.Error,
            // del 在未执行的死分支中，注解仍然有效：null 写入被拒绝。
            SourceCode = """
                func getNull() -> object {
                    return null
                }

                g:int <- 5
                if false {
                    del g
                }
                g <- getNull()
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["类型不匹配"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // VM 以 VmException 报告赋值类型不符，不带语言错误码。
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    exceptionTypeName: "VmException",
                    messageContains: ["类型不匹配"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-E5",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioIds = ["SYN-CTL-002:del_clears_annotation"],
            ScenarioKind = ScenarioKind.Error,
            // del 后带注解的显式重声明重新启用校验，再次写入 null 必须报错。
            SourceCode = """
                func getNull() -> object {
                    return null
                }

                func readG() -> object {
                    return g
                }

                g:int <- 5
                del g
                g <- getNull()
                r <- readG() ?? "was-null"
                del g
                g:int <- getNull()
                PrintLine(r.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["类型不匹配"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // VM 以 VmException 报告赋值类型不符，不带语言错误码。
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    exceptionTypeName: "VmException",
                    messageContains: ["类型不匹配"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-004-N4",
            FeatureIds = ["SYN-CTL-004"],
            ScenarioIds = ["SYN-CTL-004:step_form", "SYN-CTL-004:while_compound_condition", "SYN-CTL-004:for_in_break", "SYN-CTL-004:infinite_loop_break", "SYN-CTL-004:factorial", "SYN-CTL-004:multiple_breaks", "SYN-CTL-004:string_build"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                r1 <- 0
                for i <- 0, i < 10, i <- i + 2 {
                    r1 <- r1 + i
                }
                r2 <- 0
                i2 <- 1
                while i2 <= 8 and i2 != 7 {
                    r2 <- r2 + i2
                    i2 <- i2 + 1
                }
                r3 <- 0
                for x in [10, 20, 30, 40] {
                    if x == 30 {
                        break
                    }
                    r3 <- r3 + x
                }
                r4 <- 0
                i4 <- 0
                while true {
                    i4 <- i4 + 1
                    r4 <- r4 + i4
                    if i4 == 3 {
                        break
                    }
                }
                fac <- 1
                n <- 1
                while n <= 5 {
                    fac <- fac * n
                    n <- n + 1
                }
                r5 <- 0
                for i <- 0, i < 10, i++ {
                    if i == 3 {
                        break
                    }
                    if i == 100 {
                        break
                    }
                    r5 <- r5 + 1
                }
                s <- ""
                for i <- 0, i < 5, i++ {
                    s <- s + i.ToStr()
                }
                PrintLine($"{r1},{r2},{r3},{r4},{fac},{r5},{s}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "20,21,30,6,120,3,01234\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-004-N5",
            FeatureIds = ["SYN-CTL-004"],
            ScenarioIds = ["SYN-CTL-004:matrix_multiplication"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                a <- [[1, 2], [3, 4]]
                b <- [[5, 6], [7, 8]]
                result <- [[0, 0], [0, 0]]

                for i <- 0, i < 2, i++ {
                    for j <- 0, j < 2, j++ {
                        sum <- 0
                        for k <- 0, k < 2, k++ {
                            sum <- sum + a[i][k] * b[k][j]
                        }
                        result[i][j] <- sum
                    }
                }

                finalResult <- result[0][0] + result[1][1]
                PrintLine(finalResult)
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "69\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-004-N6",
            FeatureIds = ["SYN-CTL-004"],
            ScenarioIds = ["SYN-CTL-004:nested_same_variable_scope"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                i <- 100
                total <- 0
                for i <- 0, i < 3, i++ {
                    for i <- 0, i < 2, i++ {
                        total <- total + 1
                    }
                }
                PrintLine(total.ToStr() + "," + i.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "6,100\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-003-N4",
            FeatureIds = ["SYN-CTL-003"],
            ScenarioIds = ["SYN-CTL-003:elif_chain", "SYN-CTL-003:if_expression", "SYN-CTL-003:function_and_array_conditions", "SYN-CTL-003:logical_operators"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func gradeOf(average) -> string {
                    grade <- ""
                    if average >= 90 {
                        grade <- "A"
                    } else if average >= 80 {
                        grade <- "B"
                    } else if average >= 70 {
                        grade <- "C"
                    } else {
                        grade <- "F"
                    }
                    return grade
                }
                hasFailed <- false
                status <- if hasFailed then "Needs Improvement" else "Pass"
                func isEven(n:int) -> bool {
                    return n % 2 == 0
                }
                cond <- false
                if isEven(4) {
                    cond <- true
                }
                arr <- [1, 2, 3]
                arrCond <- false
                if arr[1] == 2 {
                    arrCond <- true
                }
                chain <- 5 < 10 and 10 < 15
                orCond <- false
                if not false or false {
                    orCond <- true
                }
                big <- 12 > 5 ? "big" : "small"
                PrintLine($"{gradeOf(87)},{gradeOf(75)},{gradeOf(60)},{status},{cond},{arrCond},{chain},{orCond},{big}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "B,C,F,Pass,true,true,true,true,big\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-007-N2",
            FeatureIds = ["SYN-CTL-007"],
            ScenarioIds = ["SYN-CTL-007:return_exits_function_not_loop", "SYN-CTL-007:return_vs_break_continue_precedence", "SYN-CTL-007:nested_continue"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func loopBreak() -> int {
                    sum <- 0
                    for i <- 0, i < 10, i <- i + 1 {
                        if i == 5 {
                            break
                        }
                        sum <- sum + i
                    }
                    return sum
                }
                func whileBreak() -> int {
                    count <- 0
                    while true {
                        count <- count + 1
                        if count >= 5 {
                            break
                        }
                    }
                    return count
                }
                func continueSum() -> int {
                    sum <- 0
                    for i <- 0, i < 10, i++ {
                        if i % 2 == 0 {
                            continue
                        }
                        sum <- sum + i
                    }
                    return sum
                }
                func findFirst(target:int) -> int {
                    arr <- [1, 5, 10, 15, 20]
                    for i <- 0, i < 5, i++ {
                        if arr[i] == target {
                            return i
                        }
                    }
                    return -1
                }
                func precedence() -> int {
                    for i <- 0, i < 5, i++ {
                        if i == 2 {
                            continue
                        }
                        if i == 3 {
                            break
                        }
                        if i == 4 {
                            return 99
                        }
                    }
                    return 0
                }
                func inLoop() -> int {
                    for i <- 0, i < 10, i++ {
                        if i == 3 {
                            return i * 10
                        }
                    }
                    return -1
                }
                func nestedContinue() -> int {
                    count <- 0
                    for i <- 0, i < 3, i++ {
                        for j <- 0, j < 4, j++ {
                            if j == 2 {
                                continue
                            }
                            count <- count + 1
                        }
                    }
                    return count
                }
                PrintLine($"{loopBreak()},{whileBreak()},{continueSum()},{findFirst(15)},{findFirst(99)},{precedence()},{inLoop()},{nestedContinue()}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "10,5,25,3,-1,0,30,9\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-007-N3",
            FeatureIds = ["SYN-CTL-007"],
            ScenarioIds = ["SYN-CTL-007:break_inside_switch_in_loop", "SYN-CTL-007:continue_inside_switch_in_loop"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                count <- 0
                for i in [1~10] {
                    count <- count + 1
                    switch i {
                        case 5 {
                            break
                        }
                        default {
                        }
                    }
                    if i >= 7 {
                        break
                    }
                }
                count2 <- 0
                sum <- 0
                for i in [1~6] {
                    count2 <- count2 + 1
                    switch i {
                        case 2 {
                            continue
                        }
                        case 4 {
                            continue
                        }
                        default {
                            sum <- sum + i
                        }
                    }
                }
                PrintLine($"{count}," + "count: " + count2.ToStr() + ", sum: " + sum.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "5,count: 6, sum: 15\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-006-N3",
            FeatureIds = ["SYN-CTL-006"],
            ScenarioIds = ["SYN-CTL-006:boolean_subject", "SYN-CTL-006:double_subject", "SYN-CTL-006:char_subject", "SYN-CTL-006:empty_switch", "SYN-CTL-006:duplicate_case_first_wins", "SYN-CTL-006:expression_subject", "SYN-CTL-006:function_call_subject"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                flag <- true
                r1 <- "maybe"
                switch flag {
                    case true {
                        r1 <- "yes"
                    }
                    case false {
                        r1 <- "no"
                    }
                }
                d <- 3.14
                r2 <- "none"
                switch d {
                    case 2.71 {
                        r2 <- "e"
                    }
                    case 3.14 {
                        r2 <- "pi"
                    }
                    default {
                        r2 <- "other"
                    }
                }
                grade <- 'B'
                r3 <- "unknown"
                switch grade {
                    case 'A' {
                        r3 <- "excellent"
                    }
                    case 'B' {
                        r3 <- "good"
                    }
                    default {
                        r3 <- "other"
                    }
                }
                r4 <- "unchanged"
                switch 1 {
                }
                r5 <- "initial"
                switch 1 {
                    case 1 {
                        r5 <- "first"
                    }
                    case 1 {
                        r5 <- "second"
                    }
                }
                x <- 10
                y <- 20
                r6 <- "none"
                switch (x + y) {
                    case 15 {
                        r6 <- "fifteen"
                    }
                    case 30 {
                        r6 <- "thirty"
                    }
                    default {
                        r6 <- "other"
                    }
                }
                func getValue() -> int {
                    return 3
                }
                r7 <- "none"
                switch getValue() {
                    case 1 {
                        r7 <- "one"
                    }
                    case 3 {
                        r7 <- "three"
                    }
                }
                PrintLine($"{r1},{r2},{r3},{r4},{r5},{r6},{r7}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "yes,pi,good,unchanged,first,thirty,three\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-004-E1",
            FeatureIds = ["SYN-CTL-004"],
            ScenarioIds = ["SYN-CTL-004:loop_variable_not_visible_after_loop"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                for i <- 0, i < 1, i++ {
                }
                PrintLine(i.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "NAME_ERROR"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "CompilerException",
                    messageContains: ["i"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-006-N4",
            FeatureIds = ["SYN-CTL-006"],
            ScenarioIds = ["SYN-CTL-006:return_inside_case", "SYN-CTL-006:empty_case_block", "SYN-CTL-006:case_null", "SYN-CTL-006:exception_propagation", "SYN-CTL-006:defer_with_return"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                func test(x:int) -> string {
                    switch x {
                        case 1 {
                            return "one"
                        }
                        case 2 {
                            return "two"
                        }
                        default {
                            return "other"
                        }
                    }
                }
                r1 <- test(2)
                r2 <- "done"
                x <- 1
                switch x {
                    case 1 {
                    }
                    case 2 {
                        r2 <- "two"
                    }
                }
                caught <- ""
                try {
                    y <- 2
                    switch y {
                        case 1 {
                            PrintLine("case 1")
                        }
                        case 2 {
                            throw "test exception"
                        }
                        case 3 {
                            PrintLine("case 3")
                        }
                    }
                } catch (e) {
                    caught <- "caught: " + e.ToStr()
                }
                n <- null
                r3 <- ""
                switch n {
                    case null {
                        r3 <- "null case"
                    }
                    case 1 {
                        r3 <- "one"
                    }
                    default {
                        r3 <- "other"
                    }
                }
                deferLog <- ""
                func test2(x:int) -> void {
                    defer deferLog <- "defer cleanup"
                    switch x {
                        case 1 {
                            PrintLine("case 1")
                        }
                        case 2 {
                            PrintLine("case 2")
                            return
                        }
                    }
                    PrintLine("after switch")
                }
                test2(2)
                PrintLine($"{r1},{r2}|{caught}|{r3}|{deferLog}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "case 2\ntwo,done|caught: test exception|null case|defer cleanup\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-005-N4",
            FeatureIds = ["SYN-CTL-005"],
            ScenarioIds = ["SYN-CTL-005:range_bracket_forms"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                a <- [1~5]
                b <- [1~<5]
                c <- [1>~5]
                d <- [1>~<5]
                e <- [5~1]
                f <- [10~1]
                g <- [5~5]
                h <- [1>~<1]
                PrintLine($"{a.Length},{b.Length},{c.Length},{d.Length},{e.Length},{f.Length},{g.Length},{h.Length}")
                PrintLine($"{a[0]},{a[-1]},{b[0]},{b[-1]},{c[0]},{c[-1]},{d[0]},{d[-1]}")
                in1 <- 3 in [1~5]
                in2 <- 6 in [1~5]
                PrintLine($"{in1},{in2}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "5,4,4,3,5,10,1,0\n1,5,1,4,2,5,2,4\ntrue,false\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-N6",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioIds = ["SYN-CTL-002:const_propagation"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PI:const <- 3.14159
                RADIUS:const <- 10
                DIAMETER:const <- RADIUS * 2
                func scaled(factor:int) -> int { return DIAMETER * factor }
                sum <- 0
                for i <- 0, i < 3, i++ { sum <- sum + RADIUS }
                PrintLine($"{DIAMETER},{scaled(3)},{sum}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "20,60,30\n")
        },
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
