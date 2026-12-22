using Old8Lang.AST.Expression.Value;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 函数值类型注解的统一描述（TypeChecker 与 TypeAnnotationManager 共用）。
/// </summary>
internal static class FunctionTypeDescription
{
    /// <summary>
    /// 获取函数值的完整类型字符串。
    /// 格式: function&lt;param1, param2, ..., returnType&gt;
    /// 规则: 最后一个泛型参数是返回值类型，前面的都是参数类型
    /// </summary>
    internal static string Describe(FuncLangValue funcValue)
    {
        // 形参绑定写入的完整函数签名优先（例如 function<A, B> 在泛型实例化后解析为
        // function<int, int>），它描述的是当前绑定的声明契约，不改变原闭包节点。
        if (!string.IsNullOrWhiteSpace(funcValue.DeclaredFunctionType))
        {
            return funcValue.DeclaredFunctionType.Trim();
        }

        // 如果是原生方法（Method 不为 null），返回基本 function 类型
        if (funcValue.Method is not null)
        {
            return "function";
        }

        // 获取返回类型
        var returnType = funcValue.Id?.AssumptionType;

        // 如果没有返回类型注解，返回基本 function 类型
        // 这样可以兼容没有完整类型注解的 lambda 表达式
        if (string.IsNullOrEmpty(returnType))
        {
            return "function";
        }

        var typeParams = new List<string>();

        // 添加参数类型
        if (funcValue.Ids is not null)
        {
            foreach (var param in funcValue.Ids)
            {
                var paramType = param.AssumptionType;
                if (string.IsNullOrEmpty(paramType))
                {
                    // 如果参数没有类型注解，返回基本 function 类型
                    return "function";
                }
                typeParams.Add(paramType);
            }
        }

        // 添加返回类型
        typeParams.Add(returnType);

        // 如果只有返回类型（无参数函数），格式为 function<returnType>
        // 如果有参数，格式为 function<param1, param2, ..., returnType>
        return $"function<{string.Join(", ", typeParams)}>";
    }

    /// <summary>
    /// 解析完整函数签名 <c>function&lt;param1, ..., returnType&gt;</c>。
    /// 返回 false 表示只有裸 <c>function</c> 或格式不完整，不能作为调用返回证据。
    /// </summary>
    internal static bool TryParseInvocationSignature(
        string? functionType,
        out List<string> parameters,
        out string returnType)
    {
        parameters = [];
        returnType = string.Empty;
        if (string.IsNullOrWhiteSpace(functionType))
        {
            return false;
        }

        var trimmed = functionType.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[6..].Trim();
        }
        if (trimmed.EndsWith('?'))
        {
            trimmed = trimmed[..^1].Trim();
        }
        if (!trimmed.StartsWith("function<", StringComparison.OrdinalIgnoreCase) ||
            !trimmed.EndsWith('>'))
        {
            return false;
        }

        var closeIndex = trimmed.LastIndexOf('>');
        var inner = trimmed["function<".Length..closeIndex].Trim();
        if (inner.Length == 0)
        {
            return false;
        }

        var parts = FuncGenericTypeSyntaxHelper.SplitGenericParameters(inner);
        if (parts.Count == 0)
        {
            return false;
        }

        for (var i = 0; i < parts.Count; i++)
        {
            var part = parts[i].Trim();
            if (part.Length == 0)
            {
                return false;
            }

            if (i < parts.Count - 1)
            {
                parameters.Add(part);
            }
            else
            {
                returnType = part;
            }
        }

        return returnType.Length > 0;
    }
}