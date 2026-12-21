using Old8Lang.Bytecode.Debugger;
using VmMachine = Old8Lang.Bytecode.VM.VirtualMachine;
using Old8Lang.Tests.Backends.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Debugger;

/// <summary>
/// VMDebugger 的命中次数条件与 logpoint 行为（不依赖 DAP 协议）。
/// </summary>
public class VMDebuggerTests
{
    [Theory]
    [InlineData("3", 3, true)]
    [InlineData("3", 2, false)]
    [InlineData("%2", 4, true)]
    [InlineData("%2", 3, false)]
    [InlineData(">=2", 2, true)]
    [InlineData(">2", 2, false)]
    [InlineData("<=1", 1, true)]
    [InlineData("==2", 2, true)]
    [InlineData("!=2", 3, true)]
    [InlineData(null, 1, true)]
    [InlineData("", 1, true)]
    public void MatchesHitCondition_HandlesCommonForms(string? hitCondition, int hitCount, bool expected)
    {
        Assert.Equal(expected, VMDebugger.MatchesHitCondition(hitCondition, hitCount));
    }

    [Fact]
    public void LogMessageBreakpoint_LogsWithoutPausing()
    {
        var debugger = new VMDebugger();
        debugger.Start();
        var messages = new List<string>();
        debugger.LogMessageSink = messages.Add;

        debugger.AddFunctionBreakpoint("loop", 0, condition: null, line: 3,
            hitCondition: null, logMessage: "i hit");

        Assert.Equal(false, debugger.ShouldPauseBeforeInstruction("loop", 0, 3));
        Assert.Equal([ "i hit" ], messages);

        // 命中两次就输出两次，且始终不暂停
        Assert.Equal(false, debugger.ShouldPauseBeforeInstruction("loop", 0, 3));
        Assert.Equal(2, messages.Count);
    }

    [Theory]
    [InlineData("try {\n    throw \"boom\"\n} catch (e) {\n    PrintLine(e)\n}\n", true)]
    [InlineData("throw \"fatal\"\n", false)]
    public void ExceptionBreakpointPausesAtThrow_BothDispatchPaths(string code, bool caught)
    {
        var bytecode = CompileHelper.CompileToBytecode(code);
        var vm = new VmMachine(bytecode);
        var debugger = new VMDebugger(bytecode.DebugInfo);
        debugger.Start();
        debugger.StopOnCaughtExceptions = caught;
        debugger.StopOnUncaughtExceptions = !caught;
        vm.Debugger = debugger;

        var paused = 0;
        vm.DebugPaused = (_, _, _) =>
        {
            paused++;
            debugger.Continue();
        };

        if (caught)
        {
            vm.Execute();
        }
        else
        {
            Assert.Throws<Old8Lang.Bytecode.VM.VmException>(() => vm.Execute());
        }

        Assert.Equal(1, paused);
    }

    [Fact]
    public void HitCondition_DoesNotPauseOnNonMatchingHits()
    {
        var debugger = new VMDebugger();
        debugger.Start();
        debugger.AddFunctionBreakpoint("loop", 0, condition: null, line: 3, hitCondition: "2");

        Assert.Equal(false, debugger.ShouldPauseBeforeInstruction("loop", 0, 3)); // 第 1 次
        Assert.Equal(true, debugger.ShouldPauseBeforeInstruction("loop", 0, 3));  // 第 2 次
        debugger.Continue();
        Assert.Equal(false, debugger.ShouldPauseBeforeInstruction("loop", 0, 3)); // 第 3 次
    }
}
