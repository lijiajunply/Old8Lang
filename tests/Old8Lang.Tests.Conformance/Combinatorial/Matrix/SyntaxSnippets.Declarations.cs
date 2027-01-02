namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

internal static partial class SyntaxSnippets
{
    private static SyntaxSnippet[] Declarations =>
    [
        new("SYN-FN-001", """
            func add(a:int, b:int <- 2) {
                return a + b
            }
            func total(params rest:array<int>) {
                return rest.Count()
            }
            """, """
            PrintLine(add(1))
            PrintLine(add(b: 5, a: 1))
            a <- 1
            b <- 5
            PrintLine(add(a:, b:))
            PrintLine(total(7, 8))
            """, """
            3
            6
            6
            2
            """),

        new("SYN-FN-002", "", """
            twice <- (n:int) -> n * 2
            block <- (n:int) -> { return n + 1 }
            PrintLine(twice(4))
            PrintLine(block(4))
            """, """
            8
            5
            """),

        new("SYN-FN-003", "", """
            total <- 0
            bump <- () -> { total <- total + 1 }
            bump()
            bump()
            PrintLine(total)
            """, "2"),

        new("SYN-FN-004", """
            func plusOne(f) {
                return (x) -> f(x) + 1
            }
            @plusOne
            func three(x:int):int { return x }
            """, "PrintLine(three(2))", "3"),

        new("SYN-FN-005", "func same<T>(x:T):T { return x }", """
            PrintLine(same<int>(3))
            PrintLine(same("s"))
            """, """
            3
            s
            """),

        new("SYN-FN-006", """
            extension int {
                func Doubled():int { return this * 2 }
            }
            """, "PrintLine(4.Doubled())", "8"),

        new("SYN-FN-007", """
            func half(x:int):int
                requires { x >= 0 }
                ensures { result <= x }
            {
                return x / 2
            }
            """, "PrintLine(half(8))", "4"),

        new("SYN-FN-008", """
            class Cell<T <- string> {
                public value:T
            }
            """, """
            cell <- Cell()
            cell.value <- "d"
            PrintLine(cell.value)
            """, "d"),

        new("SYN-FN-009", """
            func call(f:(int) -> int, x:int):int { return f(x) }
            func inc(x:int):int { return x + 1 }
            """, "PrintLine(call(inc, 1))", "2"),

        new("SYN-FN-010", """
            class Tally {
                private n:int <- 0
                public func add(x:int):int
                    ensures { result == old(this.n) + x }
                {
                    this.n <- this.n + x
                    return this.n
                }
            }
            """, """
            tally <- Tally()
            tally.add(1)
            PrintLine(tally.add(2))
            """, "3"),

        new("SYN-OOP-001", """
            class Dog {
                public name:string <- "d"
                static count:int <- 3
                func init(name) { this.name <- name }
                func hi() { return this.name + "!" }
            }
            """, """
            PrintLine(Dog("rex").hi())
            PrintLine(Dog.count)
            """, """
            rex!
            3
            """),

        new("SYN-OOP-002", """
            class Animal {
                func say() { return "a" }
            }
            class Cat : Animal {
                func say() { return super.say() + "c" }
            }
            """, "PrintLine(Cat().say())", "ac"),

        new("SYN-OOP-003", """
            interface Shape {
                func area():int
            }
            class Unit : Shape {
                func area():int { return 1 }
            }
            """, """
            unit <- Unit()
            PrintLine(unit.area())
            PrintLine(unit is Shape)
            """, """
            1
            true
            """),

        new("SYN-OOP-004", """
            mixin Loud {
                func shout() { return "LOUD" }
            }
            class Horn : Loud { }
            """, "PrintLine(Horn().shout())", "LOUD"),

        new("SYN-OOP-005", """
            class Box<T> {
                v:T
                func init(v:T) { this.v <- v }
            }
            """, "PrintLine(Box<int>(3).v)", "3"),

        new("SYN-OOP-006", """
            class Vec {
                x <- 0
                func init(x) { this.x <- x }
                func _add(o) { return Vec(this.x + o.x) }
            }
            """, "PrintLine((Vec(1) + Vec(2)).x)", "3"),

        new("SYN-OOP-007", "enum Color { Red, Green }", """
            c <- Color.Green
            PrintLine(c == Color.Green)
            """, "true"),

        new("SYN-OOP-008", """
            class Acc {
                public n:int { get; set; } <- 1
                public twice:int -> this.n * 2
            }
            """, """
            acc <- Acc()
            acc.n <- 4
            PrintLine(acc.twice)
            """, "8"),

        new("SYN-OOP-009", """
            class Conf {
                public host:string { get; set; } <- ""
            }
            """, """
            conf <- Conf() { host <- "h" }
            PrintLine(conf.host)
            """, "h"),

        new("SYN-OOP-010", "record Point(x:int, y:int) {}", """
            p1 <- Point(1, 2)
            p2 <- p1 with { y <- 5 }
            PrintLine(p2.x + p2.y)
            PrintLine(p1 == Point(1, 2))
            """, """
            6
            true
            """),

        new("SYN-OOP-011", """
            union State {
                Idle
                Busy(n:int)
            }
            """, """
            PrintLine(switch State.Busy(3) {
                case State.Idle -> 0
                case State.Busy(n) -> n
            })
            """, "3"),

        new("SYN-OOP-012", """
            class Meter {
                private n:int <- 0
                invariant { this.n >= 0 }
                public func add(x:int):int {
                    this.n <- this.n + x
                    return this.n
                }
            }
            """, "PrintLine(Meter().add(2))", "2"),

        new("SYN-OOP-013", """
            record Aged(age:int) {
                invariant { this.age >= 0 }
            }
            """, "PrintLine(Aged(3).age)", "3"),

        new("SYN-MOD-001", "import Math", "PrintLine(Math.Abs(-3))", "3"),

        new("SYN-MOD-002", """
            extern "C#:System" Math {
                func Pow(x:double, y:double):double
            }
            """, "PrintLine(Pow(2.0, 3.0))", "8"),

        new("SYN-MOD-003", "", "", "")
        {
            Scope = SnippetScope.Platform,
            ScopeReason = "原生库名随平台变化，行为由 SYN-MOD-003 的平台用例约束"
        },

        new("SYN-MOD-004", "", "", "")
        {
            Scope = SnippetScope.Platform,
            ScopeReason = "需要 Python 或 JavaScript 运行时，且 IL 明确拒绝"
        },

        new("SYN-MOD-005", "", """
            a:int? <- null
            b:int | string <- "s"
            c:list<int> <- {1}
            PrintLine(a)
            PrintLine(b)
            PrintLine(c)
            """, """
            null
            s
            [1]
            """),

        new("SYN-MOD-006", "", """
            PrintLine(("5" as int) + 1)
            """, "6"),

        new("SYN-MOD-007", "import TestDsl", """"
            piece <- dsl echo """
            body
            """
            PrintLine(TestDsl.PluginOf(piece))
            """", "test.echo"),

        new("SYN-MOD-008", "type UserId <- int", """
            uid:UserId <- 4
            PrintLine(uid)
            """, "4"),

        new("SYN-MOD-009", "distinct OrderId <- int", "PrintLine(OrderId(6).Value)", "6"),

        new("SYN-MOD-010", """
            type Mode <- "on" | "off"
            """, """
            mode:Mode <- "on"
            PrintLine(mode)
            """, "on"),

        new("SYN-MOD-012", "type Age <- int where 0 <= value <= 150", """
            age:Age <- 30
            PrintLine(age)
            """, "30"),

        new("SYN-FN-011", """
            func dist((x1, y1), (x2, y2)) {
                dx <- x1 - x2
                dy <- y1 - y2
                return dx * dx + dy * dy
            }
            func greet({name, age}) { return name + age.ToStr() }
            """, """
            PrintLine(dist((1, 2), (4, 6)))
            PrintLine(greet({"name": "A", "age": 3}))
            """, """
            25
            A3
            """),

        new("SYN-OOP-014", """
            class AsyncCalc {
                public async func add(x:int):int {
                    await Task.Delay(1)
                    return x + 1
                }
            }
            """, "PrintLine(await AsyncCalc().add(4))", "5")
        {
            RejectsDeferred = true,
            ScopeReason = "defer 块内不允许 await，语法规定在解析期报 SYNTAX_ERROR",
            ScopeAnchor = "Docs/MODE_SUPPORT.md#8-异步编程"
        },

        new("SYN-CTL-009", "", """
            const <- 2
            ro: const <- 1
            PrintLine(ro + const)
            """, "3"),

        new("SYN-MOD-013", "import Math\nimport Regex", """
            PrintLine(Math.PI == Math.GetPi())
            PrintLine(Regex.IsMatch("a1", "\\d+"))
            """, """
            true
            true
            """)
    ];
}
