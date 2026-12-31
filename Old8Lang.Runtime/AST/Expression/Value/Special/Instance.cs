using System.Reflection;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 实例，a(b,c)，支持命名参数
/// </summary>
public partial class Instance : LangValueType
{
    public List<LangExpression> Ids { get; set; }
    public readonly LangId Id;
    public readonly List<NamedArgument> NamedArgs;

    public List<ObjectInitializerMember>? Initializers { get; init; }

    public Instance(LangId langId, List<LangExpression> ids, SourcePosition position = default)
        : base(position)
    {
        Id = langId;
        Ids = ids;
        NamedArgs = [];
    }

    public Instance(LangId langId, List<LangExpression> ids, List<NamedArgument> namedArgs,
        SourcePosition position = default)
        : base(position)
    {
        Id = langId;
        Ids = ids;
        NamedArgs = namedArgs;
    }

    public LangValueType FromClassToResult(LangValueType baseLangValue, VariateManager? manager = null)
    {
        // 1. 首先尝试通过实例方法注册器执行（新系统）
        if (this.TryExecuteInstanceMethod(baseLangValue, manager ?? new VariateManager(), out var instanceMethodResult))
        {
            return instanceMethodResult;
        }

        // 已登记的内置/扩展方法但实参不匹配：不能回退到 CLR 反射调用同名内部方法。
        if (Old8Lang.InstanceMethods.Core.InstanceMethodRegistry.Instance.GetOverloadGroup(
                baseLangValue.GetType(), Id.IdName) is not null)
        {
            throw new ArgumentError(Position, $"方法 '{Id.IdName}' 参数数量或类型不匹配");
        }

        // 2. 如果新系统没有找到方法，使用旧的反射系统（向后兼容）
        MethodInfo? m = null;

        // 设置执行上下文，以便扩展方法可以访问当前的 VariateManager
        if (manager is not null)
        {
            ValueFunctions.ExecutionContext.SetCurrentManager(manager);
        }

        // Old8Lang 类型的实例方法已经通过 InstanceMethods 系统处理
        // 这里不再需要旧的 ValueFunctions 回退逻辑

        // 如果没有找到扩展方法，尝试在类型本身上查找
        if (m is null)
        {
            var type = baseLangValue.GetType();
            // 根据参数数量查找正确的重载（静态方法第一个形参接收实例，不占显式实参名额）
            var allInstanceMethods = type.GetMethods().Where(x => x.Name == Id.IdName).ToArray();
            if (allInstanceMethods is { Length: > 0 })
            {
                m = allInstanceMethods.FirstOrDefault(x =>
                    (x.IsStatic ? x.GetParameters().Length - 1 : x.GetParameters().Length) == Ids.Count);
                if (m is null)
                {
                    throw new ArgumentError(Position,
                        $"方法 '{Id.IdName}' 参数数量不匹配：提供了 {Ids.Count} 个参数");
                }
            }
        }

        // 如果找不到方法，抛出异常
        if (m is null)
        {
            // 与 typeof()/IL/VM 一致使用语言层类型名，不泄漏 StringLangValue 等内部类型名。
            throw new AttributeError(baseLangValue, Id.IdName, baseLangValue.TypeToString());
        }

        var os = new List<object>();

        // 检查方法是否需要参数
        var parameters = m?.GetParameters() ?? [];

        // 反射兜底此前按参数个数循环、把多余实参直接截断，导致解释器静默忽略
        // `i.ToString("X")` 这类多余实参（IL/VM 会报错）。这里按形参元数拒绝。
        var allowedArgumentCount = m?.IsStatic == true
            ? Math.Max(0, parameters.Length - 1)
            : parameters.Length;
        if (Ids.Count > allowedArgumentCount)
        {
            throw new ArgumentError(Position,
                $"方法 '{Id.IdName}' 期望最多 {allowedArgumentCount} 个参数，实际提供了 {Ids.Count} 个");
        }

        // 对于静态方法（扩展方法），第一个参数是 baseLangValue
        if (m?.IsStatic == true && parameters.Length > 0)
        {
            os.Add(baseLangValue);
        }

        // 只添加与方法参数数量匹配的参数（反射调用的 this 由 invokeInstance 传入，不占参数位）
        for (int i = 0; i < Ids.Count && os.Count < parameters.Length; i++)
        {
            // 运行表达式获取参数值
            // 如果参数已经是 LangValueType，则直接使用；否则调用 Run
            // 对于 TaskLangValue 和 ThreadLangValue，优先使用 ExternalManager
            LangValueType argValue;
            if (Ids[i] is LangValueType langValue)
            {
                argValue = langValue;
            }
            else if (baseLangValue is TaskLangValue { ExternalManager: not null } taskLangValue)
            {
                argValue = Ids[i].Accept(RuntimeVisitors.CreateInterpreter(taskLangValue.ExternalManager));
            }
            else if (baseLangValue is ThreadLangValue { ExternalManager: not null } threadLangValue)
            {
                argValue = Ids[i].Accept(RuntimeVisitors.CreateInterpreter(threadLangValue.ExternalManager));
            }
            else if (baseLangValue is FuncLangValue funcLangValue)
            {
                argValue = funcLangValue;
            }
            else
            {
                // 使用传入的 manager 参数来运行表达式，而不是 null
                argValue = Ids[i].Accept(RuntimeVisitors.CreateInterpreter(manager ?? new VariateManager()));
            }

            os.Add(argValue);
        }

        // 补充缺失的参数，包括可选参数的默认值和 SourcePosition 参数
        if (os.Count < parameters.Length)
        {
            for (int i = os.Count; i < parameters.Length; i++)
            {
                if (parameters[i].ParameterType == typeof(SourcePosition))
                {
                    // 使用 Instance 的位置信息
                    os.Add(Position);
                }
                else if (parameters[i].IsOptional || parameters[i].HasDefaultValue)
                {
                    // 使用可选参数的默认值
                    os.Add(parameters[i].DefaultValue!);
                }
            }
        }

        // 对于静态方法，实例参数为 null；对于实例方法，实例参数为 baseLangValue
        object? invokeInstance = m?.IsStatic == false ? baseLangValue : null;

        try
        {
            var r = m?.Invoke(invokeInstance, [.. os]);
            if (r is LangValueType v) return v;
            return ObjToValue(r!);
        }
        finally
        {
            // 清理执行上下文
            ValueFunctions.ExecutionContext.ClearCurrentManager();
        }
    }

    public override string ToString()
    {
        return $"{Id}({string.Join(", ", Ids)})";
    }
}
