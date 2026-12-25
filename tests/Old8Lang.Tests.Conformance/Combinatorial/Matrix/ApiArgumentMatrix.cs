using System.Text.Json;

namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>非法实参的种类。</summary>
internal enum ArgumentKind
{
    /// <summary>比最少参数少一个。</summary>
    Missing,

    /// <summary>比最多参数多一个。</summary>
    Extra,

    /// <summary>全部参数为 null。</summary>
    Null,

    /// <summary>全部参数为无关的用户类实例。</summary>
    WrongType
}

/// <summary>同名重载合并后的调用信息。</summary>
internal sealed record ApiSignature(string Id, string Receiver, string Name, int Min, int Max);

/// <summary>
/// API × 非法实参：统一预期为可被语言 <c>try/catch</c> 捕获、带错误码的语言级错误。
/// 签名来自 api-catalog.json 的参数个数；没有参数个数的条目不生成，由缺口清单跟踪。
/// </summary>
internal static class ApiArgumentMatrix
{
    private const int Unbounded = -1;

    /// <summary>接收者表达式；Global 直接调用，静态类用类名。未列出的接收者需要专门的前置步骤，不生成。</summary>
    private static readonly Dictionary<string, string> Receivers = new(StringComparer.Ordinal)
    {
        ["Global"] = "", ["Array"] = "[1, 2]", ["List"] = "{1, 2}", ["Dictionary"] = "{\"a\": 1}", ["String"] = "\"ab\"",
        ["Char"] = "'a'", ["Tuple"] = "(1, 2)", ["ValueType"] = "5", ["TypeValue"] = "typeof(5)",
        ["Result"] = "Result<int, string>.Ok(1)", ["DateTime"] = "", ["TimeSpan"] = ""
    };

    /// <summary>不生成的条目及原因。</summary>
    public static readonly IReadOnlyDictionary<string, string> Excluded = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Global.ToListAsync"] = "返回任务，错误在 await 时出现",
        ["Global.ForEachAsync"] = "返回任务，错误在 await 时出现",
        ["Global.CaptureAsync"] = "返回任务，且 IL 在编译期校验参数",
        ["Global.ReadLine"] = "读取标准输入",
        ["Global.Input"] = "读取标准输入",
        ["Global.Compiler"] = "调试入口，参数为编译器开关",
        ["Result.Capture"] = "静态工厂，清单误记为实例方法"
    };

    /// <summary>接受任意值的 API：null 与无关类型都是合法实参。</summary>
    private static readonly HashSet<string> AcceptsAnything = new(StringComparer.Ordinal)
    {
        "Global.JsonSerialize", "Global.JsonIsValid", "Global.JsonCompare", "Global.Lock", "Global.TypeOf", "Global.bool",
        "Global.Type", "Global.Assert", "Global.GetClassInfo", "Global.IsInstanceOf", "Global.HasMember",
        "List.Add", "List.Contains", "List.IndexOf", "List.LastIndexOf", "List.SingleOrDefault", "List.Remove",
        "Array.Contains", "Array.IndexOf", "Tuple.Contains", "Tuple.IndexOf",
        "Dictionary.ContainsKey", "Dictionary.ContainsValue", "Dictionary.Add", "Dictionary.Remove", "Dictionary.GetValue",
        "Dictionary.GetOrElse", "Dictionary.SetItem", "ValueType.Equal", "Result.GetOrDefault", "Result.GetOrElse", "Result.OnFailure"
    };

    /// <summary>null 有明确含义的 API：只对无关类型生成用例。</summary>
    private static readonly HashSet<string> AcceptsNull = new(StringComparer.Ordinal)
    {
        "Global.IsNullOrEmpty", "Global.IsNullOrWhiteSpace"
    };

    public static IReadOnlyList<ApiSignature> Signatures { get; } = Load();

    // 不公开：清单会收集所有公开的用例集合，而这里含有默认档不运行的组合。
    internal static IReadOnlyList<ConformanceCase> All { get; } =
    [
        .. from signature in Signatures
        from kind in Enum.GetValues<ArgumentKind>()
        let caseDef = Build(signature, kind)
        where caseDef is not null
        select MatrixDefectRules.Apply(caseDef, ApiMatrixDefects.Rules, kind.ToString(), signature.Receiver, signature.Name)
    ];

    /// <summary>默认档：每个 API 轮换抽取一种非法实参，加上全部已登记缺陷。</summary>
    public static bool IsInDefaultTier(ConformanceCase caseDef) => caseDef.KnownDefectModes.Count > 0 || Sampled.Contains(caseDef.CaseId);

    private static HashSet<string> Sampled { get; } =
    [
        .. All.GroupBy(c => c.ApiIds[0]).Select((group, index) => group.ElementAt(index % group.Count()).CaseId)
    ];

    public static ConformanceCase? Build(ApiSignature signature, ArgumentKind kind)
    {
        var name = $"{signature.Receiver}.{signature.Name}";
        string[]? arguments = kind switch
        {
            ArgumentKind.Missing when signature.Min > 0 => [.. Enumerable.Repeat("1", signature.Min - 1)],
            ArgumentKind.Extra when signature.Max != Unbounded => [.. Enumerable.Repeat("1", signature.Max + 1)],
            ArgumentKind.Null when signature.Min > 0 && !AcceptsAnything.Contains(name) && !AcceptsNull.Contains(name) =>
                [.. Enumerable.Repeat("null", signature.Min)],
            ArgumentKind.WrongType when signature.Min > 0 && !AcceptsAnything.Contains(name) =>
                [.. Enumerable.Repeat("Unrelated()", signature.Min)],
            _ => null
        };
        if (arguments is null)
        {
            return null;
        }

        var receiver = Receivers[signature.Receiver];
        var target = receiver.Length > 0 ? "target." : signature.Receiver == "Global" ? "" : signature.Receiver + ".";
        string[] lines =
        [
            "class Unrelated { }",
            .. receiver.Length > 0 ? new[] { $"target <- {receiver}" } : [],
            "try {",
            $"    {target}{signature.Name}({string.Join(", ", arguments)})",
            "    PrintLine(\"accepted\")",
            "} catch e {",
            "    PrintLine(e.ErrorCode is string)",
            "}"
        ];
        return Contract.Ok($"ARG-{signature.Id}-{signature.Name}-{kind}", $"{signature.Id}:invalid_args_negative",
            string.Join('\n', lines), "true");
    }

    private static List<ApiSignature> Load()
    {
        var path = Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "api-catalog.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var signatures =
            from entry in document.RootElement.GetProperty("entries").EnumerateArray()
            let id = entry.GetProperty("id").GetString()!
            let receiver = entry.GetProperty("receiverOrModule").GetString()!
            // API-INS-9xx 由 ApiInstanceMethodAliasContractTests 逐项验证；加入矩阵会改变其他 API 的固定抽样。
            where !id.StartsWith("API-INS-9", StringComparison.Ordinal) && Receivers.ContainsKey(receiver) &&
                  entry.TryGetProperty("minParams", out var min) && min.ValueKind == JsonValueKind.Number
            select new ApiSignature(id, receiver, entry.GetProperty("name").GetString()!,
                entry.GetProperty("minParams").GetInt32(), entry.GetProperty("maxParams").GetInt32());

        return
        [
            .. signatures.GroupBy(s => $"{s.Receiver}.{s.Name}").Where(g => !Excluded.ContainsKey(g.Key))
                .Select(g => g.First() with
                {
                    Min = g.Min(s => s.Min),
                    Max = g.Any(s => s.Max == Unbounded) ? Unbounded : g.Max(s => s.Max)
                })
        ];
    }
}
