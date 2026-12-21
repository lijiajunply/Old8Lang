using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 静态类方法命名参数、Mock 验证错误与 Task 故障传播的跨模式契约（批次 14）。
/// </summary>
[Collection("Sequential")]
public class StaticClassNamedArgumentTests
{
    private static string Capture(Action action)
    {
        var originalOut = TestOutput.Out;
        using var writer = new StringWriter();
        TestOutput.SetOut(writer);
        try
        {
            action();
            return writer.ToString().Trim().Replace("\r\n", "\n");
        }
        finally
        {
            TestOutput.SetOut(originalOut);
        }
    }

    private static string RunInterpreter(string code) => Capture(() =>
    {
        var interpreter = new LangInterpreter();
        interpreter.Build(code).Run(interpreter.Manager);
    });

    private static string RunVm(string code) => Capture(() =>
    {
        var bytecode = new BytecodeCompiler().Compile(new LangInterpreter().Build(code));
        new VM(bytecode).Execute();
    });

    private static string RunIl(string code)
    {
        var ilInterp = new LangInterpreter();
        var compiled = Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp);
        return Capture(() => compiled());
    }

    [Fact]
    public void NamedArguments_WorkInAllThreeModes()
    {
        const string code = """
            Assert.Equal(expected: 2, actual: 1 + 1)
            Assert.True(condition: true, message: "c")
            Task.WaitAll(tasks: [Task.Completed()])
            r <- Task.FromResult(result: 7)
            PrintLine("task=" + r.Await().ToStr())
            Thread.Sleep(milliseconds: 1)
            tr <- TestRunner.Describe(suiteName: "s", suiteSetup: () -> {
                TestRunner.It(testName: "t", testAction: () -> {})
            })
            PrintLine("tr=" + TestRunner.GetSuiteCount().ToStr() + "/" + TestRunner.GetTestCount().ToStr())
            TestRunner.Clear()
            """;
        const string expected = "task=7\ntr=1/1";

        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void NamedArguments_PositionalCallsUnaffected()
    {
        const string code = """
            Assert.Equal(1, 1)
            TestRunner.Clear()
            tr <- TestRunner.Describe("s", () -> {
                TestRunner.It("t", () -> {})
            })
            PrintLine("tr=" + TestRunner.GetSuiteCount().ToStr() + "/" + TestRunner.GetTestCount().ToStr())
            TestRunner.Clear()
            """;
        const string expected = "tr=1/1";

        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void MissingNamedArgument_RejectedAsArgumentError()
    {
        const string code = "Assert.Equal(actual: 1)";

        var interpreterError = Assert.Throws<ArgumentError>(() => RunInterpreter(code));
        Assert.Contains("expected", interpreterError.Message);

        var ilError = Assert.Throws<ArgumentError>(() =>
        {
            var ilInterp = new LangInterpreter();
            Old8Lang.Compiler.Compiler.Compile(ilInterp.Build(code), "test", ilInterp);
        });
        Assert.Contains("expected", ilError.Message);

        var vmError = Assert.Throws<ArgumentError>(() =>
            new BytecodeCompiler().Compile(new LangInterpreter().Build(code)));
        Assert.Contains("expected", vmError.Message);
    }

    [Fact]
    public void UnknownNamedArgument_RejectedAsArgumentError()
    {
        const string code = "Assert.Equal(expected: 1, actual: 1, nope: 2)";

        Assert.Throws<ArgumentError>(() => RunInterpreter(code));
        Assert.Throws<ArgumentError>(() => RunVm(code));
    }

    [Fact]
    public void MockNamedArgumentsAndInstanceCall_DispatchInInterpreterAndVm()
    {
        const string code = """
            m <- Mock.CreateMock(name: "m")
            m.Call("foo", 1, 2)
            Mock.VerifyCallCount(mock: m, methodName: "foo", expectedCount: 1)
            Mock.PrintCalls(mock: m, methodName: "foo")
            PrintLine("calls=" + m.GetCallCount("foo").ToStr())
            """;

        // Mock 静态类在 IL 尚无实现（既有缺口），此处只覆盖解释器与虚拟机。
        var interpreterOutput = RunInterpreter(code);
        var vmOutput = RunVm(code);

        Assert.Contains("[1] (1, 2)", interpreterOutput);
        Assert.Equal(interpreterOutput, vmOutput);
        Assert.EndsWith("calls=1", interpreterOutput);
    }

    [Fact]
    public void MockVerificationFailure_IsCatchableAssertionError_InInterpreterAndVm()
    {
        const string code = """
            m <- Mock.CreateMock(name: "m")
            try {
                Mock.VerifyCalled(mock: m, methodName: "foo")
            } catch (e) {
                PrintLine("verify=" + e.ErrorCode)
            }
            """;
        const string expected = "verify=ASSERTION_ERROR";

        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunVm(code));
    }

    [Fact]
    public void TaskWaitAllFault_IsCatchableRuntimeError_InAllThreeModes()
    {
        const string code = """
            try {
                Task.WaitAll([Task.FromException("e1")])
            } catch (e) {
                PrintLine("caught")
            }
            PrintLine("done")
            """;
        const string expected = "caught\ndone";

        Assert.Equal(expected, RunInterpreter(code));
        Assert.Equal(expected, RunIl(code));
        Assert.Equal(expected, RunVm(code));
    }
}
