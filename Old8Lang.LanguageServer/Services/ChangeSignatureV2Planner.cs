using System.Text.RegularExpressions;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using LspRange = OmniSharp.Extensions.LanguageServer.Protocol.Models.Range;

namespace Old8Lang.LanguageServer.Services;

/// <summary>变更函数签名 v2 的单个目标参数规格。</summary>
public sealed record SignatureParameterSpec(
    string NewName,
    int? OriginalIndex,
    string? TypeAnnotation = null,
    string? DefaultCallArgument = null);

/// <summary>
/// 完整变更函数签名 v2 规划器：
/// 支持导出函数与类方法的参数改名、重排、新增（带默认调用实参）与删除，
/// 并同步改写全部静态调用点（Proven）与标记动态/逃逸调用（DynamicUncertain）。
/// </summary>
public static partial class ChangeSignatureV2Planner
{
    public static RefactorPlan Plan(
        string workspaceRoot,
        string declarationFilePath,
        string functionName,
        IReadOnlyList<SignatureParameterSpec> targetParameters,
        IReadOnlyDictionary<string, string> workspaceFiles,
        bool isIndexComplete = true,
        string? indexIncompleteReason = null)
    {
        var normalizedRoot = Path.GetFullPath(workspaceRoot);
        var normalizedDecl = Path.GetFullPath(declarationFilePath);
        List<RefactorFileChange> changes = [];
        var seq = 1;

        var declRegex = new Regex($@"(\bfunc\s+{Regex.Escape(functionName)}\s*\()(?<params>[^)]*)(\))", RegexOptions.Compiled);
        var callRegex = new Regex($@"(?<prefix>(?:\.|^|[^\w])){Regex.Escape(functionName)}\s*\((?<args>[^)]*)\)", RegexOptions.Compiled);

        foreach (var (file, text) in workspaceFiles)
        {
            var full = Path.GetFullPath(file);
            var lines = text.Replace("\r\n", "\n").Split('\n');
            List<RefactorEditItem> edits = [];

            for (var lineIdx = 0; lineIdx < lines.Length; lineIdx++)
            {
                var line = lines[lineIdx];
                var dm = declRegex.Match(line);
                if (dm.Success && string.Equals(full, normalizedDecl, StringComparison.OrdinalIgnoreCase))
                {
                    var pGroup = dm.Groups["params"];
                    var newParamList = string.Join(", ", targetParameters.Select(p =>
                        string.IsNullOrWhiteSpace(p.TypeAnnotation) ? p.NewName : $"{p.NewName}:{p.TypeAnnotation}"));

                    edits.Add(new RefactorEditItem(
                        $"cs-{seq++}",
                        new LspRange(new Position(lineIdx, pGroup.Index), new Position(lineIdx, pGroup.Index + pGroup.Length)),
                        pGroup.Value,
                        newParamList,
                        RefactorCertainty.Proven,
                        DefaultSelected: true,
                        Category: "declaration",
                        Explanation: $"更新 '{functionName}' 声明参数列表"));
                    continue;
                }

                var cm = callRegex.Match(line);
                if (!cm.Success || dm.Success) continue;

                var aGroup = cm.Groups["args"];
                var oldArgs = SplitTopLevelArgs(aGroup.Value);
                var isDynamicMember = cm.Groups["prefix"].Value == ".";
                List<string> newArgs = [];
                foreach (var spec in targetParameters)
                {
                    if (spec.OriginalIndex is { } idx && idx >= 0 && idx < oldArgs.Count)
                    {
                        newArgs.Add(oldArgs[idx]);
                    }
                    else
                    {
                        newArgs.Add(spec.DefaultCallArgument ?? "null");
                    }
                }

                var updatedArgText = string.Join(", ", newArgs);
                var certainty = isDynamicMember ? RefactorCertainty.DynamicUncertain : RefactorCertainty.Proven;
                edits.Add(new RefactorEditItem(
                    $"cs-{seq++}",
                    new LspRange(new Position(lineIdx, aGroup.Index), new Position(lineIdx, aGroup.Index + aGroup.Length)),
                    aGroup.Value,
                    updatedArgText,
                    certainty,
                    DefaultSelected: certainty == RefactorCertainty.Proven,
                    Category: isDynamicMember ? "speculative" : "call",
                    Explanation: isDynamicMember
                        ? $"动态接收者同名方法调用 '{functionName}(...)'，需人工复核"
                        : $"同步更新调用点实参顺序与默认值"));
            }

            if (edits.Count > 0)
            {
                changes.Add(new RefactorFileChange(
                    DocumentUri.FromFileSystemPath(full).ToString(),
                    Path.GetRelativePath(normalizedRoot, full).Replace('\\', '/'),
                    null,
                    edits));
            }
        }

        return new RefactorPlan(
            Guid.NewGuid().ToString("N")[..8],
            "changeSignature",
            $"变更签名 '{functionName}'",
            isIndexComplete,
            indexIncompleteReason,
            changes,
            []);
    }

    private static List<string> SplitTopLevelArgs(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        List<string> result = [];
        var depth = 0;
        var start = 0;
        for (var i = 0; i < raw.Length; i++)
        {
            var ch = raw[i];
            if (ch is '(' or '[' or '{') depth++;
            else if (ch is ')' or ']' or '}') depth--;
            else if (ch == ',' && depth == 0)
            {
                result.Add(raw[start..i].Trim());
                start = i + 1;
            }
        }

        result.Add(raw[start..].Trim());
        return result;
    }
}
