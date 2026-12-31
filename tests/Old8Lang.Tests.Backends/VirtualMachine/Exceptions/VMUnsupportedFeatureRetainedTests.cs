using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Exceptions;

/// <summary>
/// 虚拟机模式下不支持特性的报错测试
/// </summary>
/// <remarks>
/// 这些特性在文档支持矩阵中一度被标为虚拟机可用，实际却是空实现。
/// 空实现（VisitXxx 直接返回 null）不产出任何字节码，栈随之失衡，
/// 最终在无关指令处报出 "Stack empty" 或 "名称 'X' 未定义"，
/// 报错原因和位置都与真实问题无关。本组用例确保报出的是真实原因。
/// </remarks>
public class VMUnsupportedFeatureRetainedTests
{
    private static BytecodeFile Compile(string code)
    {
        var interpreter = new LangInterpreter();
        return new BytecodeCompiler().Compile(interpreter.Build(code));
    }

    [Fact]
    public void TaskApi_BareReference_CanBeStoredAndCalled()
    {
        var output = RunAndCaptureOutput("""
            func work() {
                delayed <- Task.Delay
                await delayed(1)
            }
            work()
            PrintLine("TASK_OK")
            """);

        Assert.Equal("TASK_OK", output);
    }

    [Fact]
    public void AssertApi_UnsupportedMethod_ReportsVmUnsupported()
    {
        var exception = Assert.Throws<VmUnsupportedError>(() =>
        {
            var vm = new VM(Compile("Assert.Bogus(1, 1)"));
            vm.Execute();
        });

        Assert.Contains("Assert.Bogus", exception.Message);
    }

    [Fact]
    public void ThreadApi_CurrentThread_IsSupported()
    {
        var vm = new VM(Compile("value <- Thread.CurrentThread"));
        vm.Execute();

        var value = Assert.IsType<AST.Expression.Value.ThreadLangValue>(vm.GetGlobalVariable("value"));
        Assert.True(value.Id > 0);
    }

    [Fact]
    public void StaticClassMethod_NamedArgument_IsSupported()
    {
        var vm = new VM(Compile("""
            t <- Task.Delay(milliseconds: 1)
            await t
            Assert.Equal(actual: 42, expected: 42)
            """));
        vm.Execute();
    }

    [Fact]
    public void TaskSchedulerApi_BareClassValue_IsSupported()
    {
        var vm = new VM(Compile("""
            ts <- TaskScheduler
            d <- ts.Default
            Assert.NotNull(d)
            """));
        vm.Execute();
    }

    [Fact]
    public void TaskSchedulerProperty_CallThroughClassValue_IsRejected()
    {
        var output = RunAndCaptureOutput("""
            schedulerClass <- TaskScheduler
            try { schedulerClass.Default() } catch e { PrintLine(e.ErrorCode) }
            """);

        Assert.Equal("ATTRIBUTE_ERROR", output);
    }

    /// <summary>
    /// 执行代码并捕获控制台输出
    /// </summary>
    private static string RunAndCaptureOutput(string code)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code);

        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);

        try
        {
            new VM(new BytecodeCompiler().Compile(ast)).Execute();
            return writer.ToString().Trim();
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }








}
