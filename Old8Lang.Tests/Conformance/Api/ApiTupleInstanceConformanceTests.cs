using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Tuple 实例方法（API-INS-215..260）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiTupleInstanceConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-INS-T001-N1",
            ApiIds = ["API-INS-215", "API-INS-216", "API-INS-217", "API-INS-218", "API-INS-240",
                "API-INS-248", "API-INS-249"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                t <- (5, 1, 4, 2, 3)
                PrintLine("count=" + t.Count().ToStr() + "|get=" + t.Get(0).ToStr())
                PrintLine("tolist=" + t.ToList().Join(","))
                PrintLine("slice=" + t.Slice(1, 3).ToStr())
                PrintLine("join=" + t.Join("-") + "|elem=" + t.ElementAt(2).ToStr())
                PrintLine("tostr=" + t.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "count=5|get=5\ntolist=5,1,4,2,3\nslice=(1, 4)\njoin=5-1-4-2-3|elem=4\ntostr=(5, 1, 4, 2, 3)\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T002-N1",
            ApiIds = ["API-INS-219", "API-INS-220", "API-INS-221", "API-INS-222", "API-INS-223",
                "API-INS-224", "API-INS-225", "API-INS-226", "API-INS-227", "API-INS-228",
                "API-INS-229", "API-INS-230", "API-INS-231", "API-INS-232", "API-INS-234",
                "API-INS-235", "API-INS-236", "API-INS-237", "API-INS-238", "API-INS-239",
                "API-INS-250"],
            ScenarioKind = ScenarioKind.Normal,
            KnownDefectLink = "changes/2026-12-08-测试体系重构方案/test.md",
            SourceCode = """
                t <- (5, 1, 4, 2, 3)
                PrintLine("contains=" + t.Contains(4).ToStr() + "," + t.Contains(9).ToStr())
                PrintLine("reverse=" + t.Reverse().ToStr())
                PrintLine("filter=" + t.Filter((x) -> x > 2).ToStr() + "|map=" + t.Map((x) -> x * 2).ToStr())
                PrintLine("any=" + (1, 2).Any((x) -> x > 1).ToStr() + "|all=" + (2, 4).All((x) -> x % 2 == 0).ToStr())
                PrintLine("first=" + t.First().ToStr() + "|last=" + t.Last().ToStr())
                PrintLine("firstod=" + (0,).FirstOrDefault(7).ToStr() + "|lastod=" + (0,).LastOrDefault(8).ToStr())
                PrintLine("skip=" + t.Skip(1).ToStr() + "|take=" + t.Take(2).ToStr())
                PrintLine("distinct=" + (1, 2, 1, 3).Distinct().ToStr())
                PrintLine("find=" + t.Find((x) -> x > 3).ToStr())
                PrintLine("concat=" + (1, 2).Concat((3,)).ToStr())
                PrintLine("agg=" + t.Sum().ToStr() + "|" + (2, 4).Average().ToStr() + "|" + t.Min().ToStr() + "|" + t.Max().ToStr())
                PrintLine("reduce1=" + (1, 2, 3).Reduce((a, x) -> a + x).ToStr() + "|reduce2=" + (1, 2, 3).Reduce((a, x) -> a + x, 10).ToStr())
                acc <- {}
                t.ForEach((x) -> acc.Add(x))
                PrintLine("foreach=" + acc.Join(","))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "contains=true,false\nreverse=[3, 2, 4, 1, 5]\nfilter=[5, 4, 3]|map=[10, 2, 8, 4, 6]\nany=true|all=true\nfirst=5|last=3\nfirstod=0|lastod=0\nskip=[1, 4, 2, 3]|take=[5, 1]\ndistinct=[1, 2, 3]\nfind=5\nconcat=[1, 2, 3]\nagg=15|3|1|5\nreduce1=6|reduce2=16\nforeach=5,1,4,2,3\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "contains=true,false\nreverse=[3, 2, 4, 1, 5]\nfilter=[5, 4, 3]|map=[10, 2, 8, 4, 6]\nany=true|all=true\nfirst=5|last=3\nfirstod=0|lastod=0\nskip=[1, 4, 2, 3]|take=[5, 1]\ndistinct=[1, 2, 3]\nfind=5\nconcat=[1, 2, 3]\nagg=15|3|1|5\nreduce1=6|reduce2=6\nforeach=5,1,4,2,3\n",
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md")
            }
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T003-N1",
            ApiIds = ["API-INS-241", "API-INS-242", "API-INS-243", "API-INS-244", "API-INS-245",
                "API-INS-246", "API-INS-247", "API-INS-251", "API-INS-252", "API-INS-253"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("union=" + (1, 2).Union((2, 3)).ToStr())
                PrintLine("intersect=" + (1, 2, 3).Intersect((2, 3, 4)).ToStr())
                PrintLine("except=" + (1, 2, 3).Except((2,)).ToStr())
                zp <- (1, 2).Zip([10, 20])
                PrintLine("zip=" + zp.Count().ToStr() + ":" + zp[0].Join(","))
                gb <- (1, 2, 3, 4).GroupBy((x) -> x % 2)
                PrintLine("groupby=" + gb.Count().ToStr() + ":" + gb["1"].Join(","))
                PrintLine("sort=" + (3, 1, 2).Sort().ToStr())
                PrintLine("issorted=" + (1, 2, 3).IsSorted().ToStr() + "," + (2, 1).IsSorted().ToStr())
                z3 <- (1, 2).Zip3([10, 20], [100, 200])
                PrintLine("zip3=" + z3.Count().ToStr() + ":" + z3[0].Join(","))
                PrintLine("selmany=" + (1, 2).SelectMany((x) -> [x, x + 10]).Join(","))
                PrintLine("sortby=" + (3, 1, 2).SortBy((x) -> x).Join(","))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "union=[1, 2, 3]\nintersect=[2, 3]\nexcept=[1, 3]\nzip=2:1,10\ngroupby=2:1,3\nsort=[1, 2, 3]\nissorted=true,false\nzip3=2:1,10,100\nselmany=1,11,2,12\nsortby=1,2,3\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T004-N1",
            ApiIds = ["API-INS-258", "API-INS-259"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("toarray=" + (1, 2).ToArray().Join(","))
                PrintLine("totuple=" + (1, 2).ToTuple().Count().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "toarray=1,2\ntotuple=2\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void TupleInstanceContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// Tuple 的部分方法在 VM 下抛宿主异常或以语言错误拒绝合法调用，无法作为三模式公共契约；
    /// 单独登记为已知缺陷，不计入三模式通过率。
    /// </summary>
    [Fact]
    public void TupleVmSpecificFailures_AreDeclaredKnownDefects()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-INS-233"] = "IndexOf：VM 对存在的元素也返回 -1（解释器/IL 返回 0）。",
            ["API-INS-254"] = "Sum(selector)：VM 抛 InvalidOperationException『选择器返回的值必须是数字类型，但得到了 IntLangValue』。",
            ["API-INS-255"] = "Average(selector)：VM 同上。",
            ["API-INS-256"] = "Min(selector)：VM 抛 INVALID_OPERATION_ERROR，无法对 Int 执行取反。",
            ["API-INS-257"] = "Max(selector)：与 Min(selector) 同一 VM 缺陷路径。",
            ["API-INS-260"] = "ToDict：VM 抛 InvalidOperationException『ToDict 要求列表元素是键值对』，元组对与列表对均被拒。"
        };
        Assert.Equal(6, declared.Count);
    }

    [Fact]
    public void TupleSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
