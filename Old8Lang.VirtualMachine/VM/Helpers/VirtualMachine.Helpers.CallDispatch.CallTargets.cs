using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private void InvokeResolvedFunction(FunctionMetadata function, object?[] args,
        ClosureEnvironment? closureEnvironment, ConstantPool? closureConstantPool)
    {
        if (function.IsGenerator)
        {
            PushGeneratorForFunction(function, args, closureConstantPool, closureEnvironment);
            return;
        }

        if (function.IsAsync)
        {
            StartAsyncFunctionTask(function, args, closureEnvironment, closureConstantPool);
            return;
        }

        if (closureEnvironment != null)
        {
            CallClosureFunction(function, args, closureEnvironment, closureConstantPool);
        }
        else
        {
            CallFunction(function, args, ResolveConstantPool(function, closureConstantPool));
        }
    }

    private void StartAsyncFunctionTask(
        FunctionMetadata function,
        object?[] args,
        ClosureEnvironment? closureEnvironment,
        ConstantPool? closureConstantPool)
    {
        if (_asyncExecutionMode)
        {
            var asyncTask = CreateAsyncFunctionTask(function, args, closureEnvironment, closureConstantPool);
            var asyncTaskValue = new TaskLangValue(asyncTask);
            Old8Lang.Execution.StructuredConcurrencyRuntime.RegisterTask(asyncTaskValue);
            Stack.PushRef(asyncTaskValue);
            return;
        }

        _globalsState.IsConcurrent = true;
        var resolvedConstantPool = ResolveConstantPool(function, closureConstantPool);

        // eager 启动：异步函数体在专用线程上立即开始，发起调用的线程等到
        // 「同步段结束」——首次真正阻塞的等待点或执行体完成——再继续。
        // 这样同步段副作用先于调用返回可见；已完成目标的 await 不视为挂起点。
        var scopeCancellationToken = Old8Lang.Execution.StructuredConcurrencyRuntime.CurrentScopeToken;
        var startupSignal = new AsyncStartupSignal();
        var completion = new TaskCompletionSource<LangValueType>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var executionThread = new Thread(() =>
        {
            using var taskTokenScope = Old8Lang.Execution.StructuredConcurrencyRuntime.EnterTask(scopeCancellationToken);
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            using var inheritedScopeGuard = Old8Lang.Execution.StructuredConcurrencyRuntime.SuppressInheritedScope();
            // 工作线程上的语言执行与主执行入口同样处于宿主作用域内，
            // 等待失败的语言异常才能按业务错误原样透传给上层 catch，而不是被压成 CustomError。
            using var hostScope = LangErrorRuntime.BeginHostScope();
            // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
            AsyncStartupContext.Active = startupSignal;
            try
            {
                var asyncVm = CreateWorkerVirtualMachine();
                asyncVm.StructuredCancellationToken = scopeCancellationToken;
                var result = closureEnvironment != null
                    ? asyncVm.ExecuteClosureAndGetResult(function, args, closureEnvironment, resolvedConstantPool)
                    : asyncVm.ExecuteFunctionAndGetResult(function, args, resolvedConstantPool);
                completion.SetResult(asyncVm.ConvertResultToLangValue(result));
            }
            catch (OperationCanceledException) when (scopeCancellationToken.IsCancellationRequested)
            {
                completion.SetCanceled(scopeCancellationToken);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                completion.SetException(NormalizeAsyncTaskException(ex));
            }
            finally
            {
                // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                startupSignal.Signal();
                AsyncStartupContext.Active = null;
            }
        })
        {
            IsBackground = true,
            Name = "old8lang-async"
        };

        executionThread.Start();
        startupSignal.WaitUntilStarted();
        startupSignal.Dispose();

        var taskLangValue = new TaskLangValue(completion.Task);
        Old8Lang.Execution.StructuredConcurrencyRuntime.RegisterTask(taskLangValue);
        Stack.PushRef(taskLangValue);
    }

    private Exception NormalizeAsyncTaskException(Exception ex)
    {
        NoteRawTaskPayload(ex);
        if (ex is not VmException vmException)
            return ex;

        // 语言错误对象与业务异常按共享记录跨任务传播；原始载荷连同抛出记录原样传播。
        switch (vmException.Value)
        {
            case ErrorLangValue error:
                // 快路径 throw 的发出点位置登记在本任务线程上，跨任务前先并入载荷
                LangErrorBridge.FoldPendingVmThrowPosition(error);
                return error.EnsureException();
            case Old8Exception old8:
                return old8;
            case { } business when BusinessErrorRuntime.GetState(business) is not null:
                var capture = LangErrorBridge.GetErrorCapture(business);
                if (capture is not null)
                    return new LangThrownException(business,
                        new ErrorLangValue(capture.Body, capture.Record), capture);
                return ex;
            default:
            {
                // 原始载荷（字符串、集合、null 等）跨任务后仍按原值绑定，不能退化成 CustomError。
                var info = ex.Data[TaskWhenAllCollector.TaskPayloadDataKey] as TaskPayloadInfo;
                var payload = info?.Payload ?? ToStaticClassArgument(vmException.Value);
                var rawCapture = info?.Capture ??
                                 LangErrorRuntime.CreateRawThrowDiagnostic(payload, new SourcePosition());
                var thrown = vmException.Value is null
                    ? new LangThrownException(payload, rawCapture)
                    : new LangThrownException(vmException.Value, payload, rawCapture);
                foreach (System.Collections.DictionaryEntry entry in ex.Data)
                    thrown.Data[entry.Key] = entry.Value;
                return thrown;
            }
        }
    }

    private void NoteRawTaskPayload(Exception ex)
    {
        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            if (current is not VmException vmException)
                continue;

            var raw = vmException.Value;
            var payload = ToStaticClassArgument(raw);
            // 结构错误与业务异常已有自己的跨任务载体；只有原始载荷需要在这里保留抛出点。
            var capture = raw is ErrorLangValue or Old8Exception ||
                          (raw is not null && BusinessErrorRuntime.GetState(raw) is not null)
                ? null
                : LangErrorBridge.CaptureVmException(raw, new SourcePosition());
            current.Data[TaskWhenAllCollector.TaskPayloadDataKey] = new TaskPayloadInfo(payload, capture);
        }
    }

    private void PushGeneratorForFunction(FunctionMetadata function, object?[] args,
        ConstantPool? closureConstantPool = null, ClosureEnvironment? closureEnvironment = null)
    {
        var resolvedPool = ResolveConstantPool(function, closureConstantPool);
        if (function.IsAsync)
        {
            var asyncGeneratorId = _nextAsyncGeneratorId++;
            _asyncGenerators[asyncGeneratorId] = new AsyncGeneratorState(function, args)
            {
                ConstantPool = resolvedPool,
                ClosureEnvironment = closureEnvironment
            };
            Stack.PushRef(new BytecodeAsyncGeneratorLangValue(asyncGeneratorId, this));
            return;
        }

        var generatorId = _nextGeneratorId++;
        _generators[generatorId] = new GeneratorState(function, args)
        {
            ConstantPool = resolvedPool,
            ClosureEnvironment = closureEnvironment
        };
        Stack.PushRef(new BytecodeGeneratorLangValue(generatorId, this));
    }

}
