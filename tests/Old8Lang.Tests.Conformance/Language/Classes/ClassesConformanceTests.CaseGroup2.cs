using Old8Lang.Tests.Conformance.Infrastructure;

namespace Old8Lang.Tests.Conformance.Language.Classes;

/// <summary>
/// 类、继承、接口、mixin、泛型类、运算符重载与枚举语法族（SYN-OOP-001..007）公共行为契约。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public partial class ClassesConformanceTests
{

    private static ConformanceCase[] CaseGroup2() =>
    [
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
            CommonExpectation = ModeExpectation.Success(stdout: "default,override,uses\n")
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
            CommonExpectation = ModeExpectation.Success(stdout: "base+child,u\n")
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
            CommonExpectation = ModeExpectation.Success(stdout: "1,s,2\n")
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
    ];
}
