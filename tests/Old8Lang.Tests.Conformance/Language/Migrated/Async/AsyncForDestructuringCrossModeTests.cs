
namespace Old8Lang.Tests.Conformance.Language.Migrated.Async;

/// <summary>
/// async for 多目标遍历嵌套列表/元组、单变量遍历与长度不匹配校验（T25）。
/// 经 <see cref="ConformanceHarness"/> 统一执行三模式并校验持久化 IL。
/// </summary>
public class AsyncForDestructuringCrossModeTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-ERR-005-N12",
            FeatureIds = ["SYN-ERR-005"],
            ScenarioIds = ["SYN-ERR-005:multi_var_and_discard_destructure"],
            ScenarioKind = ScenarioKind.Normal,
            FileName = "async_for_destructure.old8",
            SourceCode = """
                async func collectList():string {
                    out <- ""
                    async for [key, value] in [[1, "a"], [2, "b"]] {
                        out <- out + key.ToStr() + ":" + value + ";"
                    }
                    return out
                }
                async func collectTuple():string {
                    out <- ""
                    async for (key, value) in [(1, "a"), (2, "b")] {
                        out <- out + key.ToStr() + ":" + value + ";"
                    }
                    return out
                }
                async func collectSingle():string {
                    out <- ""
                    async for item in [[1, "a"], [2, "b"]] {
                        out <- out + item[0].ToStr() + ":" + item[1] + ";"
                    }
                    return out
                }
                async func mismatch():string {
                    async for pair in [[1, "a"]] {
                        (a, b, c) <- pair
                        return "WRONG"
                    }
                    return "ok"
                }
                PrintLine(await collectList())
                PrintLine(await collectTuple())
                PrintLine(await collectSingle())
                try {
                    PrintLine(await mismatch())
                } catch e {
                    PrintLine("mismatch:" + typeof(e).Name + ":" + e.ErrorCode)
                }
                """,
            IncludeVmRoundTrip = true,
            CommonExpectation = ModeExpectation.Success(
                stdout: "1:a;2:b;\n1:a;2:b;\n1:a;2:b;\nmismatch:InvalidOperationError:INVALID_OPERATION_ERROR\n")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void AsyncFor_NestedListTupleSingleAndMismatch_AllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
