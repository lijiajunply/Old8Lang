namespace Old8Lang.Tests.Conformance.Api;

/// <summary>惰性序列方法：空序列结果与返回值。预期取自 Docs/API_REFERENCE.md。</summary>
[Trait("Category", "Conformance")]
public class ApiLazyContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-INS-401-C1", "API-INS-401:empty_or_null_negative", """
            PrintLine([].AsLazy().ToList())
            """, "[]"),

        Contract.Ok("API-INS-401-C2", "API-INS-401:return_value_and_type", """
            s <- {1, 2}.AsLazy()
            PrintLine(s is list)
            PrintLine(s.AsLazy().ToList())
            """, """
            false
            [1, 2]
            """)
            .Also("API-INS-401:normal"),

        Contract.Ok("API-INS-402-C1", "API-INS-402:empty_or_null_negative", """
            PrintLine([].AsLazy().Where((x) -> x > 1).ToList())
            """, "[]"),

        Contract.Ok("API-INS-402-C2", "API-INS-402:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().Where((x) -> x > 1).ToList())
            """, "[3, 2]")
            .Also("API-INS-402:normal"),

        Contract.Ok("API-INS-403-C1", "API-INS-403:empty_or_null_negative", """
            PrintLine([].AsLazy().Select((x) -> x * 2).ToList())
            """, "[]"),

        Contract.Ok("API-INS-403-C2", "API-INS-403:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().Select((x) -> x * 2).ToList())
            """, "[6, 2, 4]")
            .Also("API-INS-403:normal"),

        Contract.Ok("API-INS-404-C1", "API-INS-404:empty_or_null_negative", """
            PrintLine([].AsLazy().SelectMany((x) -> [x, x]).ToList())
            """, "[]"),

        Contract.Ok("API-INS-404-C2", "API-INS-404:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().SelectMany((x) -> [x, x]).ToList())
            """, "[3, 3, 1, 1, 2, 2]")
            .Also("API-INS-404:normal"),

        Contract.Ok("API-INS-405-C1", "API-INS-405:empty_or_null_negative", """
            PrintLine([].AsLazy().Take(2).ToList())
            """, "[]"),

        Contract.Ok("API-INS-405-C2", "API-INS-405:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().Take(2).ToList())
            """, "[3, 1]")
            .Also("API-INS-405:normal"),

        Contract.Ok("API-INS-406-C1", "API-INS-406:empty_or_null_negative", """
            PrintLine([].AsLazy().Skip(2).ToList())
            """, "[]"),

        Contract.Ok("API-INS-406-C2", "API-INS-406:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().Skip(2).ToList())
            """, "[2]")
            .Also("API-INS-406:normal"),

        Contract.Ok("API-INS-407-C1", "API-INS-407:empty_or_null_negative", """
            PrintLine([].AsLazy().ToList())
            """, "[]"),

        Contract.Ok("API-INS-407-C2", "API-INS-407:return_value_and_type", """
            xs <- [3, 1].AsLazy().ToList()
            PrintLine(xs is list)
            PrintLine(xs)
            """, """
            true
            [3, 1]
            """)
            .Also("API-INS-407:normal"),

        Contract.Ok("API-INS-408-C1", "API-INS-408:empty_or_null_negative", """
            PrintLine([].AsLazy().Any())
            """, "false"),

        Contract.Ok("API-INS-408-C2", "API-INS-408:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().Any())
            """, "true")
            .Also("API-INS-408:normal"),

        Contract.Ok("API-INS-409-C1", "API-INS-409:empty_or_null_negative", """
            source <- [].AsLazy()
            try {
                source.Fold((a, b) -> a + b)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "INVALID_OPERATION_ERROR"),

        Contract.Ok("API-INS-409-C2", "API-INS-409:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().Fold((a, b) -> a + b))
            """, "6")
            .Also("API-INS-409:normal"),

        Contract.Ok("API-INS-410-C1", "API-INS-410:empty_or_null_negative", """
            n <- 0
            source <- [].AsLazy()
            source.ForEach((x) -> { n <- n + 1 })
            PrintLine(n)
            """, "0"),

        Contract.Ok("API-INS-410-C2", "API-INS-410:return_value_and_type", """
            xs <- {}
            source <- [3, 1].AsLazy()
            source.ForEach((x) -> { xs.Add(x) })
            PrintLine(xs)
            """, "[3, 1]")
            .Also("API-INS-410:normal"),

        Contract.Ok("API-INS-411-C1", "API-INS-411:empty_or_null_negative", """
            PrintLine([].AsLazy().DistinctBy((x) -> x % 2).ToList())
            """, "[]"),

        Contract.Ok("API-INS-411-C2", "API-INS-411:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().DistinctBy((x) -> x % 2).ToList())
            """, "[3, 2]")
            .Also("API-INS-411:normal"),

        Contract.Ok("API-INS-412-C1", "API-INS-412:empty_or_null_negative", """
            source <- [].AsLazy()
            try {
                source.MinBy((x) -> x)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "INVALID_OPERATION_ERROR"),

        Contract.Ok("API-INS-412-C2", "API-INS-412:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().MinBy((x) -> x))
            """, "1")
            .Also("API-INS-412:normal"),

        Contract.Ok("API-INS-413-C1", "API-INS-413:empty_or_null_negative", """
            source <- [].AsLazy()
            try {
                source.MaxBy((x) -> x)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "INVALID_OPERATION_ERROR"),

        Contract.Ok("API-INS-413-C2", "API-INS-413:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().MaxBy((x) -> x))
            """, "3")
            .Also("API-INS-413:normal"),

        Contract.Ok("API-INS-414-C1", "API-INS-414:empty_or_null_negative", """
            PrintLine([].AsLazy().OrderBy((x) -> x).ToList())
            """, "[]"),

        Contract.Ok("API-INS-414-C2", "API-INS-414:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().OrderBy((x) -> x).ToList())
            """, "[1, 2, 3]")
            .Also("API-INS-414:normal"),

        Contract.Ok("API-INS-415-C1", "API-INS-415:empty_or_null_negative", """
            PrintLine([].AsLazy().OrderByDescending((x) -> x).ToList())
            """, "[]"),

        Contract.Ok("API-INS-415-C2", "API-INS-415:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().OrderByDescending((x) -> x).ToList())
            """, "[3, 2, 1]")
            .Also("API-INS-415:normal"),

        Contract.Ok("API-INS-416-C1", "API-INS-416:empty_or_null_negative", """
            PrintLine([].AsLazy().OrderBy((x) -> x % 2).ThenBy((x) -> x).ToList())
            """, "[]"),

        Contract.Ok("API-INS-416-C2", "API-INS-416:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().OrderBy((x) -> x % 2).ThenBy((x) -> x).ToList())
            """, "[2, 1, 3]")
            .Also("API-INS-416:normal"),

        Contract.Ok("API-INS-417-C1", "API-INS-417:empty_or_null_negative", """
            PrintLine([].AsLazy().OrderBy((x) -> x % 2).ThenByDescending((x) -> x).ToList())
            """, "[]"),

        Contract.Ok("API-INS-417-C2", "API-INS-417:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().OrderBy((x) -> x % 2).ThenByDescending((x) -> x).ToList())
            """, "[2, 3, 1]")
            .Also("API-INS-417:normal"),

        Contract.Ok("API-INS-418-C1", "API-INS-418:empty_or_null_negative", """
            PrintLine([].AsLazy().CountBy((x) -> x % 2).Count())
            """, "0"),

        Contract.Ok("API-INS-418-C2", "API-INS-418:return_value_and_type", """
            d <- [3, 1, 2].AsLazy().CountBy((x) -> x % 2)
            PrintLine(d[1])
            PrintLine(d[0])
            """, """
            2
            1
            """)
            .Also("API-INS-418:normal"),

        Contract.Ok("API-INS-419-C1", "API-INS-419:empty_or_null_negative", """
            PrintLine([].AsLazy().ToDictionary((x) -> x, (x) -> x * 10).Count())
            """, "0"),

        Contract.Ok("API-INS-419-C2", "API-INS-419:return_value_and_type", """
            d <- [3, 1].AsLazy().ToDictionary((x) -> x, (x) -> x * 10)
            PrintLine(d[3])
            twice <- [1, 1].AsLazy()
            try {
                twice.ToDictionary((x) -> x, (x) -> x)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            30
            INVALID_OPERATION_ERROR
            """)
            .Also("API-INS-419:normal"),

        Contract.Ok("API-INS-420-C1", "API-INS-420:empty_or_null_negative", """
            PrintLine([].AsLazy().ToLookup((x) -> x, (x) -> x).Count())
            """, "0"),

        Contract.Ok("API-INS-420-C2", "API-INS-420:return_value_and_type", """
            d <- [3, 1, 2].AsLazy().ToLookup((x) -> x % 2, (x) -> x)
            PrintLine(d[1])
            PrintLine(d[0])
            """, """
            [3, 1]
            [2]
            """)
            .Also("API-INS-420:normal"),

        Contract.Ok("API-INS-421-C1", "API-INS-421:empty_or_null_negative", """
            PrintLine([].AsLazy().WhereNotNull().ToList())
            """, "[]"),

        Contract.Ok("API-INS-421-C2", "API-INS-421:return_value_and_type", """
            PrintLine([1, null, 2].AsLazy().WhereNotNull().ToList())
            """, "[1, 2]")
            .Also("API-INS-421:normal"),

        Contract.Ok("API-INS-422-C1", "API-INS-422:empty_or_null_negative", """
            PrintLine([].AsLazy().SelectNotNull((x) -> x > 1 ? x * 10 : null).ToList())
            """, "[]"),

        Contract.Ok("API-INS-422-C2", "API-INS-422:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().SelectNotNull((x) -> x > 1 ? x * 10 : null).ToList())
            """, "[30, 20]")
            .Also("API-INS-422:normal"),

        Contract.Ok("API-INS-423-C1", "API-INS-423:empty_or_null_negative", """
            PrintLine([].AsLazy().Sum())
            """, "0"),

        Contract.Ok("API-INS-423-C2", "API-INS-423:return_value_and_type", """
            PrintLine([3, 1, 2].AsLazy().Sum())
            """, "6")
            .Also("API-INS-423:normal"),

        Contract.Ok("API-INS-424-C1", "API-INS-424:empty_or_null_negative", """
            PrintLine([].AsLazy().OfType<string>().ToList())
            """, "[]"),

        Contract.Ok("API-INS-424-C2", "API-INS-424:return_value_and_type", """
            PrintLine([1, "a"].AsLazy().OfType<string>().ToList())
            """, "[\"a\"]")
            .Also("API-INS-424:normal"),

        Contract.Ok("API-INS-425-C1", "API-INS-425:empty_or_null_negative", """
            source <- [].AsLazy()
            try {
                source.Random()
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, "INVALID_OPERATION_ERROR"),

        Contract.Ok("API-INS-425-C2", "API-INS-425:return_value_and_type", """
            PrintLine([7, 7].AsLazy().Random())
            """, "7")
            .Also("API-INS-425:normal"),

        Contract.Ok("API-INS-426-C1", "API-INS-426:empty_or_null_negative", """
            PrintLine([].AsLazy().Shuffle())
            """, "[]"),

        Contract.Ok("API-INS-426-C2", "API-INS-426:return_value_and_type", """
            xs <- [3, 1, 2].AsLazy().Shuffle()
            PrintLine(xs.Count())
            PrintLine(xs.AsLazy().OrderBy((x) -> x).ToList())
            """, """
            3
            [1, 2, 3]
            """)
            .Also("API-INS-426:normal")
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Api_MatchesReference(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
