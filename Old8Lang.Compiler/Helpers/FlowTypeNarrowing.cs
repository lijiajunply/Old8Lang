using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Helpers;

/// <summary>
/// 从条件表达式推导分支内的变量窄化类型（流敏感类型）。
/// </summary>
/// <remarks>
/// 只支持可以静态确定的分支条件：<c>x is T</c>、<c>x is not T</c>、<c>x == null</c>、<c>x != null</c>。
/// 补集类型从 <see cref="LocalManager.LogicalVarTypes"/> 里的联合类型去掉已排除的成员得到；
/// 联合类型未知时不窄化，避免错误地改变 IL 槽位语义。
/// </remarks>
internal static class FlowTypeNarrowing
{
    /// <summary>
    /// 条件推导结果：变量名、条件为真时的类型、条件为假时（else 分支）的类型。
    /// </summary>
    internal readonly record struct Narrowing(string Variable, Type? IfType, Type? ElseType);

    /// <summary>
    /// 分析条件表达式；不支持的形态返回 null。
    /// </summary>
    public static Narrowing? Analyze(LangExpression? condition, LocalManager local)
    {
        // a && b：条件为真时 a 也为真；a || b：条件为假时 a 也为假（else 分支可用 a 的补集）。
        switch (condition)
        {
            case Operation { Opera: LangTokenType.And } conjunction:
                // 条件为真时两个操作数都真，左右任一侧的窄化都成立。
                return Analyze(conjunction.Left, local) ?? Analyze(conjunction.Right, local);
            case Operation { Opera: LangTokenType.Or } disjunction:
            {
                // 条件为假时两个操作数都假，左右任一侧的补集都成立。
                var left = Analyze(disjunction.Left, local);
                if (left is { } leftNarrowing)
                {
                    return new Narrowing(leftNarrowing.Variable, null, leftNarrowing.ElseType);
                }

                var right = Analyze(disjunction.Right, local);
                return right is { } rightNarrowing
                    ? new Narrowing(rightNarrowing.Variable, null, rightNarrowing.ElseType)
                    : null;
            }
        }

        if (condition is not Operation operation || operation.Left is not LangId id)
        {
            return null;
        }

        // 被闭包捕获的变量会被装箱到 object[]，窄化后读槽位还需要额外的拆箱路径，直接不做。
        if (local.TryGetCapturedLocal(id.IdName, out _))
        {
            return null;
        }

        switch (operation.Opera)
        {
            case LangTokenType.Is:
            case LangTokenType.IsNot:
            {
                var typeName = GetTypeName(operation.Right);
                if (typeName is null)
                {
                    return null;
                }

                var narrowed = ResolveType(typeName, local);
                if (narrowed is null)
                {
                    return null;
                }

                var complement = Complement(id.IdName, typeName, local);
                return operation.Opera == LangTokenType.Is
                    ? new Narrowing(id.IdName, narrowed, complement)
                    : new Narrowing(id.IdName, complement, narrowed);
            }

            case LangTokenType.Equals:
            case LangTokenType.NotEquals:
            {
                if (!IsNullLiteral(operation.Right) && !IsNullLiteral(operation.Left))
                {
                    return null;
                }

                // 非 null 分支保持当前类型（只是去掉 null），null 分支没有可用的 CLR 类型。
                var current = local.NarrowedVarTypes.GetValueOrDefault(id.IdName) ??
                              local.GetLocalVar(id.IdName)?.LocalType;
                return operation.Opera == LangTokenType.NotEquals
                    ? new Narrowing(id.IdName, current, null)
                    : new Narrowing(id.IdName, null, current);
            }

            default:
                return null;
        }
    }

    /// <summary>
    /// 判断语句块是否总会提前退出（末尾是 return / throw）。
    /// </summary>
    public static bool BlockTerminates(BlockStatement? block)
    {
        if (block is null || block.Count == 0)
        {
            return false;
        }

        return block[^1] is ReturnStatement or ThrowStatement;
    }

    private static string? GetTypeName(LangExpression? expression)
    {
        return expression switch
        {
            LangId typeId => typeId.IdName,
            ScalarLiteralExpression { Kind: LiteralKind.String or LiteralKind.RawString } literal => literal.LiteralValue as string,
            _ => null
        };
    }

    private static bool IsNullLiteral(LangExpression? expression)
    {
        return expression is ScalarLiteralExpression { Kind: LiteralKind.Null };
    }

    private static Type? ResolveType(string? typeName, LocalManager local)
    {
        if (string.IsNullOrEmpty(typeName))
        {
            return null;
        }

        switch (typeName)
        {
            case "int": return typeof(int);
            case "double": return typeof(double);
            case "string": return typeof(string);
            case "bool": return typeof(bool);
            case "char": return typeof(char);
            case "object": return typeof(object);
            case "list": return typeof(List<object>);
            case "array": return typeof(object[]);
        }

        return local.ClassVar.GetValueOrDefault(typeName);
    }

    private static Type? Complement(string variable, string excludedTypeName, LocalManager local)
    {
        if (!local.LogicalVarTypes.TryGetValue(variable, out var logicalType))
        {
            return null;
        }

        switch (logicalType)
        {
            case UnionTypeInfo union:
            {
                var remaining = union.Without(excludedTypeName);
                if (remaining is VoidTypeInfo or AnyTypeInfo or UnionTypeInfo)
                {
                    return null;
                }

                var remainingType = ClrTypeLowering.ToClrType(remaining);
                // `x is int` 为假可能因为 x 是 null；把补集窄成值类型会在 null 上拆箱崩溃，
                // 因此只保留引用类型的补集（null 过 castclass 仍是 null）。
                return remainingType.IsValueType ? null : remainingType;
            }
            case NullableTypeInfo when excludedTypeName == "null":
                return ClrTypeLowering.ToClrType(logicalType);
            default:
                return null;
        }
    }
}
