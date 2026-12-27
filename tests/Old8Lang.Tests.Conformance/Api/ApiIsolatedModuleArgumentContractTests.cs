using System.Globalization;
using System.Text.Json;
using Old8Lang.NetLib;
using Old8Lang.Tests.Conformance.Combinatorial.Matrix;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 需要临时目录、内存 SQLite 或回环请求的官方模块入口 × 非法实参，由 <see cref="ApiIsolatedModuleArgumentDomain"/> 生成。
/// 每个用例先执行合法调用并核对返回值与资源状态，再在全新资源上只改动一处实参。
/// </summary>
[Trait("Category", "Conformance")]
public class ApiIsolatedModuleArgumentContractTests
{
    /// <summary>与 ApiWebApiRoundTripConformanceTests 的占位端口一致，执行前换成空闲端口。</summary>
    private const string PortPlaceholder = "18080";

    private const string Prelude = """
        class Unrelated { }
        func CodeOf(action):string {
            try {
                action()
                return "accepted"
            } catch e {
                return e.ErrorCode
            }
        }
        """;

    private static readonly IReadOnlyList<Mutation> Mutations =
    [
        .. from api in ApiIsolatedModuleArgumentDomain.Apis
        from mutation in Mutate(api)
        select mutation
    ];

    /// <summary>错误可捕获、错误码一致，且被拒绝的调用没有改动资源。</summary>
    public static IReadOnlyList<ConformanceCase> CaughtCases { get; } = [.. Mutations.Select(BuildCaught)];

    /// <summary>同一改动不捕获时，在调用所在行报告同一错误码。</summary>
    public static IReadOnlyList<ConformanceCase> LineCases { get; } = [.. Mutations.Select(BuildLine)];

    /// <summary>
    /// 请求对象只存在于处理函数内，未捕获的错误由服务端转成 HTTP 500，因此没有行号证据；
    /// 字符串形参的类型转换规则在三种模式中不同且尚未裁定，因此只核对参数个数。
    /// </summary>
    public static IReadOnlyList<ConformanceCase> RequestCases { get; } =
    [
        .. RequestPair("API-MOD-320", "Param", "", "r.Param(\"id\")", "7", "", "\"id\", 1"),
        .. RequestPair("API-MOD-321", "Query", "", "r.Query(\"q\")", "yes", "", "\"q\", 1"),
        .. RequestPair("API-MOD-322", "Header", "", "r.Header(\"X-Token\")", "abc", "", "\"X-Token\", 1"),
        .. RequestPair("API-MOD-326", "Set", "r.Set(\"k\", \"v\")", "r.Get(\"k\")", "v", "\"k\"", "\"k\", \"w\", 1"),
        .. RequestPair("API-MOD-327", "Get", "r.Set(\"k\", \"v\")", "r.Get(\"k\")", "v", "", "\"k\", 1")
    ];

    public static IReadOnlyList<ConformanceCase> Cases { get; } = [.. CaughtCases, .. LineCases, .. RequestCases];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void InvalidArguments_AreRejectedWithoutTouchingTheResource(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        if (caseDef.EnvironmentDependencies.Contains("loopback_network"))
        {
            var port = WebApiHttpServer.FindAvailableLoopbackPort().ToString(CultureInfo.InvariantCulture);
            caseDef = caseDef with { SourceCode = caseDef.SourceCode.Replace(PortPlaceholder, port) };
        }

        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void Suite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }

    /// <summary>每个有必需参数的入口都有缺参用例，每个入口都有多参用例，每个形参都有类型错误用例。</summary>
    [Fact]
    public void Domain_MatchesCatalogSignatures()
    {
        var path = Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "api-catalog.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var catalog = document.RootElement.GetProperty("entries").EnumerateArray()
            .Where(entry => entry.TryGetProperty("minParams", out var min) && min.ValueKind == JsonValueKind.Number)
            .ToDictionary(entry => entry.GetProperty("id").GetString()!, entry =>
                $"{entry.GetProperty("name").GetString()}({entry.GetProperty("minParams").GetInt32()}..{entry.GetProperty("maxParams").GetInt32()})");

        Assert.Equal(24, ApiIsolatedModuleArgumentDomain.Apis.Count);
        Assert.All(ApiIsolatedModuleArgumentDomain.Apis, api =>
        {
            Assert.Equal(catalog[api.Id], $"{api.Name}({api.Minimum.Arguments.Length}..{api.Maximum.Arguments.Length})");
            Assert.Equal(Enumerable.Range(0, api.Maximum.Arguments.Length), api.Wrong.Select(wrong => wrong.Index));
        });
        Assert.Equal((23, 24, 35), (Count(ArgumentKind.Missing), Count(ArgumentKind.Extra), Count(ArgumentKind.WrongType)));

        static int Count(ArgumentKind kind) => Mutations.Count(mutation => mutation.Kind == kind);
    }

    /// <summary>一处改动：<paramref name="Legal"/> 是对照调用，<paramref name="Arguments"/> 是改动后的实参。</summary>
    private sealed record Mutation(IsolatedApi Api, ArgumentKind Kind, string Suffix, IsolatedCall Legal, string[] Arguments);

    private static IEnumerable<Mutation> Mutate(IsolatedApi api)
    {
        if (api.Minimum.Arguments.Length > 0)
        {
            yield return new(api, ArgumentKind.Missing, "Missing", api.Minimum, api.Minimum.Arguments[..^1]);
        }

        yield return new(api, ArgumentKind.Extra, "Extra", api.Maximum, [.. api.Maximum.Arguments, "1"]);
        foreach (var wrong in api.Wrong)
        {
            var legal = wrong.FromMinimum ? api.Minimum : api.Maximum;
            yield return new(api, ArgumentKind.WrongType, $"WrongType{wrong.Index + 1}", legal,
                [.. legal.Arguments.Select((argument, index) => index == wrong.Index ? wrong.Value : argument)]);
        }
    }

    private static ConformanceCase BuildCaught(Mutation mutation)
    {
        var (api, resource) = (mutation.Api, mutation.Api.Resource);
        string[] source =
        [
            .. Control(mutation),
            $"before <- {resource.State}",
            $"PrintLine(CodeOf(() -> {{ {api.Call(mutation.Arguments)} }}))",
            $"PrintLine({resource.State} == before)",
            .. resource.Release
        ];
        return Contract.Ok(CaseId(mutation), $"{api.Id}:invalid_args_negative", string.Join('\n', source),
            ControlOutput(mutation) + "ARGUMENT_ERROR\ntrue\n") with
        {
            ScenarioKind = ScenarioKind.Error,
            EnvironmentDependencies = [resource.Environment]
        };
    }

    private static ConformanceCase BuildLine(Mutation mutation)
    {
        var api = mutation.Api;
        var source = string.Join('\n', [.. Control(mutation), "PrintLine(\"before\")", api.Call(mutation.Arguments)]);
        var caseDef = Contract.Error($"{CaseId(mutation)}-LINE", $"{api.Id}:invalid_args_negative", source,
            "ARGUMENT_ERROR", source.Split('\n').Length);
        var output = ControlOutput(mutation) + "before\n";
        return caseDef with
        {
            EnvironmentDependencies = [api.Resource.Environment],
            // 负例预期不比较输出；这里要求对照调用成功，且错误发生在最后一行之前的语句全部完成之后。
            CommonExpectation = caseDef.CommonExpectation with
            {
                CustomVerifier = result => result.Stdout == output
                    ? null
                    : $"对照输出不匹配。预期: {JsonSerializer.Serialize(output)}，实际: {JsonSerializer.Serialize(result.Stdout)}"
            }
        };
    }

    private static string CaseId(Mutation mutation) => $"ARGI-{mutation.Api.Id}-{mutation.Api.Name}-{mutation.Suffix}";

    /// <summary>合法调用及其前后状态，随后准备一份全新的资源。</summary>
    private static IEnumerable<string> Control(Mutation mutation)
    {
        var (api, resource) = (mutation.Api, mutation.Api.Resource);
        return
        [
            .. resource.Imports.Select(module => $"import {module}"),
            .. Prelude.ReplaceLineEndings("\n").Split('\n'),
            .. resource.Functions.ReplaceLineEndings("\n").Split('\n'),
            .. Prepare("legal"),
            $"PrintLine({resource.State})",
            mutation.Legal.Show.Replace("$call", api.Call(mutation.Legal.Arguments)),
            $"PrintLine({resource.State})",
            .. resource.Release,
            .. Prepare("invalid")
        ];

        IEnumerable<string> Prepare(string scope) =>
            resource.Prepare.Concat(api.ExtraPrepare).Select(line => line.Replace("$scope", scope));
    }

    private static string ControlOutput(Mutation mutation)
    {
        string?[] lines = [mutation.Api.StateBefore, mutation.Legal.Output, mutation.Legal.StateAfter];
        return string.Concat(lines.OfType<string>().Select(line => line + "\n"));
    }

    private static ConformanceCase[] RequestPair(
        string id, string name, string prepare, string read, string value, string missing, string extra) =>
    [
        BuildRequest(id, name, ArgumentKind.Missing, prepare, read, value, missing),
        BuildRequest(id, name, ArgumentKind.Extra, prepare, read, value, extra)
    ];

    private static ConformanceCase BuildRequest(
        string id, string name, ArgumentKind kind, string prepare, string read, string value, string arguments)
    {
        const string start = "app <- Net.WebApiServer()";
        // 复用现有回环夹具的启动与停止函数，监听就绪的判定只保留一份。
        var fixture = ApiWebApiRoundTripConformanceTests.Cases.Single(item => item.CaseId == "API-MOD-WEB013-N1").SourceCode;
        var helpers = fixture[..fixture.IndexOf(start, StringComparison.Ordinal)].ReplaceLineEndings("\n");
        var source = $$"""
            {{start}}
            app.Get("/x/{id}", (r) -> {
                {{prepare}}
                legal <- {{read}}
                code <- CodeOf(() -> { r.{{name}}({{arguments}}) })
                return legal + "|" + code + "|" + {{read}}
            })
            client <- Net.WebApiClient("http://127.0.0.1:{{PortPlaceholder}}")
            client.AddDefaultHeader("X-Token", "abc")
            Exchange(app, client, (c) -> { log.Add(Send(() -> c.GetAsync("x/7?q=yes")).Content) })
            Show()
            """;
        return Contract.Ok($"ARGI-{id}-{name}-{kind}", $"{id}:invalid_args_negative", helpers + source,
            $"{value}|ARGUMENT_ERROR|{value}") with
        {
            ScenarioKind = ScenarioKind.Error,
            EnvironmentDependencies = ["loopback_network"],
            Timeout = TimeSpan.FromSeconds(30)
        };
    }
}
