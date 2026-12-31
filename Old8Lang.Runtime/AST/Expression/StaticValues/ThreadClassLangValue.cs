using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.StaticValues;

public partial class ThreadClassLangValue : LangValueType
{
    internal static readonly ThreadClassLangValue Instance = new();

    /// <summary>
    /// 获取 Task 类的全局单例
    /// </summary>
    public static ThreadClassLangValue GetInstance() => Instance;

    public override string TypeToString() => "ThreadClass";

    public override string ToDisplayString() => "Thread";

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
                $"调用静态方法 Thread.{methodName} 时发生错误: {exception.Message}", exception);
        }
    }

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        // 处理 Thread.WhenAll(...) 形式的调用
        if (dotExpression is Instance instance)
        {
            var methodName = instance.Id.IdName;

            // 返回一个包装函数,用于调用静态方法
            Func<List<LangValueType>, SourcePosition, LangValueType>? method = methodName switch
            {
                "WhenAll" => WhenAll,
                "WhenAny" => WhenAny,
                "Delay" => Delay,
                "Sleep" => Sleep,
                "CurrentThread" => CurrentThread,
                _ => null
            };

            if (method is null)
            {
                throw new AttributeError(dotExpression.Position, methodName, "Thread");
            }

            // 执行参数（命名实参先按形参名重排再求值）
            var currentManager = ExternalManager ?? manager;
            var args = StaticClassNamedArguments.Evaluate(instance, "Thread",
                id => id.Accept(RuntimeVisitors.CreateInterpreter(currentManager)));

            return InvokeHostStatic(methodName, method, args, instance.Position);
        }

        // 处理 Thread.WhenAll 形式的访问（不带调用）
        if (dotExpression is LangId memberId)
        {
            var methodName = memberId.IdName;

            // 返回一个包装函数,用于调用静态方法
            return methodName switch
            {
                "WhenAll" => new ThreadStaticMethodWrapper("WhenAll", WhenAll),
                "WhenAny" => new ThreadStaticMethodWrapper("WhenAny", WhenAny),
                "Delay" => new ThreadStaticMethodWrapper("Delay", Delay),
                "Sleep" => new ThreadStaticMethodWrapper("Sleep", Sleep),
                "CurrentThread" => CurrentThread([], dotExpression.Position),
                _ => throw new AttributeError(dotExpression.Position, methodName, "Thread")
            };
        }

        throw new AttributeError(dotExpression.Position,
            dotExpression.ToString() ?? "unknown", "Thread");
    }

    /// <summary>
    /// WhenAll 静态方法实现
    /// </summary>
    internal static LangValueType WhenAll(List<LangValueType> args, SourcePosition position) =>
        ThreadLangValue.WhenAll(
            StaticTaskArgumentBinder.RequireTaskArray<ThreadLangValue>(args, nameof(WhenAll), position, "Task"),
            position);

    /// <summary>
    /// WhenAny 静态方法实现
    /// </summary>
    internal static LangValueType WhenAny(List<LangValueType> args, SourcePosition position) =>
        ThreadLangValue.WhenAny(
            StaticTaskArgumentBinder.RequireTaskArray<ThreadLangValue>(args, nameof(WhenAny), position, "Task"),
            position);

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

        return ThreadLangValue.Delay(delayMs.Value, CancellationToken.None, position);
    }

    /// <summary>
    /// Sleep 静态方法实现
    /// </summary>
    internal static LangValueType Sleep(List<LangValueType> args, SourcePosition position)
    {
        if (args.Count != 1)
        {
            throw new ArgumentError(position,
                $"Sleep 期望 1 个参数,但提供了 {args.Count} 个");
        }

        if (args[0] is not IntLangValue delayMs)
        {
            var tempNode = new NullLangValue(position);
            throw new TypeError(tempNode, "int", args[0].TypeToString());
        }

        // 直接调用 .NET Thread.Sleep
        Thread.Sleep(delayMs.Value);

        return new VoidLangValue(position);
    }

    /// <summary>
    /// CurrentThread 静态方法实现 - 返回当前线程的 ThreadLangValue 包装
    /// </summary>
    internal static LangValueType CurrentThread(List<LangValueType> args, SourcePosition position)
    {
        if (args.Count != 0)
        {
            throw new ArgumentError(position,
                $"CurrentThread 不需要参数,但提供了 {args.Count} 个");
        }

        return new ThreadLangValue(Thread.CurrentThread, position);
    }

    /// <summary>
    /// 字节码虚拟机可以直接复用的静态方法（规范名 → 实现）。
    /// </summary>
    /// <remarks>
    /// 只有 <c>Sleep</c>：它不依赖解释器的线程模型。
    /// <c>CurrentThread</c> / <c>Delay</c> / <c>WhenAll</c> / <c>WhenAny</c> 都围绕解释器的
    /// <see cref="ThreadLangValue"/> 构造，而虚拟机用的是 <c>VMThreadLangValue</c> 与
    /// <c>Concurrency.ResourceManager</c>，两者不同构，因此不在表内。
    ///
    /// 这里刻意复用本类实现而不转发给同名的全局函数 <c>Sleep</c>：后者用 <c>Convert.ToInt32</c>
    /// 转换参数，会接受 double/string，而 <c>Thread.Sleep</c> 在解释器下只接受整数。
    /// </remarks>
    internal static readonly Dictionary<string, Func<List<LangValueType>, SourcePosition, LangValueType>>
        VmReusableMethods = new(StringComparer.Ordinal)
        {
            ["Sleep"] = Sleep,
            // 返回 ThreadLangValue（原生线程包装）；虚拟机线程对象另有 VMThreadLangValue，
            // 但 CurrentThread 只用于读取当前原生线程的信息，两者不冲突。
            ["CurrentThread"] = CurrentThread,
        };

    public static LangValueType InvokeFromIl(string methodName, List<LangValueType> args, SourcePosition position) =>
        methodName switch
        {
            "Sleep" => Sleep(args, position),
            "Delay" => Delay(args, position),
            "WhenAll" => WhenAll(args, position),
            "WhenAny" => WhenAny(args, position),
            "CurrentThread" => CurrentThread(args, position),
            _ => throw new AttributeError(position, methodName, "Thread", isMethod: true)
        };
}

/// <summary>
/// Thread 静态方法的包装器
/// </summary>
public partial class ThreadStaticMethodWrapper(
    string methodName,
    Func<List<LangValueType>, SourcePosition, LangValueType> method)
    : LangValueType
{
    public override string TypeToString() => "ThreadStaticMethod";

    public override string ToDisplayString() => $"Thread.{methodName}";

    /// <summary>
    /// 执行静态方法
    /// </summary>
    public LangValueType Invoke(List<LangValueType> args, SourcePosition position)
    {
        return ThreadClassLangValue.InvokeHostStatic(methodName, method, args, position);
    }
}
