namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 防止测试框架自身误判的自测套件（使用可控假适配器 + 少量真实三端故障注入）。
/// 对照 spec.md §4.8 与 design.md §6 验证全部关键失败路径。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P1SelfTest")]
[Trait("Category", "PerformanceSmoke")]
public class ConformanceFrameworkSelfTests
{
    private sealed class FakeBackendAdapter(ExecutionMode mode, Func<ConformanceCase, ModeExecutionResult> handler)
        : IBackendAdapter
    {
        public ExecutionMode Mode => mode;
        public int CallCount { get; private set; }

        public ModeExecutionResult Execute(ConformanceCase caseDef)
        {
            CallCount++;
            return handler(caseDef);
        }
    }

    private sealed class FakeSyntaxGateChecker(ObservedDiagnostic? diagnostic) : ISyntaxGateChecker
    {
        public ObservedDiagnostic? CheckSyntax(ConformanceCase caseDef) => diagnostic;
    }

    private sealed class FakeEnvironmentProbe(params string[] available) : IEnvironmentProbe
    {
        private readonly HashSet<string> _available = new(available, StringComparer.Ordinal);
        public bool IsAvailable(string dependencyTag) => _available.Contains(dependencyTag);
    }

    private static ConformanceRunner CreateFakeRunner(
        Func<ExecutionMode, ConformanceCase, ModeExecutionResult> handler,
        out Dictionary<ExecutionMode, FakeBackendAdapter> fakes,
        ISyntaxGateChecker? syntaxGate = null,
        IEnvironmentProbe? envProbe = null)
    {
        var map = new Dictionary<ExecutionMode, FakeBackendAdapter>
        {
            [ExecutionMode.Interpreter] = new(ExecutionMode.Interpreter, c => handler(ExecutionMode.Interpreter, c)),
            [ExecutionMode.Il] = new(ExecutionMode.Il, c => handler(ExecutionMode.Il, c)),
            [ExecutionMode.Vm] = new(ExecutionMode.Vm, c => handler(ExecutionMode.Vm, c))
        };
        fakes = map;

        return new ConformanceRunner(
            adapters: map.ToDictionary(kv => kv.Key, kv => (IBackendAdapter)kv.Value),
            syntaxGateChecker: syntaxGate ?? new FakeSyntaxGateChecker(null),
            environmentProbe: envProbe ?? DefaultEnvironmentProbe.Instance,
            catalog: null);
    }

    private static ConformanceCase BasicCase(
        ModeExpectation common,
        ExecutionPolicy policy = ExecutionPolicy.FullRegression,
        IReadOnlyDictionary<ExecutionMode, ModeExpectation>? overrides = null,
        IReadOnlyList<string>? envDeps = null,
        string? knownDefect = null) => new()
        {
            CaseId = "SELF-TEST-001",
            FeatureIds = ["SYN-OP-001"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = "x <- 2 + 2",
            ObservedGlobals = ["x"],
            CommonExpectation = common,
            ModeOverrides = overrides ?? new Dictionary<ExecutionMode, ModeExpectation>(),
            EnvironmentDependencies = envDeps ?? [],
            KnownDefectLink = knownDefect,
            Policy = policy
        };

    [Fact]
    public void HarnessPostconditions_RejectLeakedDirectoryEvenWhenValuesMatch()
    {
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        var leaked = Path.Combine(root, "Vm");
        Directory.CreateDirectory(leaked);
        try
        {
            var runner = CreateFakeRunner((mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                ObservedGlobals = new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) },
                TempDirectoryPath = Path.Combine(root, mode.ToString()),
                CleanupSucceeded = true
            }, out _);
            var report = runner.Run(BasicCase(ModeExpectation.Success(
                globals: new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) })));
            Assert.True(report.RawPassed);
            var postconditionError = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() =>
                ConformanceHarness.VerifyPostconditions(report));
            Assert.Contains("Assert.All", postconditionError.Message);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void AllThreeModesReturnSameWrongValue_MustFail()
    {
        var runner = CreateFakeRunner(
            (mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                ObservedGlobals = new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(5) }
            },
            out _);

        var report = runner.Run(BasicCase(ModeExpectation.Success(
            globals: new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) })));

        Assert.False(report.RawPassed);
        Assert.All(report.ModeResults, r => Assert.False(r.Passed));
        Assert.Empty(report.Discrepancies); // 三端一致但仍因独立预期失败
    }

    [Fact]
    public void IntDoubleTypeMismatch_MustFail()
    {
        var runner = CreateFakeRunner(
            (mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                ObservedGlobals = new Dictionary<string, ObservedValue>
                {
                    ["x"] = mode == ExecutionMode.Vm ? ObservedValue.Double(42.0) : ObservedValue.Int(42)
                }
            },
            out _);

        var report = runner.Run(BasicCase(ModeExpectation.Success(
            globals: new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(42) })));

        Assert.False(report.RawPassed);
        Assert.True(report.ModeResults.Single(r => r.Mode == ExecutionMode.Interpreter).Passed);
        Assert.True(report.ModeResults.Single(r => r.Mode == ExecutionMode.Il).Passed);
        Assert.False(report.ModeResults.Single(r => r.Mode == ExecutionMode.Vm).Passed);
        Assert.Contains(report.Discrepancies, d => d.RightMode == ExecutionMode.Vm && d.Dimension == "Global:x");
    }

    [Fact]
    public void EmptyStdoutWithZeroExit_MustFailWhenOutputExpected()
    {
        var runner = CreateFakeRunner(
            (mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                Stdout = ""
            },
            out _);

        var report = runner.Run(BasicCase(ModeExpectation.Success(stdout: "done\n")));

        Assert.False(report.RawPassed);
        Assert.All(report.ModeResults, r =>
        {
            Assert.False(r.Passed);
            Assert.Contains(r.FailureReasons, msg => msg.Contains("stdout 不匹配"));
        });
    }

    [Fact]
    public void MissingSideEffect_MustFailEvenWhenReturnValueMatches()
    {
        var runner = CreateFakeRunner(
            (mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                ObservedGlobals = new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) },
                ObservedFiles = new Dictionary<string, string?>
                {
                    ["out.txt"] = mode == ExecutionMode.Il ? null : "ok"
                }
            },
            out _);

        var report = runner.Run(BasicCase(ModeExpectation.Success(
            globals: new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) },
            files: new Dictionary<string, string> { ["out.txt"] = "ok" })));

        Assert.False(report.RawPassed);
        var ilResult = report.ModeResults.Single(r => r.Mode == ExecutionMode.Il);
        Assert.False(ilResult.Passed);
        Assert.Contains(ilResult.FailureReasons, r => r.Contains("文件副作用 'out.txt'"));
    }

    [Fact]
    public void ErrorCodeMatchesButWrongStage_MustFail()
    {
        var runner = CreateFakeRunner(
            (mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = ExecutionStatus.LanguageError,
                ActualStage = ExecutionStage.Execute,
                Diagnostic = new ObservedDiagnostic
                {
                    Stage = ExecutionStage.Execute,
                    ExceptionType = "TypeError",
                    ErrorCode = "TYPE_ERROR",
                    Message = "类型不匹配"
                }
            },
            out _);

        var report = runner.Run(BasicCase(ModeExpectation.ExpectError(
            stage: ExecutionStage.Compile,
            errorCode: "TYPE_ERROR")));

        Assert.False(report.RawPassed);
        Assert.All(report.ModeResults, r =>
        {
            Assert.False(r.Passed);
            Assert.Contains(r.FailureReasons, msg => msg.Contains("错误阶段不匹配"));
        });
    }

    [Fact]
    public void UnsupportedModeUnexpectedlySucceeds_MustFail()
    {
        var runner = CreateFakeRunner(
            (mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                ObservedGlobals = new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) }
            },
            out _);

        var report = runner.Run(BasicCase(
            common: ModeExpectation.Success(globals: new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) }),
            overrides: new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.ExpectUnsupported(
                    stage: ExecutionStage.Compile,
                    differenceDocAnchor: "Docs/MODE_SUPPORT.md#已知限制",
                    errorCode: "COMPILER_ERROR")
            }));

        Assert.False(report.RawPassed);
        var ilResult = report.ModeResults.Single(r => r.Mode == ExecutionMode.Il);
        Assert.False(ilResult.Passed);
        Assert.Contains(ilResult.FailureReasons, msg => msg.Contains("实际执行成功"));
    }

    [Theory]
    [InlineData(ExecutionStatus.Timeout)]
    [InlineData(ExecutionStatus.Crashed)]
    [InlineData(ExecutionStatus.HostException)]
    public void TimeoutCrashOrHostException_CannotPassAsExpectedLanguageError(ExecutionStatus abnormalStatus)
    {
        var runner = CreateFakeRunner(
            (mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = abnormalStatus,
                ActualStage = ExecutionStage.Execute,
                Diagnostic = new ObservedDiagnostic
                {
                    Stage = ExecutionStage.Execute,
                    ExceptionType = abnormalStatus.ToString(),
                    ErrorCode = "ZERO_DIVISION_ERROR",
                    Message = "simulated abnormal failure"
                }
            },
            out _);

        var report = runner.Run(BasicCase(ModeExpectation.ExpectError(
            stage: ExecutionStage.Execute,
            errorCode: "ZERO_DIVISION_ERROR")));

        Assert.False(report.RawPassed);
        Assert.All(report.ModeResults, r =>
        {
            Assert.False(r.Passed);
            Assert.Contains(r.FailureReasons, msg => msg.Contains("严禁将超时/崩溃/未识别宿主异常视为预期语言错误"));
        });
    }

    [Fact]
    public void FullRegression_FirstModeFailureDoesNotMaskSubsequentModes()
    {
        var runner = CreateFakeRunner(
            (mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                ObservedGlobals = new Dictionary<string, ObservedValue>
                {
                    ["x"] = mode == ExecutionMode.Interpreter ? ObservedValue.Int(999) : ObservedValue.Int(4)
                }
            },
            out var fakes);

        var report = runner.Run(BasicCase(
            ModeExpectation.Success(globals: new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) }),
            policy: ExecutionPolicy.FullRegression));

        Assert.False(report.RawPassed);
        Assert.Equal(1, fakes[ExecutionMode.Interpreter].CallCount);
        Assert.Equal(1, fakes[ExecutionMode.Il].CallCount);
        Assert.Equal(1, fakes[ExecutionMode.Vm].CallCount);
        Assert.False(report.ModeResults.Single(r => r.Mode == ExecutionMode.Interpreter).Passed);
        Assert.True(report.ModeResults.Single(r => r.Mode == ExecutionMode.Il).Passed);
        Assert.True(report.ModeResults.Single(r => r.Mode == ExecutionMode.Vm).Passed);
    }

    [Fact]
    public void StagedGate_BlocksSubsequentModesWhenEarlierGateFails()
    {
        var runner = CreateFakeRunner(
            (mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                ObservedGlobals = new Dictionary<string, ObservedValue>
                {
                    ["x"] = mode == ExecutionMode.Interpreter ? ObservedValue.Int(999) : ObservedValue.Int(4)
                }
            },
            out var fakes);

        var report = runner.Run(BasicCase(
            ModeExpectation.Success(globals: new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) }),
            policy: ExecutionPolicy.StagedGate));

        Assert.False(report.RawPassed);
        Assert.Equal(1, fakes[ExecutionMode.Interpreter].CallCount);
        Assert.Equal(0, fakes[ExecutionMode.Il].CallCount);
        Assert.Equal(0, fakes[ExecutionMode.Vm].CallCount);
        Assert.Equal(ExecutionStatus.Blocked, report.ModeResults.Single(r => r.Mode == ExecutionMode.Il).Execution.Status);
        Assert.Equal(ExecutionStatus.Blocked, report.ModeResults.Single(r => r.Mode == ExecutionMode.Vm).Execution.Status);
    }

    [Fact]
    public void StagedGate_SyntaxGateFailureBlocksAllThreeModes()
    {
        var syntaxFailure = new ObservedDiagnostic
        {
            Stage = ExecutionStage.Parse,
            ExceptionType = "SyntaxError",
            ErrorCode = "SYNTAX_ERROR",
            Message = "unexpected token"
        };

        var runner = CreateFakeRunner(
            (mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                ObservedGlobals = new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) }
            },
            out var fakes,
            syntaxGate: new FakeSyntaxGateChecker(syntaxFailure));

        var report = runner.Run(BasicCase(
            ModeExpectation.Success(globals: new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) }),
            policy: ExecutionPolicy.StagedGate));

        Assert.False(report.RawPassed);
        Assert.All(fakes.Values, f => Assert.Equal(0, f.CallCount));
        Assert.All(report.ModeResults, r => Assert.Equal(ExecutionStatus.Blocked, r.Execution.Status));
    }

    [Fact]
    public void MissingEnvironmentDependency_MarkedSkippedEnvironmentAndNotPassed()
    {
        var runner = CreateFakeRunner(
            (mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                ObservedGlobals = new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) }
            },
            out var fakes,
            envProbe: new FakeEnvironmentProbe("temp_filesystem"));

        var report = runner.Run(BasicCase(
            ModeExpectation.Success(globals: new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) }),
            envDeps: ["python_runtime"]));

        Assert.True(report.IsSkippedEnvironment);
        Assert.False(report.RawPassed);
        Assert.Contains("python_runtime", report.MissingEnvironmentDependencies);
        Assert.All(fakes.Values, f => Assert.Equal(0, f.CallCount));
        Assert.All(report.ModeResults, r => Assert.Equal(ExecutionStatus.SkippedEnvironment, r.Execution.Status));
    }

    [Fact]
    public void CleanupFailure_MustBeDetectedAndFailed()
    {
        var runner = CreateFakeRunner(
            (mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                ObservedGlobals = new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) },
                CleanupSucceeded = mode != ExecutionMode.Vm,
                TempDirectoryPath = "/tmp/leaked_dir"
            },
            out _);

        var report = runner.Run(BasicCase(ModeExpectation.Success(
            globals: new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) })));

        Assert.False(report.RawPassed);
        var vmResult = report.ModeResults.Single(r => r.Mode == ExecutionMode.Vm);
        Assert.False(vmResult.Passed);
        Assert.Contains(vmResult.FailureReasons, msg => msg.Contains("临时目录未成功清理"));
    }

    [Fact]
    public void KnownDefectWithCleanupFailure_MustNotBeClassifiedAsKnownFailure()
    {
        var runner = CreateFakeRunner(
            (mode, c) => new ModeExecutionResult
            {
                CaseId = c.CaseId,
                Mode = mode,
                Status = ExecutionStatus.Succeeded,
                ActualStage = ExecutionStage.Observe,
                ObservedGlobals = new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(5) },
                CleanupSucceeded = mode != ExecutionMode.Vm,
                TempDirectoryPath = "/tmp/leaked_dir"
            },
            out _);

        var report = runner.Run(BasicCase(
            ModeExpectation.Success(globals: new Dictionary<string, ObservedValue> { ["x"] = ObservedValue.Int(4) }),
            knownDefect: "changes/Todo.md#cleanup"));

        Assert.True(report.HasCleanupFailure);
        Assert.False(report.IsKnownFailure);
        Assert.Equal(ConformanceOutcome.Failed, report.Outcome);
    }

    [Fact]
    public void CaseValidator_RejectsEmptyExpectationUndocumentedOverrideDuplicateAndDanglingCatalogIds()
    {
        // 空预期（仅无异常退出）
        var emptyExpCase = BasicCase(ModeExpectation.Success());
        var emptyErrors = CaseValidator.Validate(emptyExpCase);
        Assert.Contains(emptyErrors, e => e.Contains("未配置任何观察断言"));

        // 缺少文档锚点的覆写
        var undocumentedOverride = BasicCase(
            common: ModeExpectation.Success(stdout: "1\n"),
            overrides: new Dictionary<ExecutionMode, ModeExpectation>
            {
                [ExecutionMode.Il] = ModeExpectation.Success(stdout: "2\n")
            });
        var overrideErrors = CaseValidator.Validate(undocumentedOverride);
        Assert.Contains(overrideErrors, e => e.Contains("DifferenceDocAnchor"));

        // 悬空 FeatureId
        var danglingCase = BasicCase(ModeExpectation.Success(stdout: "1\n")) with
        {
            FeatureIds = ["SYN-NONEXISTENT-999"]
        };
        var catalogErrors = CaseValidator.Validate(danglingCase, CatalogRegistry.Default);
        Assert.Contains(catalogErrors, e => e.Contains("SYN-NONEXISTENT-999"));

        // 空套件与重复 CaseId
        Assert.Contains(CaseValidator.ValidateSuite([]), e => e.Contains("用例集合为空"));
        var validCase = BasicCase(ModeExpectation.Success(stdout: "1\n"));
        Assert.Contains(CaseValidator.ValidateSuite([validCase, validCase]), e => e.Contains("重复的 CaseId"));
    }

    [Fact]
    public void ConsoleCaptureScope_IgnoresParallelWritersOutsideScopeAndRestoresConsole()
    {
        var originalOut = TestOutput.Out;
        using var outerSink = new StringWriter();
        TestOutput.SetOut(outerSink);
        var started = new ManualResetEventSlim(false);
        var stop = new ManualResetEventSlim(false);
        var noiseThread = new Thread(() =>
        {
            started.Set();
            while (!stop.IsSet)
            {
                Console.Write("NOISE");
                Thread.Sleep(1);
            }
        })
        {
            IsBackground = true
        };

        try
        {
            // 干扰线程在进入捕获作用域前启动，其执行上下文不含当前用例的捕获 writer。
            noiseThread.Start();
            Assert.True(started.Wait(TimeSpan.FromSeconds(5)));

            string captured;
            using (var scope = new ConsoleCaptureScope(null))
            {
                ExecutionOutput.Write("PROGRAM");
                Thread.Sleep(80);
                captured = scope.GetStdout();
            }

            ExecutionOutput.Write("AFTER");
            Assert.Contains("PROGRAM", captured);
            Assert.DoesNotContain("NOISE", captured);
            Assert.Contains("AFTER", outerSink.ToString());
            Assert.DoesNotContain("PROGRAM", outerSink.ToString());
        }
        finally
        {
            stop.Set();
            noiseThread.Join(TimeSpan.FromSeconds(5));
            TestOutput.SetOut(originalOut);
        }
    }

    [Fact]
    public void RealThreeMode_FaultInjection_WrongExpectationFailsAndListsAllModes()
    {
        var faultCase = new ConformanceCase
        {
            CaseId = "SELF-REAL-FAULT-001",
            FeatureIds = ["SYN-OP-001"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                res <- 2 + 3 * 4
                PrintLine(res)
                """,
            ObservedGlobals = ["res"],
            CommonExpectation = ModeExpectation.Success(
                stdout: "999\n",
                globals: new Dictionary<string, ObservedValue> { ["res"] = ObservedValue.Int(999) })
        };

        var report = ConformanceRunner.Default.Run(faultCase);

        Assert.False(report.RawPassed);
        Assert.Equal(3, report.ModeResults.Count);
        Assert.All(report.ModeResults, r =>
        {
            Assert.False(r.Passed);
            Assert.Equal(ExecutionStatus.Succeeded, r.Execution.Status);
            Assert.Equal(ObservedValue.Int(14), r.Execution.ObservedGlobals["res"]);
            Assert.True(r.Execution.CleanupSucceeded);
            Assert.False(Directory.Exists(r.Execution.TempDirectoryPath));
        });

        var formatted = report.FormatDiagnosticReport();
        Assert.Contains("Mode: Interpreter", formatted);
        Assert.Contains("Mode: Il", formatted);
        Assert.Contains("Mode: Vm", formatted);
        Assert.Contains("Int(999)", formatted);
        Assert.Contains("Int(14)", formatted);
    }
}
