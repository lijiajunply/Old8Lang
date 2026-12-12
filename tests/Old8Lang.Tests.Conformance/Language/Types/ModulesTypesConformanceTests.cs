using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Syntax;

/// <summary>
/// 模块导入、extern、类型注解与显式转换语法族（SYN-MOD-001..006）公共行为契约。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public class ModulesTypesConformanceTests
{
    private static string NativeLibcName =>
        OperatingSystem.IsWindows() ? "msvcrt.dll" :
        OperatingSystem.IsMacOS() ? "libc.dylib" : "libc.so.6";

    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-MOD-001-N1",
            FeatureIds = ["SYN-MOD-001"],
            ScenarioIds = ["SYN-MOD-001:normal", "SYN-MOD-001:stdlib_and_file_import", "SYN-MOD-001:alias_and_selective_import"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                import "./modhelper.old8"
                import { helpDouble } from "./modhelper.old8"
                import Math
                import "Csv" as csv
                a <- helpDouble(5)
                b <- Math.Factorial(5)
                parts <- csv.ParseCsvLine("p,q,r")
                second <- helpDouble(2)
                PrintLine($"{a},{b},{parts.Length},{second}")
                """,
            SupportFiles = new Dictionary<string, string>
            {
                ["modhelper.old8"] = """
                    func helpDouble(x:int) -> int { return x * 2 }
                    helpValue <- 21
                    """
            },
            ObservedGlobals = ["a", "second"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "10,120,3,4\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.Int(10),
                    ["second"] = ObservedValue.Int(4)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-001-E1",
            FeatureIds = ["SYN-MOD-001"],
            ScenarioIds = ["SYN-MOD-001:missing_module_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                import "./missing_module.old8"
                PrintLine("after")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "IMPORT_ERROR",
                messageContains: ["missing_module"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "IMPORT_ERROR",
                    messageContains: ["missing_module"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-002-N1",
            FeatureIds = ["SYN-MOD-002"],
            ScenarioIds = ["SYN-MOD-002:normal", "SYN-MOD-002:single_selective_wildcard_alias"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                extern "Old8LangLib" MathLib Sqrt csqrt
                extern "Old8LangLib" MathLib { Factorial }
                extern "C#:System" Math {
                    func Pow(x:double, y:double) -> double as Power,
                    func Sqrt(x:double) -> double as Sq
                }
                a <- csqrt(25.0)
                b <- Factorial(5)
                c <- Power(2.0, 8.0)
                d <- Sq(81.0)
                PrintLine($"{a},{b},{c},{d}")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "5,120,256,9\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-002-E1",
            FeatureIds = ["SYN-MOD-002"],
            ScenarioIds = ["SYN-MOD-002:missing_assembly_or_method_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                extern "NoSuchAssembly.dll" GhostLib Nope ghost
                PrintLine("after")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "IMPORT_ERROR",
                messageContains: ["NoSuchAssembly"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "IMPORT_ERROR",
                    messageContains: ["NoSuchAssembly"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "IO_ERROR",
                    messageContains: ["NoSuchAssembly"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#12-外部互操作")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-003-N1",
            FeatureIds = ["SYN-MOD-003"],
            ScenarioIds = ["SYN-MOD-003:normal", "SYN-MOD-003:calling_conventions", "SYN-MOD-003:block_and_alias", "SYN-MOD-003:platform_env_dependent"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = $$"""
                extern "{{NativeLibcName}}" func abs(x:int) -> int as cabs
                extern "{{NativeLibcName}}" cdecl {
                    func abs(x:int) -> int as cabs2
                }
                a <- cabs(-5)
                b <- cabs2(-9)
                PrintLine($"{a},{b}")
                """,
            EnvironmentDependencies = ["native_c_abi"],
            CommonExpectation = ModeExpectation.Success(stdout: "5,9\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-003-E1",
            FeatureIds = ["SYN-MOD-003"],
            ScenarioIds = ["SYN-MOD-003:missing_dll_or_symbol_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = $"""
                extern "{NativeLibcName}" func definitely_not_a_symbol_98765() -> int
                x <- definitely_not_a_symbol_98765()
                PrintLine(x)
                """,
            EnvironmentDependencies = ["native_c_abi"],
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                messageContains: ["definitely_not_a_symbol_98765"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "RUNTIME_ERROR",
                    messageContains: ["definitely_not_a_symbol_98765"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#12-外部互操作"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "METHOD_NOT_FOUND_ERROR",
                    messageContains: ["definitely_not_a_symbol_98765"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#12-外部互操作")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-004-N1",
            FeatureIds = ["SYN-MOD-004"],
            ScenarioIds = ["SYN-MOD-004:normal_when_env_ready", "SYN-MOD-004:il_explicit_rejection"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                extern "pymodule:math" {
                    func sqrt(x:double) -> double
                }
                a <- sqrt(9.0)
                PrintLine(a)
                """,
            EnvironmentDependencies = ["python_runtime"],
            CommonExpectation = ModeExpectation.Success(stdout: "3\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["不支持 IL 模式"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#12-外部互操作")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-N1",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:normal", "SYN-MOD-005:nullable_value_and_ref_null_contract", "SYN-MOD-005:union_and_intersection_null_contract", "SYN-MOD-005:generic_collection_element_check"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                a:int <- 1
                b:int? <- null
                c:string? <- "x"
                d:int|string <- "u"
                e:int|string <- 3
                f:int|string <- null
                items:list<int> <- {1, 2, 3}
                m:dict<string, int> <- {"a": 1, "b": 2}
                func describe(x:int|string) -> string { return x.ToStr() }
                mv <- m["a"]
                j1 <- describe(7)
                j2 <- describe("z")
                PrintLine($"{a},{b},{c},{d},{e},{f},{items.Count()},{mv},{j1},{j2}")
                """,
            ObservedGlobals = ["a", "b", "d", "items"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "1,null,x,u,3,null,3,1,7,z\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["a"] = ObservedValue.Int(1),
                    ["b"] = ObservedValue.Null(),
                    ["d"] = ObservedValue.String("u"),
                    ["items"] = ObservedValue.List(ObservedValue.Int(1), ObservedValue.Int(2), ObservedValue.Int(3))
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-E1",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:generic_collection_element_check"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                items:list<int> <- {1, "x", 3}
                PrintLine(items.Count())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["列表元素类型不匹配"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "CompilerException",
                    messageContains: ["列表元素类型不匹配"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    exceptionTypeName: "VmException",
                    messageContains: ["类型不匹配"],
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-006-N1",
            FeatureIds = ["SYN-MOD-006"],
            ScenarioIds = ["SYN-MOD-006:normal", "SYN-MOD-006:primitive_conversions", "SYN-MOD-006:dict_to_class_conversion", "SYN-MOD-006:precedence_between_mul_and_add"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Point {
                    public x:int <- 0
                    public y:int <- 0
                }
                a <- 123
                b <- a as double
                c <- b as string
                d <- "42" as int
                e <- true as string
                fields <- {"x": 7, "y": 8}
                p <- fields as Point
                prec <- 2 + 3 as double
                r <- 2 * 3 as string
                px <- p.x
                py <- p.y
                PrintLine($"{b},{c},{d},{e},{px},{py},{prec},{r}")
                """,
            ObservedGlobals = ["d", "px", "py"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "123,123,42,True,7,8,5,6\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["d"] = ObservedValue.Int(42),
                    ["px"] = ObservedValue.Int(7),
                    ["py"] = ObservedValue.Int(8)
                })
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-006-E1",
            FeatureIds = ["SYN-MOD-006"],
            ScenarioIds = ["SYN-MOD-006:invalid_conversion_negative"],
            ScenarioKind = ScenarioKind.Error,
            SourceCode = """
                x <- "abc" as int
                PrintLine(x)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "FORMAT_ERROR",
                messageContains: ["abc"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "CAST_ERROR",
                    messageContains: ["abc"],
                    differenceDocAnchor: "changes/2026-12-08-测试体系重构方案/test.md")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-001-N2",
            FeatureIds = ["SYN-MOD-001"],
            ScenarioKind = ScenarioKind.SideEffect,
            ScenarioIds = ["SYN-MOD-001:nested_and_repeated_import_idempotent"],
            SourceCode = """
                import "./a.old8"
                import "./modprint.old8"
                import "./modprint.old8"
                PrintLine(af(2).ToStr())
                PrintLine("main")
                """,
            SupportFiles = new Dictionary<string, string>
            {
                ["a.old8"] = """
                    import "./b.old8"
                    func af(x:int) -> int { return bf(x) + 1 }
                    """,
                ["b.old8"] = """
                    func bf(x:int) -> int { return x * 10 }
                    """,
                ["modprint.old8"] = """
                    PrintLine("loaded")
                    """
            },
            CommonExpectation = ModeExpectation.Success(stdout: "loaded\n21\nmain\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // IL 对重复 import 不幂等，模块体被执行两次。
                [ExecutionMode.Il] = ModeExpectation.Success(
                    stdout: "loaded\nloaded\n21\nmain\n",
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-002-N2",
            FeatureIds = ["SYN-MOD-002"],
            ScenarioKind = ScenarioKind.Normal,
            ScenarioIds = ["SYN-MOD-002:single_selective_wildcard_alias"],
            SourceCode = """
                extern "Old8LangLib" MathLib *
                PrintLine(Sqrt(16.0).ToStr())
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "4\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-002-E2",
            FeatureIds = ["SYN-MOD-002"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-MOD-002:missing_assembly_or_method_negative"],
            SourceCode = """
                extern "Old8LangLib" MathLib NoSuchFn fnx
                y <- fnx(1)
                PrintLine(y.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                messageContains: ["NoSuchFn", "MathLib"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // IL 在编译期解析托管库方法。
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    messageContains: ["NoSuchFn", "MathLib"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#12-外部互操作"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    errorCode: "METHOD_NOT_FOUND_ERROR",
                    messageContains: ["NoSuchFn"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#12-外部互操作")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-E2",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioKind = ScenarioKind.Error,
            ScenarioIds = ["SYN-MOD-005:type_mismatch_negative"],
            SourceCode = """
                x:int <- "s"
                PrintLine(x.ToStr())
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                messageContains: ["类型不匹配"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                // VM 以 VmException 报告赋值类型不符，不带语言错误码。
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Execute,
                    exceptionTypeName: "VmException",
                    messageContains: ["类型不匹配"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
    ];

    /// <summary>
    /// 环境门控用例（如 Python 运行时）不进入默认 Theory；缺失环境时列入 test.md 的未执行清单。
    /// </summary>
    public static IReadOnlyList<ConformanceCase> ExecutableCases { get; } =
        Cases.Where(c => c.EnvironmentDependencies.All(d => DefaultEnvironmentProbe.Instance.IsAvailable(d)))
            .ToList();

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(ExecutableCases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void ModuleTypeContract_PassesThreeModes(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void EnvironmentGatedCases_DeclareDependenciesAndRejections()
    {
        var pythonCase = Assert.Single(Cases.Where(c => c.FeatureIds.Contains("SYN-MOD-004")));
        Assert.Contains("python_runtime", pythonCase.EnvironmentDependencies);
        Assert.True(pythonCase.ModeOverrides.ContainsKey(ExecutionMode.Il));
        Assert.All(Cases.Where(c => c.EnvironmentDependencies.Count > 0),
            c => Assert.NotEmpty(c.EnvironmentDependencies));
    }

    [Fact]
    public void ModuleTypeSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
