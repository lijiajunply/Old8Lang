using Old8Lang.Ide.Core.Lsp;

namespace Old8Lang.Ide.Core.Ui;

public sealed record SignatureHelpPresentation(
    string Prefix,
    string ActiveParameter,
    string Suffix,
    string ParameterLabel,
    string AccessibleText)
{
    public static readonly SignatureHelpPresentation Empty = new("", "", "", "", "");
}

/// <summary>状态栏签名文本格式：仅在有当前签名时显示，并给出从 1 开始的参数序号。</summary>
public static class SignatureHelpFormatter
{
    public static string Format(LspSignatureHelpResult? result)
    {
        if (result is null || string.IsNullOrWhiteSpace(result.ActiveSignatureLabel))
        {
            return "";
        }

        var parameterNumber = Math.Max(1, result.ActiveParameter + 1);
        if (result.Parameters.Count > 0)
        {
            parameterNumber = Math.Min(parameterNumber, result.Parameters.Count);
        }

        return $"{result.ActiveSignatureLabel}  [参数 {parameterNumber}]";
    }

    public static SignatureHelpPresentation Present(LspSignatureHelpResult? result)
    {
        if (result is null || string.IsNullOrWhiteSpace(result.ActiveSignatureLabel))
        {
            return SignatureHelpPresentation.Empty;
        }

        var signature = result.ActiveSignatureLabel;
        var activeIndex = result.Parameters.Count == 0
            ? 0
            : Math.Clamp(result.ActiveParameter, 0, result.Parameters.Count - 1);
        var searchFrom = Math.Max(0, signature.IndexOf('(') + 1);
        var activeStart = -1;
        var activeLength = 0;
        for (var index = 0; index < result.Parameters.Count; index++)
        {
            var label = result.Parameters[index];
            if (string.IsNullOrEmpty(label))
            {
                continue;
            }

            var found = signature.IndexOf(label, searchFrom, StringComparison.Ordinal);
            if (found < 0)
            {
                continue;
            }

            if (index == activeIndex)
            {
                activeStart = found;
                activeLength = label.Length;
                break;
            }

            searchFrom = found + label.Length;
        }

        if (activeStart < 0)
        {
            return new SignatureHelpPresentation(
                signature,
                "",
                "",
                $"[参数 {Math.Max(1, result.ActiveParameter + 1)}]",
                Format(result));
        }

        return new SignatureHelpPresentation(
            signature[..activeStart],
            signature.Substring(activeStart, activeLength),
            signature[(activeStart + activeLength)..],
            $"[参数 {Math.Max(1, result.ActiveParameter + 1)}]",
            Format(result));
    }
}
