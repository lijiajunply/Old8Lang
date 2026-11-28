using Old8Lang.Bytecode;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Classes;

/// <summary>
/// 用户自定义运算符重载三端（解释器 / IL / VM）一致性回归测试。
/// 覆盖二元算术、比较、自动 !=、null 比较、链式调用、动态 object、继承多态、泛型类、
/// 一元运算符（_neg / _not）、索引运算符（_getitem / _setitem）与错误路径。
/// </summary>
[Collection("Sequential")]
public class OperatorOverloadTests
{
    private static void RunAllThreeModes(string code, string testName)
    {
        // 1. 解释器模式 (-f)
        {
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);
            ast.Run(interpreter.Manager);
        }

        // 2. IL 编译模式 (-il)
        {
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);
            var compiled = Old8Lang.Compiler.Compiler.Compile(ast, testName, interpreter);
            compiled();
        }

        // 3. 虚拟机模式 (-vm)
        {
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);
            var compiler = new BytecodeCompiler();
            var bytecode = compiler.Compile(ast);
            var vm = new Old8Lang.Bytecode.VM.VirtualMachine(bytecode);
            vm.Execute();
        }
    }

    [Fact]
    public void BinaryArithmeticAndChaining_AllThreeModes()
    {
        const string code = @"
            class Vec {
                public x:int
                public y:int

                func init(x:int, y:int) {
                    this.x <- x
                    this.y <- y
                }

                func _add(other:Vec) -> Vec {
                    return Vec(this.x + other.x, this.y + other.y)
                }

                func _sub(other:Vec) -> Vec {
                    return Vec(this.x - other.x, this.y - other.y)
                }

                func _mul(scalar:int) -> Vec {
                    return Vec(this.x * scalar, this.y * scalar)
                }

                func _div(scalar:int) -> Vec {
                    return Vec(this.x / scalar, this.y / scalar)
                }

                func _mod(other:Vec) -> int {
                    return this.x % other.x + this.y % other.y
                }

                func _pow(exp:int) -> Vec {
                    return Vec((this.x ^ exp) as int, (this.y ^ exp) as int)
                }

                func sum() -> int {
                    return this.x + this.y
                }
            }

            v1 <- Vec(1, 2)
            v2 <- Vec(3, 4)
            v3 <- Vec(5, 6)

            // 链式加法与立即成员调用
            vSum <- v1 + v2 + v3
            Assert.Equal(9, vSum.x)
            Assert.Equal(12, vSum.y)
            Assert.Equal(21, (v1 + v2 + v3).sum())

            // 混合运算与括号优先级
            vMix <- (v1 + v2) * 3 - v3
            Assert.Equal(7, vMix.x)
            Assert.Equal(12, vMix.y)

            // 除法、取模、幂运算
            vDiv <- Vec(10, 20) / 2
            Assert.Equal(5, vDiv.x)
            Assert.Equal(10, vDiv.y)

            modRes <- Vec(10, 15) % Vec(3, 4)
            Assert.Equal(4, modRes)

            vPow <- Vec(2, 3) ^ 2
            Assert.Equal(4, vPow.x)
            Assert.Equal(9, vPow.y)
        ";

        RunAllThreeModes(code, nameof(BinaryArithmeticAndChaining_AllThreeModes));
    }

    [Fact]
    public void BinaryAddWithStringRightOperand_PrefersOverload_AllThreeModes()
    {
        const string code = @"
            class Tag {
                public name:string

                func init(name:string) {
                    this.name <- name
                }

                func _add(suffix:string) -> string {
                    return this.name + "":"" + suffix
                }
            }

            t <- Tag(""v1"")
            Assert.Equal(""v1:beta"", t + ""beta"")
        ";

        RunAllThreeModes(code, nameof(BinaryAddWithStringRightOperand_PrefersOverload_AllThreeModes));
    }

    [Fact]
    public void ComparisonOperatorsAndNullSafety_AllThreeModes()
    {
        const string code = @"
            class Score {
                public val:int

                func init(v:int) {
                    this.val <- v
                }

                func _eq(other) -> bool {
                    return this.val == other.val
                }

                func _lt(other) -> bool {
                    return this.val < other.val
                }

                func _gt(other) -> bool {
                    return this.val > other.val
                }

                func _le(other) -> bool {
                    return this.val <= other.val
                }

                func _ge(other) -> bool {
                    return this.val >= other.val
                }
            }

            class Plain {
                public id:int
                func init(id:int) {
                    this.id <- id
                }
            }

            s1 <- Score(10)
            s2 <- Score(10)
            s3 <- Score(20)

            Assert.True(s1 == s2)
            Assert.False(s1 == s3)
            Assert.False(s1 != s2)
            Assert.True(s1 != s3)

            Assert.True(s1 < s3)
            Assert.False(s3 < s1)
            Assert.True(s3 > s1)
            Assert.False(s1 > s3)
            Assert.True(s1 <= s2)
            Assert.True(s1 <= s3)
            Assert.True(s1 >= s2)
            Assert.True(s3 >= s1)

            // 与 null 比较不应进入 _eq 导致空引用异常
            Assert.False(s1 == null)
            Assert.True(s1 != null)
            Assert.False(null == s1)
            Assert.True(null != s1)

            // 未定义 _eq 时回退引用相等
            p1 <- Plain(1)
            p2 <- Plain(1)
            p3 <- p1
            Assert.True(p1 == p3)
            Assert.False(p1 != p3)
            Assert.False(p1 == p2)
            Assert.True(p1 != p2)
            Assert.False(p1 == null)
            Assert.True(p1 != null)
        ";

        RunAllThreeModes(code, nameof(ComparisonOperatorsAndNullSafety_AllThreeModes));
    }

    [Fact]
    public void DynamicObjectContext_OperatorsDispatchCorrectly_AllThreeModes()
    {
        const string code = @"
            class BoxNum {
                public v

                func init(v) {
                    this.v <- v
                }

                func _add(other) {
                    return BoxNum(this.v + other.v)
                }

                func _sub(other) {
                    return BoxNum(this.v - other.v)
                }

                func _mul(k) {
                    return BoxNum(this.v * k)
                }

                func _eq(other) {
                    return this.v == other.v
                }

                func _lt(other) {
                    return this.v < other.v
                }

                func _neg() {
                    return BoxNum(-this.v)
                }

                func _not() {
                    return this.v == 0
                }
            }

            func dynAdd(a, b) {
                return a + b
            }

            func dynEq(a, b) {
                return a == b
            }

            func dynNe(a, b) {
                return a != b
            }

            func dynLt(a, b) {
                return a < b
            }

            func dynNeg(a) {
                return -a
            }

            func dynNot(a) {
                return !a
            }

            items <- {BoxNum(3), BoxNum(7), BoxNum(0)}

            sum <- dynAdd(items[0], items[1])
            Assert.Equal(10, sum.v)

            // 集合元素直接参与运算与比较
            diff <- items[1] - items[0]
            Assert.Equal(4, diff.v)
            scaled <- items[0] * 5
            Assert.Equal(15, scaled.v)

            Assert.True(dynEq(items[0], BoxNum(3)))
            Assert.False(dynNe(items[0], BoxNum(3)))
            Assert.True(dynNe(items[0], items[1]))
            Assert.True(dynLt(items[0], items[1]))
            Assert.False(dynLt(items[1], items[0]))

            negItem <- dynNeg(items[0])
            Assert.Equal(-3, negItem.v)
            Assert.False(dynNot(items[0]))
            Assert.True(dynNot(items[2]))
        ";

        RunAllThreeModes(code, nameof(DynamicObjectContext_OperatorsDispatchCorrectly_AllThreeModes));
    }

    [Fact]
    public void InheritanceAndPolymorphism_OperatorsDispatchCorrectly_AllThreeModes()
    {
        const string code = @"
            class BaseNum {
                public v:int

                func init(v:int) {
                    this.v <- v
                }

                func _add(other:BaseNum) -> int {
                    return this.v + other.v
                }

                func _eq(other:BaseNum) -> bool {
                    return this.v == other.v
                }
            }

            class DoubleAddNum extends BaseNum {
                func init(v:int) {
                    this.v <- v
                }

                func _add(other:BaseNum) -> int {
                    return (this.v + other.v) * 2
                }
            }

            b1 <- BaseNum(3)
            b2 <- BaseNum(4)
            d1 <- DoubleAddNum(3)
            d2 <- DoubleAddNum(4)

            Assert.Equal(7, b1 + b2)
            Assert.Equal(14, d1 + d2)
            // 继承父类的 _eq
            Assert.True(d1 == DoubleAddNum(3))
            Assert.False(d1 != DoubleAddNum(3))
        ";

        RunAllThreeModes(code, nameof(InheritanceAndPolymorphism_OperatorsDispatchCorrectly_AllThreeModes));
    }

    [Fact]
    public void GenericClass_OperatorOverload_AllThreeModes()
    {
        const string code = @"
            class Wrapper<T> {
                public value:T

                func init(v:T) {
                    this.value <- v
                }

                func _add(other:Wrapper<T>) -> T {
                    return this.value + other.value
                }

                func _eq(other:Wrapper<T>) -> bool {
                    return this.value == other.value
                }

                func _neg() -> T {
                    return -this.value
                }
            }

            w1 <- Wrapper<int>(10)
            w2 <- Wrapper<int>(25)
            Assert.Equal(35, w1 + w2)
            Assert.True(w1 == Wrapper<int>(10))
            Assert.False(w1 != Wrapper<int>(10))
            Assert.True(w1 != w2)
            Assert.Equal(-10, -w1)
        ";

        RunAllThreeModes(code, nameof(GenericClass_OperatorOverload_AllThreeModes));
    }

    [Fact]
    public void GenericClass_OperatorOverloadReturningSelf_IlAndVm()
    {
        const string code = @"
            class Wrapper<T> {
                public value:T

                func init(v:T) {
                    this.value <- v
                }

                func _add(other:Wrapper<T>) -> Wrapper<T> {
                    return Wrapper<T>(this.value + other.value)
                }

                func _eq(other:Wrapper<T>) -> bool {
                    return this.value == other.value
                }

                func _neg() -> Wrapper<T> {
                    return Wrapper<T>(-this.value)
                }
            }

            w1 <- Wrapper<int>(10)
            w2 <- Wrapper<int>(25)
            w3 <- w1 + w2
            Assert.Equal(35, w3.value)
            Assert.True(w3 == Wrapper<int>(35))
            Assert.False(w3 != Wrapper<int>(35))
            Assert.Equal(-10, (-w1).value)
        ";

        // IL 模式
        {
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);
            Old8Lang.Compiler.Compiler.Compile(ast, nameof(GenericClass_OperatorOverloadReturningSelf_IlAndVm), interpreter)();
        }

        // VM 模式
        {
            var interpreter = new LangInterpreter();
            var ast = interpreter.Build(code);
            var bytecode = new BytecodeCompiler().Compile(ast);
            new Old8Lang.Bytecode.VM.VirtualMachine(bytecode).Execute();
        }
    }

    [Fact]
    public void UnaryOperators_NegAndNot_AllThreeModes()
    {
        const string code = @"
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

                func _not() -> bool {
                    return this.x == 0 && this.y == 0
                }
            }

            v <- Vec2(3, -4)
            nv <- -v
            Assert.Equal(-3, nv.x)
            Assert.Equal(4, nv.y)

            nnv <- -(-v)
            Assert.Equal(3, nnv.x)
            Assert.Equal(-4, nnv.y)

            negSum <- -(v + Vec2(1, 2))
            Assert.Equal(-4, negSum.x)
            Assert.Equal(2, negSum.y)

            zero <- Vec2(0, 0)
            Assert.False(!v)
            Assert.True(!zero)
            Assert.True(not zero)
            Assert.False(not v)
        ";

        RunAllThreeModes(code, nameof(UnaryOperators_NegAndNot_AllThreeModes));
    }

    [Fact]
    public void IndexOperators_GetItemAndSetItem_AllThreeModes()
    {
        const string code = @"
            class Store {
                private data

                func init() {
                    this.data <- {""seed"": 0}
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
            s[""hello""] <- 99
            Assert.Equal(42, s[0])
            Assert.Equal(99, s[""hello""])

            s[0] <- 100
            Assert.Equal(100, s[0])

            dynWrite(s, ""dyn"", 77)
            Assert.Equal(77, dynRead(s, ""dyn""))
        ";

        RunAllThreeModes(code, nameof(IndexOperators_GetItemAndSetItem_AllThreeModes));
    }

    [Fact]
    public void MissingOperators_ThrowCatchableLanguageError_AllThreeModes()
    {
        const string code = @"
            class Empty {
                public x:int
                func init(x:int) {
                    this.x <- x
                }
            }

            e1 <- Empty(1)
            e2 <- Empty(2)

            caughtAdd <- false
            try {
                _ <- e1 + e2
            } catch (err) {
                caughtAdd <- true
            }
            Assert.True(caughtAdd)

            caughtLt <- false
            try {
                _ <- e1 < e2
            } catch (err) {
                caughtLt <- true
            }
            Assert.True(caughtLt)

            caughtNeg <- false
            try {
                _ <- -e1
            } catch (err) {
                caughtNeg <- true
            }
            Assert.True(caughtNeg)

            caughtNot <- false
            try {
                _ <- !e1
            } catch (err) {
                caughtNot <- true
            }
            Assert.True(caughtNot)

            caughtGet <- false
            try {
                _ <- e1[0]
            } catch (err) {
                caughtGet <- true
            }
            Assert.True(caughtGet)

            caughtSet <- false
            try {
                e1[0] <- 10
            } catch (err) {
                caughtSet <- true
            }
            Assert.True(caughtSet)
        ";

        RunAllThreeModes(code, nameof(MissingOperators_ThrowCatchableLanguageError_AllThreeModes));
    }
}
