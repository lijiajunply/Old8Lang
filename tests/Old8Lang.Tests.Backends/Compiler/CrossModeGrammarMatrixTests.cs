using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Compiler;

/// <summary>
/// 语法全量跨模式一致性矩阵回归测试（对照 Docs/Old8Lang_Grammar.md 与 Docs/MODE_SUPPORT.md）。
/// 同一份 Old8Lang 源码在解释器 (-f)、IL 编译 (-il) 与虚拟机 + 字节码序列化往返 (-vm) 下执行，确保行为完全一致。
/// </summary>
[Collection("Sequential")]
public class CrossModeGrammarMatrixTests
{
    private static void RunAllThreeModes(string code, bool roundTripBytecode = true)
    {
        // 1. 解释器模式 (-f)
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        // 2. IL 编译模式 (-il)
        var ilInterp = new LangInterpreter();
        var ilAction = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "cross_mode_grammar", ilInterp);
        ilAction();

        // 3. 虚拟机模式 (-vm)（含字节码二进制往返序列化校验）
        var vmInterp = new LangInterpreter();
        var bytecode = new BytecodeCompiler().Compile(vmInterp.Build(code));
        if (roundTripBytecode)
        {
            using var ms = new MemoryStream();
            using (var writer = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
                bytecode.WriteTo(writer);
            ms.Position = 0;
            using var reader = new BinaryReader(ms);
            bytecode = BytecodeFile.ReadFrom(reader);
        }
        new VM(bytecode).Execute();
    }

    [Fact]
    public void Matrix01_LiteralsAndCollections_ConsistentAcrossAllModes()
    {
        const string code = """
            i:int <- 42
            d:double <- 3.5
            b:bool <- true
            c:char <- 'Z'
            s:string <- "hello\nworld"
            tpl:string <- $"i={i}, d={d}"
            n <- null

            Assert.Equal(42, i)
            Assert.Equal(3.5, d)
            Assert.True(b)
            Assert.Equal('Z', c)
            Assert.Contains(s, "world")
            Assert.Equal("i=42, d=3.5", tpl)
            Assert.Null(n)

            arr <- [10, 20, 30]
            lst <- {1, 2, 3}
            dict <- {"a": 1, "b": 2}
            tup <- (7, "ok", true)
            rng <- [1~5]
            stepRng <- [1~9:2]
            charRng <- ['a'~'e':2]

            Assert.Equal(3, arr.Length)
            Assert.Equal(30, arr[-1])
            Assert.Equal(3, lst.Count())
            Assert.Equal(2, dict["b"])
            Assert.Equal(7, tup[0])
            Assert.Equal("ok", tup[1])
            Assert.Equal(5, rng.Length)
            Assert.Equal(5, stepRng.Length)
            Assert.Equal(9, stepRng[4])
            Assert.Equal(3, charRng.Length)
            Assert.Equal('c', charRng[1])
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Matrix02_OperatorsAndPrecedence_ConsistentAcrossAllModes()
    {
        const string code = """
            Assert.Equal(14, 2 + 3 * 4)
            Assert.Equal(20, (2 + 3) * 4)
            Assert.Equal(2, 7 / 3)
            Assert.Equal(1, 7 % 3)
            Assert.Equal(8.0, 2 ^ 3)
            Assert.Equal(-5, -5)

            // 比较与逻辑运算（含短路求值验证）
            Assert.True(3 < 5 && 5 > 2)
            Assert.False(3 > 5 && 5 > 2)
            Assert.True(3 > 5 || 5 > 2)
            Assert.True(!false)

            sideEffectCount <- 0
            func bumpAndTrue() -> bool {
                sideEffectCount <- sideEffectCount + 1
                return true
            }
            Assert.False(false && bumpAndTrue())
            Assert.Equal(0, sideEffectCount)
            Assert.True(true || bumpAndTrue())
            Assert.Equal(0, sideEffectCount)
            Assert.True(true && bumpAndTrue())
            Assert.Equal(1, sideEffectCount)
            Assert.True(false || bumpAndTrue())
            Assert.Equal(2, sideEffectCount)

            // 三元与空合并
            x <- 10 > 5 ? "big" : "small"
            Assert.Equal("big", x)
            maybe <- null
            fallback <- maybe ?? "default"
            Assert.Equal("default", fallback)

            // in 运算符与复合赋值
            Assert.True(2 in {1, 2, 3})
            Assert.False(9 in {1, 2, 3})
            Assert.True("a" in {"a": 1})
            Assert.True("ell" in "hello")

            acc <- 10
            acc <- acc + 5
            acc++
            acc--
            Assert.Equal(15, acc)

            // as 类型转换
            Assert.Equal(123, "123" as int)
            Assert.Equal("45", 45 as string)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Matrix03_ControlFlowAndMatchAndDefer_ConsistentAcrossAllModes()
    {
        const string code = """
            // if / elif / else
            func classify(n:int) -> string {
                if n < 0 {
                    return "neg"
                } elif n == 0 {
                    return "zero"
                } else {
                    return "pos"
                }
            }
            Assert.Equal("neg", classify(-1))
            Assert.Equal("zero", classify(0))
            Assert.Equal("pos", classify(5))

            // while + break + continue
            sum <- 0
            i <- 0
            while i < 10 {
                i <- i + 1
                if i % 2 == 0 {
                    continue
                }
                if i > 7 {
                    break
                }
                sum <- sum + i
            }
            Assert.Equal(16, sum)

            // C-style for & for-in
            total <- 0
            for j <- 1, j <= 5, j++ {
                total <- total + j
            }
            Assert.Equal(15, total)

            prod <- 1
            for item in {2, 3, 4} {
                prod <- prod * item
            }
            Assert.Equal(24, prod)

            // switch
            sw <- ""
            switch 2 {
                case 1 { sw <- "one" }
                case 2 { sw <- "two" }
                default { sw <- "other" }
            }
            Assert.Equal("two", sw)

            // match（字面量、范围、通配符、元组解构）
            func matchScore(s:int) -> string {
                return match s {
                    case 100 -> "perfect"
                    case [90~99] -> "A"
                    case [60~89] -> "pass"
                    case _ -> "fail"
                }
            }
            Assert.Equal("perfect", matchScore(100))
            Assert.Equal("A", matchScore(95))
            Assert.Equal("pass", matchScore(70))
            Assert.Equal("fail", matchScore(40))

            pairVal <- match (3, 4) {
                case (a, b) -> a * a + b * b
                case _ -> 0
            }
            Assert.Equal(25, pairVal)

            // defer LIFO 顺序
            log <- {}
            func runDefer() -> void {
                defer { log.Add("first") }
                defer { log.Add("second") }
                log.Add("body")
            }
            runDefer()
            Assert.Equal(3, log.Count())
            Assert.Equal("body", log[0])
            Assert.Equal("second", log[1])
            Assert.Equal("first", log[2])
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Matrix04_FunctionsClosuresDecorators_ConsistentAcrossAllModes()
    {
        const string code = """
            // 默认参数与命名参数
            func greet(name:string, prefix: "Hi") -> string {
                return prefix + ", " + name
            }
            Assert.Equal("Hi, Alice", greet("Alice"))
            Assert.Equal("Hello, Bob", greet(prefix: "Hello", name: "Bob"))

            // 递归
            func fact(n:int) -> int {
                if n <= 1 { return 1 }
                return n * fact(n - 1)
            }
            Assert.Equal(120, fact(5))

            // 闭包捕获与写回外层局部变量
            func makeCounter(start:int) -> object {
                count <- start
                return () -> {
                    count <- count + 1
                    return count
                }
            }
            counter <- makeCounter(10)
            Assert.Equal(11, counter())
            Assert.Equal(12, counter())

            // Lambda 与高阶函数
            func applyTwice(f:object, x:int) -> int {
                return f(f(x))
            }
            Assert.Equal(16, applyTwice((n:int) -> n * 2, 4))

            // 装饰器
            func doubleResult(fn:object) -> object {
                return (x:int) -> fn(x) * 2
            }

            @doubleResult
            func inc(x:int) -> int {
                return x + 1
            }
            Assert.Equal(12, inc(5))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void Matrix05_ClassesInheritanceInterfacesMixinGenericsEnum_ConsistentAcrossAllModes()
    {
        const string code = """
            enum Color {
                Red <- 1,
                Green <- 2,
                Blue <- 3
            }
            Assert.Equal(2, Color.Green)

            interface IDescribable {
                func describe() -> string
            }

            mixin Named {
                public tag:string <- "base"
                public func getTag() -> string {
                    return this.tag
                }
            }

            class Animal implements IDescribable with Named {
                public name:string
                public static count:int <- 0

                func init(n:string) -> void {
                    this.name <- n
                    Animal.count <- Animal.count + 1
                }

                public func describe() -> string {
                    return "Animal:" + this.name
                }
            }

            class Dog extends Animal {
                func init(n:string) -> void {
                    super.init(n)
                }

                public func describe() -> string {
                    return "Dog:" + this.name
                }
            }

            d <- Dog("Rex")
            Assert.Equal("Dog:Rex", d.describe())
            Assert.Equal("base", d.getTag())
            Assert.Equal(1, Animal.count)

            // 运算符重载（二元 + 一元）
            class Vec2 {
                public x:int
                public y:int

                func init(x:int, y:int) {
                    this.x <- x
                    this.y <- y
                }

                func _add(other:Vec2) -> Vec2 {
                    return Vec2(this.x + other.x, this.y + other.y)
                }

                func _neg() -> Vec2 {
                    return Vec2(-this.x, -this.y)
                }

                func _getitem(idx:int) -> int {
                    if idx == 0 { return this.x }
                    return this.y
                }

                func _setitem(idx:int, val:int) -> void {
                    if idx == 0 {
                        this.x <- val
                    } else {
                        this.y <- val
                    }
                }
            }

            v1 <- Vec2(1, 2)
            v2 <- Vec2(3, 4)
            v3 <- v1 + v2
            vNeg <- -v3
            Assert.Equal(4, v3.x)
            Assert.Equal(6, v3.y)
            Assert.Equal(4, v3[0])
            Assert.Equal(6, v3[1])
            Assert.Equal(-4, vNeg.x)
            Assert.Equal(-6, vNeg.y)
            Assert.Equal(-4, vNeg[0])
            v3[0] <- 40
            Assert.Equal(40, v3[0])

            // 泛型类与泛型函数
            class Box<T> {
                public value:T
                func init(v:T) -> void {
                    this.value <- v
                }
                public func get() -> T {
                    return this.value
                }
            }

            bInt <- Box<int>(99)
            bStr <- Box<string>("ok")
            Assert.Equal(99, bInt.get())
            Assert.Equal("ok", bStr.get())
            """;

        RunAllThreeModes(code, roundTripBytecode: true);
    }

    [Fact]
    public void Matrix06_AsyncAndGenerators_ConsistentAcrossAllModes()
    {
        const string code = """
            // async / await
            async func addAsync(a:int, b:int) -> int {
                await Task.Delay(1)
                return a + b
            }

            async func compute() -> int {
                r1 <- await addAsync(10, 20)
                r2 <- await addAsync(r1, 12)
                return r2
            }

            t <- compute()
            Assert.Equal(42, await t)

            // Task.Await() 实例方法三端一致
            t2 <- compute()
            Assert.Equal(42, t2.Await())

            // 同步生成器（while + C 风格 for + 多 yield + 提前 break）
            func genNumbers(n:int) {
                i <- 1
                while i <= n {
                    yield i * 10
                    i <- i + 1
                }
            }

            func genForNumbers(n:int) {
                for i <- 1, i <= n, i++ {
                    yield i * 10
                }
            }

            collected <- {}
            for v in genNumbers(5) {
                collected.Add(v)
                if v == 30 {
                    break
                }
            }
            Assert.Equal(3, collected.Count())
            Assert.Equal(10, collected[0])
            Assert.Equal(30, collected[2])

            forCollected <- {}
            for v in genForNumbers(5) {
                forCollected.Add(v)
                if v == 30 {
                    break
                }
            }
            Assert.Equal(3, forCollected.Count())
            Assert.Equal(10, forCollected[0])
            Assert.Equal(20, forCollected[1])
            Assert.Equal(30, forCollected[2])

            allFor <- {}
            for v in genForNumbers(4) {
                allFor.Add(v)
            }
            Assert.Equal(4, allFor.Count())
            Assert.Equal(40, allFor[3])

            // 嵌套 C 风格 for + 单轮多次 yield
            func genNestedFor() {
                for i <- 1, i <= 2, i++ {
                    for j <- 1, j <= 2, j++ {
                        yield i * 10 + j
                    }
                }
            }
            nestedRes <- {}
            for v in genNestedFor() {
                nestedRes.Add(v)
            }
            Assert.Equal(4, nestedRes.Count())
            Assert.Equal(11, nestedRes[0])
            Assert.Equal(12, nestedRes[1])
            Assert.Equal(21, nestedRes[2])
            Assert.Equal(22, nestedRes[3])

            // 异步生成器 + async for-in
            async func asyncGen() {
                await Task.Delay(1)
                yield 1
                await Task.Delay(1)
                yield 2
                yield 3
            }

            async func consumeAsyncGen() -> int {
                total <- 0
                async for item in asyncGen() {
                    total <- total + item
                }
                return total
            }

            tGen <- consumeAsyncGen()
            Assert.Equal(6, await tGen)
            """;

        RunAllThreeModes(code, roundTripBytecode: true);
    }

    [Fact]
    public void Matrix07_LinqAndExceptions_ConsistentAcrossAllModes()
    {
        const string code = """
            // LINQ: from / where / orderby / select / let
            nums <- {5, 1, 4, 2, 3}
            res <- from x in nums
                   let sq <- x * x
                   where x > 2
                   orderby x ascending
                   select sq
            Assert.Equal(3, res.Count())
            Assert.Equal(9, res[0])
            Assert.Equal(16, res[1])
            Assert.Equal(25, res[2])

            // try / catch / finally
            trace <- {}
            try {
                trace.Add("try")
                throw "boom"
            } catch (e) {
                trace.Add("catch")
            } finally {
                trace.Add("finally")
            }
            Assert.Equal(3, trace.Count())
            Assert.Equal("try", trace[0])
            Assert.Equal("catch", trace[1])
            Assert.Equal("finally", trace[2])
            """;

        RunAllThreeModes(code);
    }
}
