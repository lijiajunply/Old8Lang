using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Syntax;

namespace Old8Lang.Runtime.Contracts;

public static partial class ComptimeRuntime
{
    private const string ComptimeRuleVersion = "1";
    private sealed record CacheEntry(ScalarLiteralExpression Literal, string Fingerprint);

    // 函数表每次语义准备都会重建，同一实例的指纹只需计算一次，避免循环内的 comptime 反复序列化函数体。
    private static readonly ConditionalWeakTable<Dictionary<string, List<FunctionSyntax>>, string> Fingerprints = new();

    private static string BuildFingerprint(Dictionary<string, List<FunctionSyntax>> functions)
    {
        var builder = new System.Text.StringBuilder();
        builder.Append("comptime-rules:").Append(ComptimeRuleVersion).Append('|');
        foreach (var name in functions.Keys.OrderBy(static key => key, StringComparer.Ordinal))
        {
            builder.Append(name).Append('=');
            foreach (var function in functions[name])
            {
                builder.Append(function.IsAsync ? "async:" : "sync:")
                    .Append(function.IsExpressionBody ? "expr:" : "block:")
                    .Append(function.Id?.AssumptionType ?? string.Empty).Append('(');
                foreach (var parameter in function.Parameters)
                    builder.Append(parameter.IdName).Append(':').Append(parameter.AssumptionType ?? string.Empty).Append(',');
                builder.Append(")=>{").Append(function.Body).Append("};");
            }
        }

        return builder.ToString();
    }
}
