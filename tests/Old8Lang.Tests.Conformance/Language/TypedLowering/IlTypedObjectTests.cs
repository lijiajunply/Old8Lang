using Old8Lang.Compiler.Roslyn;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Conformance.Language.TypedLowering;

/// <summary>IL 强类型对象：字段原生存储、方法分派、构造与动态边界，特化开关两侧结果必须相同。</summary>
[Trait("Category", "Conformance")]
public class IlTypedObjectTests
{
    private static readonly (string Name, string Source, string Expected)[] Cases =
    [
        ("字段读写与方法", """
            class Counter {
                public value:int <- 0
                public func add(delta:int):int {
                    this.value <- this.value + delta
                    return this.value
                }
            }
            func run(n:int):int {
                c:Counter <- Counter()
                i:int <- 0
                while i < n {
                    c.add(1)
                    i <- i + 1
                }
                return c.value
            }
            PrintLine(run(10))
            """, "10"),
        ("虚分派与 super", """
            class Shape { public func score(x:int):int { return x } }
            class Circle : Shape { public func score(x:int):int { return x + 1 } }
            class Large : Circle { public func score(x:int):int { return super.score(x) * 10 } }
            func call(s:Shape, x:int):int { return s.score(x) }
            PrintLine(call(Shape(), 1))
            PrintLine(call(Circle(), 1))
            PrintLine(call(Large(), 1))
            """, "1|2|20"),
        ("父类构造", """
            class Base {
                public a:int <- 0
                func init(x:int) { this.a <- x }
            }
            class Derived : Base {
                public b:int <- 0
                func init(x:int, y:int) {
                    super.init(x)
                    this.b <- y
                }
            }
            func f():int {
                d:Derived <- Derived(1, 2)
                return d.a + d.b
            }
            PrintLine(f())
            """, "3"),
        ("空接收者先求值实参再报错", """
            class Worker { public func run(a:int):int { return a } }
            func say():int {
                PrintLine("evaluated")
                return 1
            }
            func dyn():object { return "bad" }
            func g(w:Worker) {
                try { w.run(say()) } catch e { PrintLine(e.Message) }
                try { w.run(dyn()) } catch e { PrintLine(e.Message) }
            }
            g(null)
            g(Worker())
            """, "evaluated|无法调用 null 的方法 'run'|无法调用 null 的方法 'run'|evaluated|" +
                 "类型不匹配: 期望 int，但得到 string。参数 'a' 类型不匹配"),
        ("字段初值先于构造实参校验", """
            func log(s:string):int {
                PrintLine(s)
                return 1
            }
            func dyn():object { return "bad" }
            class Point {
                public a:int <- log("field")
                func init(x:int) { PrintLine("init") }
            }
            try { Point(dyn()) } catch e { PrintLine(e.Message) }
            Point(3)
            """, "field|类型不匹配: 期望 int，但得到 string。参数 'x' 类型不匹配|field|init"),
        ("子类重复声明同名字段", """
            class Base {
                public v:int <- 1
                public func get():int { return this.v }
            }
            class Derived : Base { public v:int <- 2 }
            func f(b:Base):int { return b.get() + b.v }
            PrintLine(f(Derived()))
            PrintLine(f(Base()))
            """, "4|2"),
        ("自引用与类返回值", """
            class Node {
                public v:int <- 0
                public next:Node <- null
                func init(v:int) { this.v <- v }
            }
            func build(n:int):Node {
                head:Node <- null
                i:int <- 0
                while i < n {
                    x:Node <- Node(i)
                    x.next <- head
                    head <- x
                    i <- i + 1
                }
                return head
            }
            func total(n:Node):int {
                s:int <- 0
                while n != null {
                    s <- s + n.v
                    n <- n.next
                }
                return s
            }
            PrintLine(total(build(5)))
            PrintLine(build(3).next.v)
            try { PrintLine(build(1).next.v) } catch e { PrintLine(e.Message) }
            """, "10|1|无法读取 null 的成员 'v'"),
        ("链式调用返回 this", """
            class Builder {
                public n:int <- 0
                public func inc():Builder {
                    this.n <- this.n + 1
                    return this
                }
            }
            func f():int {
                b:Builder <- Builder()
                return b.inc().inc().n
            }
            PrintLine(f())
            """, "2"),
        ("省略 this 的成员访问", """
            class Counter {
                public n:int <- 0
                public func inc() { n <- n + 1 }
                public func twice():int {
                    inc()
                    inc()
                    return n
                }
            }
            PrintLine(Counter().twice())
            """, "2"),
        ("属性访问器", """
            class Box {
                private _n:int <- 3
                public N:int { get { return this._n } set { this._n <- value } }
            }
            func f(b:Box):int {
                b.N <- 9
                return b.N
            }
            PrintLine(f(Box()))
            """, "9"),
        ("init 属性构造后只读", """
            class Box { public N:int { get; init; } }
            func f():int {
                b:Box <- Box() { N <- 4 }
                try { b.N <- 5 } catch e { PrintLine(TypeOf(e)) }
                return b.N
            }
            PrintLine(f())
            """, "InvalidOperationError|4"),
        ("运算符重载", """
            class Vec {
                public x:int <- 0
                func init(x:int) { this.x <- x }
                func _add(o:Vec):Vec { return Vec(this.x + o.x) }
                func _eq(o:Vec):bool { return this.x == o.x }
            }
            func f():int {
                a:Vec <- Vec(1)
                b:Vec <- Vec(2)
                c:Vec <- a + b
                return c.x
            }
            PrintLine(f())
            PrintLine(Vec(1) == Vec(1))
            """, "3|true"),
        ("覆盖方法返回 null 时整组降级", """
            class First {
                public func f(x:int):int {
                    if x > 0 { return null }
                    return 1
                }
            }
            class Second : First { public func f(x:int):int { return 5 } }
            func g(m:First):object { return m.f(1) }
            PrintLine(g(First()))
            PrintLine(g(Second()))
            """, "null|5"),
        ("覆盖版本报告自己的形参名", """
            class Shape { public func go(x:int):int { return x } }
            class Circle : Shape { public func go(y:int):int { return y } }
            func dyn():object { return "bad" }
            func f(s:Shape):int { return s.go(dyn()) }
            try { f(Circle()) } catch e { PrintLine(e.Message) }
            """, "类型不匹配: 期望 int，但得到 string。参数 'y' 类型不匹配"),
        ("double 字段保留 int 身份", """
            class Point { public x:double <- 1 }
            func f(p:Point):object {
                p.x <- 3
                return p.x / 2
            }
            PrintLine(f(Point()))
            """, "1"),
        ("枚举写入 int 字段报错且不改写字段", """
            enum Color { Red, Green }
            class Point {
                public x:int <- 7
                public y:int? <- null
                public func own(c:object):void { this.x <- c }
            }
            func f(p:Point):void { p.x <- Color.Green }
            func g(p:Point):void { p.y <- Color.Green }
            p <- Point()
            try { f(p) } catch e { PrintLine(e.Message) }
            try { g(p) } catch e { PrintLine(e.Message) }
            try { p.own(Color.Green) } catch e { PrintLine(e.Message) }
            PrintLine(p.x)
            """, "类型不匹配: 期望 int，但得到 Color。变量 'x' 赋值类型不匹配|" +
                 "类型不匹配: 期望 int?，但得到 Color。变量 'y' 赋值类型不匹配|" +
                 "类型不匹配: 期望 int，但得到 Color。变量 'x' 赋值类型不匹配|7"),
        ("枚举写入 int 变量不再崩溃", """
            enum Color { Red, Green }
            func f():int {
                x:int <- Color.Green
                return x
            }
            PrintLine(f())
            """, "1"),
        ("null 接收者的 ToStr", """
            class Point { public func ToStr():string { return "me" } }
            func f(p:Point):string { return p.ToStr() }
            PrintLine(f(null))
            PrintLine(f(Point()))
            """, "null|me"),
        ("模式绑定写入既有类变量", """
            class Point { public x:int <- 7 }
            func f(o:object):int {
                p:Point <- Point()
                if o is q:Point { p <- q }
                return p.x
            }
            PrintLine(f(Point()))
            """, "7")
    ];

    public static TheoryData<string, bool> CaseNames()
    {
        var data = new TheoryData<string, bool>();
        foreach (var (name, _, _) in Cases)
        foreach (var typed in (bool[])[true, false])
            data.Add(name, typed);
        return data;
    }

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void 对象语义与动态形态一致(string name, bool typedLowering)
    {
        var (_, source, expected) = Cases.Single(candidate => candidate.Name == name);

        var output = TypedLoweringDifferential.WithTypedLowering(typedLowering,
            () => MigratedConformanceBridge.Il(source));

        Assert.Equal(expected, Lines(output));
    }

    /// <summary>D1：反射、字典转换等动态写入原生字段时报类型错误，且字段保持原值。</summary>
    [Fact]
    public void 动态写入原生字段会校验类型()
    {
        const string source = """
            class Point {
                public x:int <- 0
                public s:string <- "a"
            }
            func put(o:object, v) { o.x <- v }
            p <- Point()
            put(p, 4)
            try { put(p, "s") } catch e { PrintLine(TypeOf(e)) }
            try { put(p, null) } catch e { PrintLine(TypeOf(e)) }
            PrintLine(p.x)
            good <- {"x": 5, "s": "q"} as Point
            PrintLine(good.x)
            try { bad <- {"x": "bad"} as Point } catch e { PrintLine(TypeOf(e)) }
            """;
        TypedLoweringDifferential.SuppressForCurrentCase.Value = true;

        Assert.Equal("TypeError|TypeError|4|5|TypeError", Lines(MigratedConformanceBridge.Il(source)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void 其他模块的同名类实例仍可传入(bool typedLowering)
    {
        var directory = Directory.CreateTempSubdirectory("o8-typed-");
        try
        {
            File.WriteAllText(Path.Combine(directory.FullName, "shapes.old8"), """
                class Box { public v:int <- 5 }
                func make():object { return Box() }
                """);
            const string main = """
                import "./shapes.old8" as shapes
                class Box { public v:int <- 1 }
                func take(b:Box):int { return b.v }
                PrintLine(take(shapes.make()))
                PrintLine(take(Box()))
                """;

            var output = TypedLoweringDifferential.WithTypedLowering(typedLowering, () =>
                MigratedConformanceBridge.Il(main, Path.Combine(directory.FullName, "main.old8"), directory.FullName));

            Assert.Equal("5|1", Lines(output));
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void 已知类型的成员访问不经过动态桥接()
    {
        const string source = """
            class Point {
                public x:int <- 0
                func init(px:int) { this.x <- px }
                public func twice():int { return this.x * 2 }
            }
            func run(n:int):int {
                p:Point <- Point(n)
                p.x <- p.x + 1
                return p.twice()
            }
            """;
        var interpreter = new LangInterpreter();

        var generated = RoslynIlCompiler.GenerateSource(interpreter.Build(source, "shape.old8"), "shape.old8");

        Assert.Contains("internal int __f_x;", generated);
        Assert.Contains("__cls_Point? __l_", generated);
        Assert.DoesNotContain("IlBuiltInBridge.InvokeInstance(", generated);
        Assert.DoesNotContain("IlBuiltInBridge.GetMember(", generated);
        Assert.DoesNotContain("PropertyInitGuard", generated);
    }

    private static string Lines(string output) =>
        output.ReplaceLineEndings("\n").TrimEnd('\n').Replace('\n', '|');
}
