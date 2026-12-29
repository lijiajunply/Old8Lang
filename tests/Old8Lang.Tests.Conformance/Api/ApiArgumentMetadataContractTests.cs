using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.Modules.Abstractions;
using Old8Lang.Modules.Official;
using Old8Lang.Runtime;
using Old8Lang.Tests.Conformance.Combinatorial.Matrix;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 清单的参数元数据须与真实声明一致：官方模块对照已注册的 CLR 类型，惰性序列与静态类对照运行时共用的签名表。
/// </summary>
[Trait("Category", "Conformance")]
public class ApiArgumentMetadataContractTests
{
    private static readonly Dictionary<Type, string> Keywords = new()
    {
        [typeof(void)] = "void", [typeof(bool)] = "bool", [typeof(byte)] = "byte", [typeof(char)] = "char",
        [typeof(int)] = "int", [typeof(long)] = "long", [typeof(double)] = "double", [typeof(string)] = "string",
        [typeof(object)] = "object"
    };

    private const string InheritedOnly = "API-MOD-229";

    private static readonly JsonElement[] Entries = LoadEntries();

    [Fact]
    public void ModuleOverloads_MatchRegisteredDeclarations()
    {
        var problems = new List<string>();
        foreach (var entry in Entries.Where(e => IsModule(e) && Id(e) != InheritedOnly))
        {
            string[] actual = [.. Declarations(entry).Order(StringComparer.Ordinal)];
            string[] declared = [.. entry.GetProperty("overloads").EnumerateArray().Select(Render).Order(StringComparer.Ordinal)];
            if (!actual.SequenceEqual(declared))
            {
                problems.Add($"{Describe(entry)}: 清单 [{string.Join(" ; ", declared)}]，声明 [{string.Join(" ; ", actual)}]");
            }
        }

        Assert.Equal("", Report(problems));
        // 该类没有声明 ToString，只有 Object 的继承实现；条目去留待裁定，不得当作已确认的签名。
        var inherited = Entries.Single(e => Id(e) == InheritedOnly);
        Assert.Equal("adjudication", Text(inherited, "parameterDisposition"));
        Assert.Empty(Declarations(inherited));
    }

    [Fact]
    public void ParameterCounts_AreCompleteAndMatchOverloads()
    {
        var problems = new List<string>();
        foreach (var entry in Entries.Where(IsTarget))
        {
            var disposition = Text(entry, "parameterDisposition");
            var (min, max) = (Number(entry, "minParams"), Number(entry, "maxParams"));
            if (disposition != "confirmed")
            {
                if (disposition is not ("property" or "not_applicable" or "adjudication"))
                {
                    problems.Add($"{Describe(entry)}: 缺少参数核对结论");
                }
                else if (min is not null || max is not null || Text(entry, "parameterNote") is not { Length: >= 12 })
                {
                    problems.Add($"{Describe(entry)}: {disposition} 条目不得填写参数个数，并须写明原因");
                }

                continue;
            }

            var ranges = entry.GetProperty("overloads").EnumerateArray()
                .Select(o => (Min: Number(o, "minParams"), Max: Number(o, "maxParams"))).ToArray();
            if (min is null || max is null || ranges.Min(r => r.Min) != min ||
                (ranges.Any(r => r.Max == -1) ? -1 : ranges.Max(r => r.Max)) != max)
            {
                problems.Add($"{Describe(entry)}: 参数个数 {min}..{max} 与重载不一致");
            }

            problems.AddRange(entry.GetProperty("overloads").EnumerateArray()
                .Where(o => (Number(o, "minParams"), Number(o, "maxParams")) != Count(o))
                .Select(o => $"{Describe(entry)}: 重载 ({Text(o, "params")}) 的参数个数不符"));
        }

        Assert.Equal("", Report(problems));
    }

    /// <summary>全部清单条目要么给出参数个数，要么明确说明不是可调用入口及其原因。</summary>
    [Fact]
    public void EveryEntry_HasParameterCountsOrExplainedDisposition()
    {
        var problems = new List<string>();
        foreach (var entry in Entries)
        {
            var min = Number(entry, "minParams");
            var max = Number(entry, "maxParams");
            if (min is not null && max is not null)
            {
                if (min < 0 || (max != -1 && max < min))
                {
                    problems.Add($"{Describe(entry)}: 参数个数范围非法 {min}..{max}");
                }

                continue;
            }

            var disposition = Text(entry, "parameterDisposition");
            if (disposition is not ("property" or "adjudication" or "not_applicable"))
            {
                problems.Add($"{Describe(entry)}: 缺少参数个数且未说明非调用形态");
            }
            else if (Text(entry, "parameterNote") is not { Length: >= 12 })
            {
                problems.Add($"{Describe(entry)}: {disposition} 须写明原因");
            }
        }

        Assert.Equal("", Report(problems));
    }

    /// <summary>补充复核的静态类入口（API-STC-064 起）：参数个数与重载声明完整。</summary>
    [Fact]
    public void RemainingStaticClasses_HaveCompleteMetadata()
    {
        var problems = new List<string>();
        var entries = Entries.Where(e =>
            Text(e, "callForm") == "StaticClass" && string.CompareOrdinal(Id(e), "API-STC-064") >= 0).ToArray();
        Assert.Equal(16, entries.Length);
        foreach (var entry in entries)
        {
            if (Text(entry, "parameterDisposition") != "confirmed" ||
                Text(entry, "memberKind") is not ("method" or "property_or_method") ||
                string.IsNullOrWhiteSpace(Text(entry, "parameterSource")) ||
                Number(entry, "minParams") is null || Number(entry, "maxParams") is null)
            {
                problems.Add($"{Describe(entry)}: 缺少 confirmed 参数元数据");
                continue;
            }

            var overloads = entry.GetProperty("overloads").EnumerateArray().ToArray();
            var min = Number(entry, "minParams");
            var max = Number(entry, "maxParams");
            if (overloads.Length == 0 || overloads.Min(o => Number(o, "minParams")) != min ||
                overloads.Max(o => Number(o, "maxParams")) != max ||
                overloads.Any(o => (Number(o, "minParams"), Number(o, "maxParams")) != Count(o)))
            {
                problems.Add($"{Describe(entry)}: 参数个数 {min}..{max} 与重载不一致");
            }
        }

        Assert.Equal("", Report(problems));
    }

    [Fact]
    public void LazySequence_MatchesOperationCatalog()
    {
        var entries = Entries.Where(e => Receiver(e) == "LazySequence").ToArray();
        Assert.Equal(LazySequenceCatalog.All.Select(o => o.Name).Order(StringComparer.Ordinal),
            entries.Select(Name).Order(StringComparer.Ordinal));
        Assert.Equal("", Report([.. from entry in entries
            let operation = LazySequenceCatalog.Get(Name(entry))
            where (Number(entry, "minParams"), Number(entry, "maxParams")) != (operation.MinParameterCount, operation.MaxParameterCount) ||
                  !ParameterNames(entry).SequenceEqual(operation.ParameterNames)
            select $"{Describe(entry)}: 应为 {operation.MinParameterCount}..{operation.MaxParameterCount} ({string.Join(", ", operation.ParameterNames)})"]));
    }

    [Fact]
    public void StaticClasses_UseTheSharedParameterNames()
    {
        var problems = new List<string>();
        foreach (var entry in Entries.Where(e => IsTarget(e) && Text(e, "callForm") == "StaticClass" && Text(e, "parameterDisposition") != "property"))
        {
            Assert.True(StaticClassNamedArguments.TryGetParameterNames($"{Receiver(entry)}.{Name(entry)}", out var names), Describe(entry));
            // 命名实参表不登记变长部分。
            if (!ParameterNames(entry).Where(name => name != "expectedArgs").SequenceEqual(names))
            {
                problems.Add($"{Describe(entry)}: 应为 ({string.Join(", ", names)})");
            }
        }

        Assert.Equal("", Report(problems));
    }

    /// <summary>
    /// 补充元数据不得改变既有 API 矩阵的编号、顺序与内容；默认档抽样因 VM 缺陷由等待基线转为
    /// KnownDefect 而增加 15 条（413 → 428），扩展档首批发现并登记的 CMD-086 组合再增加 5 条
    /// （428 → 433），全量内容指纹保持不变。
    /// </summary>
    [Fact]
    public void ExistingMatrix_KeepsItsCasesAndSample()
    {
        Assert.Equal("1038:77FC983509B6 433:A8F16325F892", $"{Fingerprint(ApiArgumentMatrix.All)} {Fingerprint(ApiArgumentMatrixTests.Cases)}");
    }

    [Fact]
    public void ModuleMatrix_CoversEveryDeterministicModuleFunction()
    {
        // 94 个纯计算函数、11 个界面控件工厂、9 个服务器登记与停止方法、3 个响应入口。
        Assert.Equal(94, ApiModuleArgumentMatrix.Signatures.Count(s => s.Receiver == s.Module && s.Module != "Gui"));
        Assert.Equal(11, ApiModuleArgumentMatrix.Signatures.Count(s => s.Module == "Gui"));
        Assert.Equal(9, ApiModuleArgumentMatrix.Signatures.Count(s => s.Receiver == "Net.WebApiServer"));
        Assert.Equal(3, ApiModuleArgumentMatrix.Signatures.Count(s => s.Receiver == "Net.WebApiResponse"));
        Assert.Empty(ApiModuleArgumentMatrix.Signatures.Select(s => s.Id).Except(ApiModuleArgumentMatrix.All.Select(c => c.ApiIds[0])));
        Assert.All(ApiModuleArgumentMatrix.Signatures, s => Assert.Equal(s.Max, ApiModuleArgumentDomain.ValidArguments(s).Count));
    }

    private static string Fingerprint(IReadOnlyList<ConformanceCase> cases) =>
        $"{cases.Count}:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n',
            cases.Select(c => $"{c.CaseId}\n{c.SourceCode}\n{c.CommonExpectation.ExpectedStdout}")))))[..12];

    private static IEnumerable<string> Declarations(JsonElement entry)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        var types = ResolveTypes(Receiver(entry));
        var name = Name(entry);
        foreach (var type in types)
        {
            foreach (var constructor in type.GetConstructors().Where(_ => type.Name == name))
            {
                yield return Render(constructor.GetParameters(), type);
            }

            foreach (var method in type.GetMethods(flags).Where(m => m.Name == name))
            {
                yield return Render(method.GetParameters(), method.ReturnType);
            }

            if (type.GetProperty(name, flags) is { } property)
            {
                yield return Render([], property.PropertyType);
            }
        }
    }

    private static Type[] ResolveTypes(string receiver)
    {
        var parts = receiver.Split('.');
        // 请求对象与表对象由模块函数交给脚本，不单独注册。
        return parts.Length == 1 ? Registered.Value[receiver]
            : receiver == "Net.WebApiRequest" ? [typeof(WebApiRequest)]
            : receiver == "Database.DatabaseTable" ? [typeof(DatabaseTable)]
            : [Registered.Value[parts[0]].Single(t => t.Name == parts[1])];
    }

    private static readonly Lazy<Dictionary<string, Type[]>> Registered = new(() =>
    {
        var registry = new RecordingRegistry();
        OfficialModules.RegisterAll(registry);
        return registry.Modules;
    });

    private sealed class RecordingRegistry : IStandardLibraryRegistry
    {
        public Dictionary<string, Type[]> Modules { get; } = new(StringComparer.Ordinal);

        public void Register(StandardLibraryModuleDescriptor descriptor) =>
            Modules.Add(descriptor.Name, [.. descriptor.Exports.Select(e => e.Type)]);
    }

    private static string Render(ParameterInfo[] parameters, Type returnType) =>
        $"({string.Join(", ", parameters.Select(p => (p.IsDefined(typeof(ParamArrayAttribute)) ? "params " : "") +
            $"{TypeName(p.ParameterType)} {p.Name}" + (p.IsOptional ? " = _" : "")))}) -> {TypeName(returnType)}";

    private static string Render(JsonElement overload) =>
        $"({string.Join(", ", ApiParameterText.Split(Text(overload, "params")!).Select(ApiParameterText.Normalize))}) -> " +
        ApiParameterText.NormalizeType(Text(overload, "return")!);

    private static string TypeName(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type.IsArray)
        {
            return TypeName(type.GetElementType()!) + "[]";
        }

        return Keywords.TryGetValue(type, out var keyword) ? keyword
            : type.IsGenericType ? $"{type.Name.Split('`')[0]}<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>"
            : type.Name;
    }

    /// <summary><c>params</c> 数组在语言侧占一个实参位（API_REFERENCE §4.1）；<c>...</c> 表示真正的变长实参。</summary>
    private static (int?, int?) Count(JsonElement overload)
    {
        var parameters = ApiParameterText.Split(Text(overload, "params")!);
        var fixedCount = parameters.Count(p => !p.StartsWith("...", StringComparison.Ordinal));
        return (parameters.Count(p => !p.Contains('=') && !p.StartsWith("...", StringComparison.Ordinal)),
            fixedCount == parameters.Count ? fixedCount : -1);
    }

    private static IEnumerable<string> ParameterNames(JsonElement entry) =>
        entry.TryGetProperty("overloads", out var overloads)
            ? ApiParameterText.Split(Text(overloads[0], "params")!)
                .Select(p => p.Split('=')[0].Trim().Split(' ')[^1].TrimStart('.'))
            : ["<缺少 overloads>"];

    private static bool IsModule(JsonElement entry) => Text(entry, "callForm") is "ModuleMethod" or "ModuleClassMethod";

    /// <summary>本批核对范围：官方模块，以及原先没有参数个数的实例方法与静态类。</summary>
    private static bool IsTarget(JsonElement entry) => IsModule(entry) || Id(entry).StartsWith("API-LCK-", StringComparison.Ordinal) ||
        Receiver(entry) == "LazySequence" || Id(entry) is "API-INS-428" or "API-INS-429" ||
        Text(entry, "callForm") == "StaticClass" && string.CompareOrdinal(Id(entry), "API-STC-063") <= 0;

    private static string Id(JsonElement entry) => Text(entry, "id")!;
    private static string Name(JsonElement entry) => Text(entry, "name")!;
    private static string Receiver(JsonElement entry) => Text(entry, "receiverOrModule")!;
    private static string Describe(JsonElement entry) => $"{Id(entry)} {Receiver(entry)}.{Name(entry)}";

    private static string? Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Number(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetInt32() : null;

    private static string Report(IReadOnlyList<string> problems) => string.Join('\n', problems);

    private static JsonElement[] LoadEntries()
    {
        var path = Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "api-catalog.json");
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return [.. document.RootElement.Clone().GetProperty("entries").EnumerateArray()];
    }
}
