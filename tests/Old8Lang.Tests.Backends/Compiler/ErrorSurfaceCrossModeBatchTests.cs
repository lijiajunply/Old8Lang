using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Compiler;

/// <summary>
/// 批次 21 的三处跨模式错误表面回归：
/// 1. 模块桥接的参数转换失败统一为 CAST_ERROR；
/// 2. 锁定变量未知成员的类型名统一为语言层名称，IL 给出真实源码位置；
/// 3. 普通类实例缺失方法调用统一为 METHOD_NOT_FOUND_ERROR。
/// </summary>
public class ErrorSurfaceCrossModeBatchTests
{
    private const string ModeInterpreter = "interpreter";
    private const string ModeIl = "il";
    private const string ModeVm = "vm";

    private static readonly string[] Modes = [ModeInterpreter, ModeIl, ModeVm];

    private static void Execute(string code, string mode)
    {
        switch (mode)
        {
            case ModeInterpreter:
            {
                var interpreter = new LangInterpreter();
                interpreter.Build(code).Run(interpreter.Manager);
                return;
            }
            case ModeIl:
            {
                var interpreter = new LangInterpreter();
                var action = Old8Lang.Compiler.Compiler.Compile(
                    interpreter.Build(code), "error_surface_batch", interpreter);
                action();
                return;
            }
            default:
            {
                var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
                new VM(bytecode).Execute();
                return;
            }
        }
    }

    private static Old8Exception? CaptureError(string code, string mode)
    {
        try
        {
            Execute(code, mode);
        }
        catch (Exception exception)
        {
            // 反射/委托边界可能再包一层，逐层剥到语言错误。
            while (exception is System.Reflection.TargetInvocationException { InnerException: { } inner })
            {
                exception = inner;
            }

            return exception as Old8Exception;
        }

        return null;
    }

    [Fact]
    public void ModuleBridgeUnconvertibleString_ReportsCastErrorAcrossModes()
    {
        // Math.Factorial 的 int 形参收到不可解析字符串：宿主 Convert.ChangeType 抛 FormatException，
        // 必须在模块桥接边界翻译成带错误码的 CAST_ERROR，而不是裸宿主消息。
        const string code = """
            import Math
            r <- Math.Factorial("abc")
            """;

        foreach (var mode in Modes)
        {
            var error = CaptureError(code, mode);
            Assert.NotNull(error);
            Assert.Equal("CAST_ERROR", error.ErrorCode);
            Assert.Equal("The input string 'abc' was not in a correct format.", error.OriginalMessage);
            Assert.True(error.Position.Line > 0,
                $"{mode} 模式未定位到调用点：{error.Position}");
        }
    }

    [Fact]
    public void LockedVariableUnknownMember_UsesLanguageTypeNameAndRealIlPosition()
    {
        // 锁定变量把未知成员转发给内部值；错误类型名应按语言层口径显示 String，
        // 而不是解释器的 StringLangValue 或包装器 LockedVariable；IL 也必须带真实位置。
        const string code = """
            l <- Lock("abc")
            z <- l.NoSuchMember
            """;

        foreach (var mode in Modes)
        {
            var error = CaptureError(code, mode);
            Assert.NotNull(error);
            Assert.Equal("ATTRIBUTE_ERROR", error.ErrorCode);
            Assert.Equal("类型 'String' 没有属性 'NoSuchMember'", error.OriginalMessage);
            Assert.Equal(2, error.Position.Line);
        }
    }

    [Fact]
    public void PlainClassMissingMethod_ReportsMethodNotFoundAcrossModes()
    {
        // 缺失方法调用与接口「声明未实现」同口径；普通属性访问仍是 ATTRIBUTE_ERROR。
        const string code = """
            class C {
                x:int <- 1
            }
            c <- C()
            c.missing()
            """;

        foreach (var mode in Modes)
        {
            var error = CaptureError(code, mode);
            Assert.NotNull(error);
            Assert.Equal("METHOD_NOT_FOUND_ERROR", error.ErrorCode);
            Assert.Equal("类 'C' 中未找到方法 'missing'", error.OriginalMessage);
        }
    }

    [Fact]
    public void PlainClassMissingProperty_StillReportsAttributeErrorInInterpreter()
    {
        // 非调用形态的属性访问保持既有契约：解释器报 ATTRIBUTE_ERROR（IL 的编译期差异是已知限制）。
        const string code = """
            class C {
                x:int <- 1
            }
            c <- C()
            z <- c.missing
            """;

        var error = CaptureError(code, ModeInterpreter);
        Assert.NotNull(error);
        Assert.Equal("ATTRIBUTE_ERROR", error.ErrorCode);
        Assert.Equal("类型 'C' 没有属性 'missing'", error.OriginalMessage);
    }
}
