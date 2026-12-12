using Old8Lang.Bytecode;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Compiler;

/// <summary>
/// Todo 中「IL 生成无效程序（IL001）」类缺陷的回归用例：
/// <c>Error(...)</c>、<c>TaskCompletionSource()</c> 所在的 void 接收者路径、
/// 语言集合（ListLangValue 等）的元素赋值，以及缺失原生程序集错误消息的重复后缀。
/// </summary>
/// <remarks>
/// 这些缺陷的共同表现是「IL 编译期验证失败 → 整个程序不可运行」，因此用例断言的是
/// 三模式的可执行性与可见输出，而不是某条具体 IL 指令。
/// </remarks>
[Collection("Sequential")]
public class IlInvalidProgramDefectRegressionTests
{
    private static Exception Unwrap(Exception exception)
    {
        while (exception is System.Reflection.TargetInvocationException { InnerException: not null } wrapper)
        {
            exception = wrapper.InnerException!;
        }

        return exception;
    }

    /// <summary>在捕获 stdout / stderr 的前提下执行 action。</summary>
    private static (string Out, string Err) CaptureOutputs(Action action)
    {
        var originalOut = Console.Out;
        var originalError = Console.Error;
        using var outWriter = new StringWriter();
        using var errorWriter = new StringWriter();
        Console.SetOut(outWriter);
        Console.SetError(errorWriter);

        try
        {
            action();
            return (outWriter.ToString(), errorWriter.ToString());
        }
        finally
        {
            Console.SetOut(originalOut);
            Console.SetError(originalError);
        }
    }

    private static (string Out, string Err) RunInterpreter(string code) =>
        CaptureOutputs(() =>
        {
            var interpreter = new LangInterpreter();
            interpreter.Build(code).Run(interpreter.Manager);
        });

    /// <summary>
    /// 进程内 IL 编译成功时会往 stdout 打印这行横幅；比较语言输出前先去掉。
    /// </summary>
    private const string IlCompileSucceededBanner = "[编译信息] 编译成功\n";

    private static (string Out, string Err) RunIl(string code)
    {
        var (output, error) = CaptureOutputs(() =>
        {
            var interpreter = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(interpreter.Build(code), "test", interpreter)();
        });
        return (output.Replace(IlCompileSucceededBanner, ""), error);
    }

    private static (string Out, string Err) RunVm(string code) =>
        CaptureOutputs(() =>
        {
            var interpreter = new LangInterpreter();
            var bytecode = new BytecodeCompiler().Compile(interpreter.Build(code));
            new VM(bytecode).Execute();
        });

    [Fact]
    public void ErrorFunction_WritesToStderr_AllModes()
    {
        // 修复前：IL 发射 Ldarg_0 试图「交换栈顶两个元素」，多压一个参数，
        // 整个程序被 CLR 判为无效程序（IL001），连 PrintLine 都无法执行。
        const string code = """
            Error("err-line")
            PrintLine("after-error")
            """;

        var interpreter = RunInterpreter(code);
        var il = RunIl(code);
        var vm = RunVm(code);

        Assert.Contains("err-line", interpreter.Err);
        Assert.Contains("err-line", il.Err);
        Assert.Contains("err-line", vm.Err);

        Assert.Contains("after-error", interpreter.Out);
        Assert.Contains("after-error", il.Out);
        Assert.Contains("after-error", vm.Out);
    }

    [Fact]
    public void TaskCompletionSourceApiGroup_MatchesInterpreterOutput_AllModes()
    {
        // 修复前：`tcs.SetResult(42).ToStr()` 的接收者是 void 调用，
        // IL 里 void 调用不压栈值，成员访问直接栈下溢（IL001）。
        const string code = """
            tcs <- TaskCompletionSource()
            tcs.SetResult(41)
            PrintLine("result=" + tcs.Task.Result.ToStr())
            PrintLine("setdup=" + tcs.SetResult(42).ToStr())
            PrintLine("trydup=" + tcs.TrySetResult(43).ToStr())
            t2 <- TaskCompletionSource()
            PrintLine("try1=" + t2.TrySetResult(5).ToStr() + "|try2=" + t2.TrySetResult(6).ToStr())
            t3 <- TaskCompletionSource()
            t3.SetException("boom")
            PrintLine("tryexc=" + t3.TrySetException("x").ToStr())
            t4 <- TaskCompletionSource()
            PrintLine("trycanc=" + t4.TrySetCanceled().ToStr())
            t5 <- TaskCompletionSource()
            t5.SetCanceled()
            PrintLine("canc=" + t5.TrySetResult(1).ToStr())
            """;

        var interpreter = RunInterpreter(code);
        var il = RunIl(code);
        var vm = RunVm(code);

        Assert.Equal(
            "result=41\nsetdup=\ntrydup=false\ntry1=true|try2=false\ntryexc=false\ntrycanc=true\ncanc=false\n",
            interpreter.Out);
        Assert.Equal(interpreter.Out, il.Out);
        Assert.Equal(interpreter.Out, vm.Out);
    }

    [Fact]
    public void VoidCallReceiver_MemberAccess_MatchesInterpreter_AllModes()
    {
        // 语言层 void 是值（VoidLangValue），不是空栈：`PrintLine("x").ToStr()` 得到空串。
        const string code = """
            PrintLine("x")
            PrintLine("v=[" + PrintLine("y").ToStr() + "]")
            """;

        var interpreter = RunInterpreter(code);
        var il = RunIl(code);

        Assert.Equal("x\ny\nv=[]\n", interpreter.Out);
        Assert.Equal(interpreter.Out, il.Out);
    }

    [Fact]
    public void LanguageListElementAssignment_WritesAndConvertsElementType_AllModes()
    {
        // 修复前：`"xy".ToCharArray()` 在 IL 里是 ListLangValue，写入分支没有对应发射，
        // 集合 / 索引 / 值三个值滞留在求值栈上（IL001）。
        const string code = """
            a <- "xy".ToCharArray()
            a[0] <- "Q"
            PrintLine(a[0].ToStr() + a[1].ToStr())
            a[-1] <- "Z"
            PrintLine(a[0].ToStr() + a[1].ToStr())
            l <- [1, 2, 3]
            l[0] <- 9
            PrintLine(l[0].ToStr())
            """;

        var interpreter = RunInterpreter(code);
        var il = RunIl(code);
        var vm = RunVm(code);

        Assert.Equal("Qy\nQZ\n9\n", interpreter.Out);
        Assert.Equal(interpreter.Out, il.Out);
        Assert.Equal(interpreter.Out, vm.Out);
    }

    [Fact]
    public void LanguageListElementAssignment_BoundsAndIndexType_ThrowLanguageErrors_AllModes()
    {
        const string code = """
            a <- "xy".ToCharArray()
            try {
                a[5] <- "E"
                PrintLine("no-oob")
            } catch (e) {
                PrintLine("oob")
            }
            try {
                a[0.5] <- "E"
                PrintLine("no-typeerr")
            } catch (e) {
                PrintLine("typeerr")
            }
            """;

        var interpreter = RunInterpreter(code);
        var il = RunIl(code);

        Assert.Equal("oob\ntypeerr\n", interpreter.Out);
        Assert.Equal(interpreter.Out, il.Out);
    }

    [Fact]
    public void MissingNativeAssemblyMessage_DoesNotDuplicateDllSuffix_AllModes()
    {
        // 修复前：`extern "X.dll"` 会被再补一次扩展名，报成 `X.dll.dll`；
        // 虚拟机走 Assembly.Load，原样报 `X.dll`，三端消息不一致。
        const string code = """extern "NoSuchAssembly.dll" GhostLib Nope ghost""";

        var interpreterMessage = Unwrap(Assert.ThrowsAny<Exception>(() => RunInterpreter(code))).Message;
        var ilMessage = Unwrap(Assert.ThrowsAny<Exception>(() => RunIl(code))).Message;
        var vmMessage = Unwrap(Assert.ThrowsAny<Exception>(() => RunVm(code))).Message;

        foreach (var message in new[] { interpreterMessage, ilMessage, vmMessage })
        {
            Assert.Contains("NoSuchAssembly.dll", message);
            Assert.DoesNotContain("NoSuchAssembly.dll.dll", message);
        }
    }
}
