using System.Text.RegularExpressions;

namespace Old8Lang.Ide.Core.Testing;

/// <summary>测试运行协议事件（与 CLI JSONL 通道对应）。</summary>
public sealed record TestRunEventDto(
    int ProtocolVersion,
    string RunId,
    string Kind,
    string? File = null,
    string? Suite = null,
    string? Case = null,
    string? CaseId = null,
    int? Line = null,
    int? Column = null,
    string? Status = null,
    long? DurationMs = null,
    string? Error = null,
    bool? RuntimeDiscovered = null,
    int? Total = null,
    int? Passed = null,
    int? Failed = null,
    string? ParentCaseId = null);

public sealed record TestRunSummary(
    string Status,
    bool Complete,
    int Total,
    int Passed,
    int Failed,
    string? Error);

/// <summary>
/// 桌面 IDE 与 CLI 测试协议共用的纯逻辑：提取测试脚本入口、构造参数、解析事件与汇总状态。
/// </summary>
public static class TestProtocol
{
    private static readonly Regex AnsiPattern = new(@"\u001b\[[0-9;]*[A-Za-z]", RegexOptions.Compiled);

    /// <summary>从 o8package.json 的脚本命令中取出 .old8 / .ol 测试入口路径（相对项目根）。</summary>
    public static string? ExtractScriptTarget(string? scriptCommand)
    {
        if (string.IsNullOrWhiteSpace(scriptCommand))
        {
            return null;
        }

        foreach (var rawToken in scriptCommand.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            var token = rawToken.Trim('"', '\'');
            if (token.Contains('$', StringComparison.Ordinal))
            {
                continue;
            }

            if (token.EndsWith(".old8", StringComparison.OrdinalIgnoreCase) ||
                token.EndsWith(".ol", StringComparison.OrdinalIgnoreCase))
            {
                return token;
            }
        }

        return null;
    }

    /// <summary>构造追加到 <c>run test</c> 之后的测试运行参数。</summary>
    public static IReadOnlyList<string> BuildRunArguments(
        IReadOnlyList<string> filters,
        string eventsPath,
        string runId)
    {
        var args = new List<string>
        {
            "--test-events",
            eventsPath,
            "--test-run-id",
            runId
        };

        foreach (var filter in filters)
        {
            args.Add("--test-filter");
            args.Add(filter);
        }

        return args;
    }

    public static IReadOnlyList<TestRunEventDto> ParseEvents(string content)
    {
        var events = new List<TestRunEventDto>();
        foreach (var line in content.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            try
            {
                var parsed = System.Text.Json.JsonSerializer.Deserialize<TestRunEventDto>(
                    trimmed,
                    new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (parsed is { ProtocolVersion: > 0 } && !string.IsNullOrEmpty(parsed.Kind))
                {
                    events.Add(parsed);
                }
            }
            catch (Exception caughtException) when (caughtException is System.Text.Json.JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
                // 忽略损坏行，完整性由 finish 事件判定
            }
        }

        return events;
    }

    public static TestRunSummary Summarize(IReadOnlyList<TestRunEventDto> events)
    {
        var finish = events.LastOrDefault(e => string.Equals(e.Kind, "finish", StringComparison.Ordinal));
        if (finish is null)
        {
            var cases = events.Where(e => string.Equals(e.Kind, "case", StringComparison.Ordinal)).ToList();
            return new TestRunSummary(
                "incomplete",
                Complete: false,
                Total: cases.Count,
                Passed: cases.Count(e => string.Equals(e.Status, "passed", StringComparison.Ordinal)),
                Failed: cases.Count(e => string.Equals(e.Status, "failed", StringComparison.Ordinal)),
                Error: "测试运行未输出完成事件（可能被中断或异常退出）");
        }

        return new TestRunSummary(
            finish.Status ?? "incomplete",
            Complete: true,
            finish.Total ?? 0,
            finish.Passed ?? 0,
            finish.Failed ?? 0,
            finish.Error);
    }

    /// <summary>
    /// 取指定用例的结果。参数化声明没有自己的事件，合并它的各组数据：任意一组失败即为失败。
    /// </summary>
    public static TestRunEventDto? FindCaseResult(IReadOnlyList<TestRunEventDto> events, string caseId)
    {
        var cases = events.Where(e => string.Equals(e.Kind, "case", StringComparison.Ordinal)).ToList();
        if (cases.LastOrDefault(e => string.Equals(e.CaseId, caseId, StringComparison.Ordinal)) is { } own)
        {
            return own;
        }

        var data = cases.Where(e => string.Equals(e.ParentCaseId, caseId, StringComparison.Ordinal)).ToList();
        if (data.Count == 0)
        {
            return null;
        }

        var failed = data.Where(e => !string.Equals(e.Status, "passed", StringComparison.Ordinal)).ToList();
        return data[0] with
        {
            CaseId = caseId,
            ParentCaseId = null,
            Status = failed.Count == 0 ? "passed" : "failed",
            DurationMs = data.Sum(e => e.DurationMs ?? 0),
            Error = failed.Count == 0 ? null : string.Join("\n", failed.Select(e => $"{e.Case}: {e.Error}"))
        };
    }

    public static string StripAnsi(string? text)
        => AnsiPattern.Replace(text ?? string.Empty, string.Empty);
}
