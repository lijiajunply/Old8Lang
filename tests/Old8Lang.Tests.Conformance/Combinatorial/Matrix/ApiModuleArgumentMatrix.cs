using System.Text.Json;

namespace Old8Lang.Tests.Conformance.Combinatorial.Matrix;

/// <summary>一个官方模块入口的调用信息，个数取自 api-catalog.json，合法实参取自 <see cref="ApiModuleArgumentDomain"/>。</summary>
internal sealed record ApiModuleSignature(string Id, string Receiver, string Name, int Min, int Max, IReadOnlyList<string> Parameters)
{
    public string Module => Receiver.Split('.')[0];
}

/// <summary>
/// 官方模块入口 × 非法实参。与 <see cref="ApiArgumentMatrix"/> 分开生成，不影响后者的编号与抽样。
/// 每个用例先执行一次合法调用并要求成功，再只改动一处，排除名称、接收者和前置步骤的错误。
/// </summary>
internal static class ApiModuleArgumentMatrix
{
    private const string Prelude = """
        class Unrelated { }
        func CodeOf(action) {
            try {
                action()
                return "accepted"
            } catch e {
                return e.ErrorCode
            }
        }
        func Names(text, action) {
            try {
                action()
                return false
            } catch e {
                return e.ErrorCode is string and e.Message.Contains(text)
            }
        }
        """;

    /// <summary>三种模式都支持、不依赖环境、负例维度适用，且不打开窗口或端口即可执行的入口。</summary>
    public static IReadOnlyList<ApiModuleSignature> Signatures { get; } = Load();

    internal static IReadOnlyList<ConformanceCase> All { get; } =
    [
        .. from signature in Signatures
        from kind in new[] { ArgumentKind.Missing, ArgumentKind.Extra, ArgumentKind.WrongType }
        let caseDef = Build(signature, kind)
        where caseDef is not null
        select caseDef
    ];

    public static ConformanceCase? Build(ApiModuleSignature signature, ArgumentKind kind)
    {
        var valid = ApiModuleArgumentDomain.ValidArguments(signature);
        (string Function, string Call, string Expected)[] checks = kind switch
        {
            ArgumentKind.Missing when signature.Min > 0 =>
                [("CodeOf(", Call(signature, valid.Take(signature.Min - 1)), "ARGUMENT_ERROR")],
            ArgumentKind.Extra => [("CodeOf(", Call(signature, [.. valid, "1"]), "ARGUMENT_ERROR")],
            ArgumentKind.WrongType =>
            [
                .. from index in Enumerable.Range(0, valid.Count)
                where ApiModuleArgumentDomain.RejectsUnrelated(signature, index)
                let check = ApiModuleArgumentDomain.TypeCheck(signature, index)
                select (check.Function, Call(signature, valid.Select((argument, i) => i == index ? "Unrelated()" : argument)), check.Expected)
            ],
            _ => []
        };
        if (checks.Length == 0)
        {
            return null;
        }

        checks = [("CodeOf(", Call(signature, valid), "accepted"), .. checks];
        string[] lines =
        [
            $"import {signature.Module}",
            Prelude,
            .. ApiModuleArgumentDomain.Setup(signature),
            .. checks.Select(check => $"PrintLine({check.Function}() -> {{ {check.Call} }}))")
        ];
        return Contract.Ok($"ARGM-{signature.Id}-{signature.Name}-{kind}", $"{signature.Id}:invalid_args_negative",
            string.Join('\n', lines), string.Join('\n', checks.Select(check => check.Expected)));
    }

    internal static string Call(ApiModuleSignature signature, IEnumerable<string> arguments) =>
        $"{ApiModuleArgumentDomain.Target(signature)}({string.Join(", ", arguments)})";

    private static List<ApiModuleSignature> Load()
    {
        var path = Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "api-catalog.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return
        [
            .. from entry in document.RootElement.GetProperty("entries").EnumerateArray()
            let receiver = entry.GetProperty("receiverOrModule").GetString()!
            let name = entry.GetProperty("name").GetString()!
            where ApiModuleArgumentDomain.Receivers.Contains(receiver) && !ApiModuleArgumentDomain.Excluded.ContainsKey($"{receiver}.{name}") &&
                  entry.GetProperty("modeExpectation").EnumerateObject().All(mode => mode.Value.GetString() == "supported") &&
                  entry.GetProperty("envDependencies").GetArrayLength() == 0 &&
                  entry.GetProperty("applicableDimensions").EnumerateArray().Any(d => d.GetString() == "invalid_args_negative") &&
                  entry.TryGetProperty("minParams", out var min) && min.ValueKind == JsonValueKind.Number
            select new ApiModuleSignature(entry.GetProperty("id").GetString()!, receiver, name,
                entry.GetProperty("minParams").GetInt32(), entry.GetProperty("maxParams").GetInt32(),
                ApiParameterText.Split(entry.GetProperty("overloads").EnumerateArray().Last().GetProperty("params").GetString()!))
        ];
    }
}
