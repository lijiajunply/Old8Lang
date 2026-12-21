using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Expressions;

/// <summary>
/// P5 特征测试：IL 模式比较运算符在各类静态类型上的可观察行为。
/// 锁定即将复用的比较发射分支：!= 等价于 == 结果取反，
/// 以及字符串/数值/元组/集合/object/LangObject 各分支与四种大小比较。
/// </summary>
[Collection("Sequential")]
public class ComparisonOperatorIlCharacterizationTests
{
    private static void CompileAndRun(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        Old8Lang.Compiler.Compiler.IlVerificationEnabled = false;
        try
        {
            Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter)();
        }
        finally
        {
            Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;
        }
    }

    [Fact]
    public void IntInequality_IsNegationOfEquality_AndNumericPromotionOrdering()
    {
        CompileAndRun("""
            x <- 3
            y <- 4
            Assert.True(x != y)
            Assert.False(x == y)
            Assert.True(x == 3)

            n <- 1
            m <- 1.5
            Assert.True(n != m)
            Assert.False(n == m)
            Assert.True(n < m)
            Assert.True(m > n)
            Assert.True(n <= m)
            Assert.True(m >= n)
            Assert.False(n > m)
            """);
    }

    [Fact]
    public void StringInequality_AndAllFourOrderings()
    {
        CompileAndRun("""
            a <- "apple"
            b <- "banana"
            Assert.True(a != b)
            Assert.False(a != "apple")
            Assert.True(a == "apple")
            Assert.True(a < b)
            Assert.True(b > a)
            Assert.True(a <= b)
            Assert.True(b >= a)
            Assert.False(a > b)
            """);
    }

    [Fact]
    public void StringOrdering_UsesOrdinalContent_NotReference()
    {
        // 运行期拼接得到的新字符串，引用地址顺序与字典序无关，
        // 防止 IL 的 clt/cgt 直接比较引用地址而偶然通过。
        CompileAndRun("""
            high <- "z" + "z"
            low <- "a" + "a"
            Assert.True(low < high)
            Assert.False(high < low)
            Assert.True(high > low)
            Assert.True(low <= high)
            Assert.True(high >= low)
            Assert.False(low >= high)
            """);
    }

    [Fact]
    public void TupleInequality_UsesElementWiseComparison()
    {
        CompileAndRun("""
            t1 <- (1, 2)
            t2 <- (1, 3)
            Assert.True(t1 != t2)
            Assert.False(t1 != (1, 2))
            Assert.True(t1 == (1, 2))
            """);
    }

    [Fact]
    public void ListAndDictionaryInequality_UseDeepEquality()
    {
        CompileAndRun("""
            l1 <- [1, 2]
            l2 <- [1, 2]
            l3 <- [2, 1]
            Assert.False(l1 != l2)
            Assert.True(l1 == l2)
            Assert.True(l1 != l3)

            d1 <- {"a": 1}
            d2 <- {"a": 1}
            d3 <- {"a": 2}
            Assert.False(d1 != d2)
            Assert.True(d1 == d2)
            Assert.True(d1 != d3)
            """);
    }

    [Fact]
    public void ObjectOperands_InequalityAndOrderingFromCollectionElements()
    {
        CompileAndRun("""
            arr <- [5, 1]
            o1 <- arr[0]
            o2 <- arr[1]
            Assert.True(o1 != o2)
            Assert.True(o1 == 5)
            Assert.False(o1 != 5)
            Assert.True(o2 < o1)
            """);
    }

    [Fact]
    public void LangObjectInstances_InequalityUsesSafeEquals()
    {
        CompileAndRun("""
            class Point {
                x: int <- 0
                func init(value: int) { this.x <- value }
            }
            p1 <- Point(1)
            p2 <- Point(1)
            Assert.True(p1 != p2)
            Assert.False(p1 == p2)
            """);
    }

    [Fact]
    public void BoolInequality_IsNegationOfEquality()
    {
        CompileAndRun("""
            Assert.True(true == true)
            Assert.True(true != false)
            Assert.False(true == false)
            """);
    }
}