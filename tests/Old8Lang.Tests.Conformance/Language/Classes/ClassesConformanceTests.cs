using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 类、继承、接口、mixin、泛型类、运算符重载与枚举语法族（SYN-OOP-001..007）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class ClassesConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N1",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal", "SYN-OOP-001:public_private_static", "SYN-OOP-001:instance_collection_field_isolation"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Counter {
                    public name:string
                    private secret:int
                    static total:int <- 0

                    func init(n:string) -> void {
                        this.name <- n
                        this.secret <- 10
                        Counter.total <- Counter.total + 1
                    }

                    public func label() -> string {
                        return this.name + ":" + this.secret.ToStr()
                    }
                }
                class Bag {
                    public items <- {1, 2}
                    public func add(v:int) -> void { this.items.Add(v) }
                }
                a <- Counter("a")
                b <- Counter("b")
                a.name <- "x"
                bagA <- Bag()
                bagB <- Bag()
                bagA.add(9)
                PrintLine($"{a.label()},{b.label()},{Counter.total},{bagA.items.Count()},{bagB.items.Count()}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "x:10,b:10,2,3,2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-E1",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:undeclared_field_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class Box {
                    public value:int <- 1
                    func init() -> void {
                        this.missing <- 5
                    }
                }
                b <- Box()
                PrintLine("after")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "FIELD_NOT_DECLARED_ERROR",
                messageContains: ["missing"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "FIELD_NOT_DECLARED_ERROR",
                    messageContains: ["missing"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-E2",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:private_access_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class Secret {
                    private code:int <- 7
                }
                s <- Secret()
                PrintLine(s.code)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ATTRIBUTE_ERROR",
                messageContains: ["code"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["code"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "ACCESS_VIOLATION_ERROR",
                    messageContains: ["code"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-E3",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:underscore_member_negative_syntax"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                class Weird {
                    public func _() -> int { return 1 }
                }
                PrintLine("after")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR",
                messageContains: ["弃元"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-N1",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:normal", "SYN-OOP-002:override_dispatch", "SYN-OOP-002:super_init_and_method", "SYN-OOP-002:polymorphism"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Animal {
                    public name:string
                    func init(n:string) -> void { this.name <- n }
                    public func describe() -> string { return "Animal:" + this.name }
                    public func kind() -> string { return "animal" }
                }
                class Dog extends Animal {
                    public breed:string
                    func init(n:string, b:string) -> void {
                        super.init(n)
                        this.breed <- b
                    }
                    public func describe() -> string { return "Dog:" + this.name }
                    public func kind() -> string { return "dog" }
                    public func baseDescribe() -> string { return super.describe() }
                }
                a <- Animal("Generic")
                d <- Dog("Rex", "lab")
                items <- [a, d]
                report <- ""
                for it in items { report <- report + it.describe() + "|" }
                direct <- d.describe() + "," + d.kind() + "," + a.kind() + "," + d.baseDescribe()
                PrintLine($"{report}{direct}")
                """,
            ObservedGlobals = ["report", "direct"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "Animal:Generic|Dog:Rex|Dog:Rex,dog,animal,Animal:Rex\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["report"] = ObservedValue.String("Animal:Generic|Dog:Rex|"),
                    ["direct"] = ObservedValue.String("Dog:Rex,dog,animal,Animal:Rex")
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-003-N1",
            FeatureIds = ["SYN-OOP-003"],
            ScenarioIds = ["SYN-OOP-003:normal", "SYN-OOP-003:multiple_interfaces"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                interface IDescribable {
                    func describe() -> string
                }
                interface IResettable {
                    func reset() -> string
                }
                interface IResettableNamed extends IResettable {
                    func nameOf() -> string
                }
                class Widget implements IDescribable, IResettableNamed {
                    public tag:string
                    func init(t:string) -> void { this.tag <- t }
                    func describe() -> string { return "Widget:" + this.tag }
                    func reset() -> string { this.tag <- "r"; return this.tag }
                    func nameOf() -> string { return this.tag }
                }
                w <- Widget("w")
                a <- w.describe()
                b <- w.reset()
                c <- w.nameOf()
                PrintLine($"{a},{b},{c}")
                """,
            ObservedGlobals = ["a", "c"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "Widget:w,r,r\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.String("Widget:w"),
                    ["c"] = ObservedValue.String("r")
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-004-N1",
            FeatureIds = ["SYN-OOP-004"],
            ScenarioIds = ["SYN-OOP-004:normal", "SYN-OOP-004:multiple_mixins", "SYN-OOP-004:instance_field_isolation"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                mixin Tagged {
                    public tag:string <- "base"
                    public func describeTag() -> string { return "tag:" + this.tag }
                }
                mixin Counted {
                    public func describeCount() -> string { return "count-" + this.name }
                }
                class Multi with Tagged, Counted {
                    public name:string <- "m"
                }
                m1 <- Multi()
                m2 <- Multi()
                m1.tag <- "one"
                PrintLine($"{m1.describeTag()},{m1.describeCount()},{m2.tag},{m2.name}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "tag:one,count-m,base,m\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N1",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:normal", "SYN-OOP-005:explicit_instantiation", "SYN-OOP-005:inferred_instantiation", "SYN-OOP-005:nullable_generic_field"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Box<T> {
                    public value:T
                    func init(v:T) -> void { this.value <- v }
                    public func get() -> T { return this.value }
                }
                class Holder<T> {
                    public value:T?
                    func init(v:T?) -> void { this.value <- v }
                    public func get() -> T? { return this.value }
                    public func isNull() -> bool { return this.value == null }
                }
                a <- Box<int>(99)
                b <- Box("ok")
                h1 <- Holder<int>(null)
                h2 <- Holder<string>("x")
                h3 <- Holder<int>(7)
                PrintLine($"{a.get()},{b.get()}|{h1.get()},{h1.isNull()},{h2.get()},{h2.isNull()},{h3.get()},{h3.isNull()}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "99,ok|null,true,x,false,7,false\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-006-N1",
            FeatureIds = ["SYN-OOP-006"],
            ScenarioIds = ["SYN-OOP-006:normal", "SYN-OOP-006:binary_arithmetic_comparison", "SYN-OOP-006:auto_not_equal", "SYN-OOP-006:index_get_set", "SYN-OOP-006:generic_class_overload"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Vec2 {
                    public x:int
                    public y:int
                    func init(x:int, y:int) -> void { this.x <- x; this.y <- y }
                    func _add(other:Vec2) -> Vec2 { return Vec2(this.x + other.x, this.y + other.y) }
                    func _eq(other:Vec2) -> bool { return this.x == other.x and this.y == other.y }
                    func _neg() -> Vec2 { return Vec2(-this.x, -this.y) }
                    func _getitem(idx:int) -> int { if idx == 0 { return this.x } return this.y }
                    func _setitem(idx:int, val:int) -> void { if idx == 0 { this.x <- val } else { this.y <- val } }
                }
                class Wrap<T> {
                    public v:T
                    func init(x:T) -> void { this.v <- x }
                    func _add(other:Wrap<T>) -> int { return 1 }
                }
                v1 <- Vec2(1, 2)
                v2 <- Vec2(3, 4)
                v3 <- v1 + v2
                vNeg <- -v3
                same <- v1 == Vec2(1, 2)
                different <- v1 != v2
                v3[0] <- 40
                g <- Wrap<int>(3) + Wrap<int>(4)
                PrintLine($"{v3.x},{v3.y},{vNeg.x},{vNeg.y},{v3[0]},{v3[1]},{same},{different},{g}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "40,6,-4,-6,40,6,true,true,1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-007-N1",
            FeatureIds = ["SYN-OOP-007"],
            ScenarioIds = ["SYN-OOP-007:normal", "SYN-OOP-007:auto_and_explicit_values", "SYN-OOP-007:enum_comparison_and_type_name"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                enum Color {
                    Red,
                    Green,
                    Blue
                }
                enum HttpStatus {
                    OK <- 200,
                    Created <- 201
                }
                enum Priority {
                    Low,
                    Medium <- 5,
                    High
                }
                c <- Color.Green
                s <- HttpStatus.OK
                p <- Priority.High
                same <- c == Color.Green
                diff <- c != Color.Red
                kind <- Type(c)
                PrintLine($"{Color.Red},{c},{Color.Blue},{s},{Priority.Low},{Priority.Medium},{p},{kind},{same},{diff}")
                """,
            ObservedGlobals = ["same"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "0,1,2,200,0,5,6,Int,true,true\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["same"] = ObservedValue.Bool(true)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-007-E1",
            FeatureIds = ["SYN-OOP-007"],
            ScenarioIds = ["SYN-OOP-007:underscore_member_negative_syntax"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                enum Bad {
                    _,
                    Ok
                }
                PrintLine(Bad.Ok)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Parse,
                errorCode: "SYNTAX_ERROR",
                messageContains: ["弃元"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-007-N3",
            FeatureIds = ["SYN-OOP-007"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OOP-007:normal", "SYN-OOP-007:auto_and_explicit_values"],
            SourceCode = """
                enum Neg {
                    Cold <- -10,
                    Cool <- 0
                }
                enum Empty {
                }
                public enum Pub {
                    V1,
                    V2
                }
                func pick(flag:bool) -> Neg {
                    if flag {
                        return Neg.Cold
                    }
                    return Neg.Cool
                }
                e <- pick(true)
                s <- ""
                switch e as int {
                    case Neg.Cold as int {
                        s <- "cold"
                    }
                    case 0 {
                        s <- "cool"
                    }
                    default {
                        s <- "other"
                    }
                }
                p <- pick(false) as int
                PrintLine($"{Neg.Cold},{Neg.Cool},{s},{p},{Pub.V1},{Pub.V2}")
                enum SingleValue {
                    OnlyOne
                }
                enum LargeRange {
                    Start <- 1000,
                    Middle <- 5000,
                    End <- 10000
                }
                only <- SingleValue.OnlyOne as int
                lr1 <- LargeRange.Start as int
                lr2 <- LargeRange.Middle as int
                lr3 <- LargeRange.End as int
                inRange <- LargeRange.Start <= LargeRange.End
                PrintLine($"{only}|{lr1},{lr2},{lr3}|{inRange}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "-10,0,cold,0,0,1\n0|1000,5000,10000|true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N2",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-OOP-001:this_static_field"],
            SourceCode = """
                class Counter2 {
                    static total:int <- 0
                    func bump() -> int {
                        this.total <- this.total + 1
                        return this.total
                    }
                }
                c1 <- Counter2()
                c2 <- Counter2()
                a <- c1.bump()
                b <- c2.bump()
                PrintLine($"{a},{b},{Counter2.total}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,2,2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-N2",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OOP-002:multi_level_inheritance"],
            SourceCode = """
                class A {
                    public func name() -> string { return "A" }
                }
                class B extends A {
                    public func name() -> string { return "B" }
                }
                class C extends B {
                    public func name() -> string { return "C" }
                }
                c <- C()
                b <- B()
                a <- A()
                PrintLine($"{c.name()},{b.name()},{a.name()}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "C,B,A\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-003-N2",
            FeatureIds = ["SYN-OOP-003"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OOP-003:default_method_and_override"],
            SourceCode = """
                interface IGreet {
                    func hi() -> string { return "default" }
                    func name() -> string
                }
                class Uses implements IGreet {
                    func name() -> string { return "uses" }
                }
                class Over implements IGreet {
                    func name() -> string { return "over" }
                    func hi() -> string { return "override" }
                }
                PrintLine(Uses().hi() + "," + Over().hi() + "," + Uses().name())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "default,override,uses\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // VM 不支持接口默认方法：未覆盖时按缺失方法报错。
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "METHOD_NOT_FOUND_ERROR",
                    messageContains: ["hi"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-004-N2",
            FeatureIds = ["SYN-OOP-004"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OOP-004:parent_mixin_inheritance"],
            SourceCode = """
                mixin BaseMix { public func baseTag() -> string { return "base" } }
                mixin ChildMix extends BaseMix { public func childTag() -> string { return this.baseTag() + "+child" } }
                class User with ChildMix { public name:string <- "u" }
                u <- User()
                PrintLine(u.childTag() + "," + u.name)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "base+child,u\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // VM 不展开父 mixin 的方法。
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "METHOD_NOT_FOUND_ERROR",
                    messageContains: ["baseTag"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N2",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-OOP-005:static_member"],
            SourceCode = """
                class G<T> {
                    static count:int <- 0
                    public v:T
                    func init(x:T) -> void { this.v <- x; G.count <- G.count + 1 }
                    public func get() -> T { return this.v }
                }
                a <- G<int>(1)
                b <- G<string>("s")
                PrintLine(a.get().ToStr() + "," + b.get() + "," + G.count.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,s,2\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // IL/VM 不支持以泛型类名访问静态成员。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "CompilerException",
                    messageContains: ["G"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "NAME_ERROR",
                    messageContains: ["G"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-006-N2",
            FeatureIds = ["SYN-OOP-006"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-OOP-006:unary_neg_not"],
            SourceCode = """
                class Truthy {
                    public v:bool
                    func init(v:bool) -> void { this.v <- v }
                    func _not() -> bool { return !this.v }
                    func _sub(other:Truthy) -> int { return 1 }
                    func _mul(other:Truthy) -> int { return 2 }
                    func _lt(other:Truthy) -> bool { return true }
                }
                a <- Truthy(true)
                b <- Truthy(false)
                PrintLine(not a)
                PrintLine((a - b).ToStr() + "," + (a * b).ToStr() + "," + (a < b).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "false\n1,2,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-007-N2",
            FeatureIds = ["SYN-OOP-007"],
            ScenarioIds = ["SYN-OOP-007:normal", "SYN-OOP-007:auto_and_explicit_values"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                enum Color {
                    Red <- 0,
                    Green <- 1,
                    Blue,
                    Purple
                }
                r <- match Color.Green {
                    case 0 -> "red"
                    case 1 -> "green"
                    case _ -> "other"
                }
                PrintLine(Color.Red.ToStr() + "," + Color.Green.ToStr() + "," + Color.Blue.ToStr() + "," + Color.Purple.ToStr() + "," + (Color.Green + 0).ToStr() + "," + r)
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "0,1,2,3,1,green\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N3",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal", "SYN-OOP-001:public_private_static"],
            ScenarioKind = ScenarioKind.Normal,
            // private static 字段可被同类静态方法读写，且被所有实例共享。
            SourceCode = """
                class Counter {
                    private static count <- 0

                    public static func inc() -> int {
                        Counter.count <- Counter.count + 1
                        return Counter.count
                    }
                }

                PrintLine(Counter.inc().ToStr() + "," + Counter.inc().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N4",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal"],
            ScenarioKind = ScenarioKind.SideEffect,
            // 字段自增写回当前实例：不同实例的字段互不串值。
            SourceCode = """
                class F {
                    calls <- 0
                    func bump() -> int {
                        calls <- calls + 1
                        return calls
                    }
                }

                f <- F()
                g <- F()
                r1 <- f.bump()
                r2 <- g.bump()
                PrintLine(r1.ToStr() + "," + f.calls.ToStr() + "|" + r2.ToStr() + "," + g.calls.ToStr() + "|" + f.calls.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,1|1,1|1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N5",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal"],
            ScenarioKind = ScenarioKind.Normal,
            // 形参遮蔽同名字段时按形参处理，不触发字段注解校验，字段值保持不变。
            SourceCode = """
                class C {
                    public x:int <- 5

                    func foo(x: object) -> string {
                        x <- null
                        return x ?? "ok"
                    }

                    func run() -> string {
                        f <- (x: object) -> {
                            x <- null
                            return x ?? "ok"
                        }
                        return f("hi")
                    }
                }

                class D {
                    public x:int <- 5
                    func init(x: object) {
                        x <- null
                    }
                }

                c <- C()
                r1 <- c.foo("hi")
                r2 <- c.run()
                d <- D("hi")
                PrintLine(r1 + "," + c.x.ToStr() + "|" + r2 + "," + d.x.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "ok,5|ok,5\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N3",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            // 泛型类持有可调用函数字段，方法内通过字段调用与属性式调用都可用。
            SourceCode = """
                class ValidatedBox<T> {
                    private value: T
                    public validator: object

                    func init(v: T, fn: object) -> void {
                        this.value <- v
                        this.validator <- fn
                    }

                    func isValid() -> bool {
                        return this.validator(this.value)
                    }

                    func check(x: T) -> bool {
                        return this.validator(x)
                    }
                }

                box <- ValidatedBox<int>(10, (n: int) -> n > 0)
                PrintLine(box.isValid().ToStr() + "," + box.check(5).ToStr() + "," + (!box.check(-3)).ToStr() + "," + box.validator(42).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "true,true,true,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-007-N4",
            FeatureIds = ["SYN-OOP-007"],
            ScenarioIds = ["SYN-OOP-007:enum_as_function_argument", "SYN-OOP-007:enum_tostr_and_cast", "SYN-OOP-007:enum_in_switch", "SYN-OOP-007:enum_boundary_values", "SYN-OOP-007:enum_cast_arithmetic"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                enum Status {
                    Active <- 1,
                    Inactive <- 0
                }
                enum Empty {
                }
                enum Single {
                    Only <- 42
                }
                enum Signed {
                    Neg <- -5
                }
                enum Big {
                    Huge <- 1000000
                }
                status <- Status.Active
                func getStatusName(level) -> string {
                    if level == 0 {
                        return "INACTIVE"
                    } elif level == 1 {
                        return "ACTIVE"
                    }
                    return "UNKNOWN"
                }
                name <- getStatusName(status)
                statusStr <- status.ToStr()
                statusDouble <- status as double
                value <- Status.Active
                value <- 100
                branch <- ""
                switch status {
                    case Status.Inactive {
                        branch <- "inactive"
                    }
                    case Status.Active {
                        branch <- "active"
                    }
                }
                sum <- (Status.Active as int) + (Status.Active as int)
                product <- (Status.Active as int) * 3
                PrintLine($"{status},{name},{statusStr},{statusDouble},{value},{branch},{Single.Only},{Signed.Neg},{Big.Huge},{sum},{product}")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "1,ACTIVE,1,1,100,active,42,-5,1000000,2,3\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N4",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:normal", "SYN-OOP-005:explicit_instantiation", "SYN-OOP-005:inferred_instantiation"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Box<T> {
                    public value:T
                }

                class NumericBox<T> where T: int {
                    public value:T
                }

                class Pair<K, V> {
                    public key:K
                    public value:V
                }

                class Wrapper<T> {
                    public content:T
                }

                class Container<T> {
                    public data:T

                    func init(d:T) -> void {
                        this.data <- d
                    }

                    func getData() -> T {
                        return this.data
                    }
                }

                class BoxHolder<T> {
                    public box:Box<T>

                    func init(v:T) -> void {
                        this.box <- Box<T>()
                        this.box.value <- v
                    }

                    func getBoxedValue() -> T {
                        return this.box.value
                    }
                }

                class Level1<T> {
                    public value:T

                    func init(v:T) -> void {
                        this.value <- v
                    }
                }

                class Level2<T> {
                    public level1:Level1<T>

                    func init(v:T) -> void {
                        this.level1 <- Level1<T>(v)
                    }
                }

                class Level3<T> {
                    public level2:Level2<T>

                    func init(v:T) -> void {
                        this.level2 <- Level2<T>(v)
                    }

                    func getValue() -> T {
                        return this.level2.level1.value
                    }
                }

                numeric <- NumericBox<int>()
                numeric.value <- 42

                boxInt <- Box<int>()
                boxInt.value <- 42
                boxStr <- Box<string>()
                boxStr.value <- "Hello Generic"

                intBox <- Box<int>()
                intBox.value <- 42
                stringBox <- Box<string>()
                stringBox.value <- "Test"

                box1 <- Box<int>()
                box1.value <- 10
                box2 <- Box<int>()
                box2.value <- 20
                box3 <- Box<int>()
                box3.value <- 30

                pair1 <- Pair<string, int>()
                pair1.key <- "age"
                pair1.value <- 30
                pair2 <- Pair<int, string>()
                pair2.key <- 100
                pair2.value <- "score"

                innerPair <- Pair<string, int>()
                innerPair.key <- "age"
                innerPair.value <- 25
                outerPair <- Container<Pair<string, int>>(innerPair)

                intContainer <- Container<int>(42)
                doubleContainer <- Container<double>(3.14)

                innerWrapper <- Wrapper<int>()
                innerWrapper.content <- 100
                outerWrapper <- Wrapper<Wrapper<int>>()
                outerWrapper.content <- innerWrapper

                boxed <- BoxHolder<int>(42)
                nestedInt <- Container<int>(42)
                nestedContainer <- Container<Container<int>>(nestedInt)
                level3 <- Level3<string>("nested")

                PrintLine(numeric.value.ToStr() + "," + boxInt.value.ToStr() + "," + boxStr.value + "," + intBox.value.ToStr() + "," + stringBox.value)
                PrintLine((box1.value + box2.value + box3.value).ToStr() + "," + pair1.key + "," + pair1.value.ToStr() + "," + pair2.key.ToStr() + "," + pair2.value)
                PrintLine(intContainer.getData().ToStr() + "," + doubleContainer.getData().ToStr() + "," + outerPair.getData().key + "," + outerPair.getData().value.ToStr())
                PrintLine(outerWrapper.content.content.ToStr() + "," + boxed.getBoxedValue().ToStr() + "," + nestedContainer.getData().getData().ToStr() + "," + level3.getValue())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "42,42,Hello Generic,42,Test\n60,age,30,100,score\n42,3.14,age,25\n100,42,42,nested\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N5",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:normal", "SYN-OOP-005:explicit_instantiation"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Box<T> {
                    public value:T
                }

                class Container<T> {
                    public data:T
                }

                class ArrayWrapper<T> {
                    public data:object
                }

                func createBox<T>(val:T) -> object {
                    box <- Box<T>()
                    box.value <- val
                    return box
                }

                func wrap<T>(value:T) -> object {
                    container <- Container<T>()
                    container.data <- value
                    return container
                }

                func unwrap<T>(container:object) -> T {
                    return container.data
                }

                func createPair<T>(key:string, value:T) -> object {
                    result <- {"key": key, "value": value}
                    return result
                }

                intBox <- createBox<int>(42)
                strBox <- createBox<string>("test")
                wrappedInt <- wrap<int>(7)
                wrappedText <- wrap<string>("hi")

                intWrapper <- ArrayWrapper<int>()
                arr1 <- [1, 2, 3, 4, 5]
                intWrapper.data <- arr1
                stringWrapper <- ArrayWrapper<string>()
                arr2 <- ["a", "b", "c"]
                stringWrapper.data <- arr2
                temp1 <- intWrapper.data
                temp2 <- stringWrapper.data

                intPair <- createPair<int>("age", 25)
                stringPair <- createPair<string>("name", "Alice")

                PrintLine(intBox.value.ToStr() + "," + strBox.value)
                PrintLine(unwrap<int>(wrappedInt).ToStr() + "," + unwrap<string>(wrappedText))
                PrintLine(temp1[2].ToStr() + "," + temp2[1])
                PrintLine(intPair["value"].ToStr() + "," + stringPair["value"])

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "42,test\n7,hi\n3,b\n25,Alice\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N6",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:nullable_generic_field", "SYN-OOP-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Container<T?> {
                    public value:T?

                    func init(v:T?) -> void {
                        this.value <- v
                    }

                    func hasValue() -> bool {
                        return this.value != null
                    }

                    func getValue() -> string {
                        if this.value == null {
                            return "no value"
                        } else {
                            return this.value.ToStr()
                        }
                    }
                }

                class Pair<K?, V?> {
                    public key:K?
                    public value:V?

                    func init(k:K?, v:V?) -> void {
                        this.key <- k
                        this.value <- v
                    }

                    func toString() -> string {
                        keyStr <- "null"
                        valueStr <- "null"
                        if this.key != null {
                            keyStr <- this.key.ToStr()
                        }
                        if this.value != null {
                            valueStr <- this.value.ToStr()
                        }
                        return keyStr + ":" + valueStr
                    }
                }

                class Box<T?> {
                    public value:T?

                    func init(v:T?) -> void {
                        this.value <- v
                    }

                    func hasValue() -> bool {
                        return this.value != null
                    }

                    func getValue() -> T? {
                        return this.value
                    }
                }

                class NullableList<T?> {
                    public items:list

                    func init() -> void {
                        this.items <- {}
                    }

                    func add(item:T?) -> void {
                        this.items.Add(item)
                    }

                    func get(index:int) -> T? {
                        return this.items[index]
                    }

                    func count() -> int {
                        return this.items.Count()
                    }

                    func countNonNull() -> int {
                        count <- 0
                        for item in this.items {
                            if item != null {
                                count <- count + 1
                            }
                        }
                        return count
                    }
                }

                container1 <- Container<int?>(null)
                container2 <- Container<int?>(100)
                boxValue <- Box<int?>(7)
                boxNull <- Box<int?>(null)

                pair1 <- Pair<int?, string?>(1, "one")
                pair2 <- Pair<int?, string?>(null, "two")
                pair3 <- Pair<int?, string?>(3, null)
                pair4 <- Pair<int?, string?>(null, null)

                list <- NullableList<int?>()
                list.add(1)
                list.add(null)
                list.add(3)
                list.add(null)
                list.add(5)

                PrintLine(container1.hasValue().ToStr() + "," + container2.hasValue().ToStr() + "," + container2.getValue())
                PrintLine(pair1.toString() + "|" + pair2.toString() + "|" + pair3.toString() + "|" + pair4.toString())
                PrintLine(boxValue.hasValue().ToStr() + "," + boxValue.getValue().ToStr() + "," + boxNull.hasValue().ToStr())
                PrintLine(list.count().ToStr() + "," + list.countNonNull().ToStr() + "," + list.get(0).ToStr() + "," + (list.get(1) == null).ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "false,true,100\n1:one|null:two|3:null|null:null\ntrue,7,false\n5,3,1,true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N7",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:normal", "SYN-OOP-005:explicit_instantiation"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Matrix<T> {
                    public rows:list

                    func init() -> void {
                        this.rows <- {}
                    }

                    func addRow(row:list) -> void {
                        this.rows.Add(row)
                    }

                    func get(row:int, col:int) -> T {
                        rowData <- this.rows[row]
                        return rowData[col]
                    }

                    func rowCount() -> int {
                        return this.rows.Count()
                    }
                }

                class GroupedData<K, V> {
                    public groups:dict

                    func init() {
                        this.groups <- dict()
                    }

                    func addToGroup(key:K, value:V) -> void {
                        if this.groups.ContainsKey(key) {
                            group1 <- this.groups[key]
                            group1.Add(value)
                        } else {
                            newGroup <- {}
                            newGroup.Add(value)
                            this.groups[key] <- newGroup
                        }
                    }

                    func getGroup(key:K) -> list {
                        return this.groups[key]
                    }

                    func groupCount() -> int {
                        return this.groups.Count()
                    }
                }

                class DataStore<K, V> {
                    public records:list

                    func init() -> void {
                        this.records <- {}
                    }

                    func addRecord(record:dict) -> void {
                        this.records.Add(record)
                    }

                    func getRecord(index:int) -> dict {
                        return this.records[index]
                    }

                    func recordCount() -> int {
                        return this.records.Count()
                    }
                }

                func createNestedList<T>() -> list {
                    outer <- {}
                    inner1 <- {}
                    inner2 <- {}
                    outer.Add(inner1)
                    outer.Add(inner2)
                    return outer
                }

                func flattenList<T>(nestedList:list) -> list {
                    result <- {}
                    for innerList in nestedList {
                        for item in innerList {
                            result.Add(item)
                        }
                    }
                    return result
                }

                matrix <- Matrix<int>()
                row1 <- {1, 2, 3}
                row2 <- {4, 5, 6}
                matrix.addRow(row1)
                matrix.addRow(row2)

                data <- GroupedData<string, int>()
                data.addToGroup("A", 1)
                data.addToGroup("A", 2)
                data.addToGroup("B", 3)
                data.addToGroup("A", 4)

                store <- DataStore<string, int>()
                record1 <- {"a": 1, "b": 2}
                record2 <- {"c": 3, "d": 4}
                store.addRecord(record1)
                store.addRecord(record2)
                r1 <- store.getRecord(0)
                r2 <- store.getRecord(1)

                nested <- createNestedList<int>()
                flattened <- flattenList<int>({{1, 2}, {3, 4}, {5, 6}})
                groupA <- data.getGroup("A")
                groupB <- data.getGroup("B")

                PrintLine(matrix.get(0, 0).ToStr() + "," + matrix.get(0, 2).ToStr() + "," + matrix.get(1, 1).ToStr() + "," + matrix.rowCount().ToStr())
                PrintLine(flattened.Count().ToStr() + "," + flattened[0].ToStr() + "," + flattened[5].ToStr())
                PrintLine(groupA.Count().ToStr() + "," + groupB.Count().ToStr() + "," + data.groupCount().ToStr())
                PrintLine(r1["a"].ToStr() + "," + r2["c"].ToStr() + "," + store.recordCount().ToStr() + "," + nested.Count().ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,3,5,2\n6,1,6\n3,1,2\n1,3,2,2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N6",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal", "SYN-OOP-001:public_private_static"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Counter {
                    public static count:int <- 0

                    public func init() -> void {
                        Counter.count <- Counter.count + 1
                    }
                }

                class Math {
                    public static func add(a:int, b:int) -> int {
                        return a + b
                    }

                    public static func multiply(a:int, b:int) -> int {
                        return a * b
                    }
                }

                class Config {
                    public static appName:string <- "MyApp"
                    public static version:string <- "1.0"

                    public func getInfo() -> string {
                        return Config.appName + " v" + Config.version
                    }
                }

                class Logger {
                    private static logCount:int <- 0

                    public static func log(message:string) -> void {
                        Logger.logCount <- Logger.logCount + 1
                        PrintLine("[" + Logger.logCount.ToStr() + "] " + message)
                    }

                    public static func getLogCount() -> int {
                        return Logger.logCount
                    }
                }

                class Person {
                    private name:string
                    private age:int

                    private func init(n:string, a:int) -> void {
                        this.name <- n
                        this.age <- a
                    }

                    public static func create(n:string, a:int) -> Person {
                        return Person(n, a)
                    }

                    public func getName() -> string {
                        return this.name
                    }

                    public func getAge() -> int {
                        return this.age
                    }
                }

                class Constants {
                    public static PI:double <- 3.14159
                    public static E:double <- 2.71828
                    public static MAX_SIZE:int <- 100
                }

                class StringUtils {
                    public static func reverse(str:string) -> string {
                        result <- ""
                        for i in [str.Length - 1~0] {
                            result <- result + str[i]
                        }
                        return result
                    }

                    public static func toUpperCase(str:string) -> string {
                        return str.ToUpper()
                    }

                    public static func toLowerCase(str:string) -> string {
                        return str.ToLower()
                    }
                }

                class Singleton {
                    private static instance:Singleton? <- null
                    private value:int

                    private func init() -> void {
                        this.value <- 42
                    }

                    public static func getInstance() -> Singleton {
                        if Singleton.instance == null {
                            Singleton.instance <- Singleton()
                        }
                        return Singleton.instance
                    }

                    public func getValue() -> int {
                        return this.value
                    }
                }

                obj1 <- Counter()
                obj2 <- Counter()
                obj3 <- Counter()

                Logger.log("First message")
                Logger.log("Second message")
                Logger.log("Third message")

                person <- Person.create("Alice", 25)
                objA <- Singleton.getInstance()
                objB <- Singleton.getInstance()
                objC <- Config()
                infoBefore <- objC.getInfo()
                Config.version <- "2.0"
                objD <- Config()

                PrintLine(Counter.count.ToStr() + "," + Math.add(10, 20).ToStr() + "," + Math.multiply(5, 6).ToStr() + "," + infoBefore + "," + objD.getInfo())
                PrintLine(Logger.getLogCount().ToStr() + "," + person.getName() + "," + person.getAge().ToStr())
                PrintLine((Constants.PI * 2).ToStr() + "," + (Constants.E + 1).ToStr() + "," + (Constants.MAX_SIZE / 2).ToStr())
                PrintLine(StringUtils.reverse("hello") + "," + StringUtils.toUpperCase("hello") + "," + StringUtils.toLowerCase("HELLO"))
                PrintLine(objA.getValue().ToStr() + "," + objB.getValue().ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "[1] First message\n[2] Second message\n[3] Third message\n3,30,30,MyApp v1.0,MyApp v2.0\n3,Alice,25\n6.28318,3.71828,50\nolleh,HELLO,hello\n42,42\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N8",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal", "SYN-OOP-001:public_private_static"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class AccessMods {
                    public pub <- 100
                    private priv <- 200
                    protected prot <- 300
                    static stat <- 400
                    func Sum() -> int {
                        total <- this.pub + this.priv
                        total <- total + this.prot
                        return total + this.stat
                    }
                    static func GetStat() -> int { return AccessMods.stat }
                }
                class 计数器 {
                    public 名称:string <- ""
                    func init(n:string) -> void { this.名称 <- n }
                    func 增加(x:int) -> int { return x + 1 }
                }
                a <- AccessMods()
                c <- 计数器("测试")
                PrintLine($"{a.pub},{a.Sum()},{AccessMods.GetStat()},{c.名称},{c.增加(41)},{Type(a)}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "100,1000,400,测试,42,AccessMods\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N11",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class SB {
                    private content <- ""
                    func Append(text:string) -> SB {
                        this.content <- this.content + text
                        return this
                    }
                    func AppendLine(text:string) -> SB {
                        this.content <- this.content + text + "|"
                        return this
                    }
                    func ToString2() -> string { return this.content }
                }
                class MathOps2 {
                    public result:double <- 1.0
                    func Power(base:double, exponent:int) -> double {
                        this.result <- 1.0
                        for i <- 1, i <= exponent, i++ {
                            this.result <- this.result * base
                        }
                        return this.result
                    }
                }
                class DynBag {
                    public props
                    func init() -> void { this.props <- dict() }
                    func Set(name:string, value:any) -> void { this.props[name] <- value }
                    func Has(name:string) -> bool { return this.props.ContainsKey(name) }
                }
                b <- SB()
                chain <- b.Append("Hello").AppendLine(" World").Append("!").ToString2()
                m <- MathOps2()
                p <- m.Power(2.0, 8)
                d <- DynBag()
                d.Set("name", "Dynamic")
                hn <- d.Has("name")
                PrintLine($"{chain}|{len(chain)}|{p}|{hn}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "Hello World|!|13|256|true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N10",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Server {
                    public host:string <- ""
                    public port:int <- 0
                    public debug:bool <- false
                    func init(host: "localhost", port: 8080, debug: false) -> void {
                        this.host <- host
                        this.port <- port
                        this.debug <- debug
                    }
                    func Url() -> string {
                        return this.host + ":" + this.port.ToStr() + ":" + this.debug.ToStr()
                    }
                }
                class Node2 {
                    public name:string <- ""
                    public next <- null
                    func init(n:string) -> void { this.name <- n }
                    func SetNext(other:Node2) -> void { this.next <- other }
                }
                class Holder2 {
                    public items <- {}
                    public fn <- null
                    func init(items:list, fn) -> void {
                        this.items <- items
                        this.fn <- fn
                    }
                    func Apply(x:int) -> int { return this.fn(x) }
                }
                s1 <- Server()
                s2 <- Server("example.com")
                s3 <- Server("api", 9000, true)
                na <- Node2("a")
                nb <- Node2("b")
                na.SetNext(nb)
                h <- Holder2({1, 2, 3}, (x:int) -> x * 2)
                PrintLine($"{s1.Url()}|{s2.Url()}|{s3.Url()}|{na.next.name},{na.next == nb}|{h.items.Count()},{h.Apply(21)}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "localhost:8080:false|example.com:8080:false|api:9000:true|b,true|3,42\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N7",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class GreeterD {
                    func hello(name:string, title: "Mr.") -> string { return "Hi " + title + " " + name }
                    func repeat(msg:string, times: 2) -> string {
                        out <- ""
                        for i <- 1, i <= times, i++ { out <- out + msg }
                        return out
                    }
                }
                class Statistics {
                    public count:int <- 0
                    public sum:int <- 0
                    func init(values:list) -> void {
                        this.count <- len(values)
                        total <- 0
                        for v in values { total <- total + v }
                        this.sum <- total
                    }
                    func Average() -> double { return this.sum / this.count }
                }
                class BankAccount {
                    public balance:double <- 0.0
                    public active:bool <- true
                    func init(initial:double) -> void {
                        if initial < 0 {
                            throw "Initial balance cannot be negative"
                        }
                        this.balance <- initial
                    }
                }
                class Address {
                    public street:string <- ""
                    public city:string <- ""
                    func init(s:string, c:string) -> void {
                        this.street <- s
                        this.city <- c
                    }
                    func Full() -> string { return this.street + "," + this.city }
                }
                class PersonN {
                    public name:string <- ""
                    public address:Address <- null
                    func init(n:string, street:string, city:string) -> void {
                        this.name <- n
                        this.address <- Address(street, city)
                    }
                    func Info() -> string { return this.name + "@" + this.address.Full() }
                }
                g <- GreeterD()
                a <- g.hello("Smith")
                b <- g.hello("Jones", "Dr.")
                c <- g.repeat("ab")
                d <- g.repeat("x", 3)
                s <- Statistics({3, 7, 5})
                ok <- BankAccount(1000.50)
                caught <- false
                msg <- ""
                try {
                    bad <- BankAccount(-5.0)
                } catch (e) {
                    caught <- true
                    msg <- "negative balance"
                }
                pn <- PersonN("Alice", "123 Main St", "New York")
                PrintLine($"{a}|{b}|{c}|{d}|{s.count},{s.sum},{s.Average()}|{ok.balance},{ok.active},{caught},{msg}|{pn.Info()}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "Hi Mr. Smith|Hi Dr. Jones|abab|xxx|3,15,5|1000.5,true,true,negative balance|Alice@123 Main St,New York\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N8",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:normal", "SYN-OOP-005:explicit_instantiation"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class MyValue {
                    public text:string <- "empty"
                    func init() -> void { this.text <- "made" }
                }
                class Factory3<T: new()> {
                    private defaultValue:T
                    func init(v:T) -> void { this.defaultValue <- v }
                    func getDefault() -> T { return this.defaultValue }
                }
                class Item {
                    public name:string <- "auto"
                    func init() -> void { this.name <- "made" }
                }
                class Repository<T: class & new()> {
                    private items:list
                    func init() -> void { this.items <- {} }
                    func add(item:T) -> void { this.items.Add(item) }
                    func get(i:int) -> T { return this.items[i] }
                    func count() -> int { return this.items.Count() }
                }
                class ValueHolder<T: struct> {
                    private value:T
                    func init(v:T) -> void { this.value <- v }
                    func getValue() -> T { return this.value }
                }
                f <- Factory3<MyValue>(MyValue())
                r <- f.getDefault()
                repo <- Repository<Item>()
                repo.add(Item())
                repo.add(Item())
                first <- repo.get(0)
                vh <- ValueHolder<int>(999)
                PrintLine($"{r.text}|{repo.count()},{first.name}|{vh.getValue()}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "made|2,made|999\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N9",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:normal", "SYN-OOP-005:explicit_instantiation", "SYN-OOP-005:nullable_generic_field"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Pair<T, U> {
                    public first:T
                    public second:U
                    func init(a:T, b:U) -> void {
                        this.first <- a
                        this.second <- b
                    }
                    func Swap() -> Pair<U, T> { return Pair<U, T>(this.second, this.first) }
                }
                class Triple<A, B, C> {
                    public a:A
                    public b:B
                    public c:C
                    func init(a:A, b:B, c:C) -> void { this.a <- a; this.b <- b; this.c <- c }
                }
                class Maybe2<T?> {
                    public v:T?
                    func init(x:T?) -> void { this.v <- x }
                    func HasValue() -> bool { return this.v != null }
                }
                class Entry<K, V> {
                    public key:K
                    public value:V
                    func init(k:K, v:V) -> void { this.key <- k; this.value <- v }
                }
                class Registry<T> {
                    public entries <- {}
                    func init() -> void { this.entries <- dict() }
                    func Put(key:string, e:T) -> void { this.entries[key] <- e }
                    func Size() -> int { return this.entries.Count() }
                }
                p <- Pair<string, int>("age", 25)
                sp <- p.Swap()
                t1 <- Triple<int, string, int>(1, "one", 3)
                m1 <- Maybe2<int>(42)
                m2 <- Maybe2<int>(null)
                nested <- Registry<Entry<string, int>>()
                nested.Put("a", Entry<string, int>("a", 1))
                nested.Put("b", Entry<string, int>("b", 2))
                e0 <- nested.entries["a"]
                PrintLine($"{p.first},{p.second}|{sp.first},{sp.second}|{t1.a},{t1.b},{t1.c}|{m1.HasValue()},{m1.v},{m2.HasValue()}|{nested.Size()},{e0.key},{e0.value}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "age,25|25,age|1,one,3|true,42,false|2,a,1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-N3",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:multi_level_inheritance"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Grandparent {
                    public generation:int <- 1
                    public parentField:string <- "gp"
                    func GetGeneration() -> int { return 1 }
                    func Label() -> string { return "gp-label" }
                }
                class Parent extends Grandparent {
                    public generation:int <- 2
                    public parentField:string <- "parent"
                    func GetGeneration() -> int { return 2 }
                    func Label() -> string { return "parent-label" }
                }
                class Child extends Parent {
                    public generation:int <- 3
                    public childField:string <- "child"
                    func GetGeneration() -> int { return 3 }
                    func Label() -> string { return "child-label" }
                }
                c <- Child()
                PrintLine($"{c.generation},{c.parentField},{c.childField},{c.GetGeneration()},{c.Label()}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "3,parent,child,3,child-label\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-003-N3",
            FeatureIds = ["SYN-OOP-003"],
            ScenarioIds = ["SYN-OOP-003:normal", "SYN-OOP-003:multiple_interfaces"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                interface Identifiable {
                    Id <- string
                    func GetInfo() -> string
                }
                interface Factory2 {
                    static func Create() -> int
                    func Kind2() -> string
                }
                class Employee implements Identifiable {
                    public Id:string <- ""
                    public name:string <- ""
                    func init(id:string, n:string) -> void {
                        this.Id <- id
                        this.name <- n
                    }
                    func GetInfo() -> string { return this.Id + ": " + this.name }
                }
                class Widget implements Factory2 {
                    public id2:int <- 0
                    func init() -> void { this.id2 <- 42 }
                    static func Create() -> int { return 7 }
                    func Kind2() -> string { return "Widget" }
                }
                interface ISwimmable {
                    func Swim() -> string
                }
                class Animal2 {
                    public name:string <- ""
                    func init(n:string) -> void { this.name <- n }
                    func Kind() -> string { return "animal:" + this.name }
                }
                class Duck extends Animal2 implements ISwimmable {
                    func init(n:string) -> void { super.init(n) }
                    func Swim() -> string { return this.name + " swims" }
                }
                interface IRepository {
                    func save(item:object) -> void
                    func getById(id:int) -> object?
                    func getAll() -> list
                }
                class InMemoryRepository implements IRepository {
                    private items <- {}
                    private nextId <- 1
                    func save(item:object) -> void {
                        this.items.Add(item)
                    }
                    func getById(id:int) -> object? {
                        if id >= 0 && id < this.items.Count() {
                            return this.items[id]
                        }
                        return null
                    }
                    func getAll() -> list {
                        return this.items
                    }
                }
                e <- Employee("EMP001", "John")
                w <- Widget()
                du <- Duck("Don")
                repo <- InMemoryRepository()
                repo.save("Item 1")
                repo.save("Item 2")
                i1 <- repo.getById(0)
                i2 <- repo.getById(1)
                i3 <- repo.getById(9)
                all <- repo.getAll()
                PrintLine($"{e.Id}|{e.GetInfo()}|{w.Kind2()},{Widget.Create()},{w.id2}|{du.Kind()},{du.Swim()}")
                PrintLine($"{all.Count()},{i1},{i2},{i3}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "EMP001|EMP001: John|Widget,7,42|animal:Don,Don swims\n2,Item 1,Item 2,null\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N9",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:instance_collection_field_isolation"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                class Nested {
                    public inner <- {}
                    public tags <- {}
                    public arr <- [1, 2, 3]
                    func init() -> void {
                        this.inner <- {"k": 1}
                        this.tags <- {"a"}
                    }
                }
                class DataProcessor {
                    public data_list <- {}
                    public data_dict <- {}
                    func init() {
                        this.data_list <- {1, 2, 3}
                        this.data_dict <- {"key1": "value1", "key2": "value2"}
                    }
                    func addItem(item:int) -> void {
                        this.data_list.Add(item)
                    }
                    func addDictEntry(key:string, value:string) -> void {
                        this.data_dict[key] <- value
                    }
                    func getListCount() -> int { return this.data_list.Count() }
                    func getDictValue(key:string) -> string {
                        return this.data_dict.GetOrElse(key, "default")
                    }
                }
                n1 <- Nested()
                n2 <- Nested()
                n1.inner["k"] <- 99
                n1.tags.Add("b")
                n1.arr[0] <- 99
                k1 <- n1.inner["k"]
                k2 <- n2.inner["k"]
                c1 <- n1.tags.Count()
                c2 <- n2.tags.Count()
                a1 <- n1.arr[0]
                a2 <- n2.arr[0]
                p <- DataProcessor()
                p.addItem(4)
                p.addDictEntry("key3", "value3")
                lc <- p.getListCount()
                dv1 <- p.getDictValue("key1")
                dv3 <- p.getDictValue("key3")
                dvm <- p.getDictValue("missing")
                PrintLine($"{k1},{k2},{c1},{c2}|{a1},{a2}|{lc},{dv1},{dv3},{dvm}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "99,1,2,1|99,1|4,value1,value3,default\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-004-N3",
            FeatureIds = ["SYN-OOP-004"],
            ScenarioIds = ["SYN-OOP-004:normal", "SYN-OOP-004:multiple_mixins"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                result <- "none"
                mixin Timed {
                    public createdAt:string <- ""
                    func Timed() -> void { this.createdAt <- "stamped" }
                }
                mixin Loggable {
                    func Log(msg:string) -> string { return "[LOG] " + msg }
                    func Report() -> void { result <- "reported" }
                }
                class Animal3 {
                    public name:string <- ""
                    func init(n:string) -> void { this.name <- n }
                    func Speak() -> string { return this.name + " speaks" }
                }
                class Job with Timed {
                    public name:string <- ""
                    func init(n:string) -> void {
                        this.name <- n
                        this.Timed()
                    }
                }
                class Dog extends Animal3 with Loggable {
                    func init(n:string) -> void { super.init(n) }
                }
                interface IPrintable {
                    func print2() -> void
                }
                mixin Loggable2 {
                    func log2(message:string) -> void {
                        result1 <- "[LOG] " + message
                    }
                }
                result1 <- ""
                class Article implements IPrintable with Loggable2 {
                    public content:string <- ""
                    func init(c:string) -> void { this.content <- c }
                    func print2() -> void {
                        result2 <- "Printing: " + this.content
                    }
                }
                result2 <- ""
                mixin Persistence {
                    public recordId:int <- 0
                    func Save(id:int) -> string {
                        this.recordId <- id
                        return "saved:" + this.recordId.ToStr()
                    }
                }
                class DatabaseObject with Persistence {
                }
                class FileSystemObject with Persistence {
                }
                j <- Job("build")
                dg <- Dog("Rex")
                dg.Report()
                a <- Article("Hello World")
                a.log2("Article created")
                a.print2()
                db <- DatabaseObject()
                fs <- FileSystemObject()
                r1 <- db.Save(123)
                r2 <- fs.Save(456)
                PrintLine($"{j.name},{j.createdAt}|{dg.Log(dg.Speak())}|{result}")
                PrintLine($"{a.content}|{result1}|{result2}")
                PrintLine($"{r1},{r2},{db.recordId},{fs.recordId}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "build,stamped|[LOG] Rex speaks|reported\nHello World|[LOG] Article created|Printing: Hello World\nsaved:123,saved:456,123,456\n")
        },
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
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ClassContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ClassSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
