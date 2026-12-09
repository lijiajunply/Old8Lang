using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Dictionary 实例方法（API-INS-115..135）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiDictionaryInstanceConformanceTests
{
    private static readonly string[] SideEffectApiIds =
        [.. Enumerable.Range(115, 16).Select(n => $"API-INS-{n}"), "API-INS-132"];

    private static readonly string[] ConversionApiIds = ["API-INS-131", "API-INS-135"];

    private static readonly string[] ExecutableApiIds = [.. SideEffectApiIds, .. ConversionApiIds];

    private static string[] Dims(IReadOnlyList<string> apiIds, string dimension) =>
        [.. apiIds.Select(id => $"{id}:{dimension}")];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-INS-D001-N1",
            ApiIds = SideEffectApiIds,
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = [.. Dims(SideEffectApiIds, "normal"), .. Dims(SideEffectApiIds, "return_value_and_side_effect")],
            SourceCode = """
                d <- {"a": 1, "b": 2}
                PrintLine("dims=" + Len(d.Keys()).ToStr() + "," + Len(d.Values()).ToStr())
                PrintLine("containsk=" + d.ContainsKey("a").ToStr() + "," + d.ContainsKey("z").ToStr())
                PrintLine("containsval=" + d.ContainsValue(2).ToStr() + "," + d.ContainsValue(9).ToStr())
                PrintLine("count=" + d.Count().ToStr() + "|empty=" + d.IsEmpty().ToStr() + "," + {}.IsEmpty().ToStr())
                PrintLine("get=" + d.GetValue("a").ToStr() + "|orelse=" + d.GetOrElse("z", 7).ToStr())
                d.Add("c", 3)
                PrintLine("add=" + d.Count().ToStr())
                PrintLine("remove=" + d.Remove("c").ToStr() + "," + d.Count().ToStr())
                d.Update("a", 30)
                PrintLine("update=" + d["a"].ToStr())
                d.Update({"b": 9, "d": 4})
                PrintLine("update2=" + d.Count().ToStr() + ":" + d["b"].ToStr() + "," + d["d"].ToStr())
                cl <- d.Clone()
                cl.Update("a", 99)
                PrintLine("clone=" + d["a"].ToStr() + "," + cl["a"].ToStr())
                mp <- d.Map((v) -> v * 2)
                PrintLine("map=" + mp["a"].ToStr() + "," + mp["b"].ToStr() + "," + mp["d"].ToStr())
                fl <- d.Filter((k, v) -> v > 10)
                PrintLine("filter=" + fl.Count().ToStr() + ":" + fl["a"].ToStr())
                acc <- {}
                d.ForEach((k, v) -> acc.Add(v))
                PrintLine("foreach=" + acc.Join(","))
                m2 <- d.Merge({"e": 5})
                PrintLine("merge=" + m2.Count().ToStr() + ":" + m2["e"].ToStr() + "|orig=" + d.Count().ToStr())
                e <- {"x": 8}
                e.Clear()
                PrintLine("clear=" + e.Count().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "dims=2,2\ncontainsk=true,false\ncontainsval=true,false\ncount=2|empty=false,true\nget=1|orelse=7\nadd=3\nremove=true,2\nupdate=30\nupdate2=3:9,4\nclone=30,99\nmap=60,18,8\nfilter=1:30\nforeach=30,9,4\nmerge=4:5|orig=3\nclear=0\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-D002-N1",
            ApiIds = ConversionApiIds,
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = [.. Dims(ConversionApiIds, "normal"), .. Dims(ConversionApiIds, "return_value_and_side_effect")],
            SourceCode = """
                d <- {"a": 1, "b": 2}
                PrintLine("tolist=" + d.ToList().Count().ToStr())
                PrintLine("todict=" + d.ToDict().Count().ToStr() + ":" + d.ToDict()["a"].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "tolist=2\ntodict=2:1\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-D003-N1",
            ApiIds = ExecutableApiIds,
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = Dims(ExecutableApiIds, "boundary"),
            SourceCode = """
                d <- {"": 0, "k": 1}
                PrintLine("basic=" + d.GetValue("").ToStr() + "," + d.GetOrElse("zz", -1).ToStr() + "|kv=" + d.Keys().Count().ToStr() + "," + d.Values().Count().ToStr())
                PrintLine("flags=" + d.ContainsKey("").ToStr() + "," + d.ContainsValue(0).ToStr() + "|count=" + d.Count().ToStr() + "|empty=" + d.IsEmpty().ToStr())
                d.Add("n", 2)
                PrintLine("addDup=")
                d.Add("k", 5)
                PrintLine("afterDup=" + d["k"].ToStr() + ":" + d.Count().ToStr())
                d.Update("k", 3)
                PrintLine("upd=" + d["k"].ToStr())
                PrintLine("remEmptyKey=" + d.Remove("").ToStr() + ":" + d.Count().ToStr())
                PrintLine("remMissing=" + d.Remove("zz").ToStr())
                m <- d.Merge({"k": 9, "z": 4})
                PrintLine("merge=" + m["k"].ToStr() + "," + m["z"].ToStr() + "|orig=" + d["k"].ToStr())
                PrintLine("clone=" + d.Clone().Count().ToStr())
                PrintLine("map=" + d.Map((v) -> v * 10)["n"].ToStr() + "|filter=" + d.Filter((k, v) -> v > 100).Count().ToStr())
                acc <- {}
                d.ForEach((k, v) -> acc.Add(k))
                PrintLine("foreach=" + acc.Join(","))
                PrintLine("conv=" + d.ToList().Count().ToStr() + "," + d.ToDict().Count().ToStr())
                e <- dict()
                PrintLine("eRemove=" + e.Remove("x").ToStr())
                PrintLine("eMerge=" + e.Merge(d).Count().ToStr())
                e.Add("t", 1)
                e.Clear()
                PrintLine("eClear=" + e.Count().ToStr())
                e2 <- dict()
                PrintLine("eConv=" + e2.ToList().Count().ToStr() + "," + e2.ToDict().Count().ToStr() + "," + e2.Map((v) -> v).Count().ToStr() + "," + e2.Filter((k, v) -> true).Count().ToStr())
                e2.ForEach((k, v) -> PrintLine("x"))
                PrintLine("eForEach=ok")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "basic=0,-1|kv=2,2\nflags=true,true|count=2|empty=false\naddDup=\nafterDup=5:3\nupd=3\nremEmptyKey=true:2\nremMissing=false\nmerge=3,4|orig=3\nclone=2\nmap=20|filter=0\nforeach=k,n\nconv=2,2\neRemove=false\neMerge=2\neClear=0\neConv=0,0,0,0\neForEach=ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-D004-N1",
            ApiIds = ["API-INS-121"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-INS-121:empty_or_null_negative"],
            SourceCode = """
                e <- dict()
                PrintLine(e.GetValue("missing").ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "KEY_ERROR",
                exceptionTypeName: "KeyError",
                messageContains: ["键 'missing' 不存在"])
        },
        new ConformanceCase
        {
            CaseId = "API-INS-D005-N1",
            ApiIds = [.. ExecutableApiIds.Where(id => id != "API-INS-121")],
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = Dims([.. ExecutableApiIds.Where(id => id != "API-INS-121")], "empty_or_null_negative"),
            SourceCode = """
                e <- dict()
                PrintLine("kv=" + e.Keys().Count().ToStr() + "," + e.Values().Count().ToStr())
                PrintLine("flags=" + e.ContainsKey("x").ToStr() + "," + e.ContainsValue(1).ToStr() + "|empty=" + e.IsEmpty().ToStr() + "|count=" + e.Count().ToStr())
                PrintLine("orelse=" + e.GetOrElse("x", 5).ToStr())
                e.Add("a", 1)
                PrintLine("add=" + e.Count().ToStr())
                PrintLine("remove=" + e.Remove("a").ToStr() + "," + e.Remove("zz").ToStr() + "," + e.Count().ToStr())
                e.Update("q", 7)
                PrintLine("update=" + e["q"].ToStr())
                m <- e.Merge({"z": 1})
                PrintLine("merge=" + m.Count().ToStr())
                PrintLine("map=" + e.Map((v) -> v + 1).Count().ToStr() + "|filter=" + e.Filter((k, v) -> true).Count().ToStr())
                e.ForEach((k, v) -> PrintLine("x"))
                PrintLine("foreach=ok")
                PrintLine("conv=" + e.ToList().Count().ToStr() + "," + e.ToDict().Count().ToStr())
                cl <- e.Clone()
                cl.Update("q", 8)
                PrintLine("clone=" + e["q"].ToStr() + "," + cl["q"].ToStr())
                e.Clear()
                PrintLine("clear=" + e.Count().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "kv=0,0\nflags=false,false|empty=true|count=0\norelse=5\nadd=1\nremove=true,false,0\nupdate=7\nmerge=2\nmap=1|filter=1\nx\nforeach=ok\nconv=1,1\nclone=7,8\nclear=0\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void DictionaryInstanceContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// Dictionary.ToArray/ToTuple 在 VM 走通用列表转换路径时抛宿主 ArgumentException；
    /// ToTuple 在解释器/IL 还返回空元组。单列已知缺陷，不计入三模式通过率。
    /// </summary>
    [Fact]
    public void DictionaryArrayAndTupleConversions_AreDeclaredKnownDefects()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-INS-133"] = "ToArray：VM 抛 ArgumentException『实例必须实现 ILangList 接口…当前类型：Dictionary』。",
            ["API-INS-134"] = "ToTuple：解释器/IL 返回空元组，VM 抛同一 ArgumentException。"
        };
        Assert.Equal(2, declared.Count);
    }

    [Fact]
    public void DictionarySuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
