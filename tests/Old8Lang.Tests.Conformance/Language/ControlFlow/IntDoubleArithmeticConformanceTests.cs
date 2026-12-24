namespace Old8Lang.Tests.Conformance.Language.ControlFlow;

/// <summary>
/// int 与 double 混合除法、取模契约：操作数顺序不可颠倒，结果为 double，截断取模符号随被除数。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class IntDoubleArithmeticConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-MIX-DIV",
            FeatureIds = ["SYN-OP-001"],
            ScenarioIds = ["SYN-OP-001:type_combinations"],
            ScenarioKind = ScenarioKind.Normal,
            IncludeVmRoundTrip = true,
            SourceCode = """
                func divide(a:int, b:double):double { return a / b }
                func divideAny(a, b) { return a / b }
                r <- 7 / 2.0
                PrintLine($"{r},{7.0 / 2},{-7 / 2.0},{7 / -2.0},{0 / 2.5}")
                PrintLine($"{divide(7, 2.0)},{divideAny(7, 2.0)},{divideAny(7.0, 2)}")
                x <- 7
                x /<- 2.0
                PrintLine($"{x},{r is double}")
                PrintLine((1 / 0.0000001 > 9999999.0).ToStr())
                """,
            ObservedGlobals = ["r"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "3.5,3.5,-3.5,-3.5,0\n3.5,3.5,3.5\n3.5,true\ntrue\n",
                globals: new Dictionary<string, ObservedValue> { ["r"] = ObservedValue.Double(3.5) })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-MIX-MOD",
            FeatureIds = ["SYN-OP-001"],
            ScenarioIds = ["SYN-OP-001:type_combinations"],
            ScenarioKind = ScenarioKind.Normal,
            IncludeVmRoundTrip = true,
            SourceCode = """
                func modulo(a:int, b:double):double { return a % b }
                func moduloAny(a, b) { return a % b }
                r <- 7 % 2.5
                PrintLine($"{r},{7.5 % 2},{-7 % 2.5},{7 % -2.5},{2 % 2.5}")
                PrintLine($"{modulo(7, 2.5)},{moduloAny(7, 2.5)},{moduloAny(7.5, 2)}")
                x <- 7
                x %<- 2.5
                PrintLine($"{x},{r is double}")
                """,
            ObservedGlobals = ["r"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "2,1.5,-2,2,2\n2,2,1.5\n2,true\n",
                globals: new Dictionary<string, ObservedValue> { ["r"] = ObservedValue.Double(2.0) })
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-MIX-LOOP",
            FeatureIds = ["SYN-OP-001"],
            ScenarioIds = ["SYN-OP-001:type_combinations"],
            ScenarioKind = ScenarioKind.Normal,
            IncludeVmRoundTrip = true,
            // 反复调用同一函数，覆盖 VM 编译后的执行路径。
            SourceCode = """
                func step(a:int, b:double):double { return a % b + a / b }
                total <- 0.0
                for i in [1~3000] { total <- total + step(5, 2.0) }
                PrintLine(total.ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "10500\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-MIX-MOD-ZERO",
            FeatureIds = ["SYN-OP-001"],
            ScenarioIds = ["SYN-OP-001:div_mod_zero_negative"],
            ScenarioKind = ScenarioKind.Error,
            IncludeVmRoundTrip = true,
            SourceCode = """
                x <- 7
                y <- 0.0
                PrintLine(x % y)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ZERO_DIVISION_ERROR")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OP-001-MIX-MOD-INT-ZERO",
            FeatureIds = ["SYN-OP-001"],
            ScenarioIds = ["SYN-OP-001:div_mod_zero_negative"],
            ScenarioKind = ScenarioKind.Error,
            IncludeVmRoundTrip = true,
            SourceCode = """
                x <- 7.5
                y <- 0
                PrintLine(x % y)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ZERO_DIVISION_ERROR")
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void IntDoubleArithmetic_PassesAllModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void IntDoubleArithmeticSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
