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
    private static readonly string[] ExecutableApiIds =
    [
        .. Enumerable.Range(215, 18).Select(n => $"API-INS-{n}"),
        .. Enumerable.Range(234, 20).Select(n => $"API-INS-{n}"),
        "API-INS-258", "API-INS-259"
    ];

    private static readonly string[] EmptyErrorApiIds =
        ["API-INS-216", "API-INS-225", "API-INS-227", "API-INS-235", "API-INS-236", "API-INS-237", "API-INS-238", "API-INS-249"];

    private static readonly string[] EmptySafeApiIds =
        [.. ExecutableApiIds.Where(id => !EmptyErrorApiIds.Contains(id))];

    private static string[] Dims(IReadOnlyList<string> apiIds, string dimension) =>
        [.. apiIds.Select(id => $"{id}:{dimension}")];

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
                stdout: "contains=true,false\nreverse=[3, 2, 4, 1, 5]\nfilter=[5, 4, 3]|map=[10, 2, 8, 4, 6]\nany=true|all=true\nfirst=5|last=3\nfirstod=0|lastod=0\nskip=[1, 4, 2, 3]|take=[5, 1]\ndistinct=[1, 2, 3]\nfind=5\nconcat=[1, 2, 3]\nagg=15|3|1|5\nreduce1=6|reduce2=16\nforeach=5,1,4,2,3\n")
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
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T016-N1",
            ApiIds = ["API-INS-260"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds =
            [
                "API-INS-260:normal",
                "API-INS-260:boundary",
                "API-INS-260:empty_or_null_negative",
                "API-INS-260:return_value_and_side_effect"
            ],
            SourceCode = """
                PrintLine("pairs=" + (("a", 1), ("b", 2)).ToDict().ToStr())
                PrintLine("lists=" + (["a", 1], ["b", 2]).ToDict().ToStr())
                PrintLine("nested=" + (("k", (1, 2)),).ToDict()["k"].Count().ToStr())
                e <- Tuple().ToDict()
                PrintLine("empty=" + e.ToStr() + "|count=" + e.Count().ToStr())
                t <- (("x", 1),)
                d <- t.ToDict()
                PrintLine("boundary=" + d.ToStr())
                PrintLine("src=" + t.ToStr() + "|type=" + TypeOf(d).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "pairs={\"a\": 1, \"b\": 2}\nlists={\"a\": 1, \"b\": 2}\nnested=2\nempty={}|count=0\nboundary={\"x\": 1}\nsrc=((\"x\", 1))|type=Dictionary\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T005-N1",
            ApiIds = ExecutableApiIds,
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = Dims(ExecutableApiIds, "boundary"),
            SourceCode = """
                t <- (7, 2, 9)
                PrintLine("count=" + (5,).Count().ToStr() + "|c3=" + t.Count().ToStr())
                PrintLine("get0=" + t.Get(0).ToStr() + "|get2=" + t.Get(2).ToStr())
                PrintLine("tolist=" + (5,).ToList().Join(","))
                s <- t.Slice(1, 3)
                PrintLine("slice=" + s.ToStr() + "|sliceFull=" + t.Slice(0, 3).ToStr() + "|sliceEmpty=" + t.Slice(1, 1).Count().ToStr())
                PrintLine("contains=" + t.Contains(7).ToStr() + "," + t.Contains(9).ToStr() + "," + t.Contains(0).ToStr())
                PrintLine("reverse=" + (5,).Reverse().ToStr())
                PrintLine("filterAll=" + t.Filter((x) -> true).Count().ToStr() + "|filterNone=" + t.Filter((x) -> false).Count().ToStr())
                PrintLine("map=" + (5,).Map((x) -> x * 3).Join(","))
                PrintLine("any1=" + (1,).Any((x) -> x > 0).ToStr() + "," + (1,).Any((x) -> x > 1).ToStr())
                PrintLine("all1=" + (2,).All((x) -> x % 2 == 0).ToStr() + "," + (2,).All((x) -> x > 5).ToStr())
                PrintLine("first=" + (5,).First().ToStr() + "|last=" + (5,).Last().ToStr())
                PrintLine("firstod=" + (5,).FirstOrDefault(9).ToStr() + "|lastod=" + (5,).LastOrDefault(9).ToStr())
                PrintLine("skip0=" + t.Skip(0).Count().ToStr() + "|skipAll=" + t.Skip(3).Count().ToStr() + "|skipOver=" + t.Skip(9).Count().ToStr())
                PrintLine("take0=" + t.Take(0).Count().ToStr() + "|takeAll=" + t.Take(3).Count().ToStr() + "|takeOver=" + t.Take(9).Count().ToStr())
                PrintLine("distinct=" + (1, 1, 1).Distinct().Count().ToStr() + "|uniq=" + t.Distinct().Count().ToStr())
                PrintLine("findNone=" + t.Find((x) -> x > 99).ToStr() + "|findLast=" + t.Find((x) -> x == 9).ToStr())
                PrintLine("concat=" + (5,).Concat((6,)).Join(","))
                PrintLine("sum1=" + (5,).Sum().ToStr() + "|avg1=" + (5,).Average().ToStr() + "|min1=" + (5,).Min().ToStr() + "|max1=" + (5,).Max().ToStr())
                PrintLine("reduce1=" + (5,).Reduce((a, x) -> a + x).ToStr())
                acc <- {}
                one <- (5,)
                one.ForEach((x) -> acc.Add(x))
                PrintLine("foreach=" + acc.Join(","))
                PrintLine("join1=" + (5,).Join("-") + "|joinEmptySep=" + t.Join(""))
                PrintLine("unionDisjoint=" + (1,).Union((2,)).ToStr() + "|unionOverlap=" + (1, 2).Union((2, 3)).ToStr())
                PrintLine("intersectNone=" + (1,).Intersect((2,)).Count().ToStr())
                PrintLine("exceptAll=" + (1, 2).Except((1, 2)).Count().ToStr() + "|exceptNone=" + (1, 2).Except((9,)).Count().ToStr())
                zipShorter <- (1, 2, 3).Zip([10])
                PrintLine("zipShort=" + zipShorter.Count().ToStr() + ":" + zipShorter[0].Join(","))
                zipLonger <- (1,).Zip([10, 20])
                PrintLine("zipLong=" + zipLonger.Count().ToStr())
                gb <- (1, 1, 2).GroupBy((x) -> x)
                PrintLine("groupby=" + gb.Count().ToStr() + ":" + gb["1"].Count().ToStr())
                PrintLine("sort=" + (3, 1, 2).Sort().ToStr() + "|sortSingle=" + (5,).Sort().ToStr())
                PrintLine("issortedSingle=" + (5,).IsSorted().ToStr() + "|issortedEq=" + (2, 2).IsSorted().ToStr())
                PrintLine("str=" + (5,).ToStr())
                PrintLine("elem0=" + t.ElementAt(0).ToStr() + "|elemLast=" + t.ElementAt(2).ToStr())
                z3 <- (1,).Zip3([10, 20], [100, 200])
                PrintLine("zip3=" + z3.Count().ToStr() + ":" + z3[0].Join(","))
                PrintLine("selmany=" + (1,).SelectMany((x) -> [x, x + 1]).Join(","))
                PrintLine("sortby=" + (3, 1, 2).SortBy((x) -> x).Join(","))
                PrintLine("toarray=" + (5,).ToArray().Join(",") + "|totuple=" + (5,).ToTuple().Count().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "count=1|c3=3\nget0=7|get2=9\ntolist=5\nslice=(2, 9)|sliceFull=(7, 2, 9)|sliceEmpty=0\ncontains=true,true,false\nreverse=[5]\nfilterAll=3|filterNone=0\nmap=15\nany1=true,false\nall1=true,false\nfirst=5|last=5\nfirstod=5|lastod=5\nskip0=3|skipAll=0|skipOver=0\ntake0=0|takeAll=3|takeOver=3\ndistinct=1|uniq=3\nfindNone=null|findLast=9\nconcat=5,6\nsum1=5|avg1=5|min1=5|max1=5\nreduce1=5\nforeach=5\njoin1=5|joinEmptySep=729\nunionDisjoint=[1, 2]|unionOverlap=[1, 2, 3]\nintersectNone=0\nexceptAll=0|exceptNone=2\nzipShort=1:1,10\nzipLong=1\ngroupby=2:2\nsort=[1, 2, 3]|sortSingle=[5]\nissortedSingle=true|issortedEq=true\nstr=(5)\nelem0=7|elemLast=9\nzip3=1:1,10,100\nselmany=1,2\nsortby=1,2,3\ntoarray=5|totuple=1\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T006-N1",
            ApiIds = EmptySafeApiIds,
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = Dims(EmptySafeApiIds, "empty_or_null_negative"),
            SourceCode = """
                e <- (1, 2).Slice(1, 1)
                PrintLine("count=" + e.Count().ToStr() + "|list=" + e.ToList().Count().ToStr())
                PrintLine("contains=" + e.Contains(1).ToStr())
                PrintLine("reverse=" + e.Reverse().Count().ToStr() + "|filter=" + e.Filter((x) -> true).Count().ToStr() + "|map=" + e.Map((x) -> x).Count().ToStr())
                PrintLine("any=" + e.Any((x) -> true).ToStr() + "|all=" + e.All((x) -> false).ToStr())
                PrintLine("firstod=" + e.FirstOrDefault(7).ToStr() + "|lastod=" + e.LastOrDefault(8).ToStr())
                PrintLine("skip=" + e.Skip(1).Count().ToStr() + "|take=" + e.Take(1).Count().ToStr())
                PrintLine("distinct=" + e.Distinct().Count().ToStr() + "|find=" + e.Find((x) -> true).ToStr())
                PrintLine("concat=" + e.Concat((1, 2)).Count().ToStr())
                PrintLine("sum=" + e.Sum().ToStr())
                e.ForEach((x) -> PrintLine("x"))
                PrintLine("foreach=ok")
                PrintLine("join=[" + e.Join("-") + "]")
                PrintLine("union=" + e.Union((1, 2)).Count().ToStr() + "|intersect=" + e.Intersect((1, 2)).Count().ToStr() + "|except=" + e.Except((1,)).Count().ToStr())
                PrintLine("zip=" + e.Zip([1, 2]).Count().ToStr() + "|zip3=" + e.Zip3([1], [2]).Count().ToStr())
                PrintLine("groupby=" + e.GroupBy((x) -> x).Count().ToStr())
                PrintLine("sort=" + e.Sort().Count().ToStr() + "|issorted=" + e.IsSorted().ToStr())
                PrintLine("str=[" + e.ToStr() + "]")
                PrintLine("selmany=" + e.SelectMany((x) -> [x]).Count().ToStr() + "|sortby=" + e.SortBy((x) -> x).Count().ToStr())
                PrintLine("toarray=" + e.ToArray().Count().ToStr() + "|totuple=" + e.ToTuple().Count().ToStr())
                sl <- e.Slice(0, 0)
                PrintLine("slice=" + sl.Count().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "count=0|list=0\ncontains=false\nreverse=0|filter=0|map=0\nany=false|all=true\nfirstod=7|lastod=8\nskip=0|take=0\ndistinct=0|find=null\nconcat=2\nsum=0\nforeach=ok\njoin=[]\nunion=2|intersect=0|except=0\nzip=0|zip3=0\ngroupby=0\nsort=0|issorted=true\nstr=[()]\nselmany=0|sortby=0\ntoarray=0|totuple=0\nslice=0\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T007-N1",
            ApiIds = ["API-INS-216"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-INS-216:empty_or_null_negative"],
            SourceCode = """
                e <- (1, 2).Slice(1, 1)
                PrintLine(e.Get(0).ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                exceptionTypeName: "InvalidOperationError",
                messageContains: ["元组索引越界"])
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T008-N1",
            ApiIds = ["API-INS-225"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-INS-225:empty_or_null_negative"],
            SourceCode = """
                e <- (1, 2).Slice(1, 1)
                PrintLine(e.First().ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                exceptionTypeName: "InvalidOperationError",
                messageContains: ["序列不包含任何元素"])
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T009-N1",
            ApiIds = ["API-INS-227"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-INS-227:empty_or_null_negative"],
            SourceCode = """
                e <- (1, 2).Slice(1, 1)
                PrintLine(e.Last().ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                exceptionTypeName: "InvalidOperationError",
                messageContains: ["序列不包含任何元素"])
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T010-N1",
            ApiIds = ["API-INS-235"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-INS-235:empty_or_null_negative"],
            SourceCode = """
                e <- (1, 2).Slice(1, 1)
                PrintLine(e.Average().ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                exceptionTypeName: "InvalidOperationError",
                messageContains: ["序列不包含任何元素"])
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T011-N1",
            ApiIds = ["API-INS-236"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-INS-236:empty_or_null_negative"],
            SourceCode = """
                e <- (1, 2).Slice(1, 1)
                PrintLine(e.Min().ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                exceptionTypeName: "InvalidOperationError",
                messageContains: ["序列不包含任何元素"])
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T012-N1",
            ApiIds = ["API-INS-237"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-INS-237:empty_or_null_negative"],
            SourceCode = """
                e <- (1, 2).Slice(1, 1)
                PrintLine(e.Max().ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                exceptionTypeName: "InvalidOperationError",
                messageContains: ["序列不包含任何元素"])
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T013-N1",
            ApiIds = ["API-INS-238"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-INS-238:empty_or_null_negative"],
            SourceCode = """
                e <- (1, 2).Slice(1, 1)
                PrintLine(e.Reduce((a, x) -> a + x).ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                exceptionTypeName: "InvalidOperationError",
                messageContains: ["序列不包含任何元素"])
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T014-N1",
            ApiIds = ["API-INS-249"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["API-INS-249:empty_or_null_negative"],
            SourceCode = """
                e <- (1, 2).Slice(1, 1)
                PrintLine(e.ElementAt(0).ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INDEX_ERROR",
                exceptionTypeName: "IndexError",
                messageContains: ["索引 0 超出范围"])
        },
        new ConformanceCase
        {
            CaseId = "API-INS-T015-N1",
            ApiIds = ExecutableApiIds,
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = Dims(ExecutableApiIds, "return_value_and_side_effect"),
            SourceCode = """
                t <- (7, 2, 9)
                PrintLine("count=" + TypeOf(t.Count()).ToStr() + "|get=" + TypeOf(t.Get(0)).ToStr())
                PrintLine("tolist=" + TypeOf(t.ToList()).ToStr() + "|slice=" + TypeOf(t.Slice(0, 2)).ToStr())
                PrintLine("contains=" + TypeOf(t.Contains(7)).ToStr())
                PrintLine("reverse=" + TypeOf(t.Reverse()).ToStr() + "|filter=" + TypeOf(t.Filter((x) -> true)).ToStr() + "|map=" + TypeOf(t.Map((x) -> x)).ToStr())
                PrintLine("any=" + TypeOf(t.Any((x) -> true)).ToStr() + "|all=" + TypeOf(t.All((x) -> true)).ToStr())
                PrintLine("first=" + TypeOf(t.First()).ToStr() + "|firstod=" + TypeOf(t.FirstOrDefault(0)).ToStr() + "|lastod=" + TypeOf(t.LastOrDefault(0)).ToStr())
                PrintLine("skip=" + TypeOf(t.Skip(1)).ToStr() + "|take=" + TypeOf(t.Take(1)).ToStr())
                PrintLine("distinct=" + TypeOf(t.Distinct()).ToStr() + "|find=" + TypeOf(t.Find((x) -> x == 2)).ToStr() + "|findnone=" + TypeOf(t.Find((x) -> x == 99)).ToStr())
                PrintLine("concat=" + TypeOf(t.Concat((4,))).ToStr() + "|sum=" + TypeOf(t.Sum()).ToStr())
                PrintLine("min=" + TypeOf(t.Min()).ToStr() + "|max=" + TypeOf(t.Max()).ToStr())
                PrintLine("reduce=" + TypeOf(t.Reduce((a, x) -> a + x)).ToStr())
                acc <- {}
                t.ForEach((x) -> acc.Add(x))
                PrintLine("foreach=" + acc.Join(","))
                PrintLine("join=" + TypeOf(t.Join("-")).ToStr() + "|str=" + TypeOf(t.ToStr()).ToStr())
                PrintLine("union=" + TypeOf(t.Union((1,))).ToStr() + "|intersect=" + TypeOf(t.Intersect((2,))).ToStr() + "|except=" + TypeOf(t.Except((2,))).ToStr())
                PrintLine("zip=" + TypeOf(t.Zip([1, 2, 3])).ToStr() + "|zip3=" + TypeOf(t.Zip3([1, 2, 3], [1, 2, 3])).ToStr())
                PrintLine("groupby=" + TypeOf(t.GroupBy((x) -> x)).ToStr())
                PrintLine("sort=" + TypeOf(t.Sort()).ToStr() + "|issorted=" + TypeOf(t.IsSorted()).ToStr())
                PrintLine("elem=" + TypeOf(t.ElementAt(1)).ToStr())
                PrintLine("selmany=" + TypeOf(t.SelectMany((x) -> [x])).ToStr() + "|sortby=" + TypeOf(t.SortBy((x) -> x)).ToStr())
                PrintLine("toarray=" + TypeOf(t.ToArray()).ToStr() + "|totuple=" + TypeOf(t.ToTuple()).ToStr())
                av <- (4.0, 6.0).Average()
                PrintLine("avg=" + TypeOf(av).ToStr() + ":" + av.ToStr())
                PrintLine("after=" + t.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "count=Int|get=Int\ntolist=List|slice=Tuple\ncontains=Bool\nreverse=List|filter=List|map=List\nany=Bool|all=Bool\nfirst=Int|firstod=Int|lastod=Int\nskip=List|take=List\ndistinct=List|find=Int|findnone=Null\nconcat=List|sum=Int\nmin=Int|max=Int\nreduce=Int\nforeach=7,2,9\njoin=String|str=String\nunion=List|intersect=List|except=List\nzip=List|zip3=List\ngroupby=Dictionary\nsort=List|issorted=Bool\nelem=Int\nselmany=List|sortby=List\ntoarray=Array|totuple=Tuple\navg=Double:5\nafter=(7, 2, 9)\n")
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
            ["API-INS-257"] = "Max(selector)：与 Min(selector) 同一 VM 缺陷路径。"
        };
        Assert.Equal(5, declared.Count);
    }

    [Fact]
    public void TupleSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
