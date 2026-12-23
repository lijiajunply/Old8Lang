using Old8Lang.AST.Expression;

namespace Old8Lang.TypeSystem;

public static partial class TypeChecker
{
    private static string NormalizeBracketArrayType(string typeName)
    {
        var trimmed = typeName.Trim();
        return trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[^1] == ']'
            ? $"array<{trimmed[1..^1].Trim()}>"
            : typeName;
    }

    /// <summary>
    /// 检查函数类型兼容性
    /// 规则：
    /// - 基本 function 类型兼容任何函数类型
    /// - 泛型函数类型 function&lt;...> 需要检查参数数量和类型匹配
    /// - 最后一个泛型参数是返回类型，前面的是参数类型
    /// </summary>
    /// <param name="expectedType">期望类型（如 "function&lt;int, string, bool>"）</param>
    /// <param name="actualType">实际类型（如 "function&lt;int, string, bool>"）</param>
    /// <returns>是否兼容</returns>
    private static bool IsFunctionTypeCompatible(string expectedType, string actualType)
    {
        var expectedBase = GetBaseTypeName(expectedType);
        var actualBase = GetBaseTypeName(actualType);

        // 期望为 function 或箭头函数类型时兼容 function 与 async_func；期望为 async_func 时仅兼容 async_func
        var expectedIsArrowFunc = expectedType.Contains("->", StringComparison.Ordinal);
        var expectedIsFunc = expectedBase is "function" or "async_func" || expectedIsArrowFunc;
        var actualIsFunc = expectedBase == "async_func"
            ? actualBase == "async_func"
            : actualBase is "function" or "async_func";
        if (!expectedIsFunc || !actualIsFunc)
        {
            return false;
        }

        if (expectedIsArrowFunc && !IsGenericType(expectedType))
        {
            return true;
        }

        // 如果期望类型是基本 function（无泛型参数），兼容任何函数
        if (!IsGenericType(expectedType))
        {
            return true;
        }

        // 如果实际类型是基本 function（无泛型参数），但期望类型有泛型参数
        // 在宽松模式下允许（因为实际函数可能没有完整的类型注解）
        if (!IsGenericType(actualType))
        {
            return true;
        }

        // 两者都有泛型参数，需要解析并比较
        var expectedParams = ParseFunctionTypeParams(expectedType);
        var actualParams = ParseFunctionTypeParams(actualType);

        if (expectedParams is null || actualParams is null)
        {
            return false;
        }

        // 检查参数数量是否匹配
        if (expectedParams.Count != actualParams.Count)
        {
            return false;
        }

        // 检查每个类型参数是否兼容
        for (int i = 0; i < expectedParams.Count; i++)
        {
            var expectedParam = expectedParams[i].Trim();
            var actualParam = actualParams[i].Trim();

            // 使用双向兼容性检查
            if (!IsTypeCompatible(expectedParam, actualParam) &&
                !IsTypeCompatible(actualParam, expectedParam))
            {
                return false;
            }
        }

        return true;
    }
}
