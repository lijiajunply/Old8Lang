namespace Old8Lang.Tests.Conformance.Language.Adjudicated;

/// <summary>原生调用中的宿主异常转换为语言错误；语言错误和抛出的原始值不受影响。</summary>
/// <remarks>依据见 changes/2026-12-23-语言契约测试体系/design.md §6 的 CMD-024。</remarks>
[Trait("Category", "Conformance")]
public class AdjudicatedNativeErrorTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        // 同一调用点重复执行，覆盖首次分派和后续缓存命中。
        Contract.Ok("CMD-024-REPEAT", "API-GLB-100:invalid_args_negative", """
            i <- 0
            while i < 3 {
                try {
                    GetField(5, "x")
                } catch e:InvalidOperationError {
                    PrintLine(e.ErrorCode + "|" + e.Message.Contains("对象不是类实例").ToStr())
                } finally {
                    i <- i + 1
                }
            }
            PrintLine(i)
            """, """
            INVALID_OPERATION_ERROR|true
            INVALID_OPERATION_ERROR|true
            INVALID_OPERATION_ERROR|true
            3
            """),

        // 取值失败、转换失败和资源不存在都报告同一种错误，与参数个数错误区分开。
        Contract.Ok("CMD-024-KINDS", "API-GLB-010:invalid_args_negative", """
            func code(f) {
                try {
                    f()
                    return "accepted"
                } catch e {
                    return typeof(e).ToStr() + "|" + e.ErrorCode
                }
            }
            PrintLine(code(() -> AtomicIntGet(-1)))
            PrintLine(code(() -> ReadLockAcquire("a")))
            PrintLine(code(() -> CyclicBarrierCreate(0)))
            PrintLine(code(() -> ForEachAsync([], 5)))
            """, """
            InvalidOperationError|INVALID_OPERATION_ERROR
            InvalidOperationError|INVALID_OPERATION_ERROR
            InvalidOperationError|INVALID_OPERATION_ERROR
            TypeError|TYPE_ERROR
            """),

        Contract.Ok("CMD-024-TASK", "API-STC-009:error_behavior", """
            class OwnError : RuntimeError { }
            func made() { throw ValueError("bad") }
            func own() { throw OwnError("mine") }
            func zero() { return 1 / 0 }
            func native() { return GetField(5, "x") }
            for f in {made, own, zero, native} {
                t <- Task.Run(f)
                try {
                    await t
                } catch e {
                    PrintLine(typeof(e))
                } finally {
                    PrintLine("finally")
                }
            }
            """, """
            ValueError
            finally
            OwnError
            finally
            ZeroDivisionError
            finally
            InvalidOperationError
            finally
            """),

        // 回调经原生函数抛出的错误和原始值必须原样传出，不能当成宿主异常。
        Contract.Ok("CMD-024-CALLBACK", "API-GLB-005:error_behavior", """
            async func raw(x) { throw "raw" }
            async func coded(x) { throw ValueError("v") }
            async func native(x) { GetClassInfo(5) }
            for f in {raw, coded, native} {
                try {
                    await ForEachAsync([1], f)
                } catch e {
                    PrintLine(typeof(e))
                }
            }
            """, """
            String
            ValueError
            InvalidOperationError
            """)
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void Adjudicated(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }
}
