using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.StaticValues;

/// <summary>
/// TaskFactory 类的全局对象
/// </summary>
public partial class TaskFactoryClassLangValue : LangValueType
{
    public override string TypeToString() => "TaskFactoryClass";

    public override string ToDisplayString() => "TaskFactory";

    /// <summary>
    /// 外部管理器，用于访问外部变量
    /// </summary>
    public VariateManager? ExternalManager { get; set; }

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is Instance instance)
        {
            var methodName = instance.Id.IdName;

            // 返回一个包装函数,用于调用静态方法
            Func<List<LangValueType>, SourcePosition, LangValueType>? method = methodName switch
            {
                "StartNew" => StartNew,
                _ => null
            };

            if (method is null)
            {
                // ToStr / ToInt / ToHash 这类 LangValueType 通用实例方法交给基类按实例方法注册表分派；
                // 真正不存在的成员在解释器里也应是「方法未找到」，与 IL/VM 的
                // METHOD_NOT_FOUND_ERROR 对齐（基类此时抛 AttributeError，这里换码）。
                try
                {
                    return base.Dot(dotExpression, manager);
                }
                catch (AttributeError)
                {
                    throw new MethodNotFoundError(dotExpression, methodName, TypeToString());
                }
            }

            // 使用 ExternalManager 或传入的 manager 执行参数；命名实参先按形参名重排再求值
            // （规范名登记为 Task.Factory.StartNew，与虚拟机命名参数表一致）。
            var currentManager = ExternalManager ?? manager;
            var args = StaticClassNamedArguments.Evaluate(instance, "Task.Factory",
                id => id.Accept(RuntimeVisitors.CreateInterpreter(currentManager)));
            return method(args, instance.Position);
        }

        if (dotExpression is ClassMemberId memberId)
        {
            var methodName = memberId.IdName;

            return methodName switch
            {
                "StartNew" => new TaskFactoryStaticMethodWrapper("StartNew", StartNew),
                _ => throw new AttributeError(dotExpression.Position, methodName, "TaskFactory")
            };
        }

        throw new AttributeError(dotExpression.Position,
            dotExpression.ToString() ?? "unknown", "TaskFactory");
    }

    /// <summary>
    /// StartNew 静态方法实现
    /// </summary>
    internal static LangValueType StartNew(List<LangValueType> args, SourcePosition position)
    {
        if (args.Count is < 1 or > 2)
        {
            throw new ArgumentError(position,
                $"StartNew 期望 1-2 个参数,但提供了 {args.Count} 个");
        }

        if (args[0] is not FuncLangValue funcValue)
        {
            var tempNode = new NullLangValue(position);
            throw new TypeError(tempNode, "function", args[0].TypeToString());
        }

        // 第二个参数是可选的 TaskScheduler (当前实现忽略，因为 TaskLangValue.Run 不支持)
        if (args is [_, not TaskSchedulerLangValue])
        {
            var tempNode = new NullLangValue(position);
            // 类型名用语言口径（Int / String …），与 IL/VM 的报错文本一致。
            throw new TypeError(tempNode, "TaskScheduler", VMReflectionHelper.DescribeValueType(args[1]));
        }

        // 注意：当前实现忽略 TaskScheduler 参数，因为 TaskLangValue.Run 使用 Task.Run
        // 如果需要真正支持 TaskScheduler，需要使用 Task.Factory.StartNew
        return TaskLangValue.Run(funcValue, CancellationToken.None, position);
    }
}

/// <summary>
/// TaskFactory 静态方法的包装器
/// </summary>
public partial class TaskFactoryStaticMethodWrapper(
    string methodName,
    Func<List<LangValueType>, SourcePosition, LangValueType> method)
    : LangValueType
{
    public override string TypeToString() => "TaskFactoryStaticMethod";

    public override string ToDisplayString() => $"TaskFactory.{methodName}";

    /// <summary>
    /// 执行静态方法
    /// </summary>
    public LangValueType Invoke(List<LangValueType> args, SourcePosition position)
    {
        return method(args, position);
    }

    /// <summary>
    /// 外部管理器，用于访问外部变量
    /// </summary>
    public VariateManager? ExternalManager { get; set; }
}