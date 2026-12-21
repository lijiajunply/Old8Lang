using Old8Lang.Tests.Conformance.Infrastructure;

namespace Old8Lang.Tests.Conformance.Language.Classes;

/// <summary>
/// 类、继承、接口、mixin、泛型类、运算符重载与枚举语法族（SYN-OOP-001..007）公共行为契约。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public partial class ClassesConformanceTests
{

    private static ConformanceCase[] CaseGroup6() =>
    [
        new ConformanceCase
        {
            CaseId = "SYN-OOP-006-N3",
            FeatureIds = ["SYN-OOP-006"],
            ScenarioIds = ["SYN-OOP-006:normal", "SYN-OOP-006:binary_arithmetic_comparison"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class NumB {
                    public v:int <- 0
                    func init(v:int) -> void { this.v <- v }
                    func _sub(o:NumB) -> NumB { return NumB(this.v - o.v) }
                    func _mul(o:NumB) -> NumB { return NumB(this.v * o.v) }
                    func _div(o:NumB) -> NumB { return NumB(this.v / o.v) }
                    func _mod(o:NumB) -> NumB { return NumB(this.v % o.v) }
                    func _lt(o:NumB) -> bool { return this.v < o.v }
                    func _gt(o:NumB) -> bool { return this.v > o.v }
                    func _le(o:NumB) -> bool { return this.v <= o.v }
                    func _ge(o:NumB) -> bool { return this.v >= o.v }
                }
                class Tag {
                    public name:string <- ""
                    func init(name:string) -> void { this.name <- name }
                    func _add(suffix:string) -> string { return this.name + ":" + suffix }
                }
                class BaseNumB {
                    public v:int <- 0
                    func init(v:int) -> void { this.v <- v }
                    func _add(other:BaseNumB) -> int { return this.v + other.v }
                    func _eq(other:BaseNumB) -> bool { return this.v == other.v }
                }
                class DoubleAddNum extends BaseNumB {
                    func init(v:int) -> void { this.v <- v }
                    func _add(other:BaseNumB) -> int { return (this.v + other.v) * 2 }
                }
                a <- NumB(10)
                b <- NumB(3)
                PrintLine($"{ (a - b).v },{ (a * b).v },{ (a / b).v },{ (a % b).v }")
                PrintLine($"{ a < b },{ a > b },{ a <= b },{ a >= b }")
                t <- Tag("v1")
                PrintLine(t + "beta")
                b1 <- BaseNumB(3)
                b2 <- BaseNumB(4)
                d1 <- DoubleAddNum(3)
                d2 <- DoubleAddNum(4)
                r1 <- b1 + b2
                r2 <- d1 + d2
                r3 <- d1 == DoubleAddNum(3)
                r4 <- d1 != DoubleAddNum(3)
                PrintLine($"{r1},{r2},{r3},{r4}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "7,30,3,1\nfalse,true,false,true\nv1:beta\n7,14,true,false\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-006-N4",
            FeatureIds = ["SYN-OOP-006"],
            ScenarioIds = ["SYN-OOP-006:normal", "SYN-OOP-006:unary_neg_not", "SYN-OOP-006:auto_not_equal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Vec2U {
                    public x:int <- 0
                    public y:int <- 0
                    func init(x:int, y:int) -> void { this.x <- x; this.y <- y }
                    func _add(other:Vec2U) -> Vec2U { return Vec2U(this.x + other.x, this.y + other.y) }
                    func _neg() -> Vec2U { return Vec2U(-this.x, -this.y) }
                    func _not() -> bool { return this.x == 0 and this.y == 0 }
                }
                class ScoreB {
                    public val:int <- 0
                    func init(v:int) -> void { this.val <- v }
                    func _eq(other:ScoreB) -> bool { return this.val == other.val }
                    func _lt(other:ScoreB) -> bool { return this.val < other.val }
                    func _gt(other:ScoreB) -> bool { return this.val > other.val }
                    func _le(other:ScoreB) -> bool { return this.val <= other.val }
                    func _ge(other:ScoreB) -> bool { return this.val >= other.val }
                }
                class PlainB {
                    public id:int <- 0
                    func init(id:int) -> void { this.id <- id }
                }
                class EmptyOp {
                    public x:int <- 0
                    func init(x:int) -> void { this.x <- x }
                }
                v <- Vec2U(3, -4)
                nv <- -v
                nnv <- -(-v)
                zero <- Vec2U(0, 0)
                PrintLine($"{nv.x},{nv.y},{nnv.x},{nnv.y}|{!v},{!zero},{not zero},{not v}")
                s1 <- ScoreB(10)
                s2 <- ScoreB(10)
                s3 <- ScoreB(20)
                n1 <- s1 == null
                n2 <- s1 != null
                n3 <- s1 < s3
                n4 <- s3 >= s1
                p1 <- PlainB(1)
                p2 <- PlainB(1)
                p3 <- p1
                r1 <- p1 == p3
                r2 <- p1 == p2
                r3 <- p1 == null
                PrintLine($"{n1},{n2},{n3},{n4}|{r1},{r2},{r3}")
                e1 <- EmptyOp(1)
                e2 <- EmptyOp(2)
                caughtAdd <- false
                try {
                    rAdd <- e1 + e2
                } catch (e) {
                    caughtAdd <- true
                }
                caughtLt <- false
                try {
                    rLt <- e1 < e2
                } catch (e) {
                    caughtLt <- true
                }
                caughtNeg <- false
                try {
                    rNeg <- -e1
                } catch (e) {
                    caughtNeg <- true
                }
                caughtGet <- false
                try {
                    rGet <- e1[0]
                } catch (e) {
                    caughtGet <- true
                }
                PrintLine($"{caughtAdd},{caughtLt},{caughtNeg},{caughtGet}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "-3,4,3,-4|false,true,true,false\nfalse,true,true,true|true,false,false\ntrue,true,true,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-006-N5",
            FeatureIds = ["SYN-OOP-006"],
            ScenarioIds = ["SYN-OOP-006:normal", "SYN-OOP-006:generic_class_overload"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Wrapper {
                    public value
                    func init(v) -> void { this.value <- v }
                    func _add(other) -> Wrapper { return Wrapper(this.value + other.value) }
                    func _eq(other) -> bool { return this.value == other.value }
                    func _neg() -> Wrapper { return Wrapper(-this.value) }
                }
                w1 <- Wrapper(10)
                w2 <- Wrapper(25)
                w3 <- w1 + w2
                e1 <- w3 == Wrapper(35)
                e2 <- w3 != Wrapper(35)
                negW <- -w1
                PrintLine($"{w3.value},{e1},{e2},{negW.value}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "35,true,false,-10\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-006-N6",
            FeatureIds = ["SYN-OOP-006"],
            ScenarioIds = ["SYN-OOP-006:normal", "SYN-OOP-006:index_get_set"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Store {
                    private data
                    func init() {
                        this.data <- {"seed": 0}
                    }
                    func _getitem(key) {
                        return this.data[key.ToStr()]
                    }
                    func _setitem(key, value) {
                        this.data[key.ToStr()] <- value
                    }
                }
                func dynWrite(s, k, v) {
                    s[k] <- v
                }
                func dynRead(s, k) {
                    return s[k]
                }
                s <- Store()
                s[0] <- 42
                s["hello"] <- 99
                a <- s[0]
                b <- s["hello"]
                s[0] <- 100
                c <- s[0]
                dynWrite(s, "dyn", 77)
                d <- dynRead(s, "dyn")
                PrintLine($"{a},{b},{c},{d}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "42,99,100,77\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-004-N-FORWARD",
            FeatureIds = ["SYN-OOP-004"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                mixin Adder {
                    func total() -> int { return add(left: 3, right: 4) }
                    func add(left: int, right: int) -> int { return left + right }
                }
                class Calc with Adder { }
                PrintLine(Calc().total())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "7\n")
        },
    ];
}
