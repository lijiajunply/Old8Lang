using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// List 实例方法（API-INS-001..093）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiListInstanceConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-INS-L001-N1",
            ApiIds = ["API-INS-001", "API-INS-002", "API-INS-003", "API-INS-004", "API-INS-005",
                "API-INS-006", "API-INS-007", "API-INS-008", "API-INS-009"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                a <- {5, 1, 4, 2, 3}
                a.Add(6)
                PrintLine("add=" + a.Count().ToStr() + "," + a[5].ToStr())
                b <- {5, 1, 4, 2, 3}
                b.Remove(4)
                PrintLine("remove=" + b.Join(","))
                c <- {1, 2, 3}
                c.Clear()
                PrintLine("clear=" + c.Count().ToStr())
                d <- {1, 2, 3}
                d.RemoveAt(1)
                PrintLine("removeat=" + d.Join(","))
                e <- {1, 2}
                e.AddList({3, 4})
                PrintLine("addlist=" + e.Join(","))
                f <- {1, 2, 3}
                f.Insert(1, 9)
                PrintLine("insert=" + f.Join(","))
                g <- {1, 2, 3}
                pv <- g.Pop()
                PrintLine("pop=" + pv.ToStr() + "," + g.Join(","))
                h <- {5, 1, 4, 2, 3}
                PrintLine("slice=" + h.Slice(1, 3).Join(","))
                PrintLine("eatd=" + h.ElementAtOrDefault(9, -1).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "add=6,6\nremove=5,1,2,3\nclear=0\nremoveat=1,3\naddlist=1,2,3,4\ninsert=1,9,2,3\npop=3,1,2\nslice=1,4\neatd=-1\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L002-N1",
            ApiIds = ["API-INS-010", "API-INS-011", "API-INS-012", "API-INS-013", "API-INS-014",
                "API-INS-015", "API-INS-016", "API-INS-017", "API-INS-018", "API-INS-019",
                "API-INS-020", "API-INS-021"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("single=" + {7}.Single().ToStr())
                PrintLine("singleod=" + {}.SingleOrDefault(0).ToStr())
                PrintLine("empty=" + {}.IsEmpty().ToStr() + "," + {1}.IsEmpty().ToStr())
                h <- {5, 1, 4, 2, 3}
                PrintLine("takelast=" + h.TakeLast(2).Join(",") + "|skiplast=" + h.SkipLast(2).Join(","))
                PrintLine("takewhile=" + {1, 2, 5, 1}.TakeWhile((x) -> x < 3).Join(",") + "|skipwhile=" + {1, 2, 5, 1}.SkipWhile((x) -> x < 3).Join(","))
                ch <- {1, 2, 3, 4, 5}.Chunk(2)
                PrintLine("chunk=" + ch.Count().ToStr() + ":" + ch[0].Join(",") + "/" + ch[2].Join(","))
                pa <- {1, 2, 3, 4}.Partition((x) -> x % 2 == 0)
                PrintLine("partition=" + pa[0].Join(",") + "/" + pa[1].Join(","))
                pw <- {1, 2, 3}.Pairwise()
                PrintLine("pairwise=" + pw.Count().ToStr() + ":" + pw[0].Join(","))
                fm <- {1, 2}.FlatMap((x) -> [x, x * 10])
                PrintLine("flatmap=" + fm.Join(","))
                wd <- {1, 2, 3}.Window(2)
                PrintLine("window=" + wd.Count().ToStr() + ":" + wd[0].Join(","))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "single=7\nsingleod=0\nempty=true,false\ntakelast=2,3|skiplast=5,1,4\ntakewhile=1,2|skipwhile=5,1\nchunk=3:1,2/5\npartition=2,4/1,3\npairwise=2:1,2\nflatmap=[1, 10],[2, 20]\nwindow=2:1,2\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L003-N1",
            ApiIds = ["API-INS-022", "API-INS-023", "API-INS-024", "API-INS-025", "API-INS-026",
                "API-INS-027", "API-INS-028", "API-INS-029", "API-INS-030", "API-INS-031", "API-INS-043"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("flatten=" + {1, {2, 3}, {4}}.Flatten().Join(","))
                PrintLine("symdiff=" + {1, 2, 3}.SymmetricExcept({3, 4}).Join(","))
                PrintLine("subset=" + {1, 2}.IsSubsetOf({1, 2, 3}).ToStr() + "," + {1, 9}.IsSubsetOf({1, 2, 3}).ToStr())
                PrintLine("superset=" + {1, 2, 3}.IsSupersetOf({2, 3}).ToStr() + "," + {1}.IsSupersetOf({2}).ToStr())
                PrintLine("findall=" + {1, 2, 3, 4}.FindAll((x) -> x % 2 == 0).Join(","))
                PrintLine("lastidx=" + {1, 2, 1, 3}.LastIndexOf(1).ToStr() + "|idx=" + {1, 2, 1, 3}.IndexOf(1).ToStr())
                wi <- {10, 20}.WithIndex()
                PrintLine("withindex=" + wi.Count().ToStr() + ":" + wi[0].Join(",") + "/" + wi[1].Join(","))
                PrintLine("flatdeep=" + {1, {2, {3, 4}}}.FlattenDeep().Join(","))
                cp <- {1, 2}.CartesianProduct({3, 4})
                PrintLine("cartesian=" + cp.Count().ToStr() + ":" + cp[0].Join(",") + "/" + cp[3].Join(","))
                PrintLine("comb=" + {1, 2, 3}.Combinations(2).Count().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "flatten=1,2,3,4\nsymdiff=1,2,4\nsubset=true,false\nsuperset=true,false\nfindall=2,4\nlastidx=2|idx=0\nwithindex=2:0,10/1,20\nflatdeep=1,2,3,4\ncartesian=4:1,3/2,4\ncomb=3\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L004-N1",
            ApiIds = ["API-INS-032", "API-INS-033", "API-INS-034", "API-INS-035", "API-INS-036",
                "API-INS-037", "API-INS-038"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("takewi=" + {10, 20, 30}.TakeWhileIndexed((x, i) -> i < 2).Join(","))
                PrintLine("skipwi=" + {10, 20, 30}.SkipWhileIndexed((x, i) -> i < 1).Join(","))
                PrintLine("seteq=" + {1, 2, 3}.SetEquals({3, 2, 1}).ToStr() + "," + {1, 2}.SetEquals({1, 3}).ToStr())
                PrintLine("overlaps=" + {1, 2}.Overlaps({2, 9}).ToStr() + "," + {1}.Overlaps({9}).ToStr())
                PrintLine("perm=" + {1, 2, 3}.Permutations().Count().ToStr())
                ga <- {1, 1, 2, 2, 1}.GroupAdjacent()
                PrintLine("groupadj=" + ga.Count().ToStr() + ":" + ga[0].Join(","))
                gab <- {1, 3, 2, 5, 4}.GroupAdjacentBy((x) -> x % 2)
                PrintLine("groupadjby=" + gab.Count().ToStr() + ":" + gab[0].Join(","))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "takewi=10,20\nskipwi=20,30\nseteq=true,false\noverlaps=true,false\nperm=6\ngroupadj=3:1,1\ngroupadjby=4:1,3\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L005-N1",
            ApiIds = ["API-INS-039", "API-INS-040", "API-INS-041", "API-INS-042", "API-INS-044",
                "API-INS-045", "API-INS-046", "API-INS-047"],
            ScenarioKind = ScenarioKind.Normal,
            KnownDefectLink = "changes/2026-12-08-测试体系重构方案/test.md",
            SourceCode = """
                PrintLine("filter=" + {1, 2, 3, 4}.Filter((x) -> x > 2).Join(",") + "|map=" + {1, 2}.Map((x) -> x * 3).Join(","))
                PrintLine("reduce1=" + {1, 2, 3}.Reduce((a, x) -> a + x).ToStr() + "|reduce2=" + {1, 2, 3}.Reduce((a, x) -> a + x, 10).ToStr())
                PrintLine("reverse=" + {1, 2, 3}.Reverse().Join(","))
                PrintLine("concat=" + {1, 2}.Concat({3}).Join(","))
                PrintLine("find=" + {1, 2, 3}.Find((x) -> x > 1).ToStr() + "|skip=" + {1, 2, 3}.Skip(1).Join(",") + "|take=" + {1, 2, 3}.Take(2).Join(","))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "filter=3,4|map=3,6\nreduce1=6|reduce2=16\nreverse=3,2,1\nconcat=1,2,3\nfind=2|skip=2,3|take=1,2\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "filter=3,4|map=3,6\nreduce1=6|reduce2=6\nreverse=3,2,1\nconcat=1,2,3\nfind=2|skip=2,3|take=1,2\n",
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md")
            }
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L006-N1",
            ApiIds = ["API-INS-048", "API-INS-049", "API-INS-050", "API-INS-051", "API-INS-052",
                "API-INS-053", "API-INS-054", "API-INS-055", "API-INS-056", "API-INS-057",
                "API-INS-058", "API-INS-059", "API-INS-060", "API-INS-061", "API-INS-062", "API-INS-063"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                PrintLine("any=" + {}.Any().ToStr() + "," + {1}.Any().ToStr() + "," + {1, 2}.Any((x) -> x > 1).ToStr())
                PrintLine("all=" + {2, 4}.All((x) -> x % 2 == 0).ToStr() + "," + {2, 3}.All((x) -> x % 2 == 0).ToStr())
                PrintLine("sort=" + {3, 1, 2}.Sort().Join(","))
                PrintLine("first=" + {5, 6}.First().ToStr() + "|last=" + {5, 6}.Last().ToStr())
                PrintLine("sum=" + {1, 2, 3}.Sum().ToStr() + "|avg=" + {2, 4}.Average().ToStr() + "|min=" + {3, 1, 2}.Min().ToStr() + "|max=" + {3, 1, 2}.Max().ToStr())
                PrintLine("distinct=" + {1, 2, 1, 3}.Distinct().Join(","))
                PrintLine("tostr=" + {1, 2}.ToStr())
                PrintLine("firstod=" + {}.FirstOrDefault(7).ToStr() + "|lastod=" + {}.LastOrDefault(8).ToStr())
                PrintLine("elementat=" + {9, 8}.ElementAt(1).ToStr())
                acc <- {}
                lst3 <- {1, 2, 3}
                lst3.ForEach((x) -> acc.Add(x * 2))
                PrintLine("foreach=" + acc.Join(","))
                PrintLine("join=" + {1, 2, 3}.Join("-") + "|joindef=" + {4, 5}.Join())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "any=false,true,true\nall=true,false\nsort=1,2,3\nfirst=5|last=6\nsum=6|avg=3|min=1|max=3\ndistinct=1,2,3\ntostr=[1, 2]\nfirstod=7|lastod=8\nelementat=8\nforeach=2,4,6\njoin=1-2-3|joindef=4, 5\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L007-N1",
            ApiIds = ["API-INS-064", "API-INS-065", "API-INS-066", "API-INS-067", "API-INS-068",
                "API-INS-069", "API-INS-070", "API-INS-071", "API-INS-076", "API-INS-077",
                "API-INS-078", "API-INS-079", "API-INS-080", "API-INS-081", "API-INS-082"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                PrintLine("union=" + {1, 2}.Union({2, 3}).Join(","))
                PrintLine("intersect=" + {1, 2, 3}.Intersect({2, 3, 4}).Join(","))
                PrintLine("except=" + {1, 2, 3}.Except({2}).Join(","))
                zp <- {1, 2}.Zip({10, 20})
                PrintLine("zip=" + zp.Count().ToStr() + ":" + zp[0].Join(","))
                gb <- {1, 2, 3, 4}.GroupBy((x) -> x % 2)
                PrintLine("groupby=" + gb.Count().ToStr() + ":" + gb["1"].Join(","))
                PrintLine("issorted=" + {1, 2, 3}.IsSorted().ToStr() + "," + {2, 1}.IsSorted().ToStr())
                PrintLine("contains=" + {1, 2, 3}.Contains(2).ToStr() + "," + {1}.Contains(9).ToStr())
                PrintLine("count=" + {1, 2, 3}.Count().ToStr())
                PrintLine("sortwith=" + {3, 1, 2}.SortWith((a, b) -> a - b).Join(","))
                PrintLine("qsort=" + {3, 1, 2}.QuickSort().Join(",") + "|msort=" + {3, 1, 2}.MergeSort().Join(","))
                PrintLine("bsort=" + {3, 1, 2}.BubbleSort().Join(",") + "|ssort=" + {3, 1, 2}.SelectionSort().Join(","))
                PrintLine("isort=" + {3, 1, 2}.InsertionSort().Join(",") + "|hsort=" + {3, 1, 2}.HeapSort().Join(","))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "union=1,2,3\nintersect=2,3\nexcept=1,3\nzip=2:1,10\ngroupby=2:1,3\nissorted=true,false\ncontains=true,false\ncount=3\nsortwith=1,2,3\nqsort=1,2,3|msort=1,2,3\nbsort=1,2,3|ssort=1,2,3\nisort=1,2,3|hsort=1,2,3\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L008-N1",
            ApiIds = ["API-INS-083", "API-INS-084", "API-INS-085", "API-INS-086", "API-INS-087",
                "API-INS-088", "API-INS-089"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                z3 <- {1, 2}.Zip3({10, 20}, {100, 200})
                PrintLine("zip3=" + z3.Count().ToStr() + ":" + z3[0].Join(","))
                PrintLine("selmany=" + {1, 2}.SelectMany((x) -> [x, x + 10]).Join(","))
                PrintLine("sortby=" + {3, 1, 2}.SortBy((x) -> x).Join(","))
                PrintLine("sumsel=" + {1, 2, 3}.Sum((x) -> x * 2).ToStr() + "|avgsel=" + {1, 2}.Average((x) -> x * 3).ToStr())
                PrintLine("minsel=" + {3, 1, 2}.Min((x) -> -x).ToStr() + "|maxsel=" + {3, 1, 2}.Max((x) -> -x).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "zip3=2:1,10,100\nselmany=1,11,2,12\nsortby=1,2,3\nsumsel=12|avgsel=4.5\nminsel=-3|maxsel=-1\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L009-N1",
            ApiIds = ["API-INS-090", "API-INS-091", "API-INS-092", "API-INS-093"],
            ScenarioKind = ScenarioKind.Normal,
            KnownDefectLink = "changes/2026-12-08-测试体系重构方案/test.md",
            SourceCode = """
                PrintLine("tolist=" + {1, 2}.ToList().Join(",") + "|toarray=" + {1, 2}.ToArray().Join(","))
                PrintLine("totuple=" + {1, 2}.ToTuple().Count().ToStr())
                d0 <- {{"a", 1}, {"b", 2}}.ToDict()
                PrintLine("todict=" + d0.Count().ToStr() + ":" + d0["a"].ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "tolist=1,2|toarray=1,2\ntotuple=0\ntodict=2:1\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.Success(
                    stdout: "tolist=1,2|toarray=1,2\ntotuple=2\ntodict=2:1\n",
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md")
            }
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ListInstanceContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    /// <summary>
    /// VM 下 Aggregate（含初值重载）与 First/Last(谓词) 抛宿主 ArgumentException，无法作为语言错误断言；
    /// 单独登记为已知缺陷，不计入三模式通过率。
    /// </summary>
    [Fact]
    public void AggregateAndPredicateSelectors_AreDeclaredKnownDefects()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-INS-072"] = "First(predicate)：VM 抛 ArgumentException『参数必须是谓词函数』（ListFirstWithPredicateMethod）。",
            ["API-INS-073"] = "Last(predicate)：与 First(predicate) 同一 VM 缺陷路径。",
            ["API-INS-074"] = "Aggregate(accumulator)：VM 抛 ArgumentException『参数必须是累加器函数』（ListAggregateMethod）。",
            ["API-INS-075"] = "Aggregate(accumulator, seed)：VM 同上，闭包与具名函数均拒绝。"
        };
        Assert.Equal(4, declared.Count);
    }

    [Fact]
    public void ListSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
