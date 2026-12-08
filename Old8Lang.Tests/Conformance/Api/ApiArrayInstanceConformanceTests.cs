using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// Array 实例方法（API-INS-136..193）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiArrayInstanceConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-INS-A001-N1",
            ApiIds = ["API-INS-136", "API-INS-137", "API-INS-138", "API-INS-139", "API-INS-140",
                "API-INS-141", "API-INS-142", "API-INS-143", "API-INS-144", "API-INS-145",
                "API-INS-146", "API-INS-147", "API-INS-148", "API-INS-149", "API-INS-150",
                "API-INS-151", "API-INS-152", "API-INS-153", "API-INS-154", "API-INS-155",
                "API-INS-156", "API-INS-157", "API-INS-158", "API-INS-159", "API-INS-160",
                "API-INS-161", "API-INS-171"],
            ScenarioKind = ScenarioKind.Normal,
            KnownDefectLink = "changes/2026-12-08-测试体系重构方案/test.md",
            SourceCode = """
                arr <- [5, 1, 4, 2, 3]
                PrintLine("count=" + arr.Count().ToStr() + "|get=" + arr.Get(0).ToStr())
                arr2 <- [1, 2, 3]
                arr2.Set(1, 9)
                PrintLine("set=" + arr2.Join(","))
                PrintLine("slice=" + arr.Slice(1, 3).Join(","))
                PrintLine("contains=" + arr.Contains(4).ToStr() + "," + arr.Contains(9).ToStr())
                PrintLine("reverse=" + arr.Reverse().Join(","))
                PrintLine("filter=" + arr.Filter((x) -> x > 2).Join(",") + "|map=" + arr.Map((x) -> x * 2).Join(","))
                PrintLine("any=" + [].Any().ToStr() + "," + [1].Any().ToStr() + "," + [1, 2].Any((x) -> x > 1).ToStr())
                PrintLine("all=" + [2, 4].All((x) -> x % 2 == 0).ToStr() + "," + [2, 3].All((x) -> x % 2 == 0).ToStr())
                PrintLine("first=" + arr.First().ToStr() + "|firstod=" + [].FirstOrDefault(7).ToStr() + "|last=" + arr.Last().ToStr() + "|lastod=" + [].LastOrDefault(8).ToStr())
                PrintLine("skip=" + arr.Skip(1).Join(",") + "|take=" + arr.Take(2).Join(","))
                PrintLine("distinct=" + [1, 2, 1, 3].Distinct().Join(","))
                PrintLine("find=" + arr.Find((x) -> x > 3).ToStr())
                PrintLine("concat=" + [1, 2].Concat([3]).Join(","))
                PrintLine("index=" + arr.IndexOf(5).ToStr() + "," + arr.IndexOf(9).ToStr())
                PrintLine("agg=" + arr.Sum().ToStr() + "|" + [2, 4].Average().ToStr() + "|" + arr.Min().ToStr() + "|" + arr.Max().ToStr())
                PrintLine("reduce1=" + [1, 2, 3].Reduce((a, x) -> a + x).ToStr() + "|reduce2=" + [1, 2, 3].Reduce((a, x) -> a + x, 10).ToStr())
                acc <- {}
                arr.ForEach((x) -> acc.Add(x))
                PrintLine("foreach=" + acc.Join(","))
                PrintLine("join=" + [1, 2, 3].Join("-") + "|joindef=" + [4, 5].Join())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "count=5|get=5\nset=1,9,3\nslice=1,4\ncontains=true,false\nreverse=3,2,4,1,5\nfilter=5,4,3|map=10,2,8,4,6\nany=false,true,true\nall=true,false\nfirst=5|firstod=7|last=3|lastod=8\nskip=1,4,2,3|take=5,1\ndistinct=1,2,3\nfind=5\nconcat=1,2,3\nindex=0,-1\nagg=15|3|1|5\nreduce1=6|reduce2=16\nforeach=5,1,4,2,3\njoin=1-2-3|joindef=4, 5\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "count=5|get=5\nset=1,9,3\nslice=1,4\ncontains=true,false\nreverse=3,2,4,1,5\nfilter=5,4,3|map=10,2,8,4,6\nany=false,true,true\nall=true,false\nfirst=5|firstod=7|last=3|lastod=8\nskip=1,4,2,3|take=5,1\ndistinct=1,2,3\nfind=5\nconcat=1,2,3\nindex=0,-1\nagg=15|3|1|5\nreduce1=6|reduce2=6\nforeach=5,1,4,2,3\njoin=1-2-3|joindef=4, 5\n",
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md")
            }
        },
        new ConformanceCase
        {
            CaseId = "API-INS-A002-N1",
            ApiIds = ["API-INS-162", "API-INS-163", "API-INS-164", "API-INS-165", "API-INS-166",
                "API-INS-167", "API-INS-168", "API-INS-169", "API-INS-170", "API-INS-172",
                "API-INS-173", "API-INS-174", "API-INS-175", "API-INS-176", "API-INS-177",
                "API-INS-178", "API-INS-179"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("union=" + [1, 2].Union([2, 3]).Join(","))
                PrintLine("intersect=" + [1, 2, 3].Intersect([2, 3, 4]).Join(","))
                PrintLine("except=" + [1, 2, 3].Except([2]).Join(","))
                zp <- [1, 2].Zip([10, 20])
                PrintLine("zip=" + zp.Count().ToStr() + ":" + zp[0].Join(","))
                gb <- [1, 2, 3, 4].GroupBy((x) -> x % 2)
                PrintLine("groupby=" + gb.Count().ToStr() + ":" + gb["1"].Join(","))
                PrintLine("sort=" + [3, 1, 2].Sort().Join(","))
                PrintLine("issorted=" + [1, 2, 3].IsSorted().ToStr() + "," + [2, 1].IsSorted().ToStr())
                PrintLine("tostr=" + [1, 2].ToStr())
                PrintLine("elementat=" + [9, 8].ElementAt(1).ToStr())
                PrintLine("seteq=" + [1, 2, 3].SetEquals([3, 2, 1]).ToStr() + "," + [1, 2].SetEquals([1, 3]).ToStr())
                PrintLine("overlaps=" + [1, 2].Overlaps([2, 9]).ToStr() + "," + [1].Overlaps([9]).ToStr())
                PrintLine("perm=" + [1, 2, 3].Permutations().Count().ToStr())
                ga <- [1, 1, 2, 2, 1].GroupAdjacent()
                PrintLine("groupadj=" + ga.Count().ToStr() + ":" + ga[0].Join(","))
                gab <- [1, 3, 2, 5, 4].GroupAdjacentBy((x) -> x % 2)
                PrintLine("groupadjby=" + gab.Count().ToStr() + ":" + gab[0].Join(","))
                z3 <- [1, 2].Zip3([10, 20], [100, 200])
                PrintLine("zip3=" + z3.Count().ToStr() + ":" + z3[0].Join(","))
                PrintLine("selmany=" + [1, 2].SelectMany((x) -> [x, x + 10]).Join(","))
                PrintLine("sortby=" + [3, 1, 2].SortBy((x) -> x).Join(","))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "union=1,2,3\nintersect=2,3\nexcept=1,3\nzip=2:1,10\ngroupby=2:1,3\nsort=1,2,3\nissorted=true,false\ntostr=[1, 2]\nelementat=8\nseteq=true,false\noverlaps=true,false\nperm=6\ngroupadj=3:1,1\ngroupadjby=4:1,3\nzip3=2:1,10,100\nselmany=1,11,2,12\nsortby=1,2,3\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-A003-N1",
            ApiIds = ["API-INS-180", "API-INS-181", "API-INS-182", "API-INS-183", "API-INS-184",
                "API-INS-185", "API-INS-186", "API-INS-187", "API-INS-188", "API-INS-189",
                "API-INS-190", "API-INS-191", "API-INS-192", "API-INS-193"],
            ScenarioKind = ScenarioKind.Normal,
            KnownDefectLink = "changes/2026-12-08-测试体系重构方案/test.md",
            SourceCode = """
                PrintLine("sumsel=" + [1, 2, 3].Sum((x) -> x * 2).ToStr() + "|avgsel=" + [1, 2].Average((x) -> x * 3).ToStr())
                PrintLine("minsel=" + [3, 1, 2].Min((x) -> -x).ToStr() + "|maxsel=" + [3, 1, 2].Max((x) -> -x).ToStr())
                PrintLine("tolist=" + [1, 2].ToList().Join(",") + "|toarray=" + [1, 2].ToArray().Join(","))
                PrintLine("totuple=" + [1, 2].ToTuple().Count().ToStr())
                d0 <- [["a", 1], ["b", 2]].ToDict()
                PrintLine("todict=" + d0.Count().ToStr() + ":" + d0["a"].ToStr())
                PrintLine("qsort=" + [3, 1, 2].QuickSort().Join(",") + "|msort=" + [3, 1, 2].MergeSort().Join(","))
                PrintLine("bsort=" + [3, 1, 2].BubbleSort().Join(",") + "|ssort=" + [3, 1, 2].SelectionSort().Join(","))
                PrintLine("isort=" + [3, 1, 2].InsertionSort().Join(",") + "|hsort=" + [3, 1, 2].HeapSort().Join(","))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "sumsel=12|avgsel=4.5\nminsel=-3|maxsel=-1\ntolist=1,2|toarray=1,2\ntotuple=0\ntodict=2:1\nqsort=1,2,3|msort=1,2,3\nbsort=1,2,3|ssort=1,2,3\nisort=1,2,3|hsort=1,2,3\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "sumsel=12|avgsel=4.5\nminsel=-3|maxsel=-1\ntolist=1,2|toarray=1,2\ntotuple=2\ntodict=2:1\nqsort=1,2,3|msort=1,2,3\nbsort=1,2,3|ssort=1,2,3\nisort=1,2,3|hsort=1,2,3\n",
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md")
            }
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ArrayInstanceContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ArraySuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
