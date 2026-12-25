namespace Old8Lang.Tests.Conformance.Api;

/// <summary>不可变集合、带选择器的聚合与 JSON 边界。预期取自 Docs/API_REFERENCE.md。</summary>
[Trait("Category", "Conformance")]
public class ApiCollectionsContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-INS-431-C1", "API-INS-431:return_value_and_type", """
            a <- {"k": 1}
            b <- a.ToImmutableDictionary()
            a["k"] <- 2
            PrintLine(b["k"])
            try {
                b["k"] <- 3
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            1
            INVALID_OPERATION_ERROR
            """)
            .Also("API-INS-431:negative"),

        Contract.Ok("API-INS-433-C1", "API-INS-433:return_value_and_type", """
            a <- {"k": 1}.ToImmutableDictionary()
            b <- a.SetItem("n", 2)
            PrintLine(a.Count())
            PrintLine(b["n"])
            try {
                a.SetItem("k")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            1
            2
            rejected
            """)
            .Also("API-INS-433:boundary", "API-INS-433:invalid_args_negative")
            .KnownDefect("CMD-088", ExecutionMode.Interpreter),

        Contract.Ok("API-INS-430-C1", "API-INS-430:return_value_and_type", """
            a <- {1}
            b <- a.ToImmutableList()
            a.Add(2)
            PrintLine(b.Count())
            try {
                b.Clear()
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            1
            INVALID_OPERATION_ERROR
            """)
            .Also("API-INS-430:negative"),

        Contract.Ok("API-INS-432-C1", "API-INS-432:return_value_and_type", """
            a <- {1, 2}.ToImmutableList()
            PrintLine(a.SetItem(1, 9))
            PrintLine(a)
            try {
                a.SetItem(5, 0)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            [1, 9]
            [1, 2]
            INDEX_ERROR
            """)
            .Also("API-INS-432:boundary", "API-INS-432:invalid_args_negative"),

        Contract.Ok("API-INS-233-C1", "API-INS-233:normal", """
            t <- (5, 6, 5)
            PrintLine(t.IndexOf(5))
            PrintLine(t.IndexOf(7))
            PrintLine(t.IndexOf(null))
            """, """
            0
            -1
            -1
            """)
            .Also("API-INS-233:boundary", "API-INS-233:empty_or_null_negative", "API-INS-233:return_value_and_side_effect"),

        Contract.Ok("API-INS-254-C1", "API-INS-254:normal", """
            t <- (5, 1, 3)
            PrintLine(t.Sum((x) -> x * 2))
            PrintLine(t)
            """, """
            18
            (5, 1, 3)
            """)
            .Also("API-INS-254:return_value_and_side_effect"),

        Contract.Ok("API-INS-255-C1", "API-INS-255:normal", """
            t <- (5, 1, 3)
            PrintLine(t.Average((x) -> x * 2))
            PrintLine(t)
            """, """
            6
            (5, 1, 3)
            """)
            .Also("API-INS-255:return_value_and_side_effect"),

        Contract.Ok("API-INS-256-C1", "API-INS-256:normal", """
            t <- (5, 1, 3)
            PrintLine(t.Min((x) -> x * 2))
            PrintLine(t)
            """, """
            2
            (5, 1, 3)
            """)
            .Also("API-INS-256:return_value_and_side_effect"),

        Contract.Ok("API-INS-257-C1", "API-INS-257:normal", """
            t <- (5, 1, 3)
            PrintLine(t.Max((x) -> x * 2))
            PrintLine(t)
            """, """
            10
            (5, 1, 3)
            """)
            .Also("API-INS-257:return_value_and_side_effect"),

        Contract.Ok("API-INS-072-C1", "API-INS-072:normal", """
            xs <- {5, 6, 7, 8}
            PrintLine(xs.First((x) -> x % 2 == 0))
            try {
                xs.First((x) -> x > 100)
            } catch e {
                PrintLine("none")
            }
            none <- {}
            try {
                none.First((x) -> true)
            } catch e {
                PrintLine("empty")
            }
            PrintLine(xs.Count())
            """, """
            6
            none
            empty
            4
            """)
            .Also("API-INS-072:boundary", "API-INS-072:empty_or_null_negative", "API-INS-072:return_value_and_side_effect"),

        Contract.Ok("API-INS-073-C1", "API-INS-073:normal", """
            xs <- {5, 6, 7, 8}
            PrintLine(xs.Last((x) -> x % 2 == 0))
            try {
                xs.Last((x) -> x > 100)
            } catch e {
                PrintLine("none")
            }
            none <- {}
            try {
                none.Last((x) -> true)
            } catch e {
                PrintLine("empty")
            }
            PrintLine(xs.Count())
            """, """
            8
            none
            empty
            4
            """)
            .Also("API-INS-073:boundary", "API-INS-073:empty_or_null_negative", "API-INS-073:return_value_and_side_effect"),

        Contract.Ok("API-INS-074-C1", "API-INS-074:normal", """
            xs <- {1, 2, 3}
            PrintLine(xs.Aggregate((a, b) -> a + b))
            PrintLine(xs)
            """, """
            6
            [1, 2, 3]
            """)
            .Also("API-INS-074:return_value_and_side_effect"),

        Contract.Ok("API-INS-075-C1", "API-INS-075:normal", """
            xs <- {1, 2, 3}
            PrintLine(xs.Aggregate((a, b) -> a + b, 10))
            PrintLine(xs)
            """, """
            16
            [1, 2, 3]
            """)
            .Also("API-INS-075:return_value_and_side_effect"),

        Contract.Ok("API-GLB-085-C1", "API-GLB-085:boundary", """
            PrintLine(ToList([]))
            PrintLine(ToList("ab").Count())
            """, """
            []
            2
            """),

        Contract.Ok("API-GLB-901-C1", "API-GLB-901:boundary", """
            PrintLine(IsNullOrEmpty(null))
            PrintLine(IsNullOrEmpty(""))
            PrintLine(IsNullOrEmpty(" "))
            """, """
            true
            true
            false
            """),

        Contract.Ok("API-GLB-902-C1", "API-GLB-902:boundary", """
            PrintLine(IsNullOrWhiteSpace(null))
            PrintLine(IsNullOrWhiteSpace(" \t"))
            PrintLine(IsNullOrWhiteSpace("a"))
            try {
                IsNullOrWhiteSpace(5)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            true
            true
            false
            TYPE_ERROR
            """)
            .Also("API-GLB-902:negative"),

        Contract.Ok("API-GLB-095-C1", "API-GLB-095:boundary", """
            PrintLine(GetType("int").Name)
            try {
                PrintLine(GetType("Missing") == null)
            } catch e {
                PrintLine("true")
            }
            """, """
            Int
            true
            """),

        Contract.Ok("API-GLB-071-C1", "API-GLB-071:boundary", """
            PrintLine(JsonDeserialize("[]").Count())
            PrintLine(JsonDeserialize("null"))
            PrintLine(JsonDeserialize("2147483647"))
            """, """
            0
            null
            2147483647
            """),

        Contract.Ok("API-GLB-073-C1", "API-GLB-073:boundary", """
            JsonSerializeToFile({}, "{{TEMP_DIR}}/e.json")
            PrintLine(JsonDeserializeFromFile("{{TEMP_DIR}}/e.json").Count())
            """, "0"),

        Contract.Ok("API-GLB-072-C1", "API-GLB-072:boundary", """
            JsonSerializeToFile({"a": []}, "{{TEMP_DIR}}/n.json")
            d <- JsonDeserializeFromFile("{{TEMP_DIR}}/n.json")
            PrintLine(d["a"].Count())
            """, "0"),

        Contract.Ok("API-GLB-132-C1", "API-GLB-132:return_value_and_type", """
            record P(x:int) {}
            p <- JsonDeserializeRecord("{\"x\":3}", P(0))
            PrintLine(p == P(3))
            try {
                JsonDeserializeRecord("{\"x\":\"s\"}", P(0))
            } catch e {
                PrintLine("rejected")
            }
            """, """
            true
            rejected
            """)
            .Also("API-GLB-132:invalid_args_negative"),

        Contract.Ok("API-INS-074-C2", "API-INS-074:empty_or_null_negative", """
            none <- {}
            one <- {5}
            try {
                PrintLine(none.Aggregate((a, b) -> a + b))
            } catch e {
                PrintLine(e.ErrorCode)
            }
            PrintLine(one.Aggregate((a, b) -> a + b))
            """, """
            INVALID_OPERATION_ERROR
            5
            """)
            .Also("API-INS-074:boundary"),

        Contract.Ok("API-INS-075-C2", "API-INS-075:empty_or_null_negative", """
            none <- {}
            one <- {5}
            try {
                PrintLine(none.Aggregate((a, b) -> a + b, 10))
            } catch e {
                PrintLine(e.ErrorCode)
            }
            PrintLine(one.Aggregate((a, b) -> a + b, 10))
            """, """
            10
            15
            """)
            .Also("API-INS-075:boundary"),

        Contract.Ok("API-INS-254-C2", "API-INS-254:boundary", """
            one <- ("abcd", "abcd")
            PrintLine(one.Sum((x) -> x.Length()))
            try {
                one.Sum(null)
                PrintLine("accepted")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            8
            rejected
            """)
            .Also("API-INS-254:empty_or_null_negative")
            .AwaitVm("CMD-093"),

        Contract.Ok("API-INS-255-C2", "API-INS-255:boundary", """
            one <- ("abcd", "abcd")
            PrintLine(one.Average((x) -> x.Length()))
            try {
                one.Average(null)
                PrintLine("accepted")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            4
            rejected
            """)
            .Also("API-INS-255:empty_or_null_negative")
            .AwaitVm("CMD-093"),

        Contract.Ok("API-INS-256-C2", "API-INS-256:boundary", """
            one <- ("abcd", "abcd")
            PrintLine(one.Min((x) -> x.Length()))
            try {
                one.Min(null)
                PrintLine("accepted")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            4
            rejected
            """)
            .Also("API-INS-256:empty_or_null_negative")
            .AwaitVm("CMD-093"),

        Contract.Ok("API-INS-257-C2", "API-INS-257:boundary", """
            one <- ("abcd", "abcd")
            PrintLine(one.Max((x) -> x.Length()))
            try {
                one.Max(null)
                PrintLine("accepted")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            4
            rejected
            """)
            .Also("API-INS-257:empty_or_null_negative")
            .AwaitVm("CMD-093")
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
