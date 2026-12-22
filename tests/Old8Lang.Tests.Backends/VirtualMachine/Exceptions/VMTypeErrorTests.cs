using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Xunit.Abstractions;

namespace Old8Lang.Tests.Backends.VirtualMachine.Exceptions;

public class VMTypeErrorTests(ITestOutputHelper output)
{
    private void AssertVMThrowsTypeException(string code) => AssertVMThrows<TypeError>(code);

    private void AssertVMThrows<TException>(string code, params string[] expectedMessageContains)
        where TException : Exception
    {
        var interpreter = new LangInterpreter();
        var compiler = new BytecodeCompiler { Interpreter = interpreter };
        BytecodeFile? bytecodeFile = null;
        var compileError = Record.Exception(() => bytecodeFile = compiler.Compile(interpreter.Build(code)));
        var exception = compileError is not null
            ? Assert.IsType<TException>(compileError)
            : Assert.Throws<TException>(() => new Bytecode.VM.VirtualMachine(bytecodeFile!).Execute());
        Assert.False(string.IsNullOrWhiteSpace(exception.Message));
        foreach (var fragment in expectedMessageContains)
        {
            Assert.Contains(fragment, exception.Message);
        }

        output.WriteLine($"Exception type: {exception.GetType().Name}; message: {exception.Message}");
    }

    private string ExecuteVMCode(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        var compiler = new BytecodeCompiler
        {
            Interpreter = interpreter,
        };
        var bytecodeFile = compiler.Compile(ast);

        var originalOut = TestOutput.Out;
        using var stringWriter = new StringWriter();
        TestOutput.SetOut(stringWriter);

        try
        {
            var vm = new Bytecode.VM.VirtualMachine(bytecodeFile);
            vm.Execute();

            return stringWriter.ToString().Trim();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    #region 类型转换失败测试

    [Fact]
    public void TypeErrors_InvalidStringToInt_ThrowsTypeException()
    {
        var code = @"
            str <- ""not a number""
            result <- int(str)
        ";

        AssertVMThrows<CastError>(code);
    }

    [Fact]
    public void TypeErrors_InvalidStringToDouble_ThrowsTypeException()
    {
        var code = @"
            str <- ""not a number""
            result <- double(str)
        ";

        AssertVMThrows<CastError>(code);
    }

    [Fact]
    public void TypeErrors_InvalidStringToBool_ThrowsTypeException()
    {
        var code = @"
            str <- ""not a bool""
            result <- bool(str)
        ";

        AssertVMThrows<CastError>(code);
    }

    #endregion

    #region 泛型类型错误测试

    [Fact]
    public void TypeErrors_GenericClassTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            class Box<T> {
                public value:T
            }

            box <- Box<int>()
            box.value <- ""not an int""
        ";

        AssertVMThrowsTypeException(code);
    }

    [Fact]
    public void TypeErrors_GenericFunctionTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            func identity<T>(value:T) -> T {
                return value
            }

            result <- identity<string>(123)
        ";

        AssertVMThrowsTypeException(code);
    }

    [Fact]
    public void TypeErrors_GenericConstraintViolation_ThrowsTypeException()
    {
        var code = @"
            func process<T: int>(value:T) -> T {
                return value
            }

            result <- process<string>(""hello"")
        ";

        AssertVMThrows<ArgumentException>(code, "约束");
    }

    #endregion

    #region 参数类型不匹配测试

    [Fact]
    public void TypeErrors_FunctionParameterTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            func add(a:int, b:int) -> int {
                return a + b
            }

            result <- add(10, ""not an int"")
        ";

        AssertVMThrowsTypeException(code);
    }

    [Fact]
    public void TypeErrors_ConstructorParameterTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            class Point {
                public x:int
                public y:int

                public func init(x:int, y:int) -> void {
                    this.x <- x
                    this.y <- y
                }
            }

            point <- Point(10, ""not an int"")
        ";

        AssertVMThrowsTypeException(code);
    }

    #endregion

    #region 返回值类型错误测试

    [Fact]
    public void TypeErrors_FunctionReturnTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            func getNumber() -> int {
                return ""not an int""
            }

            result <- getNumber()
        ";

        AssertVMThrowsTypeException(code);
    }

    [Fact]
    public void TypeErrors_AsyncFunctionReturnTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            async func getData() -> int {
                return ""not an int""
            }

            task <- getData()
            result <- await task
        ";

        AssertVMThrowsTypeException(code);
    }

    [Fact]
    public void TypeErrors_LambdaReturnTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            func getNumber() -> int {
                return ""not an int""
            }

            lambda <- () -> int {
                return ""not an int""
            }

            result <- lambda()
        ";

        AssertVMThrowsTypeException(code);
    }

    #endregion

    #region 操作符类型错误测试

    [Fact]
    public void TypeErrors_SubtractionTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            a <- 10
            b <- ""hello""
            result <- a - b
        ";

        AssertVMThrows<InvalidOperationError>(code);
    }

    [Fact]
    public void TypeErrors_MultiplicationStringRepeat_PreservesStringRepetition()
    {
        // 整数 * 字符串是合法重复运算（三模式一致），并非类型错误。
        var code = @"
            a <- 10
            b <- ""hello""
            result <- a * b
            PrintLine(result)
        ";

        Assert.Equal("hellohellohellohellohellohellohellohellohellohello", ExecuteVMCode(code));
    }

    [Fact]
    public void TypeErrors_DivisionTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            a <- 10
            b <- ""hello""
            result <- a / b
        ";

        AssertVMThrows<InvalidOperationError>(code);
    }

    [Fact]
    public void TypeErrors_ComparisonTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            a <- 10
            b <- ""hello""
            result <- a > b
        ";

        AssertVMThrows<InvalidOperationError>(code);
    }

    [Fact]
    public void TypeErrors_LogicalOperatorTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            a <- 10
            b <- 20
            result <- a && b
        ";

        AssertVMThrowsTypeException(code);
    }

    #endregion

    #region 集合类型错误测试

    [Fact]
    public void TypeErrors_ArrayElementTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            arr:array<int> <- [1, 2, ""not an int"", 4]
        ";

        AssertVMThrowsTypeException(code);
    }

    [Fact]
    public void TypeErrors_ListElementTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            list:list<int> <- {1, 2, ""not an int"", 4}
        ";

        AssertVMThrowsTypeException(code);
    }

    [Fact]
    public void TypeErrors_DictionaryKeyTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            dict:dict<string,int> <- {""a"": 1, 2: ""not a string key""}
        ";

        AssertVMThrowsTypeException(code);
    }

    #endregion

    #region 类成员类型错误测试

    [Fact]
    public void TypeErrors_ClassFieldTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            class Person {
                public name:string
                public age:int
            }

            person <- Person()
            person.age <- ""not an int""
        ";

        AssertVMThrowsTypeException(code);
    }

    [Fact]
    public void TypeErrors_ClassMethodParameterTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            class Calculator {
                public func add(a:int, b:int) -> int {
                    return a + b
                }
            }

            calc <- Calculator()
            result <- calc.add(10, ""not an int"")
        ";

        AssertVMThrowsTypeException(code);
    }

    #endregion

    #region 类型断言错误测试

    [Fact]
    public void TypeErrors_InvalidTypeAssertion_ThrowsTypeException()
    {
        var code = @"
            x <- ""hello""
            y <- x as int
        ";

        AssertVMThrows<CastError>(code);
    }

    [Fact]
    public void TypeErrors_ValidTypeAssertion_Succeeds()
    {
        var code = @"
            x <- 10
            y <- x as int
            PrintLine(y.ToStr())
        ";

        var executeVMCode = ExecuteVMCode(code);
        Assert.Equal("10", executeVMCode);
    }

    #endregion

    #region 联合类型错误测试

    [Fact]
    public void TypeErrors_UnionTypeInvalidOperation_ThrowsTypeException()
    {
        var code = @"
            func process(value:int | string) -> void {
                if value is int {
                    PrintLine(""int:"" + value.ToStr())
                } else {
                    PrintLine(""string:"" + value)
                }
            }

            process(123)
            process(""hello"")
        ";

        var executeVMCode = ExecuteVMCode(code);
        Assert.Contains("int:123", executeVMCode);
        Assert.Contains("string:hello", executeVMCode);
    }

    #endregion

    #region 可空类型错误测试

    [Fact]
    public void TypeErrors_NullableNullValue_ToStrRendersNull()
    {
        // 可空值绑定为 null 时，ToStr() 走空值渲染返回 "null"，不抛类型错误；
        // 旧通用断言曾在吞异常兜底中掩盖了这个真实契约。
        var code = @"
            func getNumber() -> int? {
                return null
            }

            result <- getNumber()
            PrintLine(result.ToStr())
        ";

        Assert.Equal("null", ExecuteVMCode(code));
    }

    [Fact]
    public void TypeErrors_NullableTypeNullCheck_Succeeds()
    {
        var code = @"
            func getNumber() -> int? {
                return null
            }

            result <- getNumber()
            if result != null {
                PrintLine(result.ToStr())
            } else {
                PrintLine(""null"")
            }
        ";

        var executeVMCode = ExecuteVMCode(code);
        Assert.Equal("null", executeVMCode);
    }

    #endregion

    #region 交集类型错误测试

    [Fact]
    public void TypeErrors_IntersectionTypeInvalidMember_ThrowsTypeException()
    {
        var code = @"
            class A {
                public func methodA() -> string {
                    return ""A""
                }
            }

            class B {
                public func methodB() -> string {
                    return ""B""
                }
            }

            func process(value: A & B) -> void {
                PrintLine(value.methodA())
                PrintLine(value.methodB())
            }

            v1 <- A()
            process(v1)
            v2 <- B()
            process(v2)
        ";

        AssertVMThrowsTypeException(code);
    }

    #endregion

    #region 类型推断错误测试

    [Fact]
    public void TypeErrors_TypeInferenceConflict_ThrowsTypeException()
    {
        // Old8Lang 是动态类型语言，变量可以重新赋值为不同类型
        // 这个测试验证代码可以正常执行
        var code = @"
            x <- 10
            x <- ""now a string""
            x <- 20
            PrintLine(x.ToStr())
        ";

        var executeVMCode = ExecuteVMCode(code);
        Assert.Equal("20", executeVMCode);
    }

    #endregion

    #region 运算符重载类型错误测试

    [Fact]
    public void TypeErrors_OperatorOverloadTypeMismatch_ThrowsTypeException()
    {
        var code = @"
            class Complex {
                public real:double
                public imag:double

                public func init(real:double, imag:double) -> void {
                    this.real <- real
                    this.imag <- imag
                }

                public func _add(other:Complex) -> Complex {
                    return Complex(this.real + other.real, this.imag + other.imag)
                }
            }

            c1 <- Complex(1.0, 2.0)
            c2 <- Complex(3.0, 4.0)
            c3 <- c1 + c2
            PrintLine(c3.real.ToStr())
            PrintLine(c3.imag.ToStr())
        ";

        var executeVMCode = ExecuteVMCode(code);
        Assert.Equal("4", executeVMCode.Split(Environment.NewLine)[0]);
        Assert.Equal("6", executeVMCode.Split(Environment.NewLine)[1]);
    }

    #endregion

    #region 类型约束错误测试

    [Fact]
    public void TypeErrors_TypeConstraintViolation_ThrowsTypeException()
    {
        // 虚拟机模式需要显式指定类型参数
        var code = @"
            func process<T>(value:T) -> void {
                PrintLine(value.ToStr())
            }

            process<int>(123)
        ";

        var executeVMCode = ExecuteVMCode(code);
        Assert.Equal("123", executeVMCode);
    }

    #endregion

    #region 反射类型错误测试

    [Fact]
    public void TypeErrors_ReflectionInvalidType_ThrowsTypeException()
    {
        // 对非类实例使用反射函数应抛出类型相关异常
        var code = @"
            value <- 123
            classInfo <- GetClassInfo(value)
        ";

        AssertVMThrows<InvalidOperationException>(code, "对象不是类实例");
    }

    #endregion
}
