using System.Collections.Concurrent;
using System.Reflection;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>
/// 原生静态类 映射
/// </summary>
/// <param name="className"></param>
/// <param name="classType"></param>
public class NativeStaticAny(string className, Type classType) : ImportInfo
{
    public readonly string ClassName = className;

    // 成员信息缓存 - 按类型缓存，所有同类型实例共享
    internal static readonly ConcurrentDictionary<Type, ConcurrentDictionary<string, MemberInfo?>> MemberCache = new();

    /// <summary>
    /// 获取缓存的成员信息（属性、字段或方法）
    /// </summary>
    internal MemberInfo? GetCachedMember(string memberName)
    {
        // 获取或创建该类型的缓存字典
        var typeCache = MemberCache.GetOrAdd(classType, _ => new ConcurrentDictionary<string, MemberInfo?>());

        // 从缓存中获取或查询成员
        return typeCache.GetOrAdd(memberName, name =>
        {
            // 依次尝试：属性 -> 字段 -> 方法
            MemberInfo? member = classType.GetProperty(name);
            if (member is not null) return member;

            member = classType.GetField(name);
            if (member is not null) return member;

            member = classType.GetMethod(name);
            return member; // 如果都找不到，返回 null
        });
    }


    public override TResult Accept<TResult>(Visitor.IVisitor<TResult> visitor)
    {
        throw new NotSupportedException("NativeStaticAny 暂不支持 Visitor 模式访问");
    }

    internal List<LangExpression> ReorderArgumentsWithNamedParameters(
        MethodInfo method,
        List<LangExpression> positionalArgs,
        List<NamedArgument> namedArgs,
        SourcePosition callPosition) =>
        NativeCallArgumentBinder.ReorderArgumentsWithNamedParameters(method, positionalArgs, namedArgs, callPosition);

    internal void ValidateNamedArguments(List<NamedArgument> namedArgs) =>
        NativeCallArgumentBinder.ValidateNamedArguments(namedArgs);
    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager) =>
        NativeStaticAnyDotAccess.Execute(this, dotExpression, manager);
}
