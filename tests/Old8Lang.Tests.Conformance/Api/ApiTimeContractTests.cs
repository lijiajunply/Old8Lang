namespace Old8Lang.Tests.Conformance.Api;

/// <summary>DateTime 与 TimeSpan。预期取自 Docs/API_REFERENCE.md。</summary>
[Trait("Category", "Conformance")]
public class ApiTimeContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-STC-065-C1", "API-STC-065:return_value_and_type", """
            DateTime.SetClock("2026-03-04T05:06:07Z")
            t <- DateTime.Now()
            DateTime.ClearClock()
            PrintLine(t.UnixTimeSeconds)
            """, "1772600767"),

        Contract.Ok("API-STC-066-C1", "API-STC-066:return_value_and_type", """
            DateTime.SetClock("2026-03-04T05:06:07Z")
            t <- DateTime.UtcNow()
            DateTime.ClearClock()
            PrintLine(t.Year)
            PrintLine(t.Hour)
            """, """
            2026
            5
            """)
            .Also("API-STC-066:normal"),

        Contract.Ok("API-STC-067-C1", "API-STC-067:return_value_and_type", """
            t <- DateTime.Today()
            PrintLine(t.Hour + t.Minute + t.Second)
            """, "0"),

        Contract.Ok("API-STC-068-C1", "API-STC-068:return_value_and_type", """
            PrintLine(DateTime.Parse("2026-03-04T05:06:07Z").Month)
            for text in ["nope", "2026-03-04T05:06:07"] {
                try {
                    DateTime.Parse(text)
                } catch e {
                    PrintLine(e.ErrorCode)
                }
            }
            """, """
            3
            ARGUMENT_ERROR
            ARGUMENT_ERROR
            """)
            .Also("API-STC-068:invalid_args_negative"),

        Contract.Ok("API-STC-069-C1", "API-STC-069:return_value_and_type", """
            good <- DateTime.TryParse("2026-03-04T05:06:07Z")
            PrintLine(good[0])
            PrintLine(good[1].Day)
            bad <- DateTime.TryParse("nope")
            PrintLine(bad[0])
            PrintLine(bad[1])
            """, """
            true
            4
            false
            null
            """)
            .Also("API-STC-069:invalid_args_negative"),

        Contract.Ok("API-STC-070-C1", "API-STC-070:invalid_args_negative", """
            try {
                DateTime.SetClock("nope")
            } catch e {
                PrintLine("rejected")
            }
            DateTime.SetClock(DateTime.Parse("2000-01-01T00:00:00Z"))
            y <- DateTime.UtcNow().Year
            DateTime.ClearClock()
            PrintLine(y)
            """, """
            rejected
            2000
            """)
            .Also("API-STC-070:return_value_and_type"),

        Contract.Ok("API-STC-071-C1", "API-STC-071:return_value_and_type", """
            DateTime.SetClock("2000-01-01T00:00:00Z")
            DateTime.ClearClock()
            PrintLine(DateTime.UtcNow().Year > 2000)
            """, "true"),

        Contract.Ok("API-STC-072-C1", "API-STC-072:normal", """
            PrintLine(TimeSpan.FromTicks(10000).TotalMilliseconds)
            try {
                TimeSpan.FromTicks("x")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            1
            rejected
            """)
            .Also("API-STC-072:return_value_and_type", "API-STC-072:invalid_args_negative"),

        Contract.Ok("API-STC-073-C1", "API-STC-073:normal", """
            PrintLine(TimeSpan.FromMilliseconds(5).TotalMilliseconds)
            try {
                TimeSpan.FromMilliseconds("x")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            5
            rejected
            """)
            .Also("API-STC-073:return_value_and_type", "API-STC-073:invalid_args_negative"),

        Contract.Ok("API-STC-074-C1", "API-STC-074:normal", """
            PrintLine(TimeSpan.FromSeconds(2).TotalMilliseconds)
            try {
                TimeSpan.FromSeconds("x")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            2000
            rejected
            """)
            .Also("API-STC-074:return_value_and_type", "API-STC-074:invalid_args_negative"),

        Contract.Ok("API-STC-075-C1", "API-STC-075:normal", """
            PrintLine(TimeSpan.FromMinutes(1).TotalMilliseconds)
            try {
                TimeSpan.FromMinutes("x")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            60000
            rejected
            """)
            .Also("API-STC-075:return_value_and_type", "API-STC-075:invalid_args_negative"),

        Contract.Ok("API-STC-076-C1", "API-STC-076:normal", """
            PrintLine(TimeSpan.FromHours(1).TotalMilliseconds)
            try {
                TimeSpan.FromHours("x")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            3600000
            rejected
            """)
            .Also("API-STC-076:return_value_and_type", "API-STC-076:invalid_args_negative"),

        Contract.Ok("API-STC-077-C1", "API-STC-077:normal", """
            PrintLine(TimeSpan.FromDays(1).TotalMilliseconds)
            try {
                TimeSpan.FromDays("x")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            86400000
            rejected
            """)
            .Also("API-STC-077:return_value_and_type", "API-STC-077:invalid_args_negative"),

        Contract.Ok("API-INS-428-C1", "API-INS-428:normal", """
            a <- DateTime.Parse("2024-02-28T23:59:59Z")
            b <- a.AddDays(1)
            PrintLine(b.Day)
            PrintLine((b - a).TotalHours)
            PrintLine(a < b)
            PrintLine((a + TimeSpan.FromSeconds(1)).Day)
            try {
                a.AddDays("x")
            } catch e {
                PrintLine("rejected")
            }
            """, """
            29
            24
            true
            29
            rejected
            """)
            .Also("API-INS-428:boundary", "API-INS-428:return_value_and_type", "API-INS-428:negative"),

        Contract.Ok("API-INS-429-C1", "API-INS-429:normal", """
            z <- TimeSpan.Zero
            PrintLine(z.TotalMilliseconds)
            h <- TimeSpan.FromMinutes(90)
            PrintLine(h.Hours)
            PrintLine(h.Minutes)
            PrintLine((h + h).TotalHours)
            try {
                bad <- h + 5
            } catch e {
                PrintLine("rejected")
            }
            """, """
            0
            1
            30
            3
            rejected
            """)
            .Also("API-INS-429:boundary", "API-INS-429:return_value_and_type", "API-INS-429:negative")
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
