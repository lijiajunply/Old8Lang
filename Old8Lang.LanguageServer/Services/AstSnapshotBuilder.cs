using System.Collections;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Tooling.Protocol;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 将语法分析得到的 <see cref="DocumentParseResult"/> 投影为可序列化的版本化 <see cref="AstSnapshotDto"/>。
/// 仅沿 <see cref="IOldLangTree"/> 语法节点白名单遍历，绝不反射展开运行时对象图。
/// </summary>
public static class AstSnapshotBuilder
{
    private const int DefaultMaxDepth = 64;
    private const int DefaultMaxNodes = 20_000;

    /// <summary>
    /// 从解析结果构建 AST 快照。
    /// </summary>
    public static AstSnapshotDto Build(
        DocumentParseResult? parseResult,
        string uri,
        int? requestedDocumentVersion = null,
        int maxDepth = DefaultMaxDepth,
        int maxNodes = DefaultMaxNodes,
        string? preprocessorSignature = null)
    {
        if (parseResult is null)
        {
            return new AstSnapshotDto(
                ToolingProtocolConstants.ProtocolVersion,
                uri,
                requestedDocumentVersion,
                0,
                "not_found",
                "文档尚未打开或未解析。",
                preprocessorSignature,
                null,
                [],
                0,
                false);
        }

        if (requestedDocumentVersion.HasValue &&
            parseResult.DocumentVersion.HasValue &&
            parseResult.DocumentVersion.Value != requestedDocumentVersion.Value)
        {
            return new AstSnapshotDto(
                ToolingProtocolConstants.ProtocolVersion,
                parseResult.Uri,
                parseResult.DocumentVersion,
                parseResult.Version,
                "version_mismatch",
                $"请求版本 {requestedDocumentVersion.Value} 与当前已解析版本 {parseResult.DocumentVersion.Value} 不一致。",
                preprocessorSignature,
                null,
                ProjectDiagnostics(parseResult),
                0,
                false);
        }

        var diagnostics = ProjectDiagnostics(parseResult);
        if (parseResult.Ast is null)
        {
            var firstError = diagnostics.FirstOrDefault(d => d.Severity == "error")?.Message;
            return new AstSnapshotDto(
                ToolingProtocolConstants.ProtocolVersion,
                parseResult.Uri,
                parseResult.DocumentVersion,
                parseResult.Version,
                "parse_failed",
                string.IsNullOrWhiteSpace(firstError) ? "当前版本解析失败。" : $"当前版本解析失败：{firstError}",
                preprocessorSignature,
                null,
                diagnostics,
                0,
                false);
        }

        var clampedMaxDepth = Math.Clamp(maxDepth, 1, 256);
        var clampedMaxNodes = Math.Clamp(maxNodes, 1, 100_000);
        var lines = SplitLines(parseResult.Text);
        var context = new ProjectionContext(clampedMaxDepth, clampedMaxNodes, lines);
        var root = ProjectNode(parseResult.Ast, context, 0, "n0");

        return new AstSnapshotDto(
            ToolingProtocolConstants.ProtocolVersion,
            parseResult.Uri,
            parseResult.DocumentVersion,
            parseResult.Version,
            "ok",
            null,
            preprocessorSignature,
            root,
            diagnostics,
            context.NodeCount,
            context.Truncated);
    }

    private static AstNodeDto ProjectNode(
        IOldLangTree node,
        ProjectionContext context,
        int depth,
        string nodeId)
    {
        context.NodeCount++;
        var type = node.GetType();
        var kind = type.Name;
        var properties = new Dictionary<string, string>(StringComparer.Ordinal);
        var childNodes = new List<(string Role, IOldLangTree Child)>();

        if (context.Visited.Add(node))
        {
            CollectScalarPropertiesAndChildren(node, type, properties, childNodes);
        }

        var label = BuildLabel(kind, properties);
        var summary = BuildSummary(properties);
        var location = ToLocationDto(node.Position, context.Lines);

        var projectedChildren = new List<AstNodeDto>();
        var truncated = false;

        if (depth >= context.MaxDepth && childNodes.Count > 0)
        {
            truncated = true;
            context.Truncated = true;
        }
        else
        {
            for (int i = 0; i < childNodes.Count; i++)
            {
                if (context.NodeCount >= context.MaxNodes)
                {
                    truncated = true;
                    context.Truncated = true;
                    break;
                }

                var (_, child) = childNodes[i];
                var childDto = ProjectNode(child, context, depth + 1, $"{nodeId}.{i}");
                projectedChildren.Add(childDto);
            }
        }

        return new AstNodeDto(
            nodeId,
            kind,
            label,
            summary,
            properties,
            location,
            projectedChildren,
            childNodes.Count,
            truncated);
    }

    private static void CollectScalarPropertiesAndChildren(
        IOldLangTree node,
        Type type,
        Dictionary<string, string> properties,
        List<(string Role, IOldLangTree Child)> childNodes)
    {
        var seenChildren = new HashSet<IOldLangTree>(ReferenceEqualityComparer.Instance);

        // 先通过 OldStatement 索引器收集顺序子语句
        if (node is OldStatement statement)
        {
            var count = statement.Count;
            for (int i = 0; i < count; i++)
            {
                OldStatement? child;
                try
                {
                    child = statement[i];
                }
                catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                {
                    break;
                }

                if (child is not null && seenChildren.Add(child))
                {
                    childNodes.Add(($"Statement[{i}]", child));
                }
            }
        }

        // 只检查声明在 Old8Lang.AST 命名空间下的语法节点属性（白名单）
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (prop.GetIndexParameters().Length > 0 || !prop.CanRead)
            {
                continue;
            }

            if (prop.Name is "Position" or "Count" or "Item" or "Parent" or "Scope" or "Manager")
            {
                continue;
            }

            object? value;
            try
            {
                value = prop.GetValue(node);
            }
            catch (Exception caughtException) when (caughtException is TargetInvocationException or AmbiguousMatchException or ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
                continue;
            }

            if (value is null)
            {
                continue;
            }

            if (value is IOldLangTree childTree)
            {
                if (seenChildren.Add(childTree))
                {
                    childNodes.Add((prop.Name, childTree));
                }
                continue;
            }

            if (value is string str)
            {
                if (!string.IsNullOrEmpty(str))
                {
                    properties[prop.Name] = Truncate(str, 120);
                }
                continue;
            }

            if (IsScalarType(value.GetType()))
            {
                properties[prop.Name] = Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
                continue;
            }

            if (value is IEnumerable enumerable)
            {
                int idx = 0;
                foreach (var item in enumerable)
                {
                    if (item is IOldLangTree elemTree && seenChildren.Add(elemTree))
                    {
                        childNodes.Add(($"{prop.Name}[{idx}]", elemTree));
                    }
                    idx++;
                    if (idx > 5000)
                    {
                        break;
                    }
                }
            }
        }
    }

    private static bool IsScalarType(Type t)
    {
        return t.IsPrimitive || t.IsEnum || t == typeof(decimal);
    }

    private static string BuildLabel(string kind, Dictionary<string, string> properties)
    {
        string? name = null;
        foreach (var key in new[] { "IdName", "Name", "FuncName", "ClassName", "ModuleName", "Operator", "Op", "Value" })
        {
            if (properties.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
            {
                name = val;
                break;
            }
        }

        return name is null ? kind : $"{kind} ({name})";
    }

    private static string? BuildSummary(Dictionary<string, string> properties)
    {
        if (properties.Count == 0)
        {
            return null;
        }

        return string.Join(", ", properties.Take(4).Select(kv => $"{kv.Key}={kv.Value}"));
    }

    /// <summary>
    /// 将 Old8Lang 的 <see cref="SourcePosition"/>（1 起始行，0 起始列）转换为 0 起始 UTF-16 坐标。
    /// 仅提供可信起点（<c>HasEndRange = false</c>），绝不伪造结束位置。
    /// </summary>
    public static SourceLocationDto? ToLocationDto(SourcePosition position, string[]? sourceLines = null)
    {
        if (position.Line <= 0)
        {
            return null;
        }

        var zeroBasedLine = position.Line - 1;
        var zeroBasedCol = Math.Max(0, position.Column);

        if (sourceLines is not null && zeroBasedLine < sourceLines.Length)
        {
            var lineText = sourceLines[zeroBasedLine];
            zeroBasedCol = Math.Min(zeroBasedCol, lineText.Length);
        }

        return new SourceLocationDto(
            position.FileName,
            position.Line,
            position.Column,
            new SourcePointDto(zeroBasedLine, zeroBasedCol),
            HasEndRange: false,
            Utf16Range: null);
    }

    private static IReadOnlyList<ToolingDiagnosticDto> ProjectDiagnostics(DocumentParseResult result)
    {
        return [.. result.Diagnostics
            .Select(d => new ToolingDiagnosticDto(
                Severity: d.Severity switch
                {
                    DiagnosticSeverity.Error => "error",
                    DiagnosticSeverity.Warning => "warning",
                    DiagnosticSeverity.Information => "info",
                    _ => "hint"
                },
                Message: d.Message,
                FilePath: result.Uri,
                Line: d.Line,
                Column: d.Column,
                Source: d.Source))];
    }

    private static string[] SplitLines(string text)
    {
        return string.IsNullOrEmpty(text) ? [] : text.Replace("\r\n", "\n").Split('\n');
    }

    private static string Truncate(string value, int maxLength)
    {
        return value.Length <= maxLength ? value : $"{value[..maxLength]}...";
    }

    private sealed class ProjectionContext(int maxDepth, int maxNodes, string[] lines)
    {
        public int MaxDepth { get; } = maxDepth;
        public int MaxNodes { get; } = maxNodes;
        public string[] Lines { get; } = lines;
        public HashSet<IOldLangTree> Visited { get; } = new(ReferenceEqualityComparer.Instance);
        public int NodeCount { get; set; }
        public bool Truncated { get; set; }
    }
}
