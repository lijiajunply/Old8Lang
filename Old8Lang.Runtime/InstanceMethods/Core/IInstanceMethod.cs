using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// 实例方法接口 - 定义所有实例方法的标准行为
/// </summary>
public interface IInstanceMethod
{
    /// <summary>
    /// 方法名称（支持多个别名，例如 "Add" 和 "add"）
    /// </summary>
    string[] Names { get; }

    /// <summary>
    /// 目标类型（此方法适用的类型）
    /// </summary>
    Type TargetType { get; }

    /// <summary>
    /// 参数名称列表（用于支持命名参数）
    /// 如果为 null 或空，则不支持命名参数
    /// </summary>
    string[]? ParameterNames { get; }

    /// <summary>
    /// 最小参数数量
    /// </summary>
    int MinParameterCount { get; }

    /// <summary>
    /// 最大参数数量（-1 表示不限制）
    /// </summary>
    int MaxParameterCount { get; }

    /// <summary>
    /// 参数类型列表（用于重载解析）
    /// null 表示接受任意类型（向后兼容）
    /// </summary>
    Type?[]? ParameterTypes { get; }

    /// <summary>
    /// 声明的返回类型（用于 IDE 显示）
    /// </summary>
    Type? DeclaredReturnType { get; }

    /// <summary>
    /// 方法文档说明
    /// </summary>
    string? Documentation { get; }

    /// <summary>
    /// 是否是扩展方法（用户定义的扩展方法）
    /// 内置方法返回 false，扩展方法返回 true
    /// 默认实现返回 false（内置方法）
    /// </summary>
    bool IsExtensionMethod => false;

    /// <summary>
    /// 检查是否可以接受给定参数
    /// </summary>
    /// <param name="parameters">参数表达式列表</param>
    /// <returns>如果可以接受返回 true，否则返回 false</returns>
    bool CanAccept(List<LangExpression> parameters);

    /// <summary>
    /// 计算匹配分数（-1表示不匹配）
    /// </summary>
    /// <param name="parameters">参数表达式列表</param>
    /// <returns>匹配分数，-1 表示不匹配</returns>
    int CalculateMatchScore(List<LangExpression> parameters);

    /// <summary>
    /// 获取方法返回类型（供静态语义、IDE 与虚拟机空值归一化使用）
    /// </summary>
    Type GetReturnType(Type instanceType, List<LangExpression> parameters);

    /// <summary>
    /// 解释器模式执行
    /// </summary>
    /// <param name="instance">实例对象</param>
    /// <param name="parameters">参数表达式列表</param>
    /// <param name="manager">变量管理器</param>
    /// <param name="position">源代码位置</param>
    /// <returns>执行结果</returns>
    LangValueType Execute(LangValueType instance, List<LangExpression> parameters,
        VariateManager manager, SourcePosition position) =>
        throw new NotSupportedException($"实例方法 {Names.FirstOrDefault() ?? "(unknown)"} 不支持解释器执行签名");

    /// <summary>
    /// 以轻量运行上下文执行；默认桥接到解释器签名，内建实现无需逐个重写。
    /// </summary>
    LangValueType Execute(LangValueType instance, List<LangExpression> parameters,
        IRuntimeContext context, SourcePosition position) =>
        Execute(instance, parameters, context.ToLegacyManager(), position);

    /// <summary>
    /// 字节码模式执行（虚拟机模式）
    /// </summary>
    /// <param name="instance">实例对象</param>
    /// <param name="arguments">已求值的参数数组</param>
    /// <returns>执行结果</returns>
    object? ExecuteInVM(object? instance, object?[] arguments);

    /// <summary>
    /// 回调用 <c>throw</c> 抛出的原始值是否原样传给调用方；默认沿用实例方法边界的错误包装。
    /// </summary>
    bool PropagatesCallbackThrow => false;
}
