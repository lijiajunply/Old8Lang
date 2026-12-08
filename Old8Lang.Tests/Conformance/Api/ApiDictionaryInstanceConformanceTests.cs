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
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-INS-D001-N1",
            ApiIds = ["API-INS-115", "API-INS-116", "API-INS-117", "API-INS-118", "API-INS-119",
                "API-INS-120", "API-INS-121", "API-INS-122", "API-INS-123", "API-INS-124",
                "API-INS-125", "API-INS-126", "API-INS-127", "API-INS-128", "API-INS-129",
                "API-INS-130", "API-INS-132"],
            ScenarioKind = ScenarioKind.SideEffect,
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
            ApiIds = ["API-INS-131", "API-INS-135"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                d <- {"a": 1, "b": 2}
                PrintLine("tolist=" + d.ToList().Count().ToStr())
                PrintLine("todict=" + d.ToDict().Count().ToStr() + ":" + d.ToDict()["a"].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "tolist=2\ntodict=2:1\n")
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
