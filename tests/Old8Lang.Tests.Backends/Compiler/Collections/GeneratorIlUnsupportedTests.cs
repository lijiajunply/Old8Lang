using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Compiler.Collections;

/// <summary>
/// IL 模式对同步生成器（<c>yield</c>）与异步生成器的编译与执行验证。
/// </summary>
public class GeneratorIlUnsupportedTests
{
    [Fact]
    public void SyncGenerator_CompilesAndExecutesCorrectly()
    {
        var code = @"
            func simpleGen() {
                yield 1
                yield 2
            }

            sum <- 0
            for v in simpleGen() {
                sum <- sum + v
            }
            Assert.Equal(3, sum)
        ";

        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);
        Assert.Null(Record.Exception(() => compiledAction()));
    }

    [Fact]
    public void AsyncGenerator_StillCompiles()
    {
        // 异步生成器走异步状态机路径，目前仍可编译（语义尚不完整）。
        var code = @"
            async func agen() -> stream {
                yield 1
            }

            s <- agen()
            PrintLine(""created"")
        ";

        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        Old8Lang.Compiler.Compiler.IlVerificationEnabled = false;
        try
        {
            var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);
            Assert.Null(Record.Exception(() => compiledAction()));
        }
        finally
        {
            Old8Lang.Compiler.Compiler.IlVerificationEnabled = true;
        }
    }
}
