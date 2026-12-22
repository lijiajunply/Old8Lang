using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 虚拟机结构化错误构造与 super 实参元数校验辅助类。
/// </summary>
internal static class VmExceptionAndSuperValidationHelper
{
    public static Old8Exception CreateStructuredError(string category, string message, SourcePosition position) =>
        category switch
        {
            "type" => new TypeError(position, message),
            "argument" => new ArgumentError(position, message),
            _ => new InvalidOperationError(position, message)
        };

    public static void ValidateSuperArguments(MethodMetadata method, object?[] arguments, SourcePosition position)
    {
        var function = method.Function;
        const int thisOffset = 1;
        var userParameterCount = Math.Max(0, function.Parameters.Count - thisOffset);

        if (function.ParamsParameterIndex >= 0)
        {
            var regularCount = Math.Max(0, function.ParamsParameterIndex - thisOffset);
            if (arguments.Length < regularCount)
            {
                throw new ArgumentError(position,
                    $"函数 '{method.Name}' 至少需要 {regularCount} 个参数，但实际提供了 {arguments.Length} 个参数");
            }

            return;
        }

        if (arguments.Length > userParameterCount)
        {
            throw new ArgumentError(position,
                $"函数 '{method.Name}' 期望最多 {userParameterCount} 个参数，但实际提供了 {arguments.Length} 个参数");
        }

        for (var i = arguments.Length; i < userParameterCount; i++)
        {
            var parameterIndex = i + thisOffset;
            var hasDefault = parameterIndex < function.DefaultValues.Count &&
                             function.DefaultValues[parameterIndex] != null;
            if (hasDefault)
            {
                continue;
            }

            var parameterName = parameterIndex < function.Parameters.Count
                ? function.Parameters[parameterIndex]
                : $"参数{i}";
            throw new ArgumentError(position,
                $"函数 '{method.Name}' 的参数 '{parameterName}' 缺少实参且没有默认值");
        }
    }
}
