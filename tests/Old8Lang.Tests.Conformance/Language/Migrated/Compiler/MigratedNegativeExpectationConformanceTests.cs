namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// 原笼统异常盲测负例的静态契约升级：精确阶段/错误码/异常类型/消息片段，
/// IL/VM 阶段差异显式挂 ModeOverrides 并绑定 MODE_SUPPORT 文档锚点。
/// </summary>
[Trait("Category", "Conformance")]
public class MigratedNegativeExpectationConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-BUILTIN-SHADOW-NEG",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:lexical_shadow_builtin"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "builtin_shadow_negative.old8",
            SourceCode = """
                func shadowLocal() -> int {
                    double <- 3
                    return double(5)
                }
                PrintLine(shadowLocal().ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["double"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Interpreter] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "INVALID_OPERATION_ERROR",
                    exceptionTypeName: "InvalidOperationError",
                    messageContains: ["double", "不可调用"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-002-SCOPE-EXT-UNIMPORTED-NEG",
            FeatureIds = ["SYN-FN-002"],
            ScenarioIds = ["SYN-FN-002:scope_extension_unimported_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "scope_extension_unimported.old8",
            SourceCode = """
                PrintLine(4.Let((x) -> x + 1).ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ATTRIBUTE_ERROR",
                exceptionTypeName: "AttributeError",
                messageContains: ["Let"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "METHOD_NOT_FOUND_ERROR",
                    exceptionTypeName: "MethodNotFoundError",
                    messageContains: ["Let"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-NESTED-COLLECTION-TYPE-NEG",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:type_mismatch_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "nested_collection_type_negative.old8",
            SourceCode = """
                nested: list<list<int>> <- {{1, 2}, {3, "bad"}}
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["类型不匹配"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "CompilerException",
                    messageContains: ["类型不匹配"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-001-BLOCK-SCOPE-LEAK-NEG",
            FeatureIds = ["SYN-CTL-001"],
            ScenarioIds = ["SYN-CTL-001:undeclared_var_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "block_scope_leak_negative.old8",
            SourceCode = """
                if true { innerVar <- "in" }
                PrintLine(innerVar)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "NAME_ERROR",
                exceptionTypeName: "NameError",
                messageContains: ["innerVar"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "CompilerException",
                    messageContains: ["未声明", "innerVar"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-001-UNASSIGNED-GLOBAL-NEG",
            FeatureIds = ["SYN-CTL-001"],
            ScenarioIds = ["SYN-CTL-001:undeclared_var_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "unassigned_global_negative.old8",
            SourceCode = """
                PrintLine(x)
                x <- 5
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "NAME_ERROR",
                exceptionTypeName: "NameError",
                messageContains: ["x"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "CompilerException",
                    messageContains: ["'x'"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void MigratedNegativeCase_HasPreciseExpectation(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void MigratedNegativeSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
