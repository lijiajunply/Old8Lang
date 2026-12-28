using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Runtime;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private readonly ConditionalWeakTable<Exception, CustomError> _awaitCatchProjections = new();

    private LangValueType AwaitLanguageTask(TaskLangValue task, CancellationToken waitToken,
        bool uncancellable, CallFrame frame)
    {
        var ordinaryWait = !waitToken.CanBeCanceled && !task.CancellationToken.CanBeCanceled;
        if (ordinaryWait)
        {
            // Wait on the underlying task before entering AwaitAsync: its inner await captures
            // SynchronizationContext when incomplete, while this VM blocks the calling thread.
            // Only wait for completion here. AwaitAsync below classifies faults and cancellation.
            ((Task)task.Task).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing).GetAwaiter().GetResult();
        }

        try
        {
            return task.AwaitAsync(waitToken).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException failure) when (ordinaryWait && task.Task.IsCanceled)
        {
            // AwaitAsync already applies host and WhenAll cancellation mappings. Keep the actual
            // cancellation through unwinding and exits; only a user catch-all binding projects it.
            if (!uncancellable && !frame.Function.IsAsync && !task.IsHostTask && !task.IsWhenAllComposition)
                _awaitCatchProjections.GetValue(failure,
                    error => new CustomError(task, error.Message) { AwaitedFailure = error });
            throw;
        }
        catch (Exception failure) when (ordinaryWait &&
            (failure is VmException thrown && !IsLanguageErrorValue(thrown.Value) ||
             failure is not (OperationCanceledException or Old8Exception or ILanguageThrow)))
        {
            // Preserve the established direct-await projection without changing the task payload.
            return task.Await();
        }
    }
}
