using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Compiler;

/// <summary>跨模式与 IL 缺陷修复回归测试。</summary>
public class CrossModeDefectsRegressionTests
{
    private static void RunAllThreeModes(string code)
    {
        var interp = new LangInterpreter();
        interp.Build(code).Run(interp.Manager);

        var ilInterp = new LangInterpreter();
        Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)();

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        using var ms = new MemoryStream();
        using (var writer = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
            bytecode.WriteTo(writer);
        ms.Position = 0;
        using var reader = new BinaryReader(ms);
        var reloaded = BytecodeFile.ReadFrom(reader);
        new VM(reloaded).Execute();
    }

    [Fact]
    public void SteppedAndCharacterRanges_WorkAcrossModesAndBytecodeSerialization()
    {
        RunAllThreeModes("""
            values <- [1~10:2]
            Assert.Equal(5, values.Length)
            Assert.Equal(9, values[4])
            Assert.Equal(0, [5>~5:2].Length)
            Assert.Equal(2147483647, [2147483647~2147483647][0])
            Assert.Equal(2, [4>~<1].Length)

            first <- 'F'
            last <- 'A'
            chars <- [first>~last:2]
            Assert.Equal(2, chars.Length)
            Assert.Equal('D', chars[0])
            Assert.Equal('B', chars[1])
            """);
    }

    [Theory]
    [InlineData("[1~10:0]", "范围步长必须大于 0")]
    [InlineData("[1~10:-2]", "范围步长必须大于 0")]
    [InlineData("[1~10:1.5]", "范围步长必须是整数")]
    [InlineData("[1~'Z']", "范围端点必须同为整数或同为字符")]
    public void RangesRejectInvalidStepsAndMixedEndpoints(string expression, string message)
    {
        var code = $"values <- {expression}";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);
        Assert.Contains(message, Assert.ThrowsAny<Old8Exception>(() => ast.Run(interpreter.Manager)).Message);

        var ilInterpreter = new LangInterpreter();
        Assert.Contains(message, Assert.ThrowsAny<Old8Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter)()).Message);

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        Assert.Contains(message, Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode).Execute()).Message);
    }

    [Fact]
    public void SteppedRange_AwaitsStepInIlMode()
    {
        const string code = """
            async func getStep() -> int {
                await Task.Delay(1)
                return 2
            }

            async func checkRange() -> int {
                values <- [1~10:await getStep()]
                Assert.Equal(5, values.Length)
                return values[4]
            }

            result <- checkRange()
            result.Wait()
            Assert.Equal(9, result.Result)
            """;
        var interpreter = new LangInterpreter();

        Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "test", interpreter)();
    }

    [Fact]
    public void MatchTupleDestructuring_ThreeAndFourElements_WorksAcrossAllThreeModes()
    {
        const string code = @"
            r3 <- match (1, 2, 3) {
                case (x, y, z) -> x + y * 10 + z * 100
                case _ -> -1
            }
            Assert.Equal(321, r3)

            r4 <- match (10, 20, 30, 40) {
                case (10, a, _, b) -> a + b
                case _ -> -1
            }
            Assert.Equal(60, r4)
        ";
        RunAllThreeModes(code);
    }

    [Fact]
    public void GenericClass_CallableFunctionField_WorksAcrossAllThreeModes()
    {
        const string code = @"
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
            Assert.True(box.isValid())
            Assert.True(box.check(5))
            Assert.True(!box.check(-3))
            Assert.True(box.validator(42))
        ";
        RunAllThreeModes(code);
    }

    [Fact]
    public void PrivateStaticField_AccessibleInsideStaticMethod_WorksAcrossAllThreeModes()
    {
        const string code = @"
            class Counter {
                private static count <- 0

                public static func inc() -> int {
                    Counter.count <- Counter.count + 1
                    return Counter.count
                }
            }

            Assert.Equal(1, Counter.inc())
            Assert.Equal(2, Counter.inc())
        ";
        RunAllThreeModes(code);
    }

    [Fact]
    public void CollectionTypeAnnotation_InvalidElementsRejectedAcrossAllThreeModes()
    {
        var invalidSnippets = new[]
        {
            @"items: list<int> <- {1, ""hello""}",
            @"nested: list<list<int>> <- {{1, 2}, {3, ""bad""}}",
            @"mapping: dict<string, int> <- {""a"": 1, ""b"": ""bad""}"
        };

        foreach (var code in invalidSnippets)
        {
            // Interpreter rejects with TypeError
            var interp = new LangInterpreter();
            Assert.Throws<TypeError>(() => interp.Build(code).Run(interp.Manager));

            // IL rejects with CompilerException / TypeError
            var ilInterp = new LangInterpreter();
            Assert.ThrowsAny<Exception>(() =>
                Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp)());

            // VM rejects at runtime
            var vm = new VM(new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
            Assert.ThrowsAny<Exception>(() => vm.Execute());
        }
    }

    [Fact]
    public void GenericFunction_ImplicitTypeArguments_WorkAcrossAllThreeModes()
    {
        const string code = """
            func second<T>(a:T, b:T) -> T {
                return b
            }

            Assert.Equal(2.5, second(1, 2.5))
            Assert.Equal(2, second(1, 2))
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void GenericClass_ImplicitTypeArgumentsFromConstructor_WorkAcrossAllThreeModes()
    {
        const string code = """
            class Pair<T> {
                first:T
                second:T

                func init(first:T, second:T) {
                    this.first <- first
                    this.second <- second
                }
            }

            p <- Pair(1, 2.5)
            Assert.Equal(1.0, p.first)
            Assert.Equal(2.5, p.second)
            """;

        RunAllThreeModes(code);
    }

    [Fact]
    public void UndeclaredFieldAssignment_ReportsFieldNotDeclaredError()
    {
        const string code = """
            class C {
                func init() {
                    this.x <- 1
                }
            }

            c <- C()
            """;

        // 解释模式：实例化时明确报「字段未声明」，而不是泛化的 ATTRIBUTE_ERROR
        var interpreter = new LangInterpreter();
        var interpError = Assert.Throws<FieldNotDeclaredError>(() =>
            interpreter.Build(code).Run(interpreter.Manager));
        Assert.Equal(FieldNotDeclaredError.ErrorCode, ((Old8Lang.Error.Old8Exception)interpError).ErrorCode);
        Assert.Contains("字段 'x' 未声明", interpError.Message);

        // IL 模式：编译期就报同样的错误，而不是运行期 invalid program
        var ilInterpreter = new LangInterpreter();
        var ilError = Assert.Throws<FieldNotDeclaredError>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(code), "test", ilInterpreter));
        Assert.Equal(FieldNotDeclaredError.ErrorCode, ((Old8Lang.Error.Old8Exception)ilError).ErrorCode);
        Assert.Contains("字段 'x' 未声明", ilError.Message);
    }

    [Fact]
    public void GenericFunction_RecursiveAndNestedImplicitCalls_WorkAcrossAllThreeModes()
    {
        RunAllThreeModes("""
            func countDown<T>(a:T, b:T) -> T {
                if a <= 0 {
                    return b
                }
                return countDown(a - 1, b)
            }

            func identity<T>(value:T) -> T {
                return value
            }

            func wrap<T>(value:T) -> T {
                return value
            }

            Assert.Equal(7, countDown(3, 7))
            Assert.Equal(42, wrap(identity(42)))
            Assert.Equal("hi", wrap(identity("hi")))
            """);
    }

    [Fact]
    public void ToObj_DeserializesJsonAndSupportsDynamicPropertyAccessAcrossModes()
    {
        RunAllThreeModes("""
            a <- ToObj("{\"a\" : 1,\"b\" : {\"c\" : 3}}")
            Assert.Equal(1, a.a)
            Assert.Equal(3, a.b.c)
            q <- $"hello {a.a}"
            Assert.Equal("hello 1", q)
            """);
    }

    [Fact]
    public void DictionaryAsCustomClass_WorksAcrossModes()
    {
        RunAllThreeModes("""
            class Test {
                a <- 1
                b <- 2
                func init(c, d) {
                    this.a <- c
                    this.b <- d
                }
                func Add() {
                    return this.a + this.b
                }
            }

            x <- ToObj("{\"a\":1}")
            x <- {"a": 1, "b": 3}
            x <- x as Test
            Assert.Equal(4, x.Add())

            y <- {"a": 10, "b": 20} as Test
            Assert.Equal(30, y.Add())
            """);
    }

    [Fact]
    public void LambdaParameterShadowingOuterVariable_WorksAcrossModes()
    {
        RunAllThreeModes("""
            b <- {12, 123, 1231}
            b.Add(2)
            func getLen() -> int {
                return b.Count()
            }
            func apply(f:function, x:int, y:int) -> int {
                return f(x, y)
            }
            Assert.Equal(4, getLen())
            Assert.Equal(7, apply((c, b) -> c + b, 5, 2))

            fn <- (c:int, b:int) -> c + b
            Assert.Equal(9, fn(4, 5))
            """);
    }

    [Fact]
    public void ClassMethodArguments_PositionalTypedDefaultDiscardNamed_WorkAcrossAllThreeModes()
    {
        // T06：位置/命名/默认/弃元参数，静态与实例方法一致
        RunAllThreeModes("""
            class C {
                static func add(a, b) {
                    return b + 1
                }

                static func typed(a:int, b:int) -> int {
                    return a * 10 + b
                }

                static func withDefault(a:int, b: 7) -> int {
                    return a * 10 + b
                }

                static func discard(a:int, _:int, c:int) -> int {
                    return a + c
                }

                static func refParam(s:string) -> string {
                    return s + "!"
                }

                func scaled(a:int, b: 3) -> int {
                    return a * b
                }
            }

            Assert.Equal(3, C.add(1, 2))
            Assert.Equal(12, C.typed(1, 2))
            Assert.Equal(12, C.typed(b: 2, a: 1))
            Assert.Equal(17, C.withDefault(1))
            Assert.Equal(13, C.withDefault(1, 3))
            Assert.Equal(13, C.withDefault(b: 3, a: 1))
            Assert.Equal(9, C.discard(4, 99, 5))
            Assert.Equal("hi!", C.refParam("hi"))

            c <- C()
            Assert.Equal(3, c.scaled(1))
            Assert.Equal(12, c.scaled(4))
            Assert.Equal(21, c.scaled(b: 7, a: 3))
            """);
    }

    [Fact]
    public void ClassMethodParameterName_MatchingTopLevelVariable_KeepsGlobalTypeAcrossAllThreeModes()
    {
        // T01：类方法形参与顶层变量同名时，顶层变量不应被提升为 object 槽位
        RunAllThreeModes("""
            class C {
                static func discard(a:int, b:int, c:int) -> int {
                    return a + c
                }

                func scaled(a:int, b: 3) -> int {
                    return a * b
                }
            }

            c <- C()
            Assert.Equal(3, c.scaled(1))
            Assert.Equal(12, c.scaled(4))
            Assert.Equal(9, C.discard(4, 0, 5))
            """);
    }

    [Fact]
    public void AsyncParameters_StayIsolatedAndInterleavedCallsKeepTheirOwnValues_AcrossAllThreeModes()
    {
        // T07：形参不得污染外层同名变量；并发/交错调用的形参互不串值
        RunAllThreeModes("""
            import Time

            class User {
                name <- ""
                func init(n) {
                    this.name <- n
                }
                func greet(s) {
                    return this.name + s
                }
            }

            async func plainDot(u) {
                Sleep(1)
                return u.greet("hi ")
            }

            u <- User("outer")
            try {
                await plainDot(null)
            } catch (e) {
            }

            Assert.Equal("outer", u.name)
            Assert.Equal("outerhi ", await plainDot(u))
            Assert.Equal("outer", u.name)

            async func echo(value) {
                Sleep(2)
                kept <- value
                Sleep(2)
                return kept
            }

            outer <- "keep"
            first <- echo("one")
            second <- echo("two")
            Assert.Equal("one", await first)
            Assert.Equal("two", await second)
            Assert.Equal("keep", outer)
            """);
    }

    [Fact]
    public void ConstDeclaration_ReadsNormally_AndReassignmentRejectedAcrossAllThreeModes()
    {
        // T12：const 声明可读，重新赋值在三种模式都必须报错
        RunAllThreeModes("""
            x : const <- 1
            y <- x + 1
            Assert.Equal(1, x)
            Assert.Equal(2, y)
            """);

        const string invalid = """
            x : const <- 1
            x <- 2
            """;

        var interpreter = new LangInterpreter();
        Assert.Contains("不能修改 const 变量 'x'", Assert.ThrowsAny<Exception>(() =>
            interpreter.Build(invalid).Run(interpreter.Manager)).Message);

        var ilInterpreter = new LangInterpreter();
        Assert.Contains("不能修改 const 变量 'x'", Assert.ThrowsAny<Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(ilInterpreter.Build(invalid), "test", ilInterpreter)()).Message);

        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(invalid));
        Assert.Contains("不能修改 const 变量 'x'", Assert.ThrowsAny<Exception>(() => new VM(bytecode).Execute()).Message);
    }
}
