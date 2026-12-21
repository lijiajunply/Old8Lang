using Old8Lang.Interpreter;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Backends.Compiler.Functions;

/// <summary>
/// 泛型约束/高阶/重载的 IL 机制断言。
/// VM 端的已知差异尚未裁决（见 changes/Todo.md），公共契约用例暂不收录这些形态；
/// 其余泛型行为已由 Conformance SYN-FN-005 承接。
/// </summary>
public class GenericConstraintRegressionTests(ITestOutputHelper output)
{
    public ITestOutputHelper Output { get; } = output;

    [Fact]
    public void GenericFunctionWithConstraints_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            func processComparable<T>(value:T) -> T where T: IComparable {
                return value
            }
            
            func processMultiple<T, U>(first:T, second:U) -> string 
                where T: IComparable, U: ISerializable {
                return first.ToStr() + ""|"" + second.ToStr()
            }
            
            // 注意：实际测试中可能需要调整，取决于接口支持情况
            result1 <- processComparable<int>(10)
            result2 <- processComparable<string>(""test"")
            
            Assert.Equal(10, result1)
            Assert.Equal(""test"", result2)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void GenericListOperations_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            func filterList<T>(list:list<T>, predicate:(T) -> bool) -> list<T> {
                result <- {}
                i <- 0
                while i < list.Count() {
                    item <- list[i]
                    if predicate(item) {
                        result.Add(item)
                    }
                    i <- i + 1
                }
                return result
            }
            
            func mapList<T, U>(list:list<T>, transform:(T) -> U) -> list<U> {
                result <- {}
                i <- 0
                while i < list.Count() {
                    item <- list[i]
                    result.Add(transform(item))
                    i <- i + 1
                }
                return result
            }
            
            numbers <- {1, 2, 3, 4, 5, 6}
            evens <- filterList<int>(numbers, (x:int) -> x % 2 == 0)
            squares <- mapList<int, int>(evens, (x:int) -> x * x)
            
            Assert.Equal({2, 4, 6}, evens)
            Assert.Equal({4, 16, 36}, squares)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void GenericComparator_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            func max<T>(a:T, b:T) -> T where T: IComparable {
                if a > b {
                    return a
                } else {
                    return b
                }
            }
            
            func min<T>(a:T, b:T) -> T where T: IComparable {
                if a < b {
                    return a
                } else {
                    return b
                }
            }
            
            intMax <- max<int>(10, 20)
            intMin <- min<int>(10, 20)
            doubleMax <- max<double>(3.14, 2.71)
            doubleMin <- min<double>(3.14, 2.71)
            
            Assert.Equal(20, intMax)
            Assert.Equal(10, intMin)
            Assert.Equal(3.14, doubleMax)
            Assert.Equal(2.71, doubleMin)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void GenericNullableType_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            func safeDivide<T>(numerator:T, denominator:T) -> T? 
                where T: IComparable {
                if denominator == 0 {
                    return null
                }
                return numerator / denominator
            }
            
            result1 <- safeDivide<int>(10, 2)
            result2 <- safeDivide<int>(10, 0)
            result3 <- safeDivide<double>(5.0, 2.0)
            result4 <- safeDivide<double>(5.0, 0.0)
            
            Assert.Equal(5, result1)
            Assert.Equal(null, result2)
            Assert.Equal(2.5, result3)
            Assert.Equal(null, result4)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void GenericRecursiveFunction_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            func factorial<T>(n:T) -> T where T: IComparable {
                if n <= 1 {
                    return 1
                }
                return n * factorial<T>(n - 1)
            }
            
            func sumRange<T>(start:T, end:T) -> T where T: IComparable {
                if start > end {
                    return 0
                }
                return start + sumRange<T>(start + 1, end)
            }
            
            fact5 <- factorial<int>(5)
            sum1to5 <- sumRange<int>(1, 5)
            
            Assert.Equal(120, fact5)  // 5! = 120
            Assert.Equal(15, sum1to5)  // 1+2+3+4+5 = 15
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void GenericFunctionComposition_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            func compose<T, U, V>(f:function, g:function) -> function {
                return (x:T) -> f(g(x))
            }
            
            func pipe<T, U, V>(value:T, first:function, second:function) -> V {
                return second(first(value))
            }
            
            add5 <- (x:int) -> x + 5
            multiply2 <- (x:int) -> x * 2
            toString <- (x:int) -> x.ToStr()
            
            add5ThenMultiply2 <- compose<int, int, int>(multiply2, add5)
            multiply2ThenToString <- compose<string, int, string>(toString, multiply2)
            
            result1 <- add5ThenMultiply2(10)  // (10 + 5) * 2 = 30
            result2 <- multiply2ThenToString(10)  // (10 * 2).ToStr() = ""20""
            
            Assert.Equal(30, result1)
            Assert.Equal(""20"", result2)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }

    [Fact]
    public void GenericFunctionOverloading_CompilesAndExecutesCorrectly()
    {
        // Arrange
        var code = @"
            func process<T>(value:T) -> string {
                return ""generic: "" + value.ToStr()
            }
            
            func process(value:int) -> string {
                return ""int: "" + value.ToStr()
            }
            
            func process(value:string) -> string {
                return ""string: "" + value
            }
            
            result1 <- process<int>(42)        // 调用泛型版本
            result2 <- process(42)              // 调用 int 专用版本
            result3 <- process<string>(""test"")  // 调用泛型版本
            result4 <- process(""test"")         // 调用 string 专用版本
            
            Assert.Equal(""generic: 42"", result1)
            Assert.Equal(""int: 42"", result2)
            Assert.Equal(""generic: test"", result3)
            Assert.Equal(""string: test"", result4)
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        // Assert
        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }
}
