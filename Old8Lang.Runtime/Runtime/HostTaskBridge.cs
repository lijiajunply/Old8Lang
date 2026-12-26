using System.Collections.Concurrent;
using System.Reflection;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Runtime;

/// <summary>
/// 宿主异步方法的统一边界：调用得到任务，只有显式 <c>await</c> 才取得结果或失败原因。
/// </summary>
public static class HostTaskBridge
{
    private static readonly ConcurrentDictionary<Type, PropertyInfo?> ResultProperties = new();

    /// <summary>转换宿主方法的返回值：任务保持未等待状态，其余沿用普通值转换。</summary>
    public static LangValueType ConvertResult(object? result, SourcePosition position) =>
        result is Task task
            ? new TaskLangValue(ProjectAsync(task, position), CancellationToken.None, position) { IsHostTask = true }
            : LangValueType.ObjToValue(result);

    /// <summary>读取已成功完成的任务结果；非泛型任务没有结果，返回语言的“无值”。</summary>
    public static object? ReadResult(Task task)
    {
        // async Task 方法在运行期是 Task<VoidTaskResult> 的派生类，不能只按是否泛型判断。
        var property = ResultProperties.GetOrAdd(task.GetType(), static type => type.GetProperty("Result"));
        return property is null || property.PropertyType.Name == "VoidTaskResult"
            ? VoidLangValue.Instance
            : property.GetValue(task);
    }

    /// <summary>
    /// 把任务失败转换为可捕获的语言异常，保留原始类型名与消息；语言异常和语言抛出值原样返回。
    /// </summary>
    public static Exception TranslateFault(Exception exception, SourcePosition position)
    {
        if (exception is Old8Exception or ILanguageThrow) return exception;

        var capture = LangErrorRuntime.CaptureException(exception, position);
        return new ErrorLangValue(capture.Body, capture.Record).EnsureException(position);
    }

    /// <summary>宿主任务自身取消或超时是可捕获的失败；脚本令牌触发的取消不在此转换，仍原样传播。</summary>
    internal static void ThrowIfOwnCancellation(TaskLangValue value, OperationCanceledException exception,
        CancellationToken scriptToken)
    {
        if (value is { IsHostTask: true, Task.IsCanceled: true } && !scriptToken.IsCancellationRequested)
            throw TranslateFault(exception, value.Position);
    }

    // 宿主任务自身的取消（含超时）保留取消状态，供 WhenAll、WhenAny 识别；直接 await 时由 ThrowIfOwnCancellation 转换。
    private static async Task<LangValueType> ProjectAsync(Task task, SourcePosition position)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw TranslateFault(exception, position);
        }

        return LangValueType.ObjToValue(ReadResult(task), position);
    }
}
