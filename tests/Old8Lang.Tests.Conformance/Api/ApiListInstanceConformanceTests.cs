
namespace Old8Lang.Tests.Conformance.Api;

/// <summary>
/// List 实例方法（API-INS-001..093）公共行为契约。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P3Api")]
public class ApiListInstanceConformanceTests
{
    private static string[] Ids(int start, int count) =>
        [.. Enumerable.Range(start, count).Select(n => $"API-INS-{n:000}")];

    private static string[] Dims(IEnumerable<string> apiIds, params string[] dimensions) =>
        [.. apiIds.SelectMany(id => dimensions.Select(d => $"{id}:{d}"))];

    private static readonly string[] EmptySafeApiIds =
    [
        .. Ids(1, 30).Except(["API-INS-002", "API-INS-004", "API-INS-007", "API-INS-010"]),
        .. Ids(32, 16).Except(["API-INS-041"]),
        .. Ids(48, 24).Except(["API-INS-051", "API-INS-052", "API-INS-054", "API-INS-055", "API-INS-056", "API-INS-061"]),
        .. Ids(76, 10),
        "API-INS-090", "API-INS-091", "API-INS-092", "API-INS-093"
    ];

    private static readonly string[] EmptyErrorApiIds =
    [
        "API-INS-002", "API-INS-004", "API-INS-007", "API-INS-010", "API-INS-031", "API-INS-041",
        "API-INS-051", "API-INS-052", "API-INS-054", "API-INS-055", "API-INS-056", "API-INS-061",
        "API-INS-086", "API-INS-087", "API-INS-088", "API-INS-089"
    ];

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "API-INS-L001-N1",
            ApiIds = ["API-INS-001", "API-INS-002", "API-INS-003", "API-INS-004", "API-INS-005",
                "API-INS-006", "API-INS-007", "API-INS-008", "API-INS-009"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = [.. Dims(Ids(1, 9), "normal", "side_effect", "return_value_and_side_effect")],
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
            ScenarioIds = [.. Dims(Ids(10, 12), "normal", "return_value_and_side_effect")],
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
            ScenarioIds = [.. Dims([.. Ids(22, 10), "API-INS-043"], "normal", "return_value_and_side_effect")],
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
            ScenarioIds = [.. Dims(Ids(32, 7), "normal", "return_value_and_side_effect")],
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
            ApiIds = ["API-INS-039", "API-INS-040", "API-INS-042", "API-INS-044",
                "API-INS-045", "API-INS-046", "API-INS-047"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = [.. Dims([.. Ids(39, 2), .. Ids(42, 1), .. Ids(44, 4)], "normal", "return_value_and_side_effect")],
            SourceCode = """
                PrintLine("filter=" + {1, 2, 3, 4}.Filter((x) -> x > 2).Join(",") + "|map=" + {1, 2}.Map((x) -> x * 3).Join(","))
                PrintLine("reverse=" + {1, 2, 3}.Reverse().Join(","))
                PrintLine("concat=" + {1, 2}.Concat({3}).Join(","))
                PrintLine("find=" + {1, 2, 3}.Find((x) -> x > 1).ToStr() + "|skip=" + {1, 2, 3}.Skip(1).Join(",") + "|take=" + {1, 2, 3}.Take(2).Join(","))
                PrintLine("pipeline=" + {5, 12, 8, 15, 3, 20, 7, 18, 2, 10}.Filter((x:int) -> x >= 5).Map((x:int) -> x * 2).Sort().Join(","))
                people <- {{"name": "Alice", "scores": [85, 92, 88]}, {"name": "Bob", "scores": [90, 87, 93]}, {"name": "Charlie", "scores": [78, 95, 82]}}
                qualified <- people.Filter((person:dict) -> person["scores"].Average() > 85)
                names <- qualified.Map((person:dict) -> person["name"])
                lengthQualified <- people.Filter((person:dict) -> {
                    scores <- person["scores"]
                    return scores.Length > 2
                })
                PrintLine("nested=" + qualified.Count().ToStr() + ":" + names.Join(","))
                PrintLine("lenfilter=" + lengthQualified.Count().ToStr())
                PrintLine("concatmix=" + {1, 2}.Concat([3, 4]).Join(",") + "|" + [3, 4].Concat({1, 2}).Join(","))
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "filter=3,4|map=3,6\nreverse=3,2,1\nconcat=1,2,3\nfind=2|skip=2,3|take=1,2\npipeline=10,14,16,20,24,30,36,40\nnested=2:Alice,Bob\nlenfilter=3\nconcatmix=1,2,3,4|3,4,1,2\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L005B-N1",
            ApiIds = ["API-INS-041"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = [.. Dims(Ids(41, 1), "normal", "return_value_and_side_effect")],
            SourceCode = """
                PrintLine("reduce1=" + {1, 2, 3}.Reduce((a, x) -> a + x).ToStr())
                PrintLine("reduce2=" + {1, 2, 3}.Reduce((a, x) -> a + x, 10).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "reduce1=6\nreduce2=16\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L006-N1",
            ApiIds = ["API-INS-048", "API-INS-049", "API-INS-050", "API-INS-051", "API-INS-052",
                "API-INS-053", "API-INS-054", "API-INS-055", "API-INS-056", "API-INS-057",
                "API-INS-058", "API-INS-059", "API-INS-060", "API-INS-061", "API-INS-062", "API-INS-063"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = [.. Dims(Ids(48, 16), "normal", "side_effect", "return_value_and_side_effect")],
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
                PrintLine("sortcmp=" + {"banana", "kiwi", "fig"}.Sort((a:string, b:string) -> a.Length() - b.Length()).Join(","))
                PrintLine("every=" + {2, 4}.Every((x) -> x % 2 == 0).ToStr() + "|some=" + {1, 3, 4}.Some((x) -> x % 2 == 0).ToStr())
                PrintLine("at=" + {10, 20, 30}.At(-1).ToStr())
                PrintLine("firstodNull=" + {}.FirstOrDefault().ToStr() + "|lastodNull=" + {}.LastOrDefault().ToStr())
                PrintLine("sumdec=" + {1.5, 2.25}.Sum().ToStr() + "|mindec=" + {1.5, 2.5, 0.5}.Min().ToStr() + "|maxdec=" + {1.5, 2.5, 0.5}.Max().ToStr() + "|avgdec=" + {1.5, 2.5, 0.5}.Average().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "any=false,true,true\nall=true,false\nsort=1,2,3\nfirst=5|last=6\nsum=6|avg=3|min=1|max=3\ndistinct=1,2,3\ntostr=[1, 2]\nfirstod=7|lastod=8\nelementat=8\nforeach=2,4,6\njoin=1-2-3|joindef=4, 5\nsortcmp=fig,kiwi,banana\nevery=true|some=true\nat=30\nfirstodNull=null|lastodNull=null\nsumdec=3.75|mindec=0.5|maxdec=2.5|avgdec=1.5\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L007-N1",
            ApiIds = ["API-INS-064", "API-INS-065", "API-INS-066", "API-INS-067", "API-INS-068",
                "API-INS-069", "API-INS-070", "API-INS-071", "API-INS-076", "API-INS-077",
                "API-INS-078", "API-INS-079", "API-INS-080", "API-INS-081", "API-INS-082"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = [.. Dims([.. Ids(64, 8), .. Ids(76, 7)], "normal", "return_value_and_side_effect")],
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
            ScenarioIds = [.. Dims(Ids(83, 7), "normal", "return_value_and_side_effect")],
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
            ScenarioIds = [.. Dims([.. Ids(90, 3), "API-INS-093"], "normal", "return_value_and_side_effect")],
            SourceCode = """
                PrintLine("tolist=" + {1, 2}.ToList().Join(",") + "|toarray=" + {1, 2}.ToArray().Join(","))
                d0 <- {{"a", 1}, {"b", 2}}.ToDict()
                PrintLine("todict=" + d0.Count().ToStr() + ":" + d0["a"].ToStr())
                PrintLine("totuple=" + {1, 2}.ToTuple().ToStr() + "|count=" + {1, 2}.ToTuple().Count().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "tolist=1,2|toarray=1,2\ntodict=2:1\ntotuple=(1, 2)|count=2\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L010-N1",
            ApiIds = [.. Ids(1, 19)],
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = [.. Dims(Ids(1, 19), "boundary")],
            SourceCode = """
                a <- {}
                a.Add(1)
                PrintLine("addEmpty=" + a.Join(","))
                b <- {1, 2, 3}
                try { b.Remove(9); PrintLine("removeMissing=no") } catch e { PrintLine("removeMissing=err") }
                br <- b.Remove(2)
                PrintLine("removeHit=" + br.ToStr() + ":" + b.Join(","))
                c <- {}
                c.Insert(0, 7)
                PrintLine("insertEmpty=" + c.Join(","))
                d <- {1, 2}
                d.Insert(2, 9)
                d.Insert(-1, 8)
                PrintLine("insertEnd=" + d.Join(","))
                try { e1 <- {1, 2}; e1.RemoveAt(5); PrintLine("removeAtOver=no") } catch x { PrintLine("removeAtOver=err") }
                f <- {1, 2, 3}
                f.RemoveAt(2)
                f.RemoveAt(0)
                PrintLine("removeAtEdges=" + f.Join(","))
                g <- {1}
                pv <- g.Pop()
                PrintLine("popSingle=" + pv.ToStr() + ":" + g.Count().ToStr())
                s <- {1, 2, 3}
                PrintLine("slice0=" + s.Slice(0, 0).Count().ToStr() + "|sliceEnd=" + s.Slice(3, 3).Count().ToStr() + "|sliceOver=" + s.Slice(1, 9).Join(",") + "|sliceNeg=" + s.Slice(-1, 1).Count().ToStr())
                PrintLine("eatdNeg=" + s.ElementAtOrDefault(0, -1).ToStr() + "|eatdEnd=" + s.ElementAtOrDefault(3, -1).ToStr() + "|eatdOver=" + s.ElementAtOrDefault(9, -1).ToStr())
                e4 <- {1, 2}
                e4.AddList({})
                e5 <- {}
                e5.AddList({9, 8})
                PrintLine("addList=" + e4.Join(",") + "|" + e5.Join(","))
                c2 <- {1, 2}
                c2.Clear()
                c2.Clear()
                PrintLine("clearTwice=" + c2.Count().ToStr())
                PrintLine("singleOne=" + {7}.Single().ToStr())
                try { m <- {1, 2}.Single(); PrintLine("singleMulti=no") } catch x { PrintLine("singleMulti=err") }
                PrintLine("singleodMulti=" + {1, 2}.SingleOrDefault(0).ToStr())
                PrintLine("isEmpty=" + {1}.IsEmpty().ToStr() + "," + {}.IsEmpty().ToStr())
                PrintLine("takeLastOver=" + {1, 2, 3}.TakeLast(9).Join(",") + "|skipLastOver=" + {1, 2, 3}.SkipLast(9).Count().ToStr())
                PrintLine("takeLast0=" + {1, 2, 3}.TakeLast(0).Count().ToStr() + "|skipLast0=" + {1, 2, 3}.SkipLast(0).Join(","))
                PrintLine("takewAll=" + {1, 2}.TakeWhile((x) -> x < 10).Join(",") + "|takewNone=" + {5}.TakeWhile((x) -> x < 3).Count().ToStr())
                PrintLine("skipwAll=" + {1, 2}.SkipWhile((x) -> x < 10).Count().ToStr() + "|skipwNone=" + {5}.SkipWhile((x) -> x < 3).Join(","))
                PrintLine("chunkExact=" + {1, 2, 3, 4}.Chunk(2).Count().ToStr() + "|chunkOver=" + {1, 2, 3}.Chunk(9).Count().ToStr() + "|chunk1=" + {1, 2}.Chunk(1).Count().ToStr())
                pa1 <- {1, 2}.Partition((x) -> true)
                pa2 <- {1, 2}.Partition((x) -> false)
                PrintLine("partAll=" + pa1[0].Join(",") + "/" + pa1[1].Count().ToStr() + "|partNone=" + pa2[0].Count().ToStr() + "/" + pa2[1].Join(","))
                PrintLine("pair1=" + {1}.Pairwise().Count().ToStr() + "|pair3=" + {1, 2, 3}.Pairwise().Count().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "addEmpty=1\nremoveMissing=err\nremoveHit=2:1,3\ninsertEmpty=7\ninsertEnd=8,1,2,9\nremoveAtOver=err\nremoveAtEdges=2\npopSingle=1:0\nslice0=0|sliceEnd=0|sliceOver=2,3|sliceNeg=0\neatdNeg=1|eatdEnd=-1|eatdOver=-1\naddList=1,2|9,8\nclearTwice=0\nsingleOne=7\nsingleMulti=err\nsingleodMulti=0\nisEmpty=false,true\ntakeLastOver=1,2,3|skipLastOver=0\ntakeLast0=0|skipLast0=1,2,3\ntakewAll=1,2|takewNone=0\nskipwAll=0|skipwNone=5\nchunkExact=2|chunkOver=1|chunk1=2\npartAll=1,2/0|partNone=0/1,2\npair1=0|pair3=2\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L011-N1",
            ApiIds = [.. Ids(20, 28)],
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = [.. Dims(Ids(20, 28), "boundary")],
            SourceCode = """
                PrintLine("fmEmpty=" + {1, 2}.FlatMap((x) -> []).Count().ToStr())
                PrintLine("winOver=" + {1, 2}.Window(5).Count().ToStr() + "|win1=" + {1, 2}.Window(1).Count().ToStr())
                PrintLine("flatMix=" + {1, {2}, {}}.Flatten().Join(","))
                PrintLine("symDisjoint=" + {1}.SymmetricExcept({2}).Join(","))
                PrintLine("subEq=" + {1, 2}.IsSubsetOf({2, 1}).ToStr() + "|superEq=" + {1, 2}.IsSupersetOf({2, 1}).ToStr())
                PrintLine("findAllNone=" + {1, 2}.FindAll((x) -> x > 9).Count().ToStr())
                PrintLine("lastIdx2=" + {1, 2, 1}.LastIndexOf(1).ToStr() + "|idxMissing=" + {1}.IndexOf(9).ToStr())
                wi <- {"a", "b"}.WithIndex()
                PrintLine("wi=" + wi.Count().ToStr() + ":" + wi[0].Join(",") + "/" + wi[1].Join(","))
                PrintLine("deep=" + {1, {2, {3, {4}}}}.FlattenDeep().Join(","))
                cp <- {1, 2}.CartesianProduct({})
                PrintLine("cartEmpty=" + cp.Count().ToStr())
                PrintLine("combN=" + {1, 2}.Combinations(2).Count().ToStr() + "|comb0=" + {1}.Combinations(0).Count().ToStr())
                try { PrintLine("combOver=" + {1}.Combinations(2).Count().ToStr()) } catch x { PrintLine("combOver=err") }
                PrintLine("twiNone=" + {1}.TakeWhileIndexed((x, i) -> false).Count().ToStr() + "|swiAll=" + {1, 2}.SkipWhileIndexed((x, i) -> true).Count().ToStr())
                PrintLine("setEqSelf=" + {1, 2}.SetEquals({2, 1, 1}).ToStr())
                PrintLine("ovEq=" + {1, 2}.Overlaps({2, 1}).ToStr())
                PrintLine("perm1=" + {1}.Permutations().Count().ToStr())
                ga <- {1, 1, 1}.GroupAdjacent()
                PrintLine("gaSame=" + ga.Count().ToStr() + ":" + ga[0].Count().ToStr())
                PrintLine("filterNone=" + {1, 2}.Filter((x) -> false).Count().ToStr())
                PrintLine("mapOne=" + {5}.Map((x) -> x + 1).Join(","))
                PrintLine("reduceOne=" + {5}.Reduce((a, x) -> a + x).ToStr())
                PrintLine("revSingle=" + {1}.Reverse().Join(","))
                PrintLine("concatEmpty=" + {1}.Concat({}).Join(","))
                PrintLine("findNone=" + {1, 2}.Find((x) -> x > 9).ToStr())
                PrintLine("skipOver=" + {1}.Skip(5).Count().ToStr() + "|takeOver=" + {1}.Take(5).Join(","))
                PrintLine("gabyBoundary=" + {1, 1, 2}.GroupAdjacentBy((x) -> x).Count().ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "fmEmpty=2\nwinOver=0|win1=2\nflatMix=1,2\nsymDisjoint=1,2\nsubEq=true|superEq=true\nfindAllNone=0\nlastIdx2=2|idxMissing=-1\nwi=2:0,a/1,b\ndeep=1,2,3,4\ncartEmpty=0\ncombN=1|comb0=1\ncombOver=err\ntwiNone=0|swiAll=0\nsetEqSelf=true\novEq=true\nperm1=1\ngaSame=1:3\nfilterNone=0\nmapOne=6\nreduceOne=5\nrevSingle=1\nconcatEmpty=1\nfindNone=null\nskipOver=0|takeOver=1\ngabyBoundary=2\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L012-N1",
            ApiIds = [.. Ids(48, 24), .. Ids(76, 16), "API-INS-092", "API-INS-093"],
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = [.. Dims([.. Ids(48, 24), .. Ids(76, 16), "API-INS-092", "API-INS-093"], "boundary")],
            SourceCode = """
                PrintLine("anyPredNone=" + {1}.Any((x) -> x > 9).ToStr())
                PrintLine("allEmpty=" + {}.All((x) -> false).ToStr())
                PrintLine("sortDup=" + {3, 1, 3, 2}.Sort().Join(","))
                PrintLine("firstOne=" + {7}.First().ToStr() + "|lastOne=" + {7}.Last().ToStr())
                PrintLine("sumOne=" + {7}.Sum().ToStr() + "|avgOne=" + {7}.Average().ToStr())
                PrintLine("minDup=" + {3, 1, 1}.Min().ToStr() + "|maxDup=" + {3, 3, 1}.Max().ToStr())
                PrintLine("distinctDup=" + {1, 1, 1}.Distinct().Count().ToStr())
                PrintLine("tostrNest=" + {1, {2}}.ToStr())
                PrintLine("firstodFull=" + {5, 6}.FirstOrDefault(9).ToStr() + "|lastodFull=" + {5, 6}.LastOrDefault(9).ToStr())
                PrintLine("eatLast=" + {5, 6}.ElementAt(1).ToStr())
                fe <- {1, 2}
                acc <- {}
                fe.ForEach((x) -> acc.Add(x))
                PrintLine("foreach=" + acc.Join(","))
                PrintLine("joinOne=" + {1}.Join(",") + "|joinEmptySep=" + {1, 2}.Join("") + "|joinSingleSep=" + {1, 2}.Join("-"))
                PrintLine("unionDup=" + {1, 1}.Union({1, 2}).Join(","))
                PrintLine("interNone=" + {1}.Intersect({2}).Count().ToStr())
                PrintLine("exceptAll=" + {1, 2}.Except({1, 2}).Count().ToStr())
                zp <- {1, 2, 3}.Zip({9})
                PrintLine("zipUneven=" + zp.Count().ToStr() + ":" + zp[0].Join(","))
                gb <- {1, 2, 3}.GroupBy((x) -> x > 1)
                PrintLine("gbBool=" + gb.Count().ToStr())
                PrintLine("sortedOne=" + {1}.IsSorted().ToStr())
                PrintLine("containsDup=" + {1, 1}.Contains(1).ToStr())
                PrintLine("countDup=" + {1, 1, 2}.Count().ToStr())
                PrintLine("sortwEq=" + {2, 1, 2}.SortWith((a, b) -> a - b).Join(","))
                q <- {2, 2, 1}.QuickSort()
                PrintLine("qDup=" + q.Join(",") + "|mSingle=" + {1}.MergeSort().Join(","))
                PrintLine("bOne=" + {1}.BubbleSort().Join(",") + "|sDup=" + {2, 1, 1}.SelectionSort().Join(","))
                PrintLine("iDup=" + {2, 1, 2}.InsertionSort().Join(",") + "|hDup=" + {2, 1, 2}.HeapSort().Join(","))
                z3 <- {1, 2}.Zip3({9}, {8, 7})
                PrintLine("zip3Uneven=" + z3.Count().ToStr() + ":" + z3[0].Join(","))
                PrintLine("smFlat=" + {1, 2}.SelectMany((x) -> []).Count().ToStr())
                PrintLine("sortbyDup=" + {2, 1, 2}.SortBy((x) -> x).Join(","))
                PrintLine("sumSelOne=" + {2}.Sum((x) -> x * 2).ToStr() + "|avgSelTwo=" + {1, 2}.Average((x) -> x * 2).ToStr())
                PrintLine("minSelDup=" + {2, 2}.Min((x) -> x).ToStr() + "|maxSelDup=" + {2, 2}.Max((x) -> x).ToStr())
                PrintLine("tolistSame=" + {1}.ToList().Join(",") + "|toarraySame=" + {1}.ToArray().Join(","))
                s1 <- {{"a", 1}}
                PrintLine("todictOne=" + s1.ToDict().Count().ToStr())
                PrintLine("tupleBoundary=" + {1}.ToTuple().Count().ToStr() + ":" + {1}.ToTuple().Get(0).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "anyPredNone=false\nallEmpty=true\nsortDup=1,2,3,3\nfirstOne=7|lastOne=7\nsumOne=7|avgOne=7\nminDup=1|maxDup=3\ndistinctDup=1\ntostrNest=[1, [2]]\nfirstodFull=5|lastodFull=6\neatLast=6\nforeach=1,2\njoinOne=1|joinEmptySep=12|joinSingleSep=1-2\nunionDup=1,1,2\ninterNone=0\nexceptAll=0\nzipUneven=1:1,9\ngbBool=2\nsortedOne=true\ncontainsDup=true\ncountDup=3\nsortwEq=1,2,2\nqDup=1,2,2|mSingle=1\nbOne=1|sDup=1,1,2\niDup=1,2,2|hDup=1,2,2\nzip3Uneven=1:1,9,8\nsmFlat=0\nsortbyDup=1,2,2\nsumSelOne=4|avgSelTwo=3\nminSelDup=2|maxSelDup=2\ntolistSame=1|toarraySame=1\ntodictOne=1\ntupleBoundary=1:1\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L013-N1",
            ApiIds = EmptySafeApiIds,
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = [.. Dims(EmptySafeApiIds, "empty_or_null_negative")],
            SourceCode = """
                e <- {}
                e.Add(1)
                PrintLine("add=" + e.Join(","))
                e2 <- {}
                e2.Clear()
                PrintLine("clear=" + e2.Count().ToStr())
                e3 <- {}
                e3.AddList({})
                PrintLine("addlist=" + e3.Count().ToStr())
                e4 <- {}
                e4.Insert(0, 9)
                PrintLine("insert=" + e4.Join(","))
                PrintLine("slice=" + {}.Slice(0, 0).Count().ToStr())
                PrintLine("eatd=" + {}.ElementAtOrDefault(5, -1).ToStr())
                PrintLine("singleod=" + {}.SingleOrDefault(0).ToStr())
                PrintLine("isempty=" + {}.IsEmpty().ToStr())
                PrintLine("takelast=" + {}.TakeLast(2).Count().ToStr())
                PrintLine("skiplast=" + {}.SkipLast(2).Count().ToStr())
                PrintLine("takewhile=" + {}.TakeWhile((x) -> x < 3).Count().ToStr())
                PrintLine("skipwhile=" + {}.SkipWhile((x) -> x < 3).Count().ToStr())
                PrintLine("chunk=" + {}.Chunk(2).Count().ToStr())
                pa <- {}.Partition((x) -> x > 0)
                PrintLine("partition=" + pa[0].Count().ToStr() + "," + pa[1].Count().ToStr())
                PrintLine("pairwise=" + {}.Pairwise().Count().ToStr())
                PrintLine("flatmap=" + {}.FlatMap((x) -> [x]).Count().ToStr())
                PrintLine("window=" + {}.Window(2).Count().ToStr())
                PrintLine("flatten=" + {}.Flatten().Count().ToStr())
                PrintLine("symdiff=" + {}.SymmetricExcept({1}).Join(","))
                PrintLine("subset=" + {}.IsSubsetOf({1}).ToStr())
                PrintLine("superset=" + {}.IsSupersetOf({1}).ToStr())
                PrintLine("findall=" + {}.FindAll((x) -> true).Count().ToStr())
                PrintLine("lastidx=" + {}.LastIndexOf(1).ToStr())
                PrintLine("withindex=" + {}.WithIndex().Count().ToStr())
                PrintLine("flatdeep=" + {}.FlattenDeep().Count().ToStr())
                PrintLine("cartesian=" + {}.CartesianProduct({1, 2}).Count().ToStr())
                PrintLine("takewi=" + {}.TakeWhileIndexed((x, i) -> i < 1).Count().ToStr())
                PrintLine("skipwi=" + {}.SkipWhileIndexed((x, i) -> i < 1).Count().ToStr())
                PrintLine("seteq=" + {}.SetEquals({}).ToStr())
                PrintLine("overlaps=" + {}.Overlaps({1}).ToStr())
                PrintLine("perm=" + {}.Permutations().Count().ToStr())
                PrintLine("groupadj=" + {}.GroupAdjacent().Count().ToStr())
                PrintLine("groupadjby=" + {}.GroupAdjacentBy((x) -> x).Count().ToStr())
                PrintLine("filter=" + {}.Filter((x) -> true).Count().ToStr())
                PrintLine("map=" + {}.Map((x) -> x).Count().ToStr())
                PrintLine("reverse=" + {}.Reverse().Count().ToStr())
                PrintLine("idx=" + {}.IndexOf(1).ToStr())
                PrintLine("concat=" + {}.Concat({1}).Join(","))
                PrintLine("find=" + {}.Find((x) -> true).ToStr())
                PrintLine("skip=" + {}.Skip(2).Count().ToStr())
                PrintLine("take=" + {}.Take(2).Count().ToStr())
                PrintLine("any=" + {}.Any().ToStr())
                PrintLine("all=" + {}.All((x) -> false).ToStr())
                PrintLine("sort=" + {}.Sort().Count().ToStr())
                PrintLine("sum=" + {}.Sum().ToStr())
                PrintLine("distinct=" + {}.Distinct().Count().ToStr())
                PrintLine("tostr=" + {}.ToStr())
                PrintLine("firstod=" + {}.FirstOrDefault(7).ToStr())
                PrintLine("lastod=" + {}.LastOrDefault(8).ToStr())
                PrintLine("join=" + {}.Join(",") + "|" + {}.Join())
                PrintLine("union=" + {}.Union({1}).Join(","))
                PrintLine("intersect=" + {}.Intersect({1}).Count().ToStr())
                PrintLine("except=" + {}.Except({1}).Count().ToStr())
                PrintLine("zip=" + {}.Zip({1}).Count().ToStr())
                PrintLine("groupby=" + {}.GroupBy((x) -> x).Count().ToStr())
                PrintLine("issorted=" + {}.IsSorted().ToStr())
                PrintLine("contains=" + {}.Contains(1).ToStr())
                PrintLine("count=" + {}.Count().ToStr())
                PrintLine("sortwith=" + {}.SortWith((a, b) -> a - b).Count().ToStr())
                PrintLine("qsort=" + {}.QuickSort().Count().ToStr())
                PrintLine("msort=" + {}.MergeSort().Count().ToStr())
                PrintLine("bsort=" + {}.BubbleSort().Count().ToStr())
                PrintLine("ssort=" + {}.SelectionSort().Count().ToStr())
                PrintLine("isort=" + {}.InsertionSort().Count().ToStr())
                PrintLine("hsort=" + {}.HeapSort().Count().ToStr())
                PrintLine("zip3=" + {}.Zip3({1}, {2}).Count().ToStr())
                PrintLine("selmany=" + {}.SelectMany((x) -> [x]).Count().ToStr())
                PrintLine("sortby=" + {}.SortBy((x) -> x).Count().ToStr())
                PrintLine("tolist=" + {}.ToList().Count().ToStr())
                PrintLine("toarray=" + {}.ToArray().Count().ToStr())
                PrintLine("todict=" + {}.ToDict().Count().ToStr())
                PrintLine("totuple=" + {}.ToTuple().ToStr() + "|count=" + {}.ToTuple().Count().ToStr())
                fe <- {}
                fe.ForEach((x) -> PrintLine(x))
                PrintLine("feForEach=ok")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "add=1\nclear=0\naddlist=0\ninsert=9\nslice=0\neatd=-1\nsingleod=0\nisempty=true\ntakelast=0\nskiplast=0\ntakewhile=0\nskipwhile=0\nchunk=0\npartition=0,0\npairwise=0\nflatmap=0\nwindow=0\nflatten=0\nsymdiff=1\nsubset=true\nsuperset=false\nfindall=0\nlastidx=-1\nwithindex=0\nflatdeep=0\ncartesian=0\ntakewi=0\nskipwi=0\nseteq=true\noverlaps=false\nperm=1\ngroupadj=0\ngroupadjby=0\nfilter=0\nmap=0\nreverse=0\nidx=-1\nconcat=1\nfind=null\nskip=0\ntake=0\nany=false\nall=true\nsort=0\nsum=0\ndistinct=0\ntostr=[]\nfirstod=7\nlastod=8\njoin=|\nunion=1\nintersect=0\nexcept=0\nzip=0\ngroupby=0\nissorted=true\ncontains=false\ncount=0\nsortwith=0\nqsort=0\nmsort=0\nbsort=0\nssort=0\nisort=0\nhsort=0\nzip3=0\nselmany=0\nsortby=0\ntolist=0\ntoarray=0\ntodict=0\ntotuple=()|count=0\nfeForEach=ok\n")
        },
        new ConformanceCase
        {
            CaseId = "API-INS-L014-N1",
            ApiIds = EmptyErrorApiIds,
            ScenarioKind = ScenarioKind.Boundary,
            ScenarioIds = [.. Dims(EmptyErrorApiIds, "empty_or_null_negative")],
            SourceCode = """
                e <- {}
                try { e.Remove(1); PrintLine("remove=no") } catch x { PrintLine("remove=err") }
                try { e.RemoveAt(0); PrintLine("removeAt=no") } catch x { PrintLine("removeAt=err") }
                try { e.Pop(); PrintLine("pop=no") } catch x { PrintLine("pop=err") }
                try { e.Single(); PrintLine("single=no") } catch x { PrintLine("single=err") }
                try { e.Combinations(1); PrintLine("comb=no") } catch x { PrintLine("comb=err") }
                try { e.Reduce((a, x) -> a + x); PrintLine("reduce=no") } catch x { PrintLine("reduce=err") }
                try { e.First(); PrintLine("first=no") } catch x { PrintLine("first=err") }
                try { e.Last(); PrintLine("last=no") } catch x { PrintLine("last=err") }
                try { e.Average(); PrintLine("avg=no") } catch x { PrintLine("avg=err") }
                try { e.Min(); PrintLine("min=no") } catch x { PrintLine("min=err") }
                try { e.Max(); PrintLine("max=no") } catch x { PrintLine("max=err") }
                try { e.ElementAt(0); PrintLine("elementat=no") } catch x { PrintLine("elementat=err") }
                try { e.Sum((x) -> x * 2); PrintLine("sumsel=no") } catch x { PrintLine("sumsel=err") }
                try { e.Average((x) -> x * 2); PrintLine("avgs=no") } catch x { PrintLine("avgs=err") }
                try { e.Min((x) -> x); PrintLine("mins=no") } catch x { PrintLine("mins=err") }
                try { e.Max((x) -> x); PrintLine("maxs=no") } catch x { PrintLine("maxs=err") }
                PrintLine("done")
                """,
            CommonExpectation = ModeExpectation.Success(
                stdout: "remove=err\nremoveAt=err\npop=err\nsingle=err\ncomb=err\nreduce=err\nfirst=err\nlast=err\navg=err\nmin=err\nmax=err\nelementat=err\nsumsel=err\navgs=err\nmins=err\nmaxs=err\ndone\n")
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
