using System.Text.RegularExpressions;
using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Interpreter.Exceptions;

/// <summary>
/// 批次 22：属性缺失错误的类型名必须使用语言层类型名（与 <c>typeof()</c> 一致），
/// 不能泄漏 <c>StringLangValue</c> 之类的内部类型名，且三种后端给出同一个类型名。
/// </summary>
public class AttributeErrorTypeNameTests
{
    // VM 在进程内把消息重排为不带引号的形态，这里只抽取类型名本身。
    private static readonly Regex TypeTokenPattern = new(@"类型\s*'?([^'\s]+)'?\s*没有属性");

    private static Old8Exception RunInterpreterError(string code)
    {
        var interpreter = new LangInterpreter();
        return Assert.ThrowsAny<Old8Exception>(() => interpreter.Build(code).Run(interpreter.Manager));
    }

    private static Old8Exception RunIlError(string code)
    {
        var interpreter = new LangInterpreter();
        return Assert.ThrowsAny<Old8Exception>(() =>
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "attribute_error", interpreter)());
    }

    private static Old8Exception RunVmError(string code)
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        return Assert.ThrowsAny<Old8Exception>(() => new VM(bytecode).Execute());
    }

    private static string ExtractTypeToken(Old8Exception error)
    {
        var text = error.OriginalMessage;
        var current = error.InnerException;
        while (!TypeTokenPattern.IsMatch(text) && current is not null)
        {
            text = current.Message;
            current = current.InnerException;
        }

        var match = TypeTokenPattern.Match(text);
        Assert.True(match.Success, $"错误消息中缺少属性错误类型名：{text}");
        return match.Groups[1].Value;
    }

    [Theory]
    [InlineData("""
        x <- "boom"
        PrintLine(x.Message)
        """, "String")]
    [InlineData("""
        x <- 1
        PrintLine(x.Message)
        """, "Int")]
    [InlineData("""
        x <- true
        PrintLine(x.Message)
        """, "Bool")]
    public void MissingProperty_InterpreterUsesLanguageTypeName(string code, string expectedType)
    {
        var error = RunInterpreterError(code);

        Assert.Equal("ATTRIBUTE_ERROR", error.ErrorCode);
        Assert.Equal(expectedType, ExtractTypeToken(error));
        Assert.Contains($"'{expectedType}'", error.Message);
        Assert.DoesNotContain("StringLangValue", error.Message);
        Assert.DoesNotContain("IntLangValue", error.Message);
        Assert.DoesNotContain("BoolLangValue", error.Message);
    }

    [Fact]
    public void MissingProperty_TypeNameTokenMatchesAcrossModes()
    {
        const string code = """
            x <- "boom"
            PrintLine(x.Message)
            """;

        var interpreterType = ExtractTypeToken(RunInterpreterError(code));
        var ilType = ExtractTypeToken(RunIlError(code));
        var vmType = ExtractTypeToken(RunVmError(code));

        Assert.Equal("String", interpreterType);
        Assert.Equal(interpreterType, ilType);
        Assert.Equal(interpreterType, vmType);
    }

    [Fact]
    public void MissingMethodOnPrimitive_TypeNameTokenMatchesAcrossModes()
    {
        const string code = """
            x <- "boom"
            PrintLine(x.NoSuchMethod())
            """;

        // 方法缺失走另一样式的错误消息（“无法在类型 'X' 中找到方法”），同样不得泄漏内部类型名。
        var interpreterMessage = RunInterpreterError(code).Message;
        Assert.Contains("'String'", interpreterMessage);
        Assert.DoesNotContain("StringLangValue", interpreterMessage);

        var ilMessage = RunIlError(code).Message;
        Assert.Contains("'String'", ilMessage);
        Assert.DoesNotContain("StringLangValue", ilMessage);
    }
}
