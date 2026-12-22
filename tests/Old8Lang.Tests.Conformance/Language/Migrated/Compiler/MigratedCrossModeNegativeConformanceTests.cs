namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// B1 跨模式负例静态契约：外部互操作缺失、循环导入、命名参数重复、
/// 可空赋值、空序列随机、空接收者写入、泛型约束/推断与泛型静态成员拒绝。
/// </summary>
[Trait("Category", "Conformance")]
public class MigratedCrossModeNegativeConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-MOD-002-MISSING-NATIVE-ASSEMBLY",
            FeatureIds = ["SYN-MOD-002"],
            ScenarioIds = ["SYN-MOD-002:missing_assembly_or_method_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "missing_native_assembly.old8",
            SourceCode = """
                extern "NoSuchAssembly.dll" GhostLib Nope ghost
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "IMPORT_ERROR",
                exceptionTypeName: "ImportError",
                messageContains: ["NoSuchAssembly.dll"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "IMPORT_ERROR",
                    exceptionTypeName: "ImportError",
                    messageContains: ["NoSuchAssembly.dll"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "IO_ERROR",
                    exceptionTypeName: "IOError",
                    messageContains: ["NoSuchAssembly.dll"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#12-外部互操作")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-001-CIRCULAR-IMPORT",
            FeatureIds = ["SYN-MOD-001"],
            ScenarioIds = ["SYN-MOD-001:missing_module_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "main.old8",
            SourceCode = """
                import "a"
                PrintLine(getA())
                """,
            SupportFiles = new Dictionary<string, string>
            {
                ["a.old8"] = "import \"b\"\nfunc getA() -> int {\n    return 5\n}\n",
                ["b.old8"] = "import \"a\"\nfunc getB() -> int {\n    return 15\n}\n"
            },
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "IMPORT_ERROR",
                exceptionTypeName: "ImportError",
                messageContains: ["循环依赖"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "IMPORT_ERROR",
                    exceptionTypeName: "ImportError",
                    messageContains: ["循环依赖"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-DUPLICATE-NAMED-ARGUMENT",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:missing_extra_duplicate_arg_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "duplicate_named_argument.old8",
            SourceCode = """
                func f(a: 1, b: 2) -> int { return a + b }
                f(a: 1, a: 2, b: 3)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ARGUMENT_ERROR",
                exceptionTypeName: "ArgumentError",
                messageContains: ["命名参数 'a' 重复指定"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "ArgumentError",
                    messageContains: ["命名参数 'a' 重复指定"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-NONNULL-NULL-ASSIGN",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:type_mismatch_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "nonnull_null_assign.old8",
            SourceCode = """
                n:int <- null
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["类型不匹配"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-NULLABLE-WRONG-TYPE",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:type_mismatch_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "nullable_wrong_type.old8",
            SourceCode = """
                bad:int? <- "text"
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["类型不匹配"])
        },
        new ConformanceCase
        {
            CaseId = "API-LAZY-EMPTY-RANDOM-NEG",
            ApiIds = ["API-INS-425"],
            ScenarioIds = ["API-INS-425:empty_lazy_random_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "lazy_empty_random.old8",
            SourceCode = """
                empty <- {}
                PrintLine(empty.AsLazy().Random().ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                exceptionTypeName: "InvalidOperationError",
                messageContains: ["无法对空序列"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-NULL-RECEIVER-MEMBER-WRITE",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioIds = ["SYN-CTL-002:del_locked_const_builtin_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "null_receiver_member_write.old8",
            SourceCode = """
                class P {
                    name <- ""
                }
                person <- P()
                func readPerson() -> object {
                    return person
                }
                person <- null
                readPerson().name <- "Bob"
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "NULL_REFERENCE_ERROR",
                exceptionTypeName: "NullReferenceError",
                messageContains: ["name"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-005-STRUCT-CONSTRAINT-NEG",
            FeatureIds = ["SYN-FN-005"],
            ScenarioIds = ["SYN-FN-005:constraint_satisfaction_and_failure"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "struct_constraint_negative.old8",
            SourceCode = """
                func hold<T>(v:T) -> T where T: struct {
                    z:T <- v
                    return z
                }
                PrintLine(hold<string>("bad"))
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["struct"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    exceptionTypeName: "TypeError",
                    messageContains: ["struct"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-005-GENERIC-FORWARD-INFERENCE-NEG",
            FeatureIds = ["SYN-FN-005"],
            ScenarioIds = ["SYN-FN-005:constraint_satisfaction_and_failure"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "generic_forward_inference_negative.old8",
            SourceCode = """
                func MapList<T, U>(items:list<T>, selector:function<T, U>) -> list<U> {
                    out <- {}
                    for item in items { out.Add(selector(item)) }
                    return out
                }
                func ForwardDyn(items, fn) {
                    return MapList(items, fn)
                }
                nums:list<int> <- {1, 2, 3}
                PrintLine(ForwardDyn(nums, (x) -> x + 1))
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                exceptionTypeName: "InvalidOperationError",
                messageContains: ["无法推断泛型函数"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    exceptionTypeName: "TypeError",
                    messageContains: ["无法推断泛型函数"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    exceptionTypeName: "InvalidOperationError",
                    messageContains: ["无法推断泛型函数"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-BARE-STATIC-CONSTRAINT-NEG",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:constraint_failure_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "bare_generic_static_constraint.old8",
            SourceCode = """
                class Num<T> where T : struct {
                    public static func bump() -> int {
                        return 1
                    }
                }
                PrintLine(Num.bump())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["默认 object 特化"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "TYPE_ERROR",
                    exceptionTypeName: "TypeError",
                    messageContains: ["默认 object 特化"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void CrossModeNegativeCase_HasPreciseExpectation(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void CrossModeNegativeSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
