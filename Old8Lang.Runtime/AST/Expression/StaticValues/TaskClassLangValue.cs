using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.StaticValues;

/// <summary>
/// Task 类的全局对象,提供静态方法访问
/// </summary>
public partial class TaskClassLangValue : LangValueType
{
    internal static readonly TaskClassLangValue Instance = new();

    /// <summary>
    /// 获取 Task 类的全局单例
    /// </summary>
    public static TaskClassLangValue GetInstance() => Instance;

    public override string TypeToString() => "TaskClass";

    public override string ToDisplayString() => "Task";

    /// <summary>
    /// 外部管理器，用于访问外部变量
    /// </summary>
    public VariateManager? ExternalManager { get; set; }

    /// <summary>静态方法入口统一把宿主异常转成可捕获的语言错误。</summary>
    internal static LangValueType InvokeHostStatic(string methodName,
        Func<List<LangValueType>, SourcePosition, LangValueType> method,
        List<LangValueType> args, SourcePosition position)
    {
        try
        {
            return method(args, position);
        }
        catch (Old8Exception)
        {
            throw;
        }
        catch (OperationCanceledException exception)
        {
            throw new OperationCancelledError(position,
                string.IsNullOrWhiteSpace(exception.Message) ? methodName : exception.Message, exception);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            throw new InvalidOperationError(position,
                $"调用静态方法 Task.{methodName} 时发生错误: {exception.Message}", exception);
        }
    }

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        // 处理 Task.WhenAll(...) 形式的调用
        if (dotExpression is Instance instance)
        {
            var methodName = instance.Id.IdName;

            // 返回一个包装函数,用于调用静态方法
            Func<List<LangValueType>, SourcePosition, LangValueType>? method = methodName switch
            {
                "WhenAll" => WhenAll,
                "WhenAny" => WhenAny,
                "WaitAll" => WaitAll,
                "WaitAny" => WaitAny,
                "Completed" => Completed,
                "Delay" => Delay,
                "FromResult" => FromResult,
                "FromException" => FromException,
                "Run" => Run,
                "StartNew" => StartNew,
                "Retry" => RetryInstance,
                _ => null
            };

            if (method is null)
            {
                throw new AttributeError(dotExpression.Position, methodName, "Task");
            }

            // 使用 ExternalManager 或传入的 manager 执行参数；命名实参先按形参名重排再求值
            var currentManager = ExternalManager ?? manager;
            var args = StaticClassNamedArguments.Evaluate(instance, "Task",
                id => id.Accept(RuntimeVisitors.CreateInterpreter(currentManager)));
            return InvokeHostStatic(methodName, method, args, instance.Position);
        }

        // 处理 Task.WhenAll 形式的访问（不带调用）
        if (dotExpression is LangId memberId)
        {
            var methodName = memberId.IdName;

            // 返回一个包装函数,用于调用静态方法
            return methodName switch
            {
                "WhenAll" => new TaskStaticMethodWrapper("WhenAll", WhenAll),
                "WhenAny" => new TaskStaticMethodWrapper("WhenAny", WhenAny),
                "WaitAll" => new TaskStaticMethodWrapper("WaitAll", WaitAll),
                "WaitAny" => new TaskStaticMethodWrapper("WaitAny", WaitAny),
                "Completed" => new TaskStaticMethodWrapper("Completed", Completed),
                "Delay" => new TaskStaticMethodWrapper("Delay", Delay),
                "FromResult" => new TaskStaticMethodWrapper("FromResult", FromResult),
                "FromException" => new TaskStaticMethodWrapper("FromException", FromException),
                "Run" => new TaskStaticMethodWrapper("Run", Run),
                "StartNew" => new TaskStaticMethodWrapper("StartNew", StartNew),
                "Retry" => new TaskStaticMethodWrapper("Retry", RetryInstance),
                "Factory" => new TaskFactoryClassLangValue(),
                _ => throw new AttributeError(dotExpression.Position, methodName, "Task")
            };
        }

        throw new AttributeError(dotExpression.Position,
            dotExpression.ToString() ?? "unknown", "Task");
    }

    /// <summary>
    /// Task.Retry(factory, attempts, delay, shouldRetry, token) 静态方法实现
    /// </summary>
    internal LangValueType RetryInstance(List<LangValueType> args, SourcePosition position) =>
        TaskAdvancedRuntime.RetryFromLangCallables(args, position);

        /// <summary>
    /// WhenAll 静态方法实现
    /// </summary>
    internal static LangValueType WhenAll(List<LangValueType> args, SourcePosition position) =>
        TaskLangValue.WhenAll(
            StaticTaskArgumentBinder.RequireTaskArray<TaskLangValue>(args, nameof(WhenAll), position, "Task"),
            position);

    /// <summary>
    /// WhenAny 静态方法实现
    /// </summary>
    internal static LangValueType WhenAny(List<LangValueType> args, SourcePosition position) =>
        TaskLangValue.WhenAny(
            StaticTaskArgumentBinder.RequireTaskArray<TaskLangValue>(args, nameof(WhenAny), position, "Task"),
            position);

    /// <summary>
    /// WaitAll 静态方法实现：同步阻塞等待所有任务完成
    /// </summary>
    internal static LangValueType WaitAll(List<LangValueType> args, SourcePosition position)
    {
        if (args.Count != 1)
        {
            throw new ArgumentError(position,
                $"WaitAll 期望 1 个参数(任务数组),但提供了 {args.Count} 个");
        }

        var taskList = args[0];
        if (taskList is not ILangList list)
        {
            var tempNode = new NullLangValue(position);
            throw new TypeError(tempNode, "Array/List", taskList.TypeToString());
        }

        var clrTasks = new List<Task>();
        foreach (var item in list.GetItems())
        {
            if (item is not TaskLangValue task)
            {
                var tempNode = new NullLangValue(position);
                throw new TypeError(tempNode, "Task", item.TypeToString());
            }

            clrTasks.Add(task.Task);
        }

        if (clrTasks.Count > 0)
        {
            try
            {
                Task.WaitAll([.. clrTasks]);
            }
            catch (AggregateException ex)
            {
                // 内层异常是宿主 Exception，语言层 try/catch 只认 Old8Exception，
                // 原样抛出会被当成宿主错误；这里折叠成语言级运行时错误。
                throw TaskFaultError.FromAggregate("Task.WaitAll", ex, position);
            }
        }

        return new VoidLangValue(position);
    }

    /// <summary>
    /// WaitAny 静态方法实现：同步阻塞等待任意一个任务完成并返回其 0 基索引
    /// </summary>
    internal static LangValueType WaitAny(List<LangValueType> args, SourcePosition position)
    {
        if (args.Count != 1)
        {
            throw new ArgumentError(position,
                $"WaitAny 期望 1 个参数(任务数组),但提供了 {args.Count} 个");
        }

        var taskList = args[0];
        if (taskList is not ILangList list)
        {
            var tempNode = new NullLangValue(position);
            throw new TypeError(tempNode, "Array/List", taskList.TypeToString());
        }

        var clrTasks = new List<Task>();
        foreach (var item in list.GetItems())
        {
            if (item is not TaskLangValue task)
            {
                var tempNode = new NullLangValue(position);
                throw new TypeError(tempNode, "Task", item.TypeToString());
            }

            clrTasks.Add(task.Task);
        }

        if (clrTasks.Count == 0)
        {
            return new IntLangValue(-1, position);
        }

        var completedIndex = Task.WaitAny([.. clrTasks]);
        return new IntLangValue(completedIndex, position);
    }

    /// <summary>
    /// Completed 静态方法实现：返回一个已完成的任务
    /// </summary>
    internal static LangValueType Completed(List<LangValueType> args, SourcePosition position)
    {
        if (args.Count != 0)
        {
            throw new ArgumentError(position,
                $"Completed 期望 0 个参数,但提供了 {args.Count} 个");
        }

        return new TaskLangValue(
            Task.FromResult<LangValueType>(new VoidLangValue(position)),
            CancellationToken.None,
            position);
    }

    /// <summary>
    /// Delay 静态方法实现
    /// </summary>
    internal static LangValueType Delay(List<LangValueType> args, SourcePosition position)
    {
        if (args.Count is < 1 or > 2)
        {
            throw new ArgumentError(position,
                $"Delay 期望 1-2 个参数,但提供了 {args.Count} 个");
        }

        if (args[0] is not IntLangValue delayMs)
        {
            var tempNode = new NullLangValue(position);
            throw new TypeError(tempNode, "int", args[0].TypeToString());
        }

        // 处理第二个参数 CancellationToken
        CancellationToken cancellationToken = CancellationToken.None;
        if (args.Count == 2)
        {
            if (args[1] is CancellationTokenLangValue tokenValue)
            {
                cancellationToken = tokenValue.Token;
            }
            else
            {
                var tempNode = new NullLangValue(position);
                throw new TypeError(tempNode, "CancellationToken", args[1].TypeToString());
            }
        }

        return TaskLangValue.Delay(delayMs.Value, cancellationToken, position);
    }
    
    /// <summary>
    /// FromResult 静态方法实现
    /// </summary>
    internal static LangValueType FromResult(List<LangValueType> args, SourcePosition position)
    {
        if (args.Count != 1)
        {
            throw new ArgumentError(position,
                $"FromResult 期望 1 个参数,但提供了 {args.Count} 个");
        }

        var resultValue = args[0];
        return TaskLangValue.FromResult(resultValue, position);
    }
    
    /// <summary>
    /// StartNew 静态方法实现
    /// </summary>
    internal static LangValueType StartNew(List<LangValueType> args, SourcePosition position)
    {
        if (args.Count != 1)
        {
            throw new ArgumentError(position,
                $"StartNew 期望 1 个参数,但提供了 {args.Count} 个");
        }

        if (args[0] is not FuncLangValue funcValue)
        {
            var tempNode = new NullLangValue(position);
            throw new TypeError(tempNode, "function", args[0].TypeToString());
        }

        return TaskLangValue.Run(funcValue, CancellationToken.None, position);
    }

    /// <summary>
    /// FromException 静态方法实现
    /// </summary>
    internal static LangValueType FromException(List<LangValueType> args, SourcePosition position)
    {
        if (args.Count != 1)
        {
            throw new ArgumentError(position,
                $"FromException 期望 1 个参数,但提供了 {args.Count} 个");
        }

        var exceptionValue = args[0];
        string exceptionMessage;

        if (exceptionValue is StringLangValue stringValue)
        {
            exceptionMessage = stringValue.Value;
        }
        else
        {
            exceptionMessage = exceptionValue.ToDisplayString();
        }

        var exception = new Exception(exceptionMessage);
        var faultedTask = Task.FromException<LangValueType>(exception);
        return new TaskLangValue(faultedTask, CancellationToken.None, position);
    }

    /// <summary>
    /// Run 静态方法实现
    /// </summary>
    internal static LangValueType Run(List<LangValueType> args, SourcePosition position)
    {
        if (args.Count is < 1 or > 2)
        {
            throw new ArgumentError(position,
                $"Run 期望 1-2 个参数,但提供了 {args.Count} 个");
        }

        if (args[0] is not FuncLangValue funcValue)
        {
            var tempNode = new NullLangValue(position);
            throw new TypeError(tempNode, "function", args[0].TypeToString());
        }

        // 第二个参数是可选的 CancellationToken
        CancellationToken cancellationToken = CancellationToken.None;
        if (args.Count == 2)
        {
            if (args[1] is CancellationTokenLangValue tokenValue)
            {
                cancellationToken = tokenValue.Token;
            }
            else
            {
                var tempNode = new NullLangValue(position);
                throw new TypeError(tempNode, "CancellationToken", args[1].TypeToString());
            }
        }

        return TaskLangValue.Run(funcValue, cancellationToken, position);
    }

    /// <summary>
    /// 字节码虚拟机可以直接复用的静态方法（规范名 → 实现）。
    /// </summary>
    /// <remarks>
    /// 这里的方法只依赖 <see cref="LangValueType"/> 参数，不要求解释器环境，因此虚拟机把栈上的值
    /// 转换成 <see cref="LangValueType"/> 后即可调用。
    /// <c>Run</c> / <c>StartNew</c> 不在表内：它们要求 <see cref="FuncLangValue"/>，
    /// 而虚拟机里的函数值是 <c>ClosureValue</c> / <c>FunctionMetadata</c>，需由虚拟机自己执行。
    /// </remarks>
    internal static readonly Dictionary<string, Func<List<LangValueType>, SourcePosition, LangValueType>>
        VmReusableMethods = new(StringComparer.Ordinal)
        {
            ["Delay"] = Delay,
            ["WhenAll"] = WhenAll,
            ["WhenAny"] = WhenAny,
            ["WaitAll"] = WaitAll,
            ["WaitAny"] = WaitAny,
            ["Completed"] = Completed,
            ["FromResult"] = FromResult,
            ["FromException"] = FromException,
        };
}

/// <summary>
/// Task 静态方法的包装器
/// </summary>
public partial class TaskStaticMethodWrapper(
    string methodName,
    Func<List<LangValueType>, SourcePosition, LangValueType> method)
    : LangValueType
{
    public override string TypeToString() => "TaskStaticMethod";

    public override string ToDisplayString() => $"Task.{methodName}";

    /// <summary>
    /// 执行静态方法
    /// </summary>
    public LangValueType Invoke(List<LangValueType> args, SourcePosition position)
    {
        return TaskClassLangValue.InvokeHostStatic(methodName, method, args, position);
    }

}