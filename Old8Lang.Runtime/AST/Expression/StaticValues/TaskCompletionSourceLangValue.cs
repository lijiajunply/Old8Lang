using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.StaticValues;

/// <summary>
/// TaskCompletionSource 值类型
/// 表示一个可以手动控制完成的 Task
/// </summary>
public partial class TaskCompletionSourceLangValue : LangValueType
{
    internal readonly TaskCompletionSource<LangValueType> _tcs;

    /// <summary>
    /// 获取关联的 Task
    /// </summary>
    public TaskLangValue Task
    {
        get
        {
            field ??= new TaskLangValue(_tcs.Task, CancellationToken.None, Position);

            return field;
        }
    }

    /// <summary>
    /// 构造函数
    /// </summary>
    public TaskCompletionSourceLangValue(SourcePosition position = default)
        : base(position)
    {
        // SetResult 不应在调用线程内联执行等待方的续体，否则 IL 异步函数会在 GUI/主线程上串行推进。
        _tcs = new TaskCompletionSource<LangValueType>(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    /// <summary>
    /// 设置任务结果（成功完成）
    /// </summary>
    public bool SetResult(LangValueType result)
    {
        return _tcs.TrySetResult(result);
    }

    /// <summary>
    /// 设置任务异常（失败）
    /// </summary>
    public bool SetException(Exception exception)
    {
        return _tcs.TrySetException(exception);
    }

    /// <summary>
    /// 设置任务为取消状态
    /// </summary>
    public bool SetCanceled()
    {
        return _tcs.TrySetCanceled();
    }

    /// <summary>
    /// 获取底层 TaskCompletionSource 对象
    /// </summary>
    public override object GetValue() => _tcs;

    /// <summary>
    /// 类型字符串表示
    /// </summary>
    public override string TypeToString() => "TaskCompletionSource";

    /// <summary>
    /// 值的字符串表示
    /// </summary>
    public override string ToString()
    {
        var taskStatus = _tcs.Task.Status;
        return $"TaskCompletionSource(Task Status: {taskStatus})";
    }

    /// <summary>
    /// Dot 方法：支持属性访问和方法调用
    /// </summary>
    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        // 处理属性访问
        if (dotExpression is LangId id)
        {
            var propertyName = id.IdName;

            return propertyName switch
            {
                "Task" => Task,
                _ => throw new AttributeError(dotExpression.Position, propertyName, "TaskCompletionSource")
            };
        }

        // 处理方法调用
        if (dotExpression is Instance instance)
        {
            var methodName = instance.Id.IdName;

            return methodName switch
            {
                "SetResult" => CallSetResult(instance.Ids, manager),
                "SetException" => CallSetException(instance.Ids, manager),
                "SetCanceled" => CallSetCanceled(instance.Ids),
                "TrySetResult" => CallTrySetResult(instance.Ids, manager),
                "TrySetException" => CallTrySetException(instance.Ids, manager),
                "TrySetCanceled" => CallTrySetCanceled(instance.Ids),
                _ => throw new AttributeError(instance.Position, methodName, "TaskCompletionSource")
            };
        }

        return base.Dot(dotExpression, manager);
    }

    internal LangValueType CallSetResult(List<LangExpression> args, VariateManager manager)
    {
        if (args.Count != 1)
        {
            throw new ArgumentError(Position, $"SetResult 期望 1 个参数，但提供了 {args.Count} 个");
        }

        var resultValue = args[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        SetResult(resultValue);
        return new VoidLangValue(Position);
    }

    internal LangValueType CallSetException(List<LangExpression> args, VariateManager manager)
    {
        if (args.Count != 1)
        {
            throw new ArgumentError(Position, $"SetException 期望 1 个参数，但提供了 {args.Count} 个");
        }

        var exceptionArg = args[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        string exceptionMessage;

        if (exceptionArg is StringLangValue stringValue)
        {
            exceptionMessage = stringValue.Value;
        }
        else
        {
            exceptionMessage = exceptionArg.ToDisplayString();
        }

        SetException(new Exception(exceptionMessage));
        return new VoidLangValue(Position);
    }

    internal LangValueType CallSetCanceled(List<LangExpression> args)
    {
        if (args.Count != 0)
        {
            throw new ArgumentError(Position, $"SetCanceled 期望 0 个参数，但提供了 {args.Count} 个");
        }

        SetCanceled();
        return new VoidLangValue(Position);
    }

    internal LangValueType CallTrySetResult(List<LangExpression> args, VariateManager manager)
    {
        if (args.Count != 1)
        {
            throw new ArgumentError(Position, $"TrySetResult 期望 1 个参数，但提供了 {args.Count} 个");
        }

        var resultValue = args[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        var success = SetResult(resultValue);
        return new BoolLangValue(success, Position);
    }

    internal LangValueType CallTrySetException(List<LangExpression> args, VariateManager manager)
    {
        if (args.Count != 1)
        {
            throw new ArgumentError(Position, $"TrySetException 期望 1 个参数，但提供了 {args.Count} 个");
        }

        var exceptionArg = args[0].Accept(RuntimeVisitors.CreateInterpreter(manager));
        string exceptionMessage;

        if (exceptionArg is StringLangValue stringValue)
        {
            exceptionMessage = stringValue.Value;
        }
        else
        {
            exceptionMessage = exceptionArg.ToDisplayString();
        }

        var success = SetException(new Exception(exceptionMessage));
        return new BoolLangValue(success, Position);
    }

    internal LangValueType CallTrySetCanceled(List<LangExpression> args)
    {
        if (args.Count != 0)
        {
            throw new ArgumentError(Position, $"TrySetCanceled 期望 0 个参数，但提供了 {args.Count} 个");
        }

        var success = SetCanceled();
        return new BoolLangValue(success, Position);
    }

}