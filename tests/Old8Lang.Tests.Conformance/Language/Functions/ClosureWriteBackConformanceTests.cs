namespace Old8Lang.Tests.Conformance.Language.Functions;

/// <summary>
/// VM 嵌套闭包写回外层共享变量的三模式契约：双返回、三层嵌套、全局/类字段写回、
/// 中间层形参遮蔽与 const 捕获只读拒绝，经 <see cref="ConformanceHarness"/> 统一校验。
/// </summary>
[Trait("Category", "Conformance")]
public class ClosureWriteBackConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-CLOSURE-T23",
            FeatureIds = ["SYN-FN-002"],
            ScenarioIds = ["SYN-FN-002:closure_writeback_t23"],
            ScenarioKind = ScenarioKind.Normal,
            FileName = "closure_writeback_t23.old8",
            SourceCode = """
                func make(seed:int) -> object {
                    state:int <- seed
                    return () -> {
                        state <- state + 1
                        return () -> { state <- state + 10; return state }
                    }
                }
                outer <- make(0)
                first <- outer()
                second <- outer()
                result:int <- first() * 10000 + first() * 100 + second()
                PrintLine(result.ToStr())
                """,
            IncludeVmRoundTrip = true,
            CommonExpectation = ModeExpectation.Success(stdout: "122232\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-CLOSURE-THREE",
            FeatureIds = ["SYN-FN-002"],
            ScenarioIds = ["SYN-FN-002:closure_writeback_three_levels"],
            ScenarioKind = ScenarioKind.Normal,
            FileName = "closure_writeback_three.old8",
            SourceCode = """
                func make(seed:int) -> object {
                    state:int <- seed
                    return () -> {
                        state <- state + 1
                        return () -> {
                            state <- state + 10
                            return () -> {
                                state <- state + 100
                                return state
                            }
                        }
                    }
                }
                outer <- make(0)
                mid <- outer()
                leaf <- mid()
                a <- leaf()
                b <- leaf()
                c <- mid()
                d <- c()
                PrintLine(a.ToStr() + "," + b.ToStr() + "," + d.ToStr())
                """,
            IncludeVmRoundTrip = true,
            CommonExpectation = ModeExpectation.Success(stdout: "111,211,321\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-CLOSURE-GLOBAL-FIELD",
            FeatureIds = ["SYN-FN-002"],
            ScenarioIds = ["SYN-FN-002:closure_writeback_global_and_field"],
            ScenarioKind = ScenarioKind.Normal,
            FileName = "closure_writeback_global_field.old8",
            SourceCode = """
                g <- 10
                class Box {
                    public v:int <- 20
                    public func bump() -> object {
                        g <- g + 1
                        this.v <- this.v + 2
                        return () -> {
                            g <- g + 3
                            this.v <- this.v + 4
                            return g * 1000 + this.v
                        }
                    }
                }
                b <- Box()
                f <- b.bump()
                r <- f()
                PrintLine(g.ToStr() + "," + b.v.ToStr() + "," + r.ToStr())
                """,
            IncludeVmRoundTrip = true,
            CommonExpectation = ModeExpectation.Success(stdout: "14,26,14026\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-CLOSURE-PARAM-SHADOW",
            FeatureIds = ["SYN-FN-002"],
            ScenarioIds = ["SYN-FN-002:closure_param_shadowing"],
            ScenarioKind = ScenarioKind.Normal,
            FileName = "closure_param_shadow.old8",
            SourceCode = """
                func make() -> object {
                    x <- 1
                    mid <- (x:int) -> {
                        return () -> { x <- x + 10; return x }
                    }
                    inner <- mid(5)
                    r <- inner()
                    return () -> r * 100 + x
                }
                PrintLine(make()().ToStr())
                """,
            IncludeVmRoundTrip = true,
            CommonExpectation = ModeExpectation.Success(stdout: "1501\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-CLOSURE-CONST-NEG",
            FeatureIds = ["SYN-FN-002"],
            ScenarioIds = ["SYN-FN-002:closure_writeback_const_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "closure_writeback_const.old8",
            SourceCode = """
                func make() -> object {
                    c:const <- 10
                    return () -> {
                        c <- c + 1
                        return c
                    }
                }
                f <- make()
                PrintLine(f())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["不能修改 const 变量"],
                expectedLine: 4)
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-CLOSURE-NESTED-CONST-NEG",
            FeatureIds = ["SYN-FN-002"],
            ScenarioIds = ["SYN-FN-002:closure_writeback_nested_const_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "closure_writeback_nested_const.old8",
            SourceCode = """
                func make() -> object {
                    c:const <- 10
                    return () -> {
                        return () -> {
                            c <- c + 1
                            return c
                        }
                    }
                }
                outer <- make()
                mid <- outer()
                leaf <- mid()
                PrintLine(leaf())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["不能修改 const 变量"],
                expectedLine: 5)
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ClosureWriteBack_PassesAllModesAndVmRoundTrip(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void ClosureWriteBackSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
