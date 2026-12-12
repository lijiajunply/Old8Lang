using Old8Lang.Tests.TestInfrastructure;

namespace Old8Lang.Tests.Conformance.Pilot;

/// <summary>
/// P1 阶段代表试点用例：覆盖正常算术、集合边界、短路副作用、参数命名、模块导入、
/// 明确语言错误、既定溢出差异、错误时点差异、环境依赖、分级门禁与子进程超时隔离。
/// 对照 CrossModeGrammarMatrixTests 与 StandardLibraryCrossModeImportTests 保留全部有效断言，不删除旧用例。
/// </summary>
[Collection("Sequential")]
[Trait("Category", "Conformance")]
[Trait("Phase", "P1Pilot")]
public class P1PilotConformanceTests
{
    private static readonly ConformanceCase Pilot01Arithmetic = new()
    {
        CaseId = "P1-SYN-ARITH-001",
        FeatureIds = ["SYN-OP-001"],
        ScenarioKind = ScenarioKind.Normal,
        IncludeVmRoundTrip = true,
        SourceCode = """
            a <- 2 + 3 * 4
            b <- (2 + 3) * 4
            c <- 7 / 3
            d <- 7 % 3
            e <- 2.0 ^ 3
            f <- -5
            PrintLine($"a={a},b={b},c={c},d={d},e={e},f={f}")
            """,
        ObservedGlobals = ["a", "b", "c", "d", "e", "f"],
        CommonExpectation = ModeExpectation.Success(
            stdout: "a=14,b=20,c=2,d=1,e=8,f=-5\n",
            globals: new Dictionary<string, ObservedValue>
            {
                ["a"] = ObservedValue.Int(14),
                ["b"] = ObservedValue.Int(20),
                ["c"] = ObservedValue.Int(2),
                ["d"] = ObservedValue.Int(1),
                ["e"] = ObservedValue.Double(8.0),
                ["f"] = ObservedValue.Int(-5)
            })
    };

    private static readonly ConformanceCase Pilot02Collections = new()
    {
        CaseId = "P1-SYN-COL-001",
        FeatureIds = ["SYN-COL-001", "SYN-OP-008"],
        ScenarioKind = ScenarioKind.Boundary,
        IncludeVmRoundTrip = true,
        SourceCode = """
            emptyArr <- []
            singleArr <- [42]
            arr <- [10, 20, 30]
            lastElem <- arr[-1]

            lst <- {1, 2}
            lst.Add(3)
            lstLen <- lst.Count()

            dict <- {"a": 1, "b": 2}
            dict["c"] <- 3
            valB <- dict["b"]

            tup <- (7, "ok", true)
            tup0 <- tup[0]
            tup1 <- tup[1]

            PrintLine($"{emptyArr.Length}|{singleArr[0]}|{lastElem}|{lstLen}|{valB}|{tup0}|{tup1}")
            """,
        ObservedGlobals = ["emptyArr", "singleArr", "lastElem", "lst", "lstLen", "valB", "tup0", "tup1"],
        CommonExpectation = ModeExpectation.Success(
            stdout: "0|42|30|3|2|7|ok\n",
            globals: new Dictionary<string, ObservedValue>
            {
                ["emptyArr"] = ObservedValue.Array(),
                ["singleArr"] = ObservedValue.Array(ObservedValue.Int(42)),
                ["lastElem"] = ObservedValue.Int(30),
                ["lst"] = ObservedValue.List(ObservedValue.Int(1), ObservedValue.Int(2), ObservedValue.Int(3)),
                ["lstLen"] = ObservedValue.Int(3),
                ["valB"] = ObservedValue.Int(2),
                ["tup0"] = ObservedValue.Int(7),
                ["tup1"] = ObservedValue.String("ok")
            })
    };

    private static readonly ConformanceCase Pilot03ShortCircuitSideEffect = new()
    {
        CaseId = "P1-SYN-SHORTCIRCUIT-001",
        FeatureIds = ["SYN-OP-003", "SYN-OP-006"],
        ScenarioKind = ScenarioKind.SideEffect,
        SourceCode = """
            trace <- ""
            calls <- 0

            func probe(tag: string, result: bool) -> bool {
                calls <- calls + 1
                trace <- trace + tag + ";"
                return result
            }

            func fallbackVal(tag: string) -> string {
                calls <- calls + 1
                trace <- trace + tag + ";"
                return "fb"
            }

            r1 <- false && probe("A", true)
            r2 <- true || probe("B", false)
            r3 <- true && probe("C", true)
            r4 <- false || probe("D", true)

            present <- "ok"
            missing <- null
            c1 <- present ?? fallbackVal("E")
            c2 <- missing ?? fallbackVal("F")

            PrintLine($"{calls}|{trace}|{c1}|{c2}")
            """,
        ObservedGlobals = ["calls", "trace", "r1", "r2", "r3", "r4", "c1", "c2"],
        CommonExpectation = ModeExpectation.Success(
            stdout: "3|C;D;F;|ok|fb\n",
            globals: new Dictionary<string, ObservedValue>
            {
                ["calls"] = ObservedValue.Int(3),
                ["trace"] = ObservedValue.String("C;D;F;"),
                ["r1"] = ObservedValue.Bool(false),
                ["r2"] = ObservedValue.Bool(true),
                ["r3"] = ObservedValue.Bool(true),
                ["r4"] = ObservedValue.Bool(true),
                ["c1"] = ObservedValue.String("ok"),
                ["c2"] = ObservedValue.String("fb")
            })
    };

    private static readonly ConformanceCase Pilot04NamedAndDefaultParams = new()
    {
        CaseId = "P1-SYN-PARAMS-001",
        FeatureIds = ["SYN-FN-001"],
        ApiIds = ["API-MOD-091"],
        ScenarioKind = ScenarioKind.Normal,
        SourceCode = """
            import "Math"

            func formatTag(prefix: string, code: 100, suffix: "end") -> string {
                return $"{prefix}-{code}-{suffix}"
            }

            u1 <- formatTag("A")
            u2 <- formatTag(suffix: "tail", prefix: "B", code: 7)
            m1 <- Math.Pow(baseValue: 2, exponent: 3)
            m2 <- Math.Pow(exponent: 2, baseValue: 3)

            PrintLine($"{u1}|{u2}|{m1}|{m2}")
            """,
        ObservedGlobals = ["u1", "u2", "m1", "m2"],
        CommonExpectation = ModeExpectation.Success(
            stdout: "A-100-end|B-7-tail|8|9\n",
            globals: new Dictionary<string, ObservedValue>
            {
                ["u1"] = ObservedValue.String("A-100-end"),
                ["u2"] = ObservedValue.String("B-7-tail"),
                ["m1"] = ObservedValue.Double(8.0),
                ["m2"] = ObservedValue.Double(9.0)
            })
    };

    private static readonly ConformanceCase Pilot05StandardLibraryImports = new()
    {
        CaseId = "P1-API-IMPORT-001",
        FeatureIds = ["SYN-MOD-001"],
        ApiIds = ["API-MOD-099", "API-MOD-091", "API-MOD-127", "API-MOD-128"],
        ScenarioKind = ScenarioKind.Normal,
        IncludeVmRoundTrip = true,
        SourceCode = """
            import "Crypto" as c
            import { Sqrt, Pow as power } from "Math"
            import "Vector"

            func roundTrip(s: string) -> string {
                return c.XorDecrypt(c.XorEncrypt(s, "k"), "k")
            }

            decrypted <- roundTrip("old8")
            rootVal <- Sqrt(16)
            powVal <- power(2, 4)
            v <- Vector.Vector2(3.0, 4.0)
            vx <- v.X
            vy <- v.Y

            PrintLine($"{decrypted}|{rootVal}|{powVal}|{vx}|{vy}")
            """,
        ObservedGlobals = ["decrypted", "rootVal", "powVal", "vx", "vy"],
        CommonExpectation = ModeExpectation.Success(
            stdout: "old8|4|16|3|4\n",
            globals: new Dictionary<string, ObservedValue>
            {
                ["decrypted"] = ObservedValue.String("old8"),
                ["rootVal"] = ObservedValue.Double(4.0),
                ["powVal"] = ObservedValue.Double(16.0),
                ["vx"] = ObservedValue.Double(3.0),
                ["vy"] = ObservedValue.Double(4.0)
            })
    };

    private static readonly ConformanceCase Pilot06ZeroDivisionError = new()
    {
        CaseId = "P1-ERR-ZERODIV-001",
        FeatureIds = ["SYN-OP-001"],
        ScenarioKind = ScenarioKind.Error,
        SourceCode = """
            x <- 10
            y <- 0
            z <- x / y
            PrintLine(z)
            """,
        CommonExpectation = ModeExpectation.ExpectError(
            stage: ExecutionStage.Execute,
            errorCode: "ZERO_DIVISION_ERROR")
    };

    private static readonly ConformanceCase Pilot07DictionaryMissingKeyError = new()
    {
        CaseId = "P1-ERR-DICTKEY-001",
        FeatureIds = ["SYN-COL-001", "SYN-OP-008"],
        ScenarioKind = ScenarioKind.Error,
        SourceCode = """
            d <- {"a": 1}
            v <- d["missing"]
            PrintLine(v)
            """,
        CommonExpectation = ModeExpectation.ExpectError(
            stage: ExecutionStage.Execute,
            errorCode: "KEY_ERROR")
    };

    private static readonly ConformanceCase Pilot08DocumentedIntOverflowDifference = new()
    {
        CaseId = "P1-DIFF-INTOVERFLOW-001",
        FeatureIds = ["SYN-OP-001"],
        ScenarioKind = ScenarioKind.Difference,
        SourceCode = """
            a <- 2147483647
            b <- 2147483646
            r <- a + b
            PrintLine(r)
            """,
        ObservedGlobals = ["r"],
        CommonExpectation = ModeExpectation.Success(
            stdout: "4294967293\n",
            globals: new Dictionary<string, ObservedValue>
            {
                ["r"] = ObservedValue.Double(4294967293.0)
            }),
        ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
        {
            [ExecutionMode.Il] = ModeExpectation.Success(
                stdout: "-3\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r"] = ObservedValue.Int(-3)
                },
                differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制"),
            [ExecutionMode.Vm] = ModeExpectation.Success(
                stdout: "4294967293\n",
                globals: new Dictionary<string, ObservedValue>
                {
                    ["r"] = ObservedValue.Int(4294967293)
                },
                differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
        }
    };

    private static readonly ConformanceCase Pilot09DocumentedErrorTimingDifference = new()
    {
        CaseId = "P1-DIFF-ERRTIMING-001",
        FeatureIds = ["SYN-CTL-001"],
        ScenarioKind = ScenarioKind.Difference,
        SourceCode = """
            x <- undeclared_symbol_p1
            PrintLine(x)
            """,
        CommonExpectation = ModeExpectation.ExpectError(
            stage: ExecutionStage.Execute,
            messageContains: ["undeclared_symbol_p1"]),
        ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
        {
            [ExecutionMode.Il] = ModeExpectation.ExpectError(
                stage: ExecutionStage.Compile,
                messageContains: ["undeclared_symbol_p1"],
                differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制")
        }
    };

    private static readonly ConformanceCase Pilot10TempFilesystemSideEffect = new()
    {
        CaseId = "P1-ENV-FILESYSTEM-001",
        FeatureIds = ["SYN-MOD-001"],
        ApiIds = ["API-MOD-013", "API-MOD-015"],
        ScenarioKind = ScenarioKind.Environment,
        EnvironmentDependencies = ["temp_filesystem"],
        SourceCode = """
            import "File"

            path <- "{{TEMP_DIR}}/pilot_output.txt"
            File.FileWrite(path, "hello-conformance")
            content <- File.FileRead(path)
            PrintLine(content)
            """,
        ObservedGlobals = ["content"],
        ObservedFiles = ["pilot_output.txt"],
        CommonExpectation = ModeExpectation.Success(
            stdout: "hello-conformance\n",
            globals: new Dictionary<string, ObservedValue>
            {
                ["content"] = ObservedValue.String("hello-conformance")
            },
            files: new Dictionary<string, string>
            {
                ["pilot_output.txt"] = "hello-conformance"
            })
    };

    private static readonly ConformanceCase Pilot11StagedGateValidProgram = new()
    {
        CaseId = "P1-GATE-STAGED-001",
        FeatureIds = ["SYN-CTL-003", "SYN-CTL-004"],
        ScenarioKind = ScenarioKind.Normal,
        Policy = ExecutionPolicy.StagedGate,
        SourceCode = """
            total <- 0
            for i <- 1, i <= 5, i++ {
                if i % 2 == 1 {
                    total <- total + i
                }
            }
            PrintLine(total)
            """,
        ObservedGlobals = ["total"],
        CommonExpectation = ModeExpectation.Success(
            stdout: "9\n",
            globals: new Dictionary<string, ObservedValue>
            {
                ["total"] = ObservedValue.Int(9)
            })
    };

    private static IReadOnlyList<ConformanceCase> AllDeterministicPilotCases =>
    [
        Pilot01Arithmetic,
        Pilot02Collections,
        Pilot03ShortCircuitSideEffect,
        Pilot04NamedAndDefaultParams,
        Pilot05StandardLibraryImports,
        Pilot06ZeroDivisionError,
        Pilot07DictionaryMissingKeyError,
        Pilot08DocumentedIntOverflowDifference,
        Pilot09DocumentedErrorTimingDifference,
        Pilot10TempFilesystemSideEffect,
        Pilot11StagedGateValidProgram
    ];

    public static IEnumerable<object[]> DeterministicPilotCaseData()
    {
        foreach (var c in AllDeterministicPilotCases)
        {
            yield return [c.CaseId, c];
        }
    }

    [Theory]
    [MemberData(nameof(DeterministicPilotCaseData))]
    public void PilotCase_PassesThreeModeContract(string caseId, ConformanceCase caseDef)
    {
        Assert.Equal(caseId, caseDef.CaseId);
        var report = ConformanceRunner.Default.Run(caseDef);
        ConformanceAssert.Pass(report);

        // 证明三端均真实执行且每个模式使用独立临时工作区并已完成清理
        var executedModes = report.ModeResults.Select(r => r.Mode).ToArray();
        Assert.Contains(ExecutionMode.Interpreter, executedModes);
        Assert.Contains(ExecutionMode.Il, executedModes);
        Assert.Contains(ExecutionMode.Vm, executedModes);
        if (caseDef.IncludeVmRoundTrip)
        {
            Assert.Contains(ExecutionMode.VmRoundTrip, executedModes);
        }

        var distinctTempDirs = report.ModeResults
            .Select(r => r.Execution.TempDirectoryPath)
            .Where(p => !string.IsNullOrEmpty(p))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(report.ModeResults.Count, distinctTempDirs.Length);
        Assert.All(distinctTempDirs, dir => Assert.False(Directory.Exists(dir)));
    }

    [Fact]
    public void Pilot12_StagedGate_RealSyntaxErrorBlocksAllModes()
    {
        var syntaxErrorCase = new ConformanceCase
        {
            CaseId = "P1-GATE-SYNTAXBLOCK-001",
            FeatureIds = ["SYN-CTL-003"],
            ScenarioKind = ScenarioKind.Normal,
            Policy = ExecutionPolicy.StagedGate,
            SourceCode = "if (1 + { broken",
            CommonExpectation = ModeExpectation.Success(stdout: "never\n")
        };

        var report = ConformanceRunner.Default.Run(syntaxErrorCase);
        Assert.False(report.RawPassed);
        Assert.Equal(3, report.ModeResults.Count);
        Assert.All(report.ModeResults, r => Assert.Equal(ExecutionStatus.Blocked, r.Execution.Status));
    }

    [Fact]
    public void Pilot13_OptionalEnvironmentDependency_ReportedAsSkippedWhenMissing()
    {
        var pythonCase = new ConformanceCase
        {
            CaseId = "P1-ENV-PYTHON-001",
            FeatureIds = ["SYN-MOD-004"],
            ScenarioKind = ScenarioKind.Environment,
            EnvironmentDependencies = ["python_runtime"],
            SourceCode = """
                extern "pymodule:math" func sqrt(x: double) -> double
                r <- sqrt(9.0)
                PrintLine(r)
                """,
            ObservedGlobals = ["r"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "3\n",
                globals: new Dictionary<string, ObservedValue> { ["r"] = ObservedValue.Double(3.0) }),
            ModeOverrides = new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(
                    stage: ExecutionStage.Compile,
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制",
                    messageContains: ["Python"])
            }
        };

        // 使用显式缺少 python_runtime 的探测器，验证环境缺失单列且不计入通过率
        var runnerWithoutPython = new ConformanceRunner(
            environmentProbe: new MissingPythonProbe(),
            catalog: CatalogRegistry.Default);

        var report = runnerWithoutPython.Run(pythonCase);
        Assert.True(report.IsSkippedEnvironment);
        Assert.False(report.RawPassed);
        Assert.Contains("python_runtime", report.MissingEnvironmentDependencies);
        Assert.All(report.ModeResults, r => Assert.Equal(ExecutionStatus.SkippedEnvironment, r.Execution.Status));
    }

    [Fact]
    public void Pilot14_OutOfProcessTimeout_TerminatesProcessTreeAndMarksTimeout()
    {
        var infiniteLoopCase = new ConformanceCase
        {
            CaseId = "P1-ISO-TIMEOUT-001",
            FeatureIds = ["SYN-CTL-004"],
            ScenarioKind = ScenarioKind.Error,
            IsolationLevel = IsolationLevel.OutOfProcess,
            Timeout = TimeSpan.FromMilliseconds(1500),
            SourceCode = """
                while true {
                }
                """,
            CommonExpectation = ModeExpectation.ExpectError(
                stage: ExecutionStage.Execute,
                errorCode: "SOME_LANG_ERROR")
        };

        // 仅跑解释器子进程验证超时杀进程树（避免 3x 1.5s 拖慢默认档）
        var result = OutOfProcessCliAdapter.Execute(infiniteLoopCase, ExecutionMode.Interpreter);
        Assert.Equal(ExecutionStatus.Timeout, result.Status);
        Assert.True(result.CleanupSucceeded);
        Assert.False(Directory.Exists(result.TempDirectoryPath));
    }

    [Fact]
    public void PilotSuite_AllCasesPassCatalogAndSchemaValidation()
    {
        var errors = CaseValidator.ValidateSuite(AllDeterministicPilotCases, CatalogRegistry.Default);
        Assert.Empty(errors);
    }

    private sealed class MissingPythonProbe : IEnvironmentProbe
    {
        public bool IsAvailable(string dependencyTag) =>
            !string.Equals(dependencyTag, "python_runtime", StringComparison.Ordinal) &&
            DefaultEnvironmentProbe.Instance.IsAvailable(dependencyTag);
    }
}
