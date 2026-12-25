namespace Old8Lang.Tests.Conformance.Api;

/// <summary>Result 方法、捕获入口与作用域扩展。预期取自 Docs/API_REFERENCE.md。</summary>
[Trait("Category", "Conformance")]
public class ApiResultContractTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        Contract.Ok("API-INS-434-C1", "API-INS-434:return_value_and_type", """
            ok <- Result<int, string>.Ok(1)
            err <- Result<int, string>.Err("bad")
            PrintLine(ok.IsSuccess())
            PrintLine(err.IsSuccess())
            PrintLine(Result<int?, string>.Ok(null).IsSuccess())
            """, """
            true
            false
            true
            """)
            .Also("API-INS-434:negative"),

        Contract.Ok("API-INS-435-C1", "API-INS-435:return_value_and_type", """
            ok <- Result<int, string>.Ok(1)
            err <- Result<int, string>.Err("bad")
            PrintLine(ok.IsFailure())
            PrintLine(err.IsFailure())
            """, """
            false
            true
            """)
            .Also("API-INS-435:negative"),

        Contract.Ok("API-INS-436-C1", "API-INS-436:return_value_and_type", """
            ok <- Result<int, string>.Ok(1)
            err <- Result<int, string>.Err("bad")
            PrintLine(ok.GetOrNull())
            PrintLine(err.GetOrNull())
            PrintLine(Result<int?, string>.Ok(null).GetOrNull())
            """, """
            1
            null
            null
            """)
            .Also("API-INS-436:negative", "API-INS-436:boundary"),

        Contract.Ok("API-INS-437-C1", "API-INS-437:return_value_and_type", """
            ok <- Result<int, string>.Ok(1)
            err <- Result<int, string>.Err("bad")
            PrintLine(ok.GetOrDefault(9))
            PrintLine(err.GetOrDefault(9))
            """, """
            1
            9
            """)
            .Also("API-INS-437:negative"),

        Contract.Ok("API-INS-438-C1", "API-INS-438:return_value_and_type", """
            ok <- Result<int, string>.Ok(1)
            err <- Result<int, string>.Err("bad")
            n <- 0
            func make() {
                n <- n + 1
                return 9
            }
            PrintLine(ok.GetOrElse(make))
            PrintLine(n)
            PrintLine(err.GetOrElse(make))
            PrintLine(n)
            """, """
            1
            0
            9
            1
            """)
            .Also("API-INS-438:negative", "API-INS-438:effect_and_side_effect"),

        Contract.Ok("API-INS-439-C1", "API-INS-439:return_value_and_type", """
            PrintLine(Result<int, string>.Ok(1).GetOrThrow())
            try {
                Result<int, any>.Err(ValueError("bad")).GetOrThrow()
            } catch e:ValueError {
                PrintLine(e.Message)
            }
            """, """
            1
            bad
            """)
            .Also("API-INS-439:invalid_args_negative"),

        Contract.Ok("API-INS-440-C1", "API-INS-440:return_value_and_type", """
            ok <- Result<int, string>.Ok(1)
            err <- Result<int, string>.Err("bad")
            n <- 0
            func f(x) {
                n <- n + 1
                return x + 1
            }
            PrintLine(ok.Map(f).GetOrNull())
            PrintLine(err.Map(f).IsFailure())
            PrintLine(n)
            """, """
            2
            true
            1
            """)
            .Also("API-INS-440:negative", "API-INS-440:effect_and_side_effect"),

        Contract.Ok("API-INS-441-C1", "API-INS-441:return_value_and_type", """
            ok <- Result<int, string>.Ok(1)
            err <- Result<int, string>.Err("bad")
            PrintLine(ok.FlatMap((x) -> Result<int, string>.Ok(x + 1)).GetOrNull())
            try {
                ok.FlatMap((x) -> x)
            } catch e {
                PrintLine(e.ErrorCode)
            }
            """, """
            2
            TYPE_ERROR
            """)
            .Also("API-INS-441:invalid_args_negative"),

        Contract.Ok("API-INS-442-C1", "API-INS-442:return_value_and_type", """
            ok <- Result<int, string>.Ok(1)
            err <- Result<int, string>.Err("bad")
            n <- 0
            PrintLine(ok.OnSuccess((x) -> { n <- n + x }) == ok)
            err.OnSuccess((x) -> { n <- n + 100 })
            PrintLine(n)
            """, """
            true
            1
            """)
            .Also("API-INS-442:negative", "API-INS-442:effect_and_side_effect"),

        Contract.Ok("API-INS-443-C1", "API-INS-443:return_value_and_type", """
            ok <- Result<int, string>.Ok(1)
            err <- Result<int, string>.Err("bad")
            n <- 0
            PrintLine(err.OnFailure((x) -> { n <- n + 1 }) == err)
            ok.OnFailure((x) -> { n <- n + 100 })
            PrintLine(n)
            """, """
            true
            1
            """)
            .Also("API-INS-443:negative", "API-INS-443:effect_and_side_effect"),

        Contract.Ok("API-STC-078-C1", "API-STC-078:return_value_and_type", """
            a <- Result.Capture(() -> 5)
            PrintLine(a.GetOrNull())
            b <- Result.Capture(() -> { throw ValueError("bad") })
            PrintLine(b.IsFailure())
            PrintLine(Result.Capture(5).IsFailure())
            """, """
            5
            true
            true
            """)
            .Also("API-STC-078:invalid_args_negative"),

        Contract.Ok("API-GLB-117-C1", "API-GLB-117:return_value_and_type", """
            async func good() { return 5 }
            async func bad() { throw ValueError("bad") }
            PrintLine((await CaptureAsync(good)).GetOrNull())
            PrintLine((await CaptureAsync(bad)).IsFailure())
            PrintLine((await CaptureAsync(5)).IsFailure())
            """, """
            5
            true
            true
            """)
            .Also("API-GLB-117:invalid_args_negative"),

        Contract.Ok("API-INS-444-C1", "API-INS-444:return_value_and_type", """
            import "Scope"
            r <- 4.Let((x) -> x * 2)
            PrintLine(r)
            try {
                4.Let((x) -> { throw ValueError("cb") })
            } catch e {
                PrintLine(e.Message)
            }
            """, """
            8
            cb
            """)
            .Also("API-INS-444:negative", "API-INS-444:effect_and_side_effect"),

        Contract.Ok("API-INS-445-C1", "API-INS-445:return_value_and_type", """
            import "Scope"
            n <- 0
            r <- 4.Also((x) -> { n <- n + x })
            PrintLine(r)
            PrintLine(n)
            try {
                4.Also((x) -> { throw ValueError("cb") })
            } catch e {
                PrintLine(e.Message)
            }
            """, """
            4
            4
            cb
            """)
            .Also("API-INS-445:negative", "API-INS-445:effect_and_side_effect")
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
