namespace Old8Lang.TypeSystem;

/// <summary>
/// 类型推断约束键的统一编码。
/// </summary>
/// <remarks>
/// 声明侧与调用侧必须使用完全相同的键，否则同一个参数会产生两条互不相干的约束，
/// 多调用点合并永远不会发生。旧格式（<c>{func}$param${i}${name}</c> 与
/// <c>{func}$return</c>）仍可解析，用于兼容既有调用方。
/// </remarks>
public static class TypeInferenceKeys
{
    /// <summary>参数键中缀。</summary>
    public const string ParamInfix = "#param#";

    /// <summary>返回键后缀。</summary>
    public const string ReturnInfix = "#return";

    /// <summary>旧版参数键中缀（仅用于解析旧键）。</summary>
    private const string LegacyParamInfix = "$param$";

    /// <summary>旧版返回键后缀（仅用于解析旧键）。</summary>
    private const string LegacyReturnSuffix = "$return";

    /// <summary>
    /// 构造参数键，例如 <c>add#param#0</c>。
    /// </summary>
    public static string Param(string functionName, int index) => $"{functionName}{ParamInfix}{index}";

    /// <summary>
    /// 构造返回键，例如 <c>add#return</c>。
    /// </summary>
    public static string Return(string functionName) => $"{functionName}{ReturnInfix}";

    /// <summary>
    /// 判断键是否为参数键（新旧格式均可）。
    /// </summary>
    public static bool IsParamKey(string key) =>
        key.Contains(ParamInfix, StringComparison.Ordinal) ||
        key.Contains(LegacyParamInfix, StringComparison.Ordinal);

    /// <summary>
    /// 判断键是否为返回键（新旧格式均可）。
    /// </summary>
    public static bool IsReturnKey(string key) =>
        key.EndsWith(ReturnInfix, StringComparison.Ordinal) ||
        key.EndsWith(LegacyReturnSuffix, StringComparison.Ordinal);

    /// <summary>
    /// 解析参数键，返回函数名与参数序号。
    /// </summary>
    public static bool TryParseParam(string key, out string functionName, out int index)
    {
        functionName = "";
        index = -1;

        var position = key.LastIndexOf(ParamInfix, StringComparison.Ordinal);
        if (position > 0)
        {
            functionName = key[..position];
            return int.TryParse(key[(position + ParamInfix.Length)..], out index) && index >= 0;
        }

        // 旧格式：{funcName}$param${index}${paramName}
        var parts = key.Split(LegacyParamInfix);
        if (parts.Length != 2)
            return false;

        functionName = parts[0];
        var paramParts = parts[1].Split('$');
        return paramParts.Length >= 1 && int.TryParse(paramParts[0], out index) && index >= 0;
    }

    /// <summary>
    /// 解析返回键，返回函数名。
    /// </summary>
    public static bool TryParseReturn(string key, out string functionName)
    {
        functionName = "";

        if (key.EndsWith(ReturnInfix, StringComparison.Ordinal))
        {
            functionName = key[..^ReturnInfix.Length];
            return functionName.Length > 0;
        }

        if (key.EndsWith(LegacyReturnSuffix, StringComparison.Ordinal))
        {
            functionName = key[..^LegacyReturnSuffix.Length];
            return functionName.Length > 0;
        }

        return false;
    }
}
