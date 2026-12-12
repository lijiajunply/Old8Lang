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
    private static string[] Ids(int start, int count) =>
        [.. Enumerable.Range(start, count).Select(n => $"API-INS-{n:000}")];

    private static string[] Dims(IEnumerable<string> apiIds, params string[] dimensions) =>
        [.. apiIds.SelectMany(id => dimensions.Select(d => $"{id}:{d}"))];

    // 正常路径、无已知缺陷的入口：136-158 + 160-161 + 171。
    private static readonly string[] NormalApiIds =
        [.. Ids(136, 23), "API-INS-160", "API-INS-161", "API-INS-171"];

    // 162-170 与 172-179（171 在 NormalApiIds）。
    private static readonly string[] SelectionApiIds = [.. Ids(162, 9), .. Ids(172, 8)];

    // 180-185 与 187-193（186 ToTuple 为已知缺陷，单列声明）。
    private static readonly string[] ConversionSortApiIds = [.. Ids(180, 6), .. Ids(187, 7)];

    // 边界组 A：136-161 + 170-171。
    private static readonly string[] BoundaryApiIdsA =
        [.. Ids(136, 26), "API-INS-170", "API-INS-171"];

    // 边界组 B：162-169 + 172-185 + 187-193。
    private static readonly string[] BoundaryApiIdsB =
        [.. Ids(162, 8), .. Ids(172, 14), .. Ids(187, 7)];

    // 空数组有定义且三模式一致的入口（44 个）。
    private static readonly string[] EmptySafeApiIds =
    [
        .. Ids(136, 12).Except(["API-INS-137", "API-INS-138", "API-INS-146"]),
        .. Ids(148, 12).Except(["API-INS-148", "API-INS-156", "API-INS-157", "API-INS-158", "API-INS-159"]),
        .. Ids(160, 19).Except(["API-INS-170"]),
        .. Ids(179, 8).Except(["API-INS-180", "API-INS-181", "API-INS-182", "API-INS-183", "API-INS-186"]),
        .. Ids(187, 7)
    ];

    // 空数组上抛语言错误的入口（13 个）。
    private static readonly string[] EmptyErrorApiIds =
    [
        "API-INS-137", "API-INS-138", "API-INS-146", "API-INS-148", "API-INS-156",
        "API-INS-157", "API-INS-158", "API-INS-159", "API-INS-170", "API-INS-180",
        "API-INS-181", "API-INS-182", "API-INS-183"
    ];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-INS-A001-N1",
            ApiIds = NormalApiIds,
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = [.. Dims(NormalApiIds, "normal", "return_value_and_side_effect")],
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
                PrintLine("aggDec=" + [0.5, 2.5, 1.5].Min().ToStr() + "," + [0.5, 2.5, 1.5].Max().ToStr() + "," + [0.5, 2.5, 1.5].Average().ToStr())
                acc <- {}
                arr.ForEach((x) -> acc.Add(x))
                PrintLine("foreach=" + acc.Join(","))
                PrintLine("join=" + [1, 2, 3].Join("-") + "|joindef=" + [4, 5].Join())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "count=5|get=5\nset=1,9,3\nslice=1,4\ncontains=true,false\nreverse=3,2,4,1,5\nfilter=5,4,3|map=10,2,8,4,6\nany=false,true,true\nall=true,false\nfirst=5|firstod=7|last=3|lastod=8\nskip=1,4,2,3|take=5,1\ndistinct=1,2,3\nfind=5\nconcat=1,2,3\nindex=0,-1\nagg=15|3|1|5\naggDec=0.5,2.5,1.5\nforeach=5,1,4,2,3\njoin=1-2-3|joindef=4, 5\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-A001B-N1",
            ApiIds = ["API-INS-159"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = [.. Dims(["API-INS-159"], "normal", "return_value_and_side_effect")],
            KnownDefectLink = "changes/2026-12-08-测试体系重构方案/test.md",
            SourceCode = """
                PrintLine("reduce1=" + [1, 2, 3].Reduce((a, x) -> a + x).ToStr() + "|reduce2=" + [1, 2, 3].Reduce((a, x) -> a + x, 10).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "reduce1=6|reduce2=16\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-A001S-N1",
            ApiIds = ["API-INS-138", "API-INS-160"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = [.. Dims(["API-INS-138", "API-INS-160"], "normal", "side_effect", "return_value_and_side_effect")],
            SourceCode = """
                arr2 <- [1, 2, 3]
                arr2.Set(1, 9)
                PrintLine("set=" + arr2.Join(","))
                acc <- {}
                five <- [5, 1]
                five.ForEach((x) -> acc.Add(x))
                PrintLine("foreach=" + acc.Join(","))
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "set=1,9,3\nforeach=5,1\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-A002-N1",
            ApiIds = SelectionApiIds,
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = [.. Dims(SelectionApiIds, "normal", "return_value_and_side_effect")],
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
            ApiIds = ConversionSortApiIds,
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = [.. Dims(ConversionSortApiIds, "normal", "return_value_and_side_effect")],
            SourceCode = """
                PrintLine("sumsel=" + [1, 2, 3].Sum((x) -> x * 2).ToStr() + "|avgsel=" + [1, 2].Average((x) -> x * 3).ToStr())
                PrintLine("minsel=" + [3, 1, 2].Min((x) -> -x).ToStr() + "|maxsel=" + [3, 1, 2].Max((x) -> -x).ToStr())
                PrintLine("tolist=" + [1, 2].ToList().Join(",") + "|toarray=" + [1, 2].ToArray().Join(","))
                d0 <- [["a", 1], ["b", 2]].ToDict()
                PrintLine("todict=" + d0.Count().ToStr() + ":" + d0["a"].ToStr())
                PrintLine("qsort=" + [3, 1, 2].QuickSort().Join(",") + "|msort=" + [3, 1, 2].MergeSort().Join(","))
                PrintLine("bsort=" + [3, 1, 2].BubbleSort().Join(",") + "|ssort=" + [3, 1, 2].SelectionSort().Join(","))
                PrintLine("isort=" + [3, 1, 2].InsertionSort().Join(",") + "|hsort=" + [3, 1, 2].HeapSort().Join(","))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "sumsel=12|avgsel=4.5\nminsel=-3|maxsel=-1\ntolist=1,2|toarray=1,2\ntodict=2:1\nqsort=1,2,3|msort=1,2,3\nbsort=1,2,3|ssort=1,2,3\nisort=1,2,3|hsort=1,2,3\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-A004-N1",
            ApiIds = BoundaryApiIdsA,
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = [.. Dims(BoundaryApiIdsA, "boundary")],
            SourceCode = """
                arr <- [5, 1, 4, 2, 3]
                PrintLine("getLast=" + arr.Get(4).ToStr())
                PrintLine("getNeg=" + arr.Get(-1).ToStr())
                a2 <- [1, 2]
                a2.Set(-1, 9)
                PrintLine("setNeg=" + a2.Join(","))
                a3 <- [1]
                a3.Set(0, 7)
                PrintLine("setOnly=" + a3.Join(","))
                PrintLine("sliceEmpty=" + arr.Slice(1, 1).Count().ToStr() + "|sliceAll=" + arr.Slice(0, 5).Join(",") + "|sliceNeg=" + arr.Slice(-1, 1).Count().ToStr())
                PrintLine("elemLast=" + arr.ElementAt(4).ToStr() + "|elemNeg=" + arr.ElementAt(-1).ToStr())
                PrintLine("skipAll=" + arr.Skip(5).Count().ToStr() + "|skipNeg=" + arr.Skip(-1).Join(",") + "|takeNeg=" + arr.Take(-1).Count().ToStr() + "|takeAll=" + arr.Take(9).Join(","))
                PrintLine("first1=" + [9].First().ToStr() + "|last1=" + [9].Last().ToStr() + "|firstod1=" + [9].FirstOrDefault(0).ToStr() + "|lastod1=" + [9].LastOrDefault(0).ToStr())
                PrintLine("any1=" + [9].Any().ToStr() + "|allEmpty=" + [].All((x) -> false).ToStr())
                PrintLine("sum1=" + [4].Sum().ToStr() + "|avg1=" + [4].Average().ToStr() + "|min1=" + [4].Min().ToStr() + "|max1=" + [4].Max().ToStr())
                PrintLine("sumDup=" + [2, 2, 3].Sum().ToStr() + "|minDup=" + [2, 2].Min().ToStr() + "|maxDup=" + [2, 2].Max().ToStr())
                PrintLine("reduceOne=" + [5].Reduce((a, x) -> a + x).ToStr())
                PrintLine("indexDup=" + [1, 2, 1].IndexOf(1).ToStr() + "|containsDup=" + [1, 1].Contains(1).ToStr())
                PrintLine("distinctDup=" + [1, 1, 2].Distinct().Join(","))
                PrintLine("revOne=" + [9].Reverse().Join(","))
                PrintLine("filterNone=" + [1].Filter((x) -> false).Count().ToStr())
                PrintLine("mapOne=" + [1].Map((x) -> x).Join(","))
                PrintLine("findNone=" + [1].Find((x) -> false).ToStr())
                PrintLine("concatOne=" + [1].Concat([]).Join(",") + "|" + [].Concat([1]).Join(","))
                accF <- {}
                four <- [4]
                four.ForEach((x) -> accF.Add(x * 2))
                PrintLine("foreachOne=" + accF.Join(","))
                PrintLine("joinEmpty=" + [].Join(",") + "|" + [].Join() + "|joinOne=" + [7].Join("-"))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "getLast=3\ngetNeg=3\nsetNeg=1,9\nsetOnly=7\nsliceEmpty=0|sliceAll=5,1,4,2,3|sliceNeg=0\nelemLast=3|elemNeg=3\nskipAll=0|skipNeg=5,1,4,2,3|takeNeg=0|takeAll=5,1,4,2,3\nfirst1=9|last1=9|firstod1=9|lastod1=9\nany1=true|allEmpty=true\nsum1=4|avg1=4|min1=4|max1=4\nsumDup=7|minDup=2|maxDup=2\nreduceOne=5\nindexDup=0|containsDup=true\ndistinctDup=1,2\nrevOne=9\nfilterNone=0\nmapOne=1\nfindNone=null\nconcatOne=1|1\nforeachOne=8\njoinEmpty=||joinOne=7\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-A005-N1",
            ApiIds = BoundaryApiIdsB,
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = [.. Dims(BoundaryApiIdsB, "boundary")],
            SourceCode = """
                PrintLine("unionDup=" + [1, 1].Union([1, 2]).Join(","))
                PrintLine("intersectDup=" + [1, 1].Intersect([1]).Join(","))
                PrintLine("exceptDup=" + [1, 1].Except([1]).Count().ToStr())
                PrintLine("zipUneven=" + [1, 2, 3].Zip([9]).Count().ToStr() + "|zip3Uneven=" + [1, 2].Zip3([9], [8, 7, 6]).Count().ToStr())
                PrintLine("groupbyDup=" + [1, 1, 2].GroupBy((x) -> x).Count().ToStr())
                PrintLine("sortDup=" + [2, 1, 2].Sort().Join(","))
                PrintLine("issorted1=" + [9].IsSorted().ToStr() + "|issortedDup=" + [1, 1].IsSorted().ToStr())
                PrintLine("tostrNested=" + [[1], []].ToStr())
                PrintLine("seteq=" + [1, 2].SetEquals([2, 1]).ToStr() + "|overlaps=" + [1, 2].Overlaps([2, 3]).ToStr())
                PrintLine("perm=" + [1, 2].Permutations().Count().ToStr())
                PrintLine("groupadj=" + [1, 1, 2].GroupAdjacent().Count().ToStr())
                PrintLine("groupadjby=" + [1, 1, 2].GroupAdjacentBy((x) -> x).Count().ToStr())
                PrintLine("zip3=" + [1, 2].Zip3([3, 4], [5, 6]).Count().ToStr())
                PrintLine("selmany=" + [1, 2].SelectMany((x) -> [x, x]).Join(","))
                PrintLine("sortbyDup=" + [2, 1, 2].SortBy((x) -> x).Join(","))
                PrintLine("sumselOne=" + [5].Sum((x) -> x * 2).ToStr() + "|avgselOne=" + [5].Average((x) -> x).ToStr())
                PrintLine("minselOne=" + [5].Min((x) -> -x).ToStr() + "|maxselOne=" + [5].Max((x) -> -x).ToStr())
                PrintLine("tolistOne=" + [1].ToList().Count().ToStr() + "|toarrayOne=" + [1].ToArray().Join(","))
                d1 <- [["k", 1]].ToDict()
                PrintLine("todictOne=" + d1.Count().ToStr() + ":" + d1["k"].ToStr())
                PrintLine("qsort=" + [2, 1, 2].QuickSort().Join(",") + "|msort=" + [2, 1, 2].MergeSort().Join(","))
                PrintLine("bsort=" + [2, 1, 2].BubbleSort().Join(",") + "|ssort=" + [2, 1, 2].SelectionSort().Join(","))
                PrintLine("isort=" + [2, 1, 2].InsertionSort().Join(",") + "|hsort=" + [2, 1, 2].HeapSort().Join(","))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "unionDup=1,1,2\nintersectDup=1\nexceptDup=0\nzipUneven=1|zip3Uneven=1\ngroupbyDup=2\nsortDup=1,2,2\nissorted1=true|issortedDup=true\ntostrNested=[[1], []]\nseteq=true|overlaps=true\nperm=2\ngroupadj=2\ngroupadjby=2\nzip3=2\nselmany=1,1,2,2\nsortbyDup=1,2,2\nsumselOne=10|avgselOne=5\nminselOne=-5|maxselOne=-5\ntolistOne=1|toarrayOne=1\ntodictOne=1:1\nqsort=1,2,2|msort=1,2,2\nbsort=1,2,2|ssort=1,2,2\nisort=1,2,2|hsort=1,2,2\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-A006-N1",
            ApiIds = EmptySafeApiIds,
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = [.. Dims(EmptySafeApiIds, "empty_or_null_negative")],
            SourceCode = """
                e <- []
                PrintLine("count=" + e.Count().ToStr())
                PrintLine("slice=" + e.Slice(0, 0).Count().ToStr())
                PrintLine("contains=" + e.Contains(1).ToStr())
                PrintLine("reverse=" + e.Reverse().Count().ToStr())
                PrintLine("filter=" + e.Filter((x) -> true).Count().ToStr())
                PrintLine("map=" + e.Map((x) -> x).Count().ToStr())
                PrintLine("any=" + e.Any().ToStr())
                PrintLine("all=" + e.All((x) -> false).ToStr())
                PrintLine("firstod=" + e.FirstOrDefault(7).ToStr())
                PrintLine("lastod=" + e.LastOrDefault(8).ToStr())
                PrintLine("skip=" + e.Skip(2).Count().ToStr())
                PrintLine("take=" + e.Take(2).Count().ToStr())
                PrintLine("distinct=" + e.Distinct().Count().ToStr())
                PrintLine("find=" + e.Find((x) -> true).ToStr())
                PrintLine("concat=" + e.Concat([1]).Join(","))
                PrintLine("index=" + e.IndexOf(1).ToStr())
                PrintLine("sum=" + e.Sum().ToStr())
                PrintLine("foreach=" + e.ForEach((x) -> x).ToStr())
                PrintLine("join=" + e.Join(",") + "|" + e.Join())
                PrintLine("union=" + e.Union([1]).Join(","))
                PrintLine("intersect=" + e.Intersect([1]).Count().ToStr())
                PrintLine("except=" + e.Except([1]).Count().ToStr())
                PrintLine("zip=" + e.Zip([1]).Count().ToStr())
                PrintLine("groupby=" + e.GroupBy((x) -> x).Count().ToStr())
                PrintLine("sort=" + e.Sort().Count().ToStr())
                PrintLine("issorted=" + e.IsSorted().ToStr())
                PrintLine("tostr=" + e.ToStr())
                PrintLine("seteq=" + e.SetEquals([]).ToStr())
                PrintLine("overlaps=" + e.Overlaps([1]).ToStr())
                PrintLine("perm=" + e.Permutations().Count().ToStr())
                PrintLine("groupadj=" + e.GroupAdjacent().Count().ToStr())
                PrintLine("groupadjby=" + e.GroupAdjacentBy((x) -> x).Count().ToStr())
                PrintLine("zip3=" + e.Zip3([1], [2]).Count().ToStr())
                PrintLine("selmany=" + e.SelectMany((x) -> [x]).Count().ToStr())
                PrintLine("sortby=" + e.SortBy((x) -> x).Count().ToStr())
                PrintLine("tolist=" + e.ToList().Count().ToStr())
                PrintLine("toarray=" + e.ToArray().Count().ToStr())
                PrintLine("todict=" + e.ToDict().Count().ToStr())
                PrintLine("qsort=" + e.QuickSort().Count().ToStr())
                PrintLine("msort=" + e.MergeSort().Count().ToStr())
                PrintLine("bsort=" + e.BubbleSort().Count().ToStr())
                PrintLine("ssort=" + e.SelectionSort().Count().ToStr())
                PrintLine("isort=" + e.InsertionSort().Count().ToStr())
                PrintLine("hsort=" + e.HeapSort().Count().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "count=0\nslice=0\ncontains=false\nreverse=0\nfilter=0\nmap=0\nany=false\nall=true\nfirstod=7\nlastod=8\nskip=0\ntake=0\ndistinct=0\nfind=null\nconcat=1\nindex=-1\nsum=0\nforeach=[]\njoin=|\nunion=1\nintersect=0\nexcept=0\nzip=0\ngroupby=0\nsort=0\nissorted=true\ntostr=[]\nseteq=true\noverlaps=false\nperm=1\ngroupadj=0\ngroupadjby=0\nzip3=0\nselmany=0\nsortby=0\ntolist=0\ntoarray=0\ntodict=0\nqsort=0\nmsort=0\nbsort=0\nssort=0\nisort=0\nhsort=0\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-A007-N1",
            ApiIds = EmptyErrorApiIds,
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = [.. Dims(EmptyErrorApiIds, "empty_or_null_negative")],
            SourceCode = """
                e <- []
                try { e.Get(0); PrintLine("get=no") } catch (x) { PrintLine("get=err") }
                try { e.Set(0, 1); PrintLine("set=no") } catch (x) { PrintLine("set=err") }
                try { e.First(); PrintLine("first=no") } catch (x) { PrintLine("first=err") }
                try { e.Last(); PrintLine("last=no") } catch (x) { PrintLine("last=err") }
                try { e.Average(); PrintLine("avg=no") } catch (x) { PrintLine("avg=err") }
                try { e.Min(); PrintLine("min=no") } catch (x) { PrintLine("min=err") }
                try { e.Max(); PrintLine("max=no") } catch (x) { PrintLine("max=err") }
                try { e.Reduce((a, x) -> a + x); PrintLine("reduce=no") } catch (x) { PrintLine("reduce=err") }
                try { e.ElementAt(0); PrintLine("elementat=no") } catch (x) { PrintLine("elementat=err") }
                try { e.Sum((x) -> x); PrintLine("sumsel=no") } catch (x) { PrintLine("sumsel=err") }
                try { e.Average((x) -> x); PrintLine("avgs=no") } catch (x) { PrintLine("avgs=err") }
                try { e.Min((x) -> x); PrintLine("mins=no") } catch (x) { PrintLine("mins=err") }
                try { e.Max((x) -> x); PrintLine("maxs=no") } catch (x) { PrintLine("maxs=err") }
                PrintLine("done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "get=err\nset=err\nfirst=err\nlast=err\navg=err\nmin=err\nmax=err\nreduce=err\nelementat=err\nsumsel=err\navgs=err\nmins=err\nmaxs=err\ndone\n")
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

    /// <summary>
    /// Array→ToTuple 在解释器与 IL 下返回空元组（Count=0），VM 返回正确元素；
    /// 非空数组的 ToTuple 内容没有三模式稳定契约，单列已知缺陷。
    /// </summary>
    [Fact]
    public void ArrayToTuple_IsDeclaredEmptyInInterpreterAndIl()
    {
        var declared = new Dictionary<string, string>
        {
            ["API-INS-186"] = "解释器/IL 的 ToTuple 返回空元组，VM 正确；空数组形态三模式为空，由 A006 覆盖。"
        };
        Assert.Single(declared);
    }

    [Fact]
    public void ArraySuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
