using Old8Lang.AST;
using Old8Lang.Compiler.CodeGeneration;

namespace Old8Lang.Execution;

/// <summary>
/// 可调用成员（全局函数/实例方法）的参数数量、类型匹配与候选评分共用实现。
/// 虚方法通过委托传入，保持子类重写时的调度语义。
/// </summary>
internal static class CallableArgumentMatching
{
    internal static bool CanAccept(List<LangExpression> parameters, int minParameterCount, int maxParameterCount,
        Type?[]? parameterTypes, LocalManager? local, Func<LangExpression, LocalManager?, Type?> getParameterType,
        Func<Type, Type, bool> isTypeCompatible)
    {
        var count = parameters.Count;

        if (count < minParameterCount)
            return false;

        if (maxParameterCount != -1 && count > maxParameterCount)
            return false;

        // 如果没有指定参数类型，接受任意类型（向后兼容）
        if (parameterTypes == null)
            return true;

        for (int i = 0; i < count && i < parameterTypes.Length; i++)
        {
            var expectedType = parameterTypes[i];
            if (expectedType == null)
                continue;

            var paramType = getParameterType(parameters[i], local);
            if (paramType == null)
                continue;

            if (!isTypeCompatible(paramType, expectedType))
                return false;
        }

        return true;
    }

    internal static int CalculateMatchScore(List<LangExpression> parameters, Type?[]? parameterTypes,
        LocalManager? local, Func<LangExpression, LocalManager?, Type?> getParameterType,
        Func<Type, Type, bool> isNumericConversion)
    {
        var count = parameters.Count;

        // 如果没有指定参数类型，返回基础分数（向后兼容）
        if (parameterTypes == null)
            return 0;

        int score = 0;
        for (int i = 0; i < count && i < parameterTypes.Length; i++)
        {
            var expectedType = parameterTypes[i];
            if (expectedType == null)
                continue;

            var paramType = getParameterType(parameters[i], local);
            if (paramType == null)
            {
                // 无法确定类型：+10 分（中等优先级）
                score += 10;
                continue;
            }

            if (paramType == expectedType)
            {
                // 精确匹配：+100 分
                score += 100;
            }
            else if (expectedType.IsAssignableFrom(paramType))
            {
                // 隐式转换匹配：+50 分
                score += 50;
            }
            else if (isNumericConversion(paramType, expectedType))
            {
                // 数值类型转换：+30 分
                score += 30;
            }
        }

        return score;
    }

    internal static bool IsTypeCompatible(Type sourceType, Type targetType,
        Func<Type, Type, bool> isNumericConversion)
        => targetType.IsAssignableFrom(sourceType) || isNumericConversion(sourceType, targetType);

    internal static bool IsNumericConversion(Type sourceType, Type targetType)
    {
        var numericTypes = new HashSet<Type>
        {
            typeof(byte), typeof(sbyte),
            typeof(short), typeof(ushort),
            typeof(int), typeof(uint),
            typeof(long), typeof(ulong),
            typeof(float), typeof(double), typeof(decimal)
        };

        return numericTypes.Contains(sourceType) && numericTypes.Contains(targetType);
    }
}