using Old8Lang.Bytecode.Debugger;
using Old8Lang.Tests.Backends.VirtualMachine;
using VmMachine = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Backends.VirtualMachine.Debugger;

/// <summary>
/// 调试器变量读取回归：剩余解构目标与结构模式绑定必须能在暂停帧里按源码名读取。
/// </summary>
public class BindingsDebugVariableReadTests
{
    private const string Code = """
        func demo() {
            values <- [1, 2, 3];
            [head, ..tail] <- values
            r <- match values {
                case [x, ..rest] -> x +
                    Len(rest)
                case _ -> 0
            }
            PrintLine((r + Len(tail)).ToStr())
        }
        demo()
        """;

    [Fact]
    public void PausedFrames_ExposeRestAndStructuralBindings()
    {
        var bytecode = CompileHelper.CompileToBytecode(Code);
        var vm = new VmMachine(bytecode);
        var debugger = new VMDebugger(bytecode.DebugInfo);
        debugger.Start();
        vm.Debugger = debugger;

        var snapshots = new List<IReadOnlyDictionary<string, object?>>();
        vm.DebugPaused = (machine, _, _) =>
        {
            foreach (var liveFrame in machine.GetLiveCallStackFrames())
            {
                snapshots.Add(VmMachine.GetFrameVariables(liveFrame));
            }

            debugger.Continue();
        };

        // 第 6 行：case 结果表达式内，结构模式绑定已发布
        Assert.NotEmpty(vm.AddBreakpointsAtLine(6));
        // 第 9 行：match 之后，剩余解构目标已写入
        Assert.NotEmpty(vm.AddBreakpointsAtLine(9));
        vm.Execute();

        Assert.Contains(snapshots, vars =>
            vars.TryGetValue("x", out var x) && x?.ToString() == "1");
        Assert.Contains(snapshots, vars =>
            vars.TryGetValue("rest", out var rest) && rest is not null);
        Assert.Contains(snapshots, vars =>
            vars.TryGetValue("head", out var head) && head?.ToString() == "1");
        Assert.Contains(snapshots, vars =>
            vars.TryGetValue("tail", out var tail) && tail is not null);
    }
}
