using Old8Lang.Bytecode;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Xunit;
using VM = Old8Lang.Bytecode.VM.VirtualMachine;

namespace Old8Lang.Tests.Conformance.Language.Migrated.Async;

/// <summary>
/// 批次 46：Task 静态类跨模式契约补齐。
/// <list type="bullet">
/// <item>Task.WhenAny 只含无结果任务时，.Result 与 .Await() 都按 VoidLangValue 处理，
/// 三模式 ToStr() 均为空串（IL 不再返回 null）；</item>
/// <item>裸 Task.Factory 是可打印的语言值，ToStr() 为 TaskFactory（IL 不再把
/// System.Threading.Tasks.TaskFactory 裸交给语言层）；</item>
/// <item>Task.Factory.StartNew 的第二个位置参数在 IL 运行期也校验为 TaskScheduler，
/// 错误码与消息和解释器/VM 一致；命名参数为 scheduler:；</item>
/// <item>经值对象的 f.StartNew 三模式可用，未支持的 f.Run 三模式统一报运行期
/// METHOD_NOT_FOUND_ERROR。</item>
/// </list>
/// </summary>
public class TaskFactoryValueCrossModeTests
{
    private const string ModeInterpreter = "interpreter";
    private const string ModeIl = "il";
    private const string ModeVm = "vm";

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
                    interpreter.Build(code), "task_factory_value", interpreter);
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

    private static string CaptureOutput(string code, string mode)
    {
        var writer = new StringWriter();
        var original = TestOutput.Out;
        TestOutput.SetOut(writer);
        try
        {
            Execute(code, mode);
        }
        finally
        {
            TestOutput.SetOut(original);
        }

        return writer.ToString();
    }

    private static string CaptureNormalizedOutput(string code, string mode)
    {
        var output = CaptureOutput(code, mode).Replace("\r\n", "\n").Replace('\r', '\n');
        return string.Join("\n", output.Split('\n')
            .Where(line => !line.StartsWith("[编译信息]", StringComparison.Ordinal)
                           && !line.StartsWith("[DEBUG]", StringComparison.Ordinal)));
    }

    [Fact]
    public void WhenAnyWithoutResultTask_ResultIsVoidAcrossModes()
    {
        const string code = """
            tw <- Task.WhenAny([Task.Delay(1)])
            PrintLine("any=" + tw.Result.ToStr())
            PrintLine("await=" + tw.Await().ToStr())
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.EndsWith($"any=\nawait=\n", CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void WhenAnyCompletedSource_ResultIsFirstCompletedValueAcrossModes()
    {
        // Fast TCS 先完成、Slow 保持挂起：WhenAny 的结果值必须是 "fast"。
        // IL 曾把 TaskCompletionSource 的 Task<LangValueType> 当成无结果任务，
        // 导致 .Result 退化为 VoidLangValue（ToStr() 为空串）。
        const string code = """
            fastTcs <- TaskCompletionSource()
            slowTcs <- TaskCompletionSource()
            fastTcs.SetResult("fast")
            tw <- Task.WhenAny([fastTcs.Task, slowTcs.Task])
            PrintLine("result=" + tw.Result.ToStr())
            PrintLine("await=" + tw.Await().ToStr())
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.EndsWith($"result=fast\nawait=fast\n", CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void WhenAny_ControlledReverseCompletionAndMultipleCompleted_AllModes()
    {
        const string code = """
            slow <- TaskCompletionSource()
            fast <- TaskCompletionSource()
            wa <- Task.WhenAny([slow.Task, fast.Task])
            PrintLine("pending:" + slow.Task.IsCompleted.ToStr() + ":" + fast.Task.IsCompleted.ToStr())
            fast.SetResult("fast")
            PrintLine("result:" + wa.Result.ToStr())
            PrintLine("remaining:" + slow.Task.IsCompleted.ToStr())
            a <- Task.FromResult("a")
            b <- Task.FromResult("b")
            PrintLine("both:" + Task.WhenAny([a, b]).Result.ToStr())
            """;

        const string expected = """
            pending:false:false
            result:fast
            remaining:false
            both:a
            """;
        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.Equal(expected + "\n", CaptureNormalizedOutput(code, mode).TrimEnd('\n') + "\n");
        }
    }

    [Fact]
    public void WhenAny_EmptyFaultAndCancel_MapsLanguageErrors_AllModes()
    {
        const string code = """
            try {
                r <- Task.WhenAny([])
                PrintLine("empty-ok:" + r.ToStr())
            } catch (e) {
                PrintLine("empty:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Message)
            }
            f <- TaskCompletionSource()
            wf <- Task.WhenAny([f.Task])
            f.SetException("boom")
            try {
                q <- wf.Result
                PrintLine("fault-ok:" + q.ToStr())
            } catch (e) {
                PrintLine("fault:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Message)
            }
            PrintLine("f-completed:" + f.Task.IsCompleted.ToStr() + ":wf-completed:" + wf.IsCompleted.ToStr())
            c <- TaskCompletionSource()
            wc <- Task.WhenAny([c.Task])
            c.SetCanceled()
            try {
                q2 <- wc.Result
                PrintLine("cancel-ok:" + q2.ToStr())
            } catch (e) {
                PrintLine("cancel:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Message)
            }
            PrintLine("c-completed:" + c.Task.IsCompleted.ToStr() + ":wc-completed:" + wc.IsCompleted.ToStr())
            """;

        const string expected = """
            empty:InvalidOperationError:INVALID_OPERATION_ERROR:Task.WhenAny 需要至少一个任务
            fault:CustomError:RUNTIME_ERROR:boom
            f-completed:true:wf-completed:true
            cancel:OperationCancelledError:OPERATION_CANCELLED_ERROR:操作 'Task.WhenAny' 已被取消
            c-completed:true:wc-completed:true
            """;
        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.Equal(expected + "\n", CaptureNormalizedOutput(code, mode).TrimEnd('\n') + "\n");
        }
    }

    [Fact]
    public void WhenAny_FaultAndCancelViaAwait_AllModes()
    {
        const string code = """
            f <- TaskCompletionSource()
            wf <- Task.WhenAny([f.Task])
            f.SetException("boom")
            try {
                await wf
                PrintLine("fault-wrong")
            } catch (e) {
                PrintLine("fault:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Message)
            }
            c <- TaskCompletionSource()
            wc <- Task.WhenAny([c.Task])
            c.SetCanceled()
            try {
                await wc
                PrintLine("cancel-wrong")
            } catch (e) {
                PrintLine("cancel:" + typeof(e).Name + ":" + e.ErrorCode + ":" + e.Message)
            }
            """;

        const string expected = """
            fault:CustomError:RUNTIME_ERROR:boom
            cancel:OperationCancelledError:OPERATION_CANCELLED_ERROR:操作 'Task.WhenAny' 已被取消
            """;
        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.Equal(expected + "\n", CaptureNormalizedOutput(code, mode).TrimEnd('\n') + "\n");
        }
    }

    [Fact]
    public void BareTaskFactory_IsPrintableLanguageValueAcrossModes()
    {
        const string code = """
            f <- Task.Factory
            PrintLine("f=" + f.ToStr())
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.EndsWith($"f=TaskFactory{System.Environment.NewLine}", CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void StartNew_NonSchedulerSecondArgument_ReportsTypeErrorAcrossModes()
    {
        const string code = """
            Task.Factory.StartNew(() -> 5, 42)
            PrintLine("unreachable")
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            var error = CaptureError(code, mode);
            Assert.NotNull(error);
            Assert.Equal("TYPE_ERROR", error.ErrorCode);
            Assert.Equal("类型不匹配: 期望 TaskScheduler，但得到 Int", error.OriginalMessage);
        }
    }

    [Fact]
    public void StartNew_WithSchedulerArgument_WorksAcrossModes()
    {
        const string code = """
            PrintLine("value=" + Task.Factory.StartNew(() -> 5, TaskScheduler.Default).Result.ToStr())
            PrintLine("named=" + Task.Factory.StartNew(action: () -> 6, scheduler: TaskScheduler.Default).Result.ToStr())
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.EndsWith($"value=5\nnamed=6\n", CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void FactoryValueStartNew_WorksAcrossModes()
    {
        const string code = """
            f <- Task.Factory
            PrintLine("plain=" + f.StartNew(() -> 5).Result.ToStr())
            PrintLine("sched=" + f.StartNew(() -> 6, TaskScheduler.Default).Result.ToStr())
            PrintLine("named=" + f.StartNew(action: () -> 7, scheduler: TaskScheduler.Default).Result.ToStr())
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            Assert.EndsWith($"plain=5\nsched=6\nnamed=7\n", CaptureOutput(code, mode));
        }
    }

    [Fact]
    public void FactoryValueMissingMember_ReportsMethodNotFoundAcrossModes()
    {
        const string code = """
            f <- Task.Factory
            f.Run(() -> 1)
            """;

        foreach (var mode in new[] { ModeInterpreter, ModeIl, ModeVm })
        {
            var error = CaptureError(code, mode);
            Assert.NotNull(error);
            Assert.Equal("METHOD_NOT_FOUND_ERROR", error.ErrorCode);
            Assert.Equal("类 'TaskFactoryClass' 中未找到方法 'Run'", error.OriginalMessage);
        }
    }
}
