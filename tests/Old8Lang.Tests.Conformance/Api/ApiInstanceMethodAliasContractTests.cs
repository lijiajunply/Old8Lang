using System.Text.Json;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// 按“接收者 + 名称”登记的字符串、字典、列表方法（API-INS-901..945），含首字母小写的别名。
/// 预期取自 Docs/API_REFERENCE.md §3.2、§3.4、§3.14；大小写两种名称各自执行。
/// </summary>
[Trait("Category", "Conformance")]
public class ApiInstanceMethodAliasContractTests
{
    private const string ExtraArgument = "try {\n    \"a\".METHOD(1)\n    PrintLine(\"accepted\")\n} catch e {\n    PrintLine(e.ErrorCode is string)\n}";
    private const string ArgumentError = "try {\n    \"a\".METHOD(VALUE)\n    PrintLine(\"accepted\")\n} catch e {\n    PrintLine(e.ErrorCode)\n}";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        .. Method([902, 903], "ContainsIgnoreCase",
            ("PrintLine(\"Hello\".METHOD(\"ELL\"))\nPrintLine(\"Hello\".METHOD(\"x\"))", "true\nfalse"),
            ("PrintLine(\"a\".METHOD(\"\"))\nPrintLine(\"\".METHOD(\"a\"))", "true\nfalse"), (ExtraArgument, "true")),
        .. Method([904, 905], "EqualsIgnoreCase",
            ("PrintLine(\"Ab\".METHOD(\"aB\"))\nPrintLine(\"Ab\".METHOD(\"ac\"))", "true\nfalse"),
            ("PrintLine(\"\".METHOD(\"\"))\nPrintLine(\"a\".METHOD(\"a \"))", "true\nfalse"), (ExtraArgument, "true")),
        .. Method([909, 910], "Indent",
            ("PrintLine(\"a\\nb\".METHOD(2))", "  a\n  b"),
            ("PrintLine(\"a\\n\\nb\".METHOD(1))\nPrintLine(\"a\".METHOD(0))", " a\n\n b\na"),
            (ArgumentError.Replace("VALUE", "-1"), "ARGUMENT_ERROR")),
        .. Method([911, 912], "IsBlank",
            ("PrintLine(\" \\t\".METHOD())\nPrintLine(\" a\".METHOD())", "true\nfalse"),
            ("PrintLine(\"\".METHOD())", "true"), (ExtraArgument, "true")),
        .. Method([913, 914], "Lines",
            ("xs <- \"a\\nb\".METHOD()\nPrintLine(xs.Count())\nPrintLine(xs[1])", "2\nb"),
            ("PrintLine(\"\".METHOD().Count())\nxs <- \"a\\r\\nb\\rc\\n\".METHOD()\nPrintLine(xs.Count())\nPrintLine(xs[2] + \"|\" + xs[3])", "1\n4\nc|"),
            (ExtraArgument, "true")),
        .. Method([915, 916], "RemovePrefix",
            ("PrintLine(\"ababc\".METHOD(\"ab\"))", "abc"),
            ("PrintLine(\"abc\".METHOD(\"\"))\nPrintLine(\"abc\".METHOD(\"bc\"))\nPrintLine(\"[\" + \"abc\".METHOD(\"abc\") + \"]\")", "abc\nabc\n[]"),
            (ExtraArgument, "true")),
        .. Method([917, 918], "RemoveSuffix",
            ("PrintLine(\"cabab\".METHOD(\"ab\"))", "cab"),
            ("PrintLine(\"abc\".METHOD(\"\"))\nPrintLine(\"abc\".METHOD(\"ab\"))\nPrintLine(\"[\" + \"abc\".METHOD(\"abc\") + \"]\")", "abc\nabc\n[]"),
            (ExtraArgument, "true")),
        .. Method([920, 921], "SubstringAfter",
            ("PrintLine(\"a=b=c\".METHOD(\"=\"))", "b=c"),
            ("PrintLine(\"abc\".METHOD(\"=\"))\nPrintLine(\"[\" + \"a=\".METHOD(\"=\") + \"]\")", "abc\n[]"),
            (ArgumentError.Replace("VALUE", "\"\""), "ARGUMENT_ERROR")),
        .. Method([922, 923], "SubstringBefore",
            ("PrintLine(\"a=b=c\".METHOD(\"=\"))", "a"),
            ("PrintLine(\"abc\".METHOD(\"=\"))\nPrintLine(\"[\" + \"=a\".METHOD(\"=\") + \"]\")", "abc\n[]"),
            (ArgumentError.Replace("VALUE", "\"\""), "ARGUMENT_ERROR")),
        .. Method([924, 925], "ToBoolOrNull",
            ("PrintLine(\"true\".METHOD())\nPrintLine(\" FALSE \".METHOD())", "true\nfalse"),
            ("PrintLine(\"\".METHOD() == null)\nPrintLine(\"yes\".METHOD() == null)", "true\ntrue"), (ExtraArgument, "true")),
        .. Method([926, 927], "ToDoubleOrNull",
            ("PrintLine(\" 1.5 \".METHOD() + 1)", "2.5"),
            ("PrintLine(\"NaN\".METHOD() == null)\nPrintLine(\"1e999\".METHOD() == null)\nPrintLine(\"\".METHOD() == null)", "true\ntrue\ntrue"),
            (ExtraArgument, "true")),
        .. Method([930, 931], "ToIntOrNull",
            ("PrintLine(\" 42 \".METHOD() + 1)\nPrintLine(\"x\".METHOD() == null)", "43\ntrue"),
            ("PrintLine(\"2147483647\".METHOD())\nPrintLine(\"2147483648\".METHOD() == null)\nPrintLine(\"1_0\".METHOD() == null)", "2147483647\ntrue\ntrue"),
            (ExtraArgument, "true")),
        .. Method([932, 933], "Truncate",
            ("PrintLine(\"hello\".METHOD(2))", "he"),
            ("PrintLine(\"[\" + \"hello\".METHOD(0) + \"]\")\nPrintLine(\"hello\".METHOD(99))", "[]\nhello"),
            (ArgumentError.Replace("VALUE", "-1"), "ARGUMENT_ERROR")),
        .. Method([940, 941], "TryToBool",
            ("r <- \" TRUE \".METHOD()\nPrintLine(r[0])\nPrintLine(r[1])", "true\ntrue"),
            ("r <- \"\".METHOD()\nPrintLine(r[0])\nPrintLine(r[1] == null)", "false\ntrue"), (ExtraArgument, "true")),
        .. Method([942, 943], "TryToDouble",
            ("r <- \"2.5\".METHOD()\nPrintLine(r[0])\nPrintLine(r[1])", "true\n2.5"),
            ("r <- \"Infinity\".METHOD()\nPrintLine(r[0])\nPrintLine(r[1] == null)", "false\ntrue"), (ExtraArgument, "true")),
        .. Method([944, 945], "TryToInt",
            ("r <- \"-7\".METHOD()\nPrintLine(r[0])\nPrintLine(r[1])", "true\n-7"),
            ("r <- \"2147483648\".METHOD()\nPrintLine(r[0])\nPrintLine(r[1] == null)", "false\ntrue"), (ExtraArgument, "true")),

        .. Method([906, 907], "GetOrAdd",
            ("d <- {\"a\": 1}\nPrintLine(d.METHOD(\"b\", () -> 2))\nPrintLine(d[\"b\"])", "2\n2"),
            ("d <- {\"a\": null}\ncalls <- 0\nr <- d.METHOD(\"a\", () -> {\n    calls <- calls + 1\n    return 5\n})\nPrintLine(r == null)\nPrintLine(calls)", "true\n0"),
            ("d <- {\"a\": 1}\ntry {\n    d.METHOD(\"b\", () -> { throw ValueError(\"x\") })\n    PrintLine(\"accepted\")\n} catch e {\n    PrintLine(\"rejected\")\n}\nPrintLine(d.ContainsKey(\"b\"))", "rejected\nfalse")),
        .. Method([908], "getOrNull",
            ("d <- {\"a\": 1}\nPrintLine(d.METHOD(\"a\"))", "1"),
            ("d <- {\"a\": null}\nPrintLine(d.METHOD(\"a\") == null)\nPrintLine(d.METHOD(\"b\") == null)\nPrintLine(d.ContainsKey(\"b\"))", "true\ntrue\nfalse"),
            (Rejected("d <- {\"a\": 1}", "d.METHOD()"), "true")),
        .. Method([934, 935], "TryAdd",
            ("d <- {\"a\": 1}\nPrintLine(d.METHOD(\"b\", 2))\nPrintLine(d[\"b\"])", "true\n2"),
            ("d <- {\"a\": null}\nPrintLine(d.METHOD(\"a\", 2))\nPrintLine(d[\"a\"] == null)", "false\ntrue"),
            (Frozen("d.METHOD(\"b\", 2)"), "INVALID_OPERATION_ERROR\n1")),
        .. Method([936, 937], "TryGetValue",
            ("d <- {\"a\": 1}\nr <- d.METHOD(\"a\")\nPrintLine(r[0])\nPrintLine(r[1])", "true\n1"),
            ("d <- {\"a\": null}\nr <- d.METHOD(\"a\")\nPrintLine(r[0])\nr <- d.METHOD(\"b\")\nPrintLine(r[0])\nPrintLine(r[1] == null)", "true\nfalse\ntrue"),
            (Rejected("d <- {\"a\": 1}", "d.METHOD()"), "true")),
        .. Method([938, 939], "TryRemove",
            ("d <- {\"a\": 1}\nr <- d.METHOD(\"a\")\nPrintLine(r[0])\nPrintLine(r[1])\nPrintLine(d.ContainsKey(\"a\"))", "true\n1\nfalse"),
            ("d <- {\"a\": 1}\nr <- d.METHOD(\"b\")\nPrintLine(r[0])\nPrintLine(r[1] == null)\nPrintLine(d.Count())", "false\ntrue\n1"),
            (Frozen("d.METHOD(\"a\")"), "INVALID_OPERATION_ERROR\n1")),
        .. Method([928], "toImmutableDictionary",
            ("d <- {\"a\": 1}\nf <- d.METHOD()\nd[\"a\"] <- 2\nPrintLine(f[\"a\"])", "1"),
            ("d <- {\"a\": 1}\nd.Remove(\"a\")\nf <- d.METHOD()\nd[\"b\"] <- 1\nPrintLine(f.Count())", "0"),
            ("f <- {\"a\": 1}.METHOD()\ntry {\n    f.Clear()\n} catch e {\n    PrintLine(e.ErrorCode)\n}\nPrintLine(f[\"a\"])", "INVALID_OPERATION_ERROR\n1")),
        .. Method([929], "toImmutableList",
            ("a <- {1, 2}\nf <- a.METHOD()\na.Add(3)\nPrintLine(f)", "[1, 2]"),
            ("a <- {1}\na.Clear()\nf <- a.METHOD()\na.Add(1)\nPrintLine(f.Count())", "0"),
            ("f <- {1}.METHOD()\ntry {\n    f.Pop()\n} catch e {\n    PrintLine(e.ErrorCode)\n}\nPrintLine(f)", "INVALID_OPERATION_ERROR\n[1]")),
        .. Method([919], "setItem",
            ("f <- {1, 2}.ToImmutableList()\nPrintLine(f.METHOD(0, 9))\nPrintLine(f)", "[9, 2]\n[1, 2]"),
            ("f <- {1, 2}.ToImmutableList()\ng <- f.METHOD(1, 9)\nPrintLine(g.Count())\nPrintLine(g.METHOD(1, 2))\nPrintLine(f)", "2\n[1, 2]\n[1, 2]"),
            ("f <- {1, 2}.ToImmutableList()\ntry {\n    f.METHOD(2, 0)\n} catch e {\n    PrintLine(e.ErrorCode)\n}\nPrintLine(f)", "INDEX_ERROR\n[1, 2]")),
        .. Method([901], "AsAsync",
            ("async func run() {\n    xs <- await {1, 2}.METHOD().ToListAsync()\n    PrintLine(xs)\n}\nawait run()", "[1, 2]"),
            ("async func run() {\n    a <- {1}\n    a.Clear()\n    xs <- await a.METHOD().ToListAsync()\n    PrintLine(xs.Count())\n}\nawait run()", "0"),
            (Rejected("a <- {1}", "a.METHOD(1)"), "true"))
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void InstanceMethod_BehavesAsDocumented(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>清单中的“接收者 + 名称”必须真实注册；只核对名称会放过记错接收者的条目。</summary>
    [Fact]
    public void CatalogReceivers_MatchRegisteredMethods()
    {
        InstanceMethodInitializer.EnsureInitialized();
        var types = new Dictionary<string, Type>
        {
            ["String"] = typeof(StringLangValue), ["List"] = typeof(ListLangValue), ["Dictionary"] = typeof(DictionaryLangValue),
            ["Array"] = typeof(ArrayLangValue), ["Tuple"] = typeof(TupleLangValue)
        };
        using var document = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(ResourceLocator.RepositoryRoot, "tests", "Catalog", "api-catalog.json")));
        var entries = document.RootElement.GetProperty("entries").EnumerateArray()
            .Where(e => e.GetProperty("callForm").GetString() == "InstanceMethod")
            .Select(e => (Id: e.GetProperty("id").GetString()!, Receiver: e.GetProperty("receiverOrModule").GetString()!,
                Name: e.GetProperty("name").GetString()!))
            .Where(e => types.ContainsKey(e.Receiver))
            .ToArray();
        Assert.Contains(entries, e => e.Id == "API-INS-905");
        Assert.False(InstanceMethodRegistry.Instance.HasMethod(typeof(ListLangValue), "EqualsIgnoreCase"));
        Assert.Equal("", string.Join('\n', entries
            .Where(e => !InstanceMethodRegistry.Instance.HasMethod(types[e.Receiver], e.Name))
            .Select(e => $"{e.Id} {e.Receiver}.{e.Name}")));
    }

    private static string Rejected(string setup, string call) =>
        $"{setup}\ntry {{\n    {call}\n    PrintLine(\"accepted\")\n}} catch e {{\n    PrintLine(e.ErrorCode is string)\n}}";

    private static string Frozen(string call) =>
        $"d <- {{\"a\": 1}}.ToImmutableDictionary()\ntry {{\n    {call}\n}} catch e {{\n    PrintLine(e.ErrorCode)\n}}\nPrintLine(d.Count())";

    /// <summary>编号依次对应首字母小写、大写的名称；只有一个编号时使用给定名称。</summary>
    private static IEnumerable<ConformanceCase> Method(int[] ids, string name, (string Source, string Output) normal,
        (string Source, string Output) boundary, (string Source, string Output) negative)
    {
        for (var i = 0; i < ids.Length; i++)
        {
            var actual = ids.Length == 2 && i == 0 ? char.ToLowerInvariant(name[0]) + name[1..] : name;
            foreach (var (dimension, (source, output)) in new[] { ("normal", normal), ("boundary", boundary), ("negative", negative) })
            {
                yield return Contract.Ok($"API-INS-{ids[i]}-{dimension}", $"API-INS-{ids[i]}:{dimension}",
                    source.Replace("METHOD", actual), output);
            }
        }
    }
}
