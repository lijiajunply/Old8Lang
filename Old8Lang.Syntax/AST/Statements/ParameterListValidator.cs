using Old8Lang.AST.Expression;
using Old8Lang.Error;

namespace Old8Lang.AST.Statement;

/// <summary>
/// 函数形参列表的声明期校验：重复形参名与 <c>params</c> 参数的位置 / 类型规则。
/// </summary>
/// <remarks>
/// 规则在解析阶段统一执行，三种执行模式都会在解析期得到同一个 <c>SYNTAX_ERROR</c>，
/// 不再依赖各后端在编译 / 执行期各自校验（此前 VM 完全缺省 <c>params</c> 位置校验）。
/// </remarks>
internal static class ParameterListValidator
{
    /// <summary>
    /// 校验函数（含方法、异步函数）的形参列表。
    /// </summary>
    /// <param name="functionName">函数名，用于错误信息（匿名函数可为 null）</param>
    /// <param name="parameters">形参列表</param>
    /// <exception cref="SyntaxError">形参名重复或 params 参数使用不当时抛出</exception>
    public static void Validate(string? functionName, IReadOnlyList<LangId> parameters)
    {
        ValidateDuplicateNames(functionName, parameters);
        ValidateParamsParameter(functionName, parameters);
    }

    /// <summary>
    /// 规则 0：形参名不能重复。
    /// </summary>
    private static void ValidateDuplicateNames(string? functionName, IReadOnlyList<LangId> parameters)
    {
        if (parameters.Count < 2)
        {
            return;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in parameters)
        {
            if (string.IsNullOrEmpty(parameter.IdName))
            {
                continue;
            }

            if (!seen.Add(parameter.IdName))
            {
                throw new SyntaxError(
                    parameter.Position,
                    $"函数 '{functionName}' 的参数名 '{parameter.IdName}' 重复声明");
            }
        }
    }

    /// <summary>
    /// 规则 1-4：params 参数必须唯一、位于参数列表末尾、声明为数组类型且不能有默认值。
    /// </summary>
    private static void ValidateParamsParameter(string? functionName, IReadOnlyList<LangId> parameters)
    {
        if (parameters.Count == 0)
        {
            return;
        }

        var paramsIndices = new List<int>();
        for (var i = 0; i < parameters.Count; i++)
        {
            if (parameters[i].IsParams)
            {
                paramsIndices.Add(i);
            }
        }

        if (paramsIndices.Count == 0)
        {
            return;
        }

        if (paramsIndices.Count > 1)
        {
            var extraParams = parameters[paramsIndices[1]];
            throw new SyntaxError(
                extraParams.Position,
                $"函数 '{functionName}' 只能有一个 params 参数，但发现了 {paramsIndices.Count} 个");
        }

        var paramsIndex = paramsIndices[0];
        var paramsId = parameters[paramsIndex];

        if (paramsIndex != parameters.Count - 1)
        {
            throw new SyntaxError(
                paramsId.Position,
                $"函数 '{functionName}' 的 params 参数 '{paramsId.IdName}' 必须是参数列表的最后一个参数");
        }

        if (string.IsNullOrEmpty(paramsId.AssumptionType))
        {
            throw new SyntaxError(
                paramsId.Position,
                $"函数 '{functionName}' 的 params 参数 '{paramsId.IdName}' 必须有类型注解，且必须是数组类型（例如 array<int>）");
        }

        var typeAnnotation = paramsId.AssumptionType.ToLowerInvariant().Trim();
        if (!typeAnnotation.StartsWith("array<") || !typeAnnotation.EndsWith(">"))
        {
            throw new SyntaxError(
                paramsId.Position,
                $"函数 '{functionName}' 的 params 参数 '{paramsId.IdName}' 的类型必须是数组类型（例如 array<int>），但当前类型为 '{paramsId.AssumptionType}'");
        }

        if (paramsId.DefaultValue is not null)
        {
            throw new SyntaxError(
                paramsId.Position,
                $"函数 '{functionName}' 的 params 参数 '{paramsId.IdName}' 不能有默认值，params 参数会自动处理为空数组");
        }
    }
}
