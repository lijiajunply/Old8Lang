using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 虚拟机任务失败时携带的原始载荷与抛出记录，按槽位交给 WhenAll 收集器。
/// </summary>
public sealed class TaskPayloadInfo
{
    public TaskPayloadInfo(LangValueType payload, CapturedLangError? capture)
    {
        Payload = payload;
        Capture = capture;
    }

    public LangValueType Payload { get; }

    public CapturedLangError? Capture { get; }
}

/// <summary>
/// Task.WhenAll 的共享收集器：输入只枚举一次，结果与错误都按输入槽位读取，
/// 完成时间不参与交付次序。
/// </summary>
internal static class TaskWhenAllCollector
{
    /// <summary>
    /// 虚拟机把裸载荷抛出包在 VmException 里，任务收尾时把原始语言值登记在异常的 Data 上，
    /// 供 WhenAll 收集器按各槽位自身的记录还原载荷；直接 await 的旧包装保持不变。
    /// </summary>
    internal const string TaskPayloadDataKey = "Old8Lang.Task.WhenAll.Payload";

    private static readonly ConcurrentDictionary<Type, PropertyInfo?> ResultProperties = new();
    private static readonly ConditionalWeakTable<Task, object> WhenAllTasks = new();

    /// <summary>
    /// 登记一个由 WhenAll 组合（或其回调链）产生的任务，供 await 时区分组合取消与普通宿主取消。
    /// </summary>
    internal static void MarkWhenAllComposition(Task task) => WhenAllTasks.AddOrUpdate(task, task);

    /// <summary>
    /// 判断任务是否由 WhenAll 组合（或其回调链）产生。仅这些任务把取消映射成语言错误。
    /// </summary>
    internal static bool IsWhenAllComposition(Task task) => WhenAllTasks.TryGetValue(task, out _);

    /// <summary>
    /// 由组合任务派生的回调任务继承组合标记，使后续 await/链式调用继续使用语言取消语义。
    /// </summary>
    internal static void MarkDerivedWhenAllComposition(Task source, Task derived)
    {
        if (IsWhenAllComposition(source))
            MarkWhenAllComposition(derived);
    }

    /// <summary>
    /// 把 WhenAll 实参转成任务槽位。允许语言任务与原生任务混排；重复引用按多个槽位保留。
    /// </summary>
    internal static List<Task> MaterializeSlots(IEnumerable items, string operation)
    {
        var slots = new List<Task>();
        foreach (var item in items)
        {
            switch (item)
            {
                case Task task:
                    slots.Add(task);
                    break;
                case TaskLangValue langTask:
                    slots.Add(langTask.Task);
                    break;
                default:
                    throw new InvalidOperationError(new SourcePosition(),
                        $"{operation} 集合元素必须是 Task，实际类型: {item?.GetType().Name ?? "null"}");
            }
        }

        return slots;
    }

    /// <summary>
    /// 等待全部槽位结束，再按输入顺序收集结果或失败。
    /// 全成功返回 <paramref name="buildSuccess"/> 的结果；零失败且有取消时保持任务取消状态；
    /// 单失败原样传播；多失败抛出一个 AggregateError。
    /// </summary>
    internal static Task<T> Collect<T>(
        IReadOnlyList<Task> slots,
        Func<object?[], T> buildSuccess,
        SourcePosition position)
    {
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var all = System.Threading.Tasks.Task.WhenAll(slots);
        all.ContinueWith(_ =>
        {
            var results = new List<object?>(slots.Count);
            var failures = new List<Exception>();
            var canceled = 0;
            foreach (var slot in slots)
            {
                if (slot.IsCanceled)
                {
                    canceled++;
                    continue;
                }

                if (slot.IsFaulted)
                {
                    failures.Add(Unwrap(slot.Exception));
                    continue;
                }

                results.Add(ReadResult(slot));
            }

            if (failures.Count == 0)
            {
                if (canceled > 0)
                    completion.TrySetCanceled();
                else
                    completion.TrySetResult(buildSuccess(results.ToArray()));
                return;
            }

            if (failures.Count == 1)
                completion.TrySetException(NormalizeFailure(failures[0], position));
            else
                completion.TrySetException(CreateAggregateFailure(failures, position));
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        MarkWhenAllComposition(completion.Task);
        return completion.Task;
    }

    /// <summary>
    /// 单失败：语言异常与原始值载体原样传播，其余宿主失败落成语言错误。
    /// </summary>
    internal static Exception NormalizeFailure(Exception exception, SourcePosition position)
    {
        exception = Unwrap(exception);
        if (exception.Data[TaskPayloadDataKey] is TaskPayloadInfo payloadInfo)
            return new LangThrownException(payloadInfo.Payload, payloadInfo.Capture);
        if (exception.Data[TaskPayloadDataKey] is LangValueType payload)
            return new LangThrownException(payload);

        // 宿主任意 .NET 异常先按语言映射归一（如除零 → ZeroDivisionError），
        // 再决定是否落成通用语言错误。
        exception = ExceptionWrapper.ToLanguageError(exception);
        return exception switch
        {
            Old8Exception => exception,
            LangThrownException => exception,
            _ => new CustomError(new VoidLangValue(position), exception.Message)
        };
    }

    private static Exception Unwrap(Exception? exception)
    {
        while (exception is not null)
        {
            if (exception is TargetInvocationException { InnerException: { } reflectionInner })
            {
                exception = reflectionInner;
                continue;
            }

            if (exception is AggregateException { InnerExceptions.Count: 1 } single)
            {
                exception = single.InnerExceptions[0];
                continue;
            }

            break;
        }

        return exception ?? new InvalidOperationError(new SourcePosition(), "任务失败但没有异常记录");
    }

    private static LangErrorException CreateAggregateFailure(IReadOnlyList<Exception> failures, SourcePosition position)
    {
        var body = new LangErrorBody(
            LangErrorTypes.AggregateErrorName,
            $"Task.WhenAll 有 {failures.Count} 个任务失败",
            LangErrorTypes.GetDefaultCode(LangErrorTypes.AggregateErrorName));
        foreach (var failure in failures)
        {
            var normalized = NormalizeFailure(failure, position);
            var capture = normalized switch
            {
                LangThrownException thrown => thrown.GetOrCreateDiagnostic(position),
                Old8Exception old8 => LangErrorRuntime.FromException(old8),
                _ => LangErrorRuntime.FromException(normalized)
            };
            body.AddError(capture.Body, capture.Record);
        }

        return LangErrorRuntime.ThrowLanguageError(body, position);
    }

    private static object? ReadResult(Task task)
    {
        var type = task.GetType();
        if (!type.IsGenericType)
            return VoidLangValue.Instance;

        var property = ResultProperties.GetOrAdd(type, static t => t.GetProperty("Result"));
        return property?.GetValue(task);
    }
}