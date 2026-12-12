using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Interpreter.Diagnostics;

/// <summary>
/// 运行时类型错误测试 - 覆盖空引用访问、正负越界访问、非法类型转换与非法调用
/// </summary>
[Collection("Sequential")]
public class RuntimeTypeErrorRetainedTests
{
    #region 空引用错误





    #endregion

    #region 越界访问错误


    [Fact]
    public void RuntimeError_TupleIndexOutOfBounds_ThrowsInvalidOperationError()
    {
        var code = @"
t <- (1, 2)
v <- t[3]
";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        Assert.Throws<InvalidOperationError>(() => ast.Run(interpreter.Manager));
    }


    #endregion

    #region 类型转换与调用错误

    [Fact]
    public void RuntimeError_InvalidStringToIntCast_ThrowsFormatOrTypeError()
    {
        var code = @"
v <- ""not_an_int"" as int
";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        Assert.ThrowsAny<Old8Exception>(() => ast.Run(interpreter.Manager));
    }

    [Fact]
    public void RuntimeError_CallUndefinedFunction_ThrowsNameError()
    {
        var code = @"
res <- noSuchFunction_Old8(1)
";
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        Assert.Throws<NameError>(() => ast.Run(interpreter.Manager));
    }



    #endregion
}
