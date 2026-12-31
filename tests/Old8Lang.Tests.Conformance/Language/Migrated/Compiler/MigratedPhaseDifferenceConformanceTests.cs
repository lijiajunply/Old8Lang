namespace Old8Lang.Tests.Conformance.Language.Migrated.Compiler;

/// <summary>
/// B2 阶段差异跨模式负例静态契约：锁定变量删除、异步块作用域、模块别名裸名、
/// 私有属性访问、词法作用域隔离与顶层未赋值全局读取。
/// </summary>
[Trait("Category", "Conformance")]
public class MigratedPhaseDifferenceConformanceTests
{
    public static IReadOnlyList<ConformanceCase> Cases { get; } =
    [
        new ConformanceCase
        {
            CaseId = "SYN-CTL-002-DEL-LOCKED-BINDING-NEG",
            FeatureIds = ["SYN-CTL-002"],
            ScenarioIds = ["SYN-CTL-002:del_locked_const_builtin_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "del_locked_binding.old8",
            SourceCode = """
                x <- 0
                lock(x)
                del x
                PrintLine("unreachable")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "INVALID_OPERATION_ERROR",
                exceptionTypeName: "InvalidOperationError",
                messageContains: ["不能删除被锁定的变量"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    exceptionTypeName: "InvalidOperationError",
                    messageContains: ["不能删除被锁定的变量"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
                [ExecutionMode.Vm] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "INVALID_OPERATION_ERROR",
                    exceptionTypeName: "InvalidOperationError",
                    messageContains: ["不能删除被锁定的变量"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-001-ASYNC-BRANCH-BLOCK-SCOPE-NEG",
            FeatureIds = ["SYN-CTL-001"],
            ScenarioIds = ["SYN-CTL-001:undeclared_var_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "async_branch_block_scope.old8",
            SourceCode = """
                async func choose(useFast: bool):string {
                    if useFast {
                        result <- "fast"
                    } else {
                        result <- "slow"
                    }
                    return "cond[" + result + "]"
                }
                PrintLine(await choose(true))
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "NAME_ERROR",
                exceptionTypeName: "NameError",
                messageContains: ["result"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "NAME_ERROR",
                    exceptionTypeName: "NameError",
                    messageContains: ["result"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-001-ALIAS-BARE-NAME-LEAK-NEG",
            FeatureIds = ["SYN-MOD-001"],
            ScenarioIds = ["SYN-MOD-001:scope_isolation"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "main.old8",
            SupportFiles = new Dictionary<string, string>
            {
                ["mod.old8"] = "base <- 41\nother <- 7\n"
            },
            SourceCode = """
                import "./mod.old8" as m
                PrintLine(base)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "NAME_ERROR",
                exceptionTypeName: "NameError",
                messageContains: ["base"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "NAME_ERROR",
                    exceptionTypeName: "NameError",
                    messageContains: ["base"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-PRIVATE-GETTER-PHASE-DIFF",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal"],
            ScenarioKind = ScenarioKind.Normal,
            FileName = "private_getter.old8",
            SourceCode = """
                class C {
                    public x:int { private get; set; }
                    public func init() { this.x <- 3 }
                }
                c <- C()
                try { PrintLine(c.x.ToStr()); PrintLine("read-ok") } catch e { PrintLine("read=" + e.Type) }
                c.x <- 4
                PrintLine("write-ok")
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "read=AccessViolationError\nwrite-ok\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "ACCESS_VIOLATION_ERROR",
                    exceptionTypeName: "AccessViolationError",
                    messageContains: ["private"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-CALLER-LOCAL-LEXICAL-ISOLATION",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:normal"],
            ScenarioKind = ScenarioKind.Normal,
            FileName = "caller_local_lexical.old8",
            SourceCode = """
                func f() {
                    return y
                }
                func g() {
                    y <- 5
                    return f()
                }
                try {
                    PrintLine(g())
                } catch e {
                    PrintLine(e.ErrorCode)
                }
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "NAME_ERROR\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "NAME_ERROR",
                    exceptionTypeName: "NameError",
                    messageContains: ["y"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-STATIC-METHOD-LEXICAL-ISOLATION",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal"],
            ScenarioKind = ScenarioKind.Normal,
            FileName = "static_method_lexical.old8",
            SourceCode = """
                class S {
                    public static func f():int {
                        return z
                    }
                    public static func g():int {
                        z <- 1
                        return S.f()
                    }
                }
                try {
                    PrintLine(S.g())
                } catch e {
                    PrintLine(e.ErrorCode)
                }
                """,
            CommonExpectation = ModeExpectation.Success(stdout: "NAME_ERROR\n"),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    errorCode: "NAME_ERROR",
                    exceptionTypeName: "NameError",
                    messageContains: ["z"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-MOD-005-UNKNOWN-TYPE-ANNOTATION-NEG",
            FeatureIds = ["SYN-MOD-005"],
            ScenarioIds = ["SYN-MOD-005:type_mismatch_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "unknown_type_annotation.old8",
            SourceCode = """
                y:NonExistentType <- 1
                PrintLine("accepted")
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["NonExistentType", "类型不匹配"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-FN-001-EXTRA-POSITIONAL-ARGUMENT-NEG",
            FeatureIds = ["SYN-FN-001"],
            ScenarioIds = ["SYN-FN-001:missing_extra_duplicate_arg_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "extra_positional_argument.old8",
            SourceCode = """
                func f(a:int):int {
                    return a
                }
                f(1, 2)
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "ARGUMENT_ERROR",
                exceptionTypeName: "ArgumentError",
                messageContains: ["参数", "2"]),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectError(
                    stage: ExecutionStage.Compile,
                    exceptionTypeName: "ArgumentError",
                    messageContains: ["参数", "2"],
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
            }
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-001-CONST-REASSIGN-NEG",
            FeatureIds = ["SYN-CTL-001"],
            ScenarioIds = ["SYN-CTL-001:const_readonly_negative"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "const_reassign_negative.old8",
            SourceCode = """
                ro : const <- 1;
                ro <- 2
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["不能修改 const 变量"])
        },
        new ConformanceCase
        {
            CaseId = "SYN-CTL-001-NON-BOOLEAN-IF-NEG",
            FeatureIds = ["SYN-CTL-001"],
            ScenarioIds = ["SYN-CTL-001:normal"],
            ScenarioKind = ScenarioKind.Error,
            FileName = "non_boolean_if.old8",
            SourceCode = """
                if 1 {
                    PrintLine("truthy")
                }
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "TYPE_ERROR",
                exceptionTypeName: "TypeError",
                messageContains: ["布尔"])
        }
    ];

    public static IEnumerable<object[]> CaseData() => ConformanceHarness.CaseRows(Cases);

    [Theory]
    [MemberData(nameof(CaseData))]
    public void PhaseDifferenceNegativeCase_HasPreciseExpectation(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        ConformanceHarness.Verify(caseDef);
    }

    [Fact]
    public void PhaseDifferenceNegativeSuite_ValidatesAgainstCatalog()
    {
        Assert.Empty(CaseValidator.ValidateSuite(Cases, CatalogRegistry.Default));
    }
}
