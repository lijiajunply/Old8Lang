using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.Collections;

/// <summary>
/// P5 回归：剩余解构 [head, ..tail] 与集合展开 ...items 在解释器 / IL / 虚拟机三模式
/// 行为一致，覆盖空尾、元素不足、弃元、别名、const、快照时点、浅拷贝与非法来源。
/// </summary>
public class SpreadAndRestDestructuringTests
{
    private static void RunAllThreeModes(string code)
    {
        // 1. 解释器模式
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        // 2. IL 编译模式（保留 IL 验证，确保生成代码合法）
        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "spread_rest", ilInterp);
        ilAction();

        // 3. 虚拟机模式
        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
    }

    private static void RunInterpreterAndVm(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var vmInterp = new LangInterpreter();
        var bytecodeFile = new BytecodeCompiler().Compile(vmInterp.Build(code));
        new Old8Lang.Bytecode.VM.VirtualMachine(bytecodeFile).Execute();
    }

    private const string RestDestructuringCode = """
        // 基础形态与长度
        [head, ..tail] <- [1, 2, 3, 4]
        Assert.Equal(1, head)
        Assert.Equal(3, Len(tail))
        Assert.Equal(2, tail[0])
        Assert.Equal(4, tail[2]);

        [first, second, ..rest] <- [10, 20, 30]
        Assert.Equal(10, first)
        Assert.Equal(20, second)
        Assert.Equal(1, Len(rest))
        Assert.Equal(30, rest[0]);

        // 恰好相等时 tail 为空列表
        [a, b, ..emptied] <- [7, 8]
        Assert.Equal(7, a)
        Assert.Equal(8, b)
        Assert.Equal(0, Len(emptied));

        // 弃元：.._ 只校验长度、不绑定
        [only, .._] <- [5, 6, 7]
        Assert.Equal(5, only);

        // 纯尾部捕获
        [..all] <- [4, 5]
        Assert.Equal(2, Len(all))
        Assert.Equal(4, all[0]);

        // 右侧只求值一次
        calls <- 0
        func makeValues() {
            calls <- calls + 1
            return [1, 2, 3]
        }
        [x, ..xs] <- makeValues()
        Assert.Equal(1, calls)
        Assert.Equal(1, x);
        Assert.Equal(2, Len(xs));

        // tail 是独立容器：修改 tail 不影响来源
        source <- [1, 2, 3];
        [s, ..copied] <- source
        copied[0] <- 99
        Assert.Equal(1, source[0])
        Assert.Equal(99, copied[0])

        // 目标与来源同名：先暂存元素与 tail 再写入
        sameName <- [4, 5, 6];
        [sameName, ..tail2] <- sameName
        Assert.Equal(4, sameName)
        Assert.Equal(2, Len(tail2))
        Assert.Equal(5, tail2[0])

        // 元素不足：校验先于写入，失败不改目标
        marker <- -1
        shortCaught <- 0
        try {
            [marker, secondTarget, ..leftover] <- [9]
        } catch (e) {
            shortCaught <- 1
        }
        Assert.Equal(1, shortCaught)
        Assert.Equal(-1, marker)

        // 右侧不是数组/列表
        typeCaught <- 0
        try {
            [n1, ..r1] <- 42
        } catch (e) {
            typeCaught <- 1
        }
        Assert.Equal(1, typeCaught)

        // const 目标：拒绝写入且保留原值
        ro : const <- 1
        constCaught <- 0
        try {
            [ro, ..rt] <- [2, 3]
        } catch (e) {
            constCaught <- 1
        }
        Assert.Equal(1, constCaught)
        Assert.Equal(1, ro)

        // 部分写入契约：从左到右写入，遇到 const 失败不回滚此前成功写入。
        // 无剩余捕获的 [a, b] <- ... 走旧解构路径（三模式去重留待 Todo），这里用 .._ 保持剩余解构路径。
        partialFirst <- 0
        constSecond : const <- 2
        partialCaught <- 0
        try {
            [partialFirst, constSecond, .._] <- [5, 6]
        } catch (e) {
            partialCaught <- 1
        }
        Assert.Equal(1, partialCaught)
        Assert.Equal(5, partialFirst)
        Assert.Equal(2, constSecond)
        """;

    private const string SpreadCode = """
        class Point {
            x <- 0
            y <- 0
            func init(x, y) {
                this.x <- x
                this.y <- y
            }
        }

        // 数组展开：顺序、多个来源、空来源
        items <- [2, 3];
        combined <- [1, ...items, 4]
        Assert.Equal(4, Len(combined))
        Assert.Equal(1, combined[0])
        Assert.Equal(2, combined[1])
        Assert.Equal(3, combined[2])
        Assert.Equal(4, combined[3])

        multi <- [0, ...[1, 2], ...[3, 4]]
        Assert.Equal(5, Len(multi))
        Assert.Equal(1, multi[1])
        Assert.Equal(4, multi[4])

        noItems <- []
        built <- [9, ...noItems, 10]
        Assert.Equal(2, Len(built))
        Assert.Equal(9, built[0])
        Assert.Equal(10, built[1])

        // 列表字面量展开与数组/列表互作来源
        listCombined <- {0, ...items, 4}
        Assert.Equal(4, Len(listCombined))
        Assert.Equal(4, listCombined[3])

        fromList <- [0, ...{8, 9}, 10]
        Assert.Equal(4, Len(fromList))
        Assert.Equal(8, fromList[1])
        Assert.Equal(9, fromList[2])

        // 混合元素保留
        mixed <- [1, ...["a", true]]
        Assert.Equal("a", mixed[1])
        Assert.Equal(true, mixed[2])

        // 强类型来源：范围在 IL/VM 产生 Int32[]/Char[]，展开三模式一致
        typedRange <- [0, ...[1~3], 4]
        Assert.Equal(5, Len(typedRange))
        Assert.Equal(0, typedRange[0])
        Assert.Equal(1, typedRange[1])
        Assert.Equal(3, typedRange[3])
        Assert.Equal(4, typedRange[4])

        charRange <- {0, ...['a'~'c']}
        Assert.Equal(4, Len(charRange))
        Assert.Equal("a", charRange[1].ToStr())
        Assert.Equal("c", charRange[3].ToStr())

        combinedRanges <- [...[1~2], ...[3~4]]
        Assert.Equal(4, Len(combinedRanges))
        Assert.Equal(2, combinedRanges[1])
        Assert.Equal(4, combinedRanges[3])

        // 展开来源只求值一次
        spreadCalls <- 0
        func makeItems() {
            spreadCalls <- spreadCalls + 1
            return [7, 8]
        }
        evaluated <- [0, ...makeItems(), 9]
        Assert.Equal(1, spreadCalls)
        Assert.Equal(7, evaluated[1])
        Assert.Equal(8, evaluated[2])

        // 复制时点：来源在求值下一元素前已被复制，后续修改不影响已填充槽位
        source2 <- [1, 2]
        func bump(arr) {
            arr[0] <- 99
            return 0
        }
        snapshot <- [...source2, bump(source2)]
        Assert.Equal(1, snapshot[0])
        Assert.Equal(99, source2[0])
        Assert.Equal(0, snapshot[2])

        // 浅拷贝：容器独立，元素引用共享
        point <- Point(1, 2)
        holder <- [point]
        copiedHolder <- [...holder]
        copyAlias <- copiedHolder[0]
        copyAlias.x <- 5
        Assert.Equal(5, point.x)
        Assert.Equal(2, point.y)

        // 非法来源：字符串 / 字典 / null，异常后不再求值后续元素
        laterRuns <- 0
        func later() {
            laterRuns <- laterRuns + 1
            return 4
        }
        stringCaught <- 0
        try {
            bad1 <- [1, ..."ab", later()]
        } catch (e) {
            stringCaught <- 1
        }
        Assert.Equal(1, stringCaught)
        Assert.Equal(0, laterRuns)

        dictCaught <- 0
        try {
            bad2 <- [...{"a": 1}]
        } catch (e) {
            dictCaught <- 1
        }
        Assert.Equal(1, dictCaught)

        nullCaught <- 0
        try {
            bad3 <- [...null]
        } catch (e) {
            nullCaught <- 1
        }
        Assert.Equal(1, nullCaught)
        """;

    private const string AsyncSpreadRestCode = """
        // 展开来源含 await：求值顺序与快照时点
        async func fetchItems() -> array {
            return [2, 3]
        }

        async func fetchVal() -> int {
            return 20
        }

        async func bump(arr) {
            arr[0] <- 99
            return 0
        }

        async func probeSpread() -> int {
            arr <- [1, ...await fetchItems(), 4]
            Assert.Equal(4, Len(arr))
            Assert.Equal(1, arr[0])
            Assert.Equal(2, arr[1])
            Assert.Equal(3, arr[2])
            Assert.Equal(4, arr[3])

            src <- [1, 2]
            snap <- [...src, await bump(src)]
            Assert.Equal(1, snap[0])
            Assert.Equal(2, snap[1])
            Assert.Equal(0, snap[2])
            Assert.Equal(99, src[0])
            return Len(snap)
        }

        async func probeRest() -> int {
            [h, ..t] <- [10, await fetchVal(), 30]
            Assert.Equal(10, h)
            Assert.Equal(2, Len(t))
            Assert.Equal(20, t[0])
            Assert.Equal(30, t[1])
            return h + t[0] + t[1]
        }

        n <- await probeSpread()
        Assert.Equal(3, n)
        total <- await probeRest()
        Assert.Equal(60, total)
        """;

    [Fact]
    public void AsyncSpreadAndRest_ThreeModes_BehaveConsistently()
    {
        RunAllThreeModes(AsyncSpreadRestCode);
    }

    [Fact]
    public void RestDestructuring_ThreeModes_BehaveConsistently()
    {
        RunAllThreeModes(RestDestructuringCode);
    }

    [Fact]
    public void Spread_ThreeModes_BehaveConsistently()
    {
        RunAllThreeModes(SpreadCode);
    }

    [Fact]
    public void RestDestructuring_TypedTargetViolation_RejectedInInterpreterAndVm()
    {
        // IL 对已注解局部变量后续赋值的类型宽松校验是既有差异，见 MODE_SUPPORT 已知限制。
        const string code = """
            x:int <- 1
            caught <- 0
            try {
                [x, ..tail] <- ["bad", 2]
            } catch (e) {
                caught <- 1
            }
            Assert.Equal(1, caught)
            Assert.Equal(1, x)
            """;

        RunInterpreterAndVm(code);
    }

    [Fact]
    public void StructuralPattern_EmptyObjectPattern_OnlyMatchesObjects_ThreeModes()
    {
        const string code = """
            class Point {
                x <- 0
                func init(x) {
                    this.x <- x
                }
            }

            func classify(v) {
                return match v {
                    case {} -> "obj"
                    case _ -> "other"
                }
            }

            // 标量 / 字符串 / 数组 / 列表 / null 不是对象
            Assert.Equal("other", classify(42))
            Assert.Equal("other", classify("hi"))
            Assert.Equal("other", classify([1, 2]))
            Assert.Equal("other", classify({1, 2}))
            Assert.Equal("other", classify(null))

            // 字典与类实例是对象
            Assert.Equal("obj", classify({"a": 1}))
            Assert.Equal("obj", classify(Point(3)))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void StructuralPattern_Bindings_DoNotLeakOuterScope_ThreeModes()
    {
        const string code = """
            // 守卫失败：绑定不得改写外层同名变量
            func guardFail(v) {
                x <- 100
                r <- match v {
                    case [x, ..rest] if x > 10 -> x
                    case _ -> x
                }
                return r
            }
            Assert.Equal(100, guardFail([1, 2]))

            // 无守卫匹配：分支结束外层同名变量保持原值
            func shadowAfterMatch(v) {
                x <- 100
                r <- match v {
                    case [x, ..rest] -> x
                    case _ -> 0
                }
                Assert.Equal(1, r)
                return x
            }
            Assert.Equal(100, shadowAfterMatch([1, 2]))

            // 守卫通过：结果表达式使用遮蔽绑定，外层仍保持原值
            func guardPass(v) {
                x <- 100
                r <- match v {
                    case [x, .._] if x > 10 -> x
                    case _ -> -1
                }
                return [r, x]
            }
            pair <- guardPass([20, 30])
            Assert.Equal(20, pair[0])
            Assert.Equal(100, pair[1])

            // 对象模式守卫失败同样不污染外层
            func objectGuard(v) {
                tag <- "outer"
                r <- match v {
                    case {tag: tag} if tag == "no" -> tag
                    case _ -> tag
                }
                return r
            }
            Assert.Equal("outer", objectGuard({"tag": "inner"}))

            // 绑定在分支结果内可见
            result <- match [5, 6] {
                case [a, b] if a < b -> [a, b, a + b]
                case _ -> []
            }
            Assert.Equal(11, result[2])
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void StructuralPattern_ShadowedTypedParams_RestoresSlotAndTypeMetadata_ThreeModes()
    {
        // R2-High-1：结构模式绑定遮蔽带注解形参后，槽位映射与 LocalVarTypes 必须独立恢复，
        // 否则后续 ldarg 仍按 int 取值而类型推断按 object 处理，IL 会抛 InvalidProgramException。
        const string code = """
            func intParam(v:object, px:int) -> string {
                hit <- match v {
                    case [px, .._] if px > 10 -> px
                    case _ -> -1
                }
                miss <- match v {
                    case [px, .._] if px > 100 -> px
                    case _ -> px
                }
                return hit.ToStr() + "," + miss.ToStr() + "," + px.ToStr()
            }
            Assert.Equal("-1,50,50", intParam([5, 6], 50))
            Assert.Equal("500,500,50", intParam([500, 6], 50))

            func doubleParam(v:object, py:double) -> string {
                objHit <- match v {
                    case {y: py} if py > 1.0 -> py
                    case _ -> 0.0
                }
                objMiss <- match v {
                    case {y: py} if py > 100.0 -> py
                    case _ -> py
                }
                return objHit.ToStr() + "," + objMiss.ToStr() + "," + py.ToStr()
            }
            Assert.Equal("2.5,7.5,7.5", doubleParam({"y": 2.5}, 7.5))
            Assert.Equal("0,7.5,7.5", doubleParam({"y": 0.5}, 7.5))

            func strParam(v:object, ps:string) -> string {
                hit <- match v {
                    case [ps, .._] if ps != "" -> ps
                    case _ -> ps
                }
                return hit + "," + ps
            }
            Assert.Equal("a,orig", strParam(["a"], "orig"))
            Assert.Equal("orig,orig", strParam({}, "orig"))

            func nested(v:object, px:int) -> string {
                r <- match v {
                    case {items: [px, .._]} if px > 10 -> px
                    case _ -> px
                }
                return r.ToStr() + "," + px.ToStr()
            }
            Assert.Equal("99,7", nested({"items": [99, 1]}, 7))
            Assert.Equal("7,7", nested({"items": [1]}, 7))

            func constSameName(v:object) -> string {
                cx : const <- 300
                r <- match v {
                    case [cx, .._] -> cx
                    case _ -> cx
                }
                return r.ToStr() + "," + cx.ToStr()
            }
            Assert.Equal("9,300", constSameName([9]))
            Assert.Equal("300,300", constSameName([]))

            // R3-High-1：闭包捕获的形参与结构模式绑定同名时，分支内绑定必须遮蔽捕获单元，退出后恢复。
            func closureParam(v:object, px:int) -> string {
                get <- () -> px
                r <- match v {
                    case [px, .._] -> px
                    case _ -> -1
                }
                return r.ToStr() + "," + px.ToStr() + "," + get().ToStr()
            }
            Assert.Equal("3,60,60", closureParam([3, 4], 60))
            Assert.Equal("-1,60,60", closureParam([], 60))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void StructuralPattern_ShadowedCapturedSymbols_RestoreCaptureMetadata_ThreeModes()
    {
        // R3-High-1/2：结构模式绑定与闭包捕获符号同名时，IL 分支编译窗口内必须屏蔽捕获单元，
        // 类型推断必须按 object 推断绑定；退出后捕获单元与后续读写仍指向原变量。
        const string code = """
            func closureParam(v:object, px:int) -> string {
                get <- () -> px
                hit <- match v {
                    case [px, .._] if px > 10 -> px
                    case _ -> -1
                }
                miss <- match v {
                    case [px, .._] if px > 100 -> px
                    case _ -> px
                }
                return hit.ToStr() + "," + miss.ToStr() + "," + px.ToStr() + "," + get().ToStr()
            }
            Assert.Equal("99,60,60,60", closureParam([99, 4], 60))
            Assert.Equal("-1,60,60,60", closureParam([5, 4], 60))

            func closureLocalRW(v:object) -> string {
                x <- 60
                get <- () -> x
                set <- (n:int) -> { x <- n }
                r <- match v {
                    case {x: x} if x > 10 -> x
                    case _ -> -1
                }
                set(70)
                return r.ToStr() + "," + x.ToStr() + "," + get().ToStr()
            }
            Assert.Equal("99,70,70", closureLocalRW({"x": 99}))
            Assert.Equal("-1,70,70", closureLocalRW({"x": 5}))

            func nestedShadow(v:object, n:object, px:int) -> string {
                get <- () -> px
                r <- match v {
                    case [px, .._] -> match n {
                        case [px, .._] -> px + 1
                        case _ -> px
                    }
                    case _ -> -1
                }
                return r.ToStr() + "," + px.ToStr() + "," + get().ToStr()
            }
            Assert.Equal("6,60,60", nestedShadow([10], [5], 60))
            Assert.Equal("10,60,60", nestedShadow([10], 7, 60))
            Assert.Equal("-1,60,60", nestedShadow([], [5], 60))

            func listStr(v:object, ps:string) -> string {
                r <- match v {
                    case [ps, .._] -> ps
                    case _ -> ps
                }
                return r.ToStr() + "," + ps
            }
            Assert.Equal("1,orig", listStr([1, 2], "orig"))
            Assert.Equal("orig,orig", listStr([], "orig"))

            func objStr(v:object, ps:string) -> string {
                r <- match v {
                    case {x: ps} -> ps
                    case _ -> ps
                }
                return r.ToStr() + "," + ps
            }
            Assert.Equal("7,orig", objStr({"x": 7}, "orig"))
            Assert.Equal("orig,orig", objStr({}, "orig"))

            func dynNoAnno(v:object, ps:string) {
                return match v {
                    case [ps, .._] -> ps
                    case _ -> "none"
                }
            }
            Assert.Equal("3", dynNoAnno([3, 4], "orig").ToStr())
            Assert.Equal("none", dynNoAnno([], "orig").ToStr())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void StructuralPattern_NarrowedOuterSymbols_ShadowAndRestore_ThreeModes()
    {
        // R4-High-1：外层变量经 `is` 窄化后，同名对象/列表绑定必须按动态 payload 读取；
        // 守卫命中/失败、嵌套 match 与闭包捕获都不能把分支 payload 按窄化类型强转，
        // 分支结束仍要恢复原窄化状态供 match 后读取。
        const string code = """
            func narrowedShadow(x:object, v:object) -> string {
                if (x is int) {
                    r <- match v {
                        case [x, .._] -> x
                        case _ -> x
                    }
                    return r.ToStr() + "," + x.ToStr()
                }
                return "no"
            }
            Assert.Equal("hello,42", narrowedShadow(42, ["hello"]))
            Assert.Equal("42,42", narrowedShadow(42, []))

            func narrowedList(v:object, x:object) -> string {
                if (x is int) {
                    get <- () -> x
                    r <- match v {
                        case [x, .._] if x is string -> x
                        case [x, .._] -> x
                        case _ -> x
                    }
                    return r.ToStr() + "," + x.ToStr() + "," + get().ToStr()
                }
                return "no"
            }
            Assert.Equal("hello,42,42", narrowedList(["hello"], 42))
            Assert.Equal("9,42,42", narrowedList([9], 42))
            Assert.Equal("42,42,42", narrowedList([], 42))

            func narrowedObj(v:object, x:object) -> string {
                if (x is int) {
                    r <- match v {
                        case {value: x} if x is string -> x
                        case {value: x} -> x
                        case _ -> x
                    }
                    return r.ToStr() + "," + x.ToStr()
                }
                return "no"
            }
            Assert.Equal("hi,42", narrowedObj({"value": "hi"}, 42))
            Assert.Equal("7,42", narrowedObj({"value": 7}, 42))
            Assert.Equal("42,42", narrowedObj({}, 42))

            func narrowedNested(v:object, w:object, x:object) -> string {
                if (x is int) {
                    r <- match v {
                        case [x, .._] -> match w {
                            case [x, .._] -> x
                            case _ -> x
                        }
                        case _ -> -1
                    }
                    return r.ToStr() + "," + x.ToStr()
                }
                return "no"
            }
            Assert.Equal("6,42", narrowedNested([10], [6], 42))
            Assert.Equal("10,42", narrowedNested([10], [], 42))
            Assert.Equal("-1,42", narrowedNested([], [6], 42))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void StructuralPattern_AsyncPromotedParams_ShadowedAndRestored_ThreeModes()
    {
        // R4 审计补充：异步状态机把形参提升为字段后，同名结构模式绑定仍要遮蔽提升字段
        // 与删除检查，分支结果读取绑定槽位，退出后读取与闭包捕获回到原形参。
        const string code = """
            async func asyncClosureShadow(v:object, px:int) -> string {
                get <- () -> px
                r <- match v {
                    case [px, .._] -> px
                    case _ -> -1
                }
                return r.ToStr() + "," + px.ToStr() + "," + get().ToStr()
            }
            Assert.Equal("99,60,60", (await asyncClosureShadow([99, 4], 60)).ToStr())
            Assert.Equal("5,60,60", (await asyncClosureShadow([5, 4], 60)).ToStr())

            gx <- 100
            async func asyncGlobalShadow(v:object) -> string {
                r <- match v {
                    case [gx, .._] -> gx
                    case _ -> gx
                }
                return r.ToStr() + "," + gx.ToStr()
            }
            Assert.Equal("5,100", (await asyncGlobalShadow([5])).ToStr())
            Assert.Equal("100,100", (await asyncGlobalShadow([])).ToStr())
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void MatchBinding_ShadowedTypedParams_VariableAndTypeArms_RestoreInInterpreterAndIl()
    {
        // VM 的 match 绑定遮蔽形参后不会在分支结束恢复原值（既有绑定作用域差异，见 changes/Todo.md），
        // 本用例聚焦 R2-High-1/R4 审计涉及的纯变量/类型匹配分支在解释器与 IL 的槽位/类型元数据恢复，
        // 包括同名闭包捕获与动态 payload 的结果类型推断。
        const string code = """
            func aliasParam(v:object, px:int) -> string {
                get <- () -> px
                r <- match v {
                    case px -> px
                }
                return r.ToStr() + "," + px.ToStr() + "," + get().ToStr()
            }
            Assert.Equal("70,5,5", aliasParam(70, 5))

            func aliasDyn(v:object, px:int) -> string {
                r <- match v {
                    case px -> px
                }
                return r.ToStr() + "," + px.ToStr()
            }
            Assert.Equal("hello,5", aliasDyn("hello", 5))

            func typeNoGuard(v:object, px:int) -> string {
                get <- () -> px
                r <- match v {
                    case px:int -> px
                    case _ -> px
                }
                return r.ToStr() + "," + px.ToStr() + "," + get().ToStr()
            }
            Assert.Equal("70,5,5", typeNoGuard(70, 5))
            Assert.Equal("5,5,5", typeNoGuard([1], 5))
            """;

        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "r2_param_shadow", ilInterp);
        ilAction();
    }

    [Fact]
    public void StructuralPattern_GuardContexts_ParamsThisAndFunctions_ThreeModes()
    {
        const string code = """
            // 守卫引用形参
            func check(v:object, limit:int) -> int {
                return match v {
                    case [x, .._] if x > limit -> x
                    case _ -> -1
                }
            }
            Assert.Equal(20, check([20, 30], 10))
            Assert.Equal(-1, check([5, 30], 10))

            // 守卫引用 this 字段
            class Threshold {
                bound <- 10
                func init(b) {
                    this.bound <- b
                }
                func pick(v:object) -> int {
                    return match v {
                        case {value: n} if n > this.bound -> n
                        case _ -> -1
                    }
                }
            }
            Assert.Equal(30, Threshold(20).pick({"value": 30}))
            Assert.Equal(-1, Threshold(40).pick({"value": 30}))

            // 守卫调用其他 IL 编译函数
            func isBig(n) {
                return n > 10
            }
            func viaCall(v:object) -> int {
                return match v {
                    case [x, .._] if isBig(x) -> x
                    case _ -> -1
                }
            }
            Assert.Equal(50, viaCall([50]))
            Assert.Equal(-1, viaCall([1]))

            // 守卫捕获外层变量
            limit <- 15
            g <- (v:object) -> {
                return match v {
                    case [x, .._] if x > limit -> x
                    case _ -> -1
                }
            }
            Assert.Equal(100, g([100]))
            Assert.Equal(-1, g([3]))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void StructuralPattern_BytecodeRoundTrip_PreservesMatchSemantics()
    {
        const string code = """
            class Box {
                value <- 0
                func init(v) {
                    this.value <- v
                }
            }

            values <- [1, 2, 3]
            result <- match values {
                case [] -> 0
                case [only] -> only
                case [head, ..tail] -> head + Len(tail)
                case _ -> -1
            }
            box <- Box(7)
            field <- match box {
                case {value: v} -> v
                case _ -> -1
            }
            PrintLine(result.ToStr())
            PrintLine(field.ToStr())
            """;

        var interpreter = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(interpreter.Build(code));

        var path = Path.Combine(Path.GetTempPath(), $"structural_roundtrip_{Guid.NewGuid():N}.o8c");
        try
        {
            bytecode.SaveToFile(path);
            var loaded = BytecodeFile.LoadFromFile(path);

            var originalOut = TestOutput.Out;
            using var writer = new StringWriter();
            try
            {
                TestOutput.SetOut(writer);
                new Old8Lang.Bytecode.VM.VirtualMachine(loaded).Execute();
            }
            finally
            {
                TestOutput.SetOut(originalOut);
            }

            Assert.Equal($"3{System.Environment.NewLine}7", writer.ToString().Trim());
        }
        finally
        {
            if (File.Exists(path))
                File.Delete(path);
        }
    }
}
