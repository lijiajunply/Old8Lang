using Old8Lang.AST;
using Old8Lang.Error;
using Old8Lang.Execution;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译后端的对象初始化器辅助：在构造/初始化守卫内按顺序写入成员，
/// 结束时校验 required 成员并确保守卫在异常路径上关闭。
/// </summary>
public static class IlObjectInitializerIntrinsics
{
    public static object? Apply(
        object? instance,
        string[] memberNames,
        Func<object?>[] valueFactories,
        SourcePosition position)
    {
        if (instance is null)
        {
            throw new NullReferenceError(position, "无法对 null 应用对象初始化器");
        }

        PropertyInitGuard.Begin(instance);
        try
        {
            for (var index = 0; index < memberNames.Length; index++)
            {
                var value = valueFactories[index]();
                IlDynamicIntrinsics.SetProperty(instance, memberNames[index], value, position);
            }

            ValidateRequired(instance, position);
        }
        finally
        {
            PropertyInitGuard.End(instance);
        }

        return instance;
    }

    public static object? ValidateRequired(object? instance, SourcePosition position)
    {
        if (instance is IlClassInstance classInstance &&
            classInstance.TryGetMissingRequired(out var missing))
        {
            throw new InvalidOperationError(position, $"缺少必填属性 '{missing}'");
        }

        return instance;
    }
}
