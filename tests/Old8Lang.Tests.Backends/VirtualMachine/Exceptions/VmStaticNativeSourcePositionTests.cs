using Old8Lang.Bytecode;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Exceptions;

/// <summary>静态类方法与内建构造函数的错误位置取自调用指令，保存并重新加载字节码后不变。</summary>
public class VmStaticNativeSourcePositionTests
{
    /// <summary>编号、类名、方法名、合法实参、缺参实参、多参实参；编号与契约用例 ARGS-API-STC 对应。</summary>
    private static readonly (string Id, string Type, string Name, string Valid, string Missing, string Extra)[] Methods =
    [
        ("004", "Task", "WaitAll", "[]", "", "[], 1"),
        ("005", "Task", "WaitAny", "[Task.FromResult(1)]", "", "[Task.FromResult(1)], 1"),
        ("007", "Task", "FromResult", "1", "", "1, 1"),
        ("008", "Task", "FromException", "\"x\"", "", "\"x\", 1"),
        ("015", "Assert", "Equal", "1, 1", "1", "1, 1, \"m\", 1"),
        ("016", "Assert", "NotEqual", "1, 2", "1", "1, 2, \"m\", 1"),
        ("017", "Assert", "True", "true", "", "true, \"m\", 1"),
        ("018", "Assert", "False", "false", "", "false, \"m\", 1"),
        ("019", "Assert", "Null", "null", "", "null, \"m\", 1"),
        ("020", "Assert", "NotNull", "1", "", "1, \"m\", 1"),
        ("021", "Assert", "Greater", "2, 1", "2", "2, 1, \"m\", 1"),
        ("022", "Assert", "GreaterOrEqual", "1, 1", "1", "1, 1, \"m\", 1"),
        ("023", "Assert", "Less", "1, 2", "1", "1, 2, \"m\", 1"),
        ("024", "Assert", "LessOrEqual", "1, 1", "1", "1, 1, \"m\", 1"),
        ("025", "Assert", "Contains", "\"ab\", \"a\"", "\"ab\"", "\"ab\", \"a\", \"m\", 1"),
        ("026", "Assert", "NotContains", "\"ab\", \"c\"", "\"ab\"", "\"ab\", \"c\", \"m\", 1"),
        ("027", "Assert", "StartsWith", "\"ab\", \"a\"", "\"ab\"", "\"ab\", \"a\", \"m\", 1"),
        ("028", "Assert", "EndsWith", "\"ab\", \"b\"", "\"ab\"", "\"ab\", \"b\", \"m\", 1"),
        ("029", "Assert", "Matches", "\"ab\", \"a\"", "\"ab\"", "\"ab\", \"a\", \"m\", 1"),
        ("030", "Assert", "ContainsItem", "[1], 1", "[1]", "[1], 1, \"m\", 1"),
        ("031", "Assert", "NotContainsItem", "[1], 2", "[1]", "[1], 2, \"m\", 1"),
        ("032", "Assert", "Empty", "[]", "", "[], \"m\", 1"),
        ("033", "Assert", "NotEmpty", "[1]", "", "[1], \"m\", 1"),
        ("034", "Assert", "Length", "[1], 1", "[1]", "[1], 1, \"m\", 1"),
        ("035", "Assert", "Throws", "() -> { throw \"x\" }", "", "() -> { throw \"x\" }, \"m\", 1"),
        ("036", "Assert", "NotThrows", "() -> { }", "", "() -> { }, \"m\", 1")
    ];

    public static TheoryData<string, string, bool> ArgumentCountCases()
    {
        var data = new TheoryData<string, string, bool>();
        foreach (var (id, type, name, valid, missing, extra) in Methods)
        foreach (var (kind, arguments) in new[] { ("Missing", missing), ("Extra", extra) })
        foreach (var reload in new[] { false, true })
            data.Add($"ARGS-API-STC-{id}-{name}-{kind}",
                $"{type}.{name}({valid})\nbefore <- 1\n{type}.{name}({arguments})", reload);
        return data;
    }

    [Theory]
    [MemberData(nameof(ArgumentCountCases))]
    public void WrongArgumentCount_ReportsCallPosition(string caseId, string code, bool reload)
    {
        Assert.StartsWith("ARGS-API-STC-", caseId);

        var error = Assert.IsType<ArgumentError>(FailAtLine3(code, reload));

        Assert.Equal("ARGUMENT_ERROR", ((Old8Exception)error).ErrorCode);
        Assert.Null(error.InnerException);
    }

    /// <summary>各条分发路径（专用实现、共用实现、时间类）的参数、类型与断言错误。</summary>
    [Theory]
    [InlineData("Task.Run()", "ARGUMENT_ERROR")]
    [InlineData("Task.Run(1)", "TYPE_ERROR")]
    [InlineData("Task.Retry(1, 1)", "TYPE_ERROR")]
    [InlineData("Task.Factory.StartNew()", "ARGUMENT_ERROR")]
    [InlineData("Task.Delay(\"x\")", "TYPE_ERROR")]
    [InlineData("Thread.Sleep()", "ARGUMENT_ERROR")]
    [InlineData("TimeSpan.FromSeconds(\"x\")", "TYPE_ERROR")]
    [InlineData("DateTime.SetClock()", "ARGUMENT_ERROR")]
    [InlineData("TestRunner.RunTest(\"t\")", "ARGUMENT_ERROR")]
    [InlineData("TestRunner.Each(\"t\")", "ARGUMENT_ERROR")]
    [InlineData("Mock.CreateMock()", "ARGUMENT_ERROR")]
    [InlineData("Assert.Throws(1)", "TYPE_ERROR")]
    [InlineData("Assert.Throws(() -> 1)", "ASSERTION_ERROR")]
    [InlineData("Assert.NotThrows(() -> { throw \"boom\" })", "ASSERTION_ERROR")]
    [InlineData("Assert.True(false)", "ASSERTION_ERROR")]
    [InlineData("Assert.Equal(1, 2)", "ASSERTION_ERROR")]
    [InlineData("Assert.ContainsItem(1, 1)", "TYPE_ERROR")]
    [InlineData("Assert.InstanceOf(1, \"String\")", "ASSERTION_ERROR")]
    [InlineData("CancellationTokenSource(1, 2)", "ARGUMENT_ERROR")]
    [InlineData("CancellationTokenSource(\"x\")", "ARGUMENT_ERROR")]
    [InlineData("TaskCompletionSource(1)", "ARGUMENT_ERROR")]
    public void EveryDispatchPath_ReportsCallPosition(string call, string errorCode)
    {
        foreach (var reload in new[] { false, true })
        {
            var error = FailAtLine3($"zero <- 0\nbefore <- 1\n{call}", reload);

            Assert.Equal(errorCode, error.ErrorCode);
        }
    }

    /// <summary>方法值、静态类值与展开实参经由不同指令到达同一实现。</summary>
    [Theory]
    [InlineData("f <- Assert.Equal\nbefore <- 1\nf(1)")]
    [InlineData("a <- Assert\nbefore <- 1\na.Equal(1)")]
    [InlineData("f <- Assert.Equal\nxs <- [1]\nbefore <- 1\nf(...xs)")]
    [InlineData("a <- Assert\nxs <- [1]\nbefore <- 1\na.Equal(...xs)")]
    public void FirstClassAndSpreadCalls_ReportCallPosition(string code)
    {
        foreach (var reload in new[] { false, true })
        {
            // 失败的调用总在最后一行
            var error = Fail(Prepare(code, reload), code.Split('\n').Length);

            Assert.Equal("ARGUMENT_ERROR", error.ErrorCode);
        }
    }

    [Fact]
    public void SourceFile_IsTakenFromInstruction()
    {
        var file = Prepare("zero <- 0\nbefore <- 1\nAssert.Equal(1)", reload: false);
        foreach (var instruction in file.Functions.SelectMany(function => function.Instructions))
            instruction.SourceFile = "probe.old8";

        Assert.Equal("probe.old8", Fail(file, 3).Position.FileName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CallInsideFunction_ReportsBodyLine(bool reload)
    {
        var error = Assert.IsType<ArgumentError>(Run("""
            func check() {
                Assert.Equal(1)
            }
            check()
            """, reload).Error);

        Assert.Equal(2, error.Position.Line);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void NestedCallbackError_KeepsBodyLine(bool reload)
    {
        // 内层断言失败由 Assert.Throws 原样抛出，不能改写成外层调用的位置
        var assertion = Assert.IsType<AssertionError>(Run("""
            before <- 1
            Assert.Throws(() -> {
                Assert.True(false)
            })
            """, reload).Error);
        var argument = Assert.IsType<ArgumentError>(Run("""
            task <- Task.Run(() -> {
                Assert.Equal(1)
            })
            await task
            """, reload).Error);

        Assert.Equal(3, assertion.Position.Line);
        Assert.Equal(2, argument.Position.Line);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CancelledRetry_IsCancellationAtCall(bool reload)
    {
        var error = Assert.IsType<OperationCancelledError>(Run("""
            cts <- CancellationTokenSource()
            cts.Cancel()
            await Task.Retry(() -> Task.FromResult(1), 2, 0, (e) -> true, cts.Token)
            """, reload).Error);

        Assert.Equal(3, error.Position.Line);
    }

    // 以下用例在修复前后结果相同，防止位置传递影响已有行为。

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingInstructionPosition_StaysUnknown(bool reload)
    {
        var file = Prepare("before <- 1\nAssert.Equal(1)", reload: false);
        foreach (var instruction in file.Functions.SelectMany(function => function.Instructions))
            instruction.WithDebugInfo(null, null);

        var error = Assert.IsType<ArgumentError>(Run(reload ? Reload(file) : file).Error);

        Assert.Equal((0, 0, (string?)null), (error.Position.Line, error.Position.Column, error.Position.FileName));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HostCause_IsKeptForMethodValue(bool reload)
    {
        var error = FailAtLine3("f <- Task.Delay\nbefore <- 1\nf(-5)", reload);

        Assert.Equal("ARGUMENT_ERROR", error.ErrorCode);
        Assert.IsType<ArgumentOutOfRangeException>(error.InnerException);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CallbackRuntimeError_KeepsTypeAndBodyLine(bool reload)
    {
        var error = Assert.IsType<ZeroDivisionError>(Run("""
            task <- Task.Run(() -> {
                return 1 / 0
            })
            await task
            """, reload).Error);

        Assert.Equal(2, error.Position.Line);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RawThrow_KeepsOriginalValueAcrossTask(bool reload)
    {
        var (vm, error) = Run("""
            async func fail():int {
                throw "raw"
            }
            same <- 0
            try {
                await Task.WhenAll({fail()})
            } catch e {
                if e == "raw" {
                    same <- 1
                }
            }
            """, reload);

        Assert.Null(error);
        AssertGlobal(vm, "same", "1");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedStaticCalls_LeaveCallerStackIntact(bool reload)
    {
        var (vm, error) = Run("""
            func run():int {
                count <- 0
                try {
                    Assert.Throws(1)
                } catch e {
                    count <- count + 1
                }
                Assert.Throws(() -> {
                    throw "boom"
                })
                return count + 41
            }
            result <- 1 + run()
            """, reload);

        Assert.Null(error);
        AssertGlobal(vm, "result", "43");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ValidCalls_StillSucceed(bool reload)
    {
        var (vm, error) = Run("""
            f <- Assert.Equal
            f(1, 1)
            xs <- [2, 2]
            f(...xs)
            a <- Assert
            a.Equal(...xs)
            cts <- CancellationTokenSource()
            tcs <- TaskCompletionSource()
            tcs.SetResult(42)
            result <- await tcs.Task
            """, reload);

        Assert.Null(error);
        AssertGlobal(vm, "result", "42");
    }

    /// <summary>静态类值作接收者与取消源构造时，宿主拒绝的实参同样转换为带调用位置的参数错误。</summary>
    [Theory]
    [InlineData("t <- Task\nbefore <- 1\nt.Delay(-5)", false)]
    [InlineData("t <- Task\nbefore <- 1\nt.Delay(-5)", true)]
    [InlineData("t <- Task\nbefore <- 1\nt.Delay(...[-5])", false)]
    [InlineData("t <- Task\nbefore <- 1\nt.Delay(...[-5])", true)]
    [InlineData("zero <- 0\nbefore <- 1\nCancellationTokenSource(-5)", false)]
    [InlineData("zero <- 0\nbefore <- 1\nCancellationTokenSource(-5)", true)]
    public void HostRejectedArgument_IsArgumentErrorAtCall(string code, bool reload)
    {
        var error = FailAtLine3(code, reload);

        Assert.Equal("ARGUMENT_ERROR", error.ErrorCode);
        Assert.IsType<ArgumentOutOfRangeException>(error.InnerException);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BoundaryDelays_AreAccepted(bool reload)
    {
        var (vm, error) = Run("""
            cts <- CancellationTokenSource(-1)
            result <- 1
            if cts.Token.IsCancellationRequested {
                result <- 0
            }
            t <- Task
            await t.Delay(0)
            """, reload);

        Assert.Null(error);
        AssertGlobal(vm, "result", "1");
    }

    private static Old8Exception FailAtLine3(string code, bool reload) => Fail(Prepare(code, reload), 3);

    /// <summary>执行到指定行的调用失败；错误位置须与该行最后一条调用指令一致。</summary>
    private static Old8Exception Fail(BytecodeFile file, int line)
    {
        var call = file.Functions[file.EntryPointIndex].Instructions.Last(instruction =>
            instruction.LineNumber == line && instruction.OpCode is OpCode.Call or OpCode.CallNative
                or OpCode.CallDynamic or OpCode.CallMethod or OpCode.CallSpread);

        var (vm, exception) = Run(file);

        AssertGlobal(vm, "before", "1");
        var error = Assert.IsType<Old8Exception>(exception, exactMatch: false);
        Assert.Equal((line, call.ColumnNumber ?? 0, call.SourceFile),
            (error.Position.Line, error.Position.Column, error.Position.FileName));
        return error;
    }

    private static void AssertGlobal(VM vm, string name, string expected) =>
        Assert.Equal(expected, vm.GetGlobalVariable(name)?.ToString());

    private static (VM Vm, Exception? Error) Run(string code, bool reload) => Run(Prepare(code, reload));

    private static (VM Vm, Exception? Error) Run(BytecodeFile file)
    {
        var vm = new VM(file);
        return (vm, Record.Exception(() => vm.Execute()));
    }

    private static BytecodeFile Prepare(string code, bool reload)
    {
        var file = CompileHelper.CompileToBytecode(code);
        return reload ? Reload(file) : file;
    }

    private static BytecodeFile Reload(BytecodeFile file)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        file.WriteTo(writer);
        writer.Flush();
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        return BytecodeFile.ReadFrom(reader);
    }
}
