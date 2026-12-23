using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.TypeSystem;

public static partial class TypeChecker
{
    // 动态函数的形参与返回值可以在调用时校验，绑定时仍须检查参数数量及已知类型。
    private static bool MatchesAssignment(string expected, string actual, LangValueType value) =>
        value is FuncLangValue or AsyncFuncLangValue &&
        (FunctionTypeCompatibility.IsArrowAnnotation(expected) ||
         expected.StartsWith("function<", StringComparison.OrdinalIgnoreCase) || expected == "async_func")
            ? FunctionTypeCompatibility.MatchesExpected(expected, value)
            : IsAssignmentCompatible(expected, actual);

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
        var expectedUnion = TypeTextSplitter.SplitTopLevel(expectedType, '|');
        if (expectedUnion.Count > 1)
            return expectedUnion.Any(part => IsFunctionTypeCompatible(part.Trim(), actualType));
        var expectedIntersection = TypeTextSplitter.SplitTopLevel(expectedType, '&');
        if (expectedIntersection.Count > 1)
            return expectedIntersection.All(part => IsFunctionTypeCompatible(part.Trim(), actualType));
        var actualUnion = TypeTextSplitter.SplitTopLevel(actualType, '|');
        if (actualUnion.Count > 1)
            return actualUnion.Any(part => IsFunctionTypeCompatible(expectedType, part.Trim()));
        var expectedBase = GetBaseTypeName(expectedType);
        var actualBase = GetBaseTypeName(actualType);
        var expectedIsFunc = expectedBase is "function" or "async_func" ||
                             FunctionTypeCompatibility.IsArrowAnnotation(expectedType);
        var actualIsFunc = actualBase is "function" or "async_func" ||
                           FunctionTypeCompatibility.IsArrowAnnotation(actualType);
        if (!expectedIsFunc || !actualIsFunc)
            return false;
        if (expectedBase == "async_func" && actualBase != "async_func")
            return false;
        if (!FunctionTypeCompatibility.TryParseShape(expectedType, out var expectedShape))
            return expectedBase is "function" or "async_func";
        if (!FunctionTypeCompatibility.TryParseShape(actualType, out var actualShape))
            return actualBase is "function" or "async_func";
        if (expectedShape.IsAsync != actualShape.IsAsync ||
            expectedShape.Parameters.Count != actualShape.Parameters.Count)
            return false;
        for (var i = 0; i < expectedShape.Parameters.Count; i++)
        {
            var expectedParam = expectedShape.Parameters[i];
            var actualParam = actualShape.Parameters[i];
            if (!IsTypeCompatible(expectedParam, actualParam) &&
                !IsTypeCompatible(actualParam, expectedParam))
                return false;
        }

        return IsTypeCompatible(expectedShape.ReturnType, actualShape.ReturnType);
    }
}
