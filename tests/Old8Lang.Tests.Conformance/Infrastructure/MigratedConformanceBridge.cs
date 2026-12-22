using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Old8Lang.Error;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 遗留 Migrated 测试兼容桥接：把单次模式执行封装为 ConformanceCase，经 ConformanceHarness 运行
/// 真实适配器（IL 模式自动启用 EcmaIlVerificationService）。保留原始输出与异常类型，
/// 让尚未拆分为静态 ConformanceCase 回归的历史用例也走同一套执行/隔离/校验链路。
/// </summary>
public static class MigratedConformanceBridge
{
    private static readonly ConformanceRunner Runner = new(catalog: null);

    public static string Run(ExecutionMode mode, string code, string? fileName = null,
        string? sourceBaseDirectory = null) =>
        RunOutcome(mode, code, fileName, sourceBaseDirectory).Output;

    public static (string Output, Exception? Error) RunOutcome(ExecutionMode mode, string code,
        string? fileName = null, string? sourceBaseDirectory = null)
    {
        var outcome = RunOutcomeCore(mode, code, fileName, sourceBaseDirectory);
        if (ExecutionOutput.CurrentOut is { } outer && outcome.Output.Length > 0)
        {
            lock (outer)
            {
                outer.Write(outcome.Output);
            }
        }

        return outcome;
    }

    public static (string Output, string Stderr, Exception? Error) RunOutcomeWithStderr(ExecutionMode mode,
        string code, string? fileName = null, string? sourceBaseDirectory = null)
    {
        var (output, stderr, error) = RunOutcomeWithStderrCore(mode, code, fileName, sourceBaseDirectory);
        if (ExecutionOutput.CurrentOut is { } outer && output.Length > 0)
        {
            lock (outer)
            {
                outer.Write(output);
            }
        }

        return (output, stderr, error);
    }

    private static (string Output, string Stderr, Exception? Error) RunOutcomeWithStderrCore(ExecutionMode mode,
        string code, string? fileName = null, string? sourceBaseDirectory = null)
    {
        var baseDirectory = ResolveBaseDirectory(sourceBaseDirectory, fileName);
        // CaseId 仅使用 base 文件名：根路径中的临时目录随机后缀不得让已登记缺口漂移。
        var actualFileName = Path.GetFileName(fileName ?? "migrated.old8");
        if (string.IsNullOrEmpty(actualFileName))
        {
            actualFileName = "migrated.old8";
        }
        var caseDef = new ConformanceCase
        {
            CaseId = $"MIGRATED-{mode}-{Hash(code, actualFileName)}",
            FeatureIds = ["SYN-MIG-001"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = code,
            FileName = actualFileName,
            SourceBaseDirectory = baseDirectory,
            ModesOverride = [mode],
            CommonExpectation = ModeExpectation.Success(customVerifier: _ => null),
            Timeout = TimeSpan.FromSeconds(30)
        };
        // 仅 IL 模式且调用栈未要求跳过时执行 ILVerify；其余模式或嵌套调用跳过。
        return mode == ExecutionMode.Il && !IlAdapter.SkipVerificationForCurrentCase.Value
            ? RunSingleDetailed(caseDef)
            : RunSingleDetailed(caseDef, skipIlVerification: true);
    }

    private static (string Output, Exception? Error) RunOutcomeCore(ExecutionMode mode, string code,
        string? fileName = null, string? sourceBaseDirectory = null)
    {
        var baseDirectory = ResolveBaseDirectory(sourceBaseDirectory, fileName);
        // CaseId 仅使用 base 文件名：根路径中的临时目录随机后缀不得让已登记缺口漂移。
        var actualFileName = Path.GetFileName(fileName ?? "migrated.old8");
        if (string.IsNullOrEmpty(actualFileName))
        {
            actualFileName = "migrated.old8";
        }
        var caseDef = new ConformanceCase
        {
            CaseId = $"MIGRATED-{mode}-{Hash(code, actualFileName)}",
            FeatureIds = ["SYN-MIG-001"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = code,
            FileName = actualFileName,
            SourceBaseDirectory = baseDirectory,
            ModesOverride = [mode],
            CommonExpectation = ModeExpectation.Success(customVerifier: _ => null),
            Timeout = TimeSpan.FromSeconds(30)
        };
        return mode == ExecutionMode.Il && !IlAdapter.SkipVerificationForCurrentCase.Value
            ? RunSingle(caseDef)
            : RunSingle(caseDef, skipIlVerification: true);
    }

    private static (string Output, Exception? Error) RunSingle(ConformanceCase caseDef, bool skipIlVerification = false)
    {
        var (output, _, error) = RunSingleDetailed(caseDef, skipIlVerification);
        return (output, error);
    }

    private static (string Output, string Stderr, Exception? Error) RunSingleDetailed(ConformanceCase caseDef,
        bool skipIlVerification = false)
    {
        var previous = IlAdapter.SkipVerificationForCurrentCase.Value;
        IlAdapter.SkipVerificationForCurrentCase.Value = skipIlVerification;
        ConformanceReport report;
        try
        {
            report = ConformanceHarness.RunCase(caseDef, Runner, verifyPostconditions: false);
        }
        finally
        {
            IlAdapter.SkipVerificationForCurrentCase.Value = previous;
        }

        var execution = report.ModeResults.Single().Execution;
        if (!execution.CleanupSucceeded)
        {
            throw new Xunit.Sdk.XunitException($"Migrated 契约临时目录清理失败: {execution.TempDirectoryPath}");
        }

        var stdout = NormalizeTempDirectory(execution.Stdout, execution.TempDirectoryPath);
        var stderr = NormalizeTempDirectory(execution.Stderr, execution.TempDirectoryPath);
        if (execution.RawException is not null)
        {
            return (stdout, stderr, execution.RawException);
        }

        if (execution.Status != ExecutionStatus.Succeeded)
        {
            return (stdout, stderr, new Xunit.Sdk.XunitException(
                $"Migrated 契约执行失败 [{caseDef.GetTargetModes()[0]}] {execution.Status}: {execution.Diagnostic?.Message ?? execution.Note}"));
        }

        return (stdout, stderr, null);
    }

    private static string NormalizeTempDirectory(string output, string? tempDirectoryPath)
    {
        if (string.IsNullOrEmpty(tempDirectoryPath) || output.Length == 0)
        {
            return output;
        }

        return output
            .Replace(tempDirectoryPath + Path.DirectorySeparatorChar, string.Empty, StringComparison.Ordinal)
            .Replace(tempDirectoryPath + Path.AltDirectorySeparatorChar, string.Empty, StringComparison.Ordinal);
    }

    public static TException AssertThrowsUnwrapped<TException>(Action action, string? context = null)
        where TException : Exception
    {
        Exception? thrown = null;
        try
        {
            action();
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            thrown = exception;
        }

        if (thrown is null)
        {
            Assert.Fail(context ?? $"期望抛出 {typeof(TException).Name}，但未抛出异常。");
            throw new InvalidOperationException("Assert.Fail 未终止测试。");
        }

        Exception unwrapped = UnwrapKnownWrappers(thrown);
        return Assert.IsType<TException>(unwrapped);
    }

    private static Exception UnwrapKnownWrappers(Exception exception)
    {
        while (true)
        {
            if (exception is System.Reflection.TargetInvocationException { InnerException: not null } wrapper)
            {
                exception = wrapper.InnerException!;
                continue;
            }

            if (exception is Old8Lang.Bytecode.VM.VmException { Value: Old8Exception wrapped })
            {
                exception = wrapped;
                continue;
            }

            return exception;
        }
    }

    public static string ThrowingRun(ExecutionMode mode, string code, string? fileName = null,
        string? sourceBaseDirectory = null)
    {
        var (output, error) = RunOutcome(mode, code, fileName, sourceBaseDirectory);
        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }

        return output;
    }

    public static void VerifyAllModes(string code, string? fileName = null,
        string? sourceBaseDirectory = null, bool includeVmRoundTrip = false)
    {
        ExecutionMode[] modes = includeVmRoundTrip
            ? [ExecutionMode.Interpreter, ExecutionMode.Il, ExecutionMode.Vm, ExecutionMode.VmRoundTrip]
            : [ExecutionMode.Interpreter, ExecutionMode.Il, ExecutionMode.Vm];
        foreach (var mode in modes)
        {
            ThrowingRun(mode, code, fileName, sourceBaseDirectory);
        }
    }

    public static string VerifyAllModesAgree(string code, string? fileName = null,
        string? sourceBaseDirectory = null)
    {
        var interpreterOutput = ThrowingRun(ExecutionMode.Interpreter, code, fileName, sourceBaseDirectory);
        Assert.Equal(interpreterOutput, ThrowingRun(ExecutionMode.Il, code, fileName, sourceBaseDirectory));
        Assert.Equal(interpreterOutput, ThrowingRun(ExecutionMode.Vm, code, fileName, sourceBaseDirectory));
        return interpreterOutput;
    }

    public static TException AssertAllModesThrow<TException>(string code, string? fileName = null,
        string? sourceBaseDirectory = null) where TException : Exception
    {
        TException? first = null;
        foreach (var mode in new[] { ExecutionMode.Interpreter, ExecutionMode.Il, ExecutionMode.Vm })
        {
            var error = Assert.ThrowsAny<TException>(() => ThrowingRun(mode, code, fileName, sourceBaseDirectory));
            first ??= error;
        }

        return first!;
    }

    public static string Interpreter(string code, string? fileName = null, string? sourceBaseDirectory = null) =>
        ThrowingRun(ExecutionMode.Interpreter, code, fileName, sourceBaseDirectory);

    public static string Il(string code, string? fileName = null, string? sourceBaseDirectory = null) =>
        ThrowingRun(ExecutionMode.Il, code, fileName, sourceBaseDirectory);

    public static string Vm(string code, string? fileName = null, string? sourceBaseDirectory = null) =>
        ThrowingRun(ExecutionMode.Vm, code, fileName, sourceBaseDirectory);

    public static string VmRoundTrip(string code, string? fileName = null, string? sourceBaseDirectory = null) =>
        ThrowingRun(ExecutionMode.VmRoundTrip, code, fileName, sourceBaseDirectory);

    public static string RunModeByName(string code, string mode, string? fileName = null,
        string? sourceBaseDirectory = null)
    {
        var parsed = mode.Trim().ToLowerInvariant() switch
        {
            "interpreter" or "f" => ExecutionMode.Interpreter,
            "il" or "c" => ExecutionMode.Il,
            "vm" or "vmroundtrip" => mode.Contains("roundtrip", StringComparison.OrdinalIgnoreCase)
                ? ExecutionMode.VmRoundTrip
                : ExecutionMode.Vm,
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "未知执行模式")
        };
        return ThrowingRun(parsed, code, fileName, sourceBaseDirectory);
    }

    public static void VerifyAllModesByName(string code, string mode, string? fileName = null,
        string? sourceBaseDirectory = null)
    {
        RunModeByName(code, mode, fileName, sourceBaseDirectory);
    }

    private static string? ResolveBaseDirectory(string? sourceBaseDirectory, string? fileName)
    {
        if (!string.IsNullOrWhiteSpace(sourceBaseDirectory))
        {
            return sourceBaseDirectory;
        }

        if (!string.IsNullOrWhiteSpace(fileName) && Path.IsPathRooted(fileName))
        {
            return Path.GetDirectoryName(fileName);
        }

        return null;
    }

    private static readonly Regex GuidPattern = new(
        @"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}|[0-9a-fA-F]{32}",
        RegexOptions.Compiled);

    private static string Hash(string code, string actualFileName)
    {
        // 只纳入源码与 base 文件名，并归一化临时路径/GUID：
        // 否则临时目录随机后缀会让已登记缺口的精确 CaseId 每次运行漂移。
        var tempRoot = Path.GetTempPath();
        var normalizedCode = code
            .Replace(tempRoot, "<tmp>", StringComparison.Ordinal)
            .Replace(tempRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), "<tmp>", StringComparison.Ordinal);
        normalizedCode = GuidPattern.Replace(normalizedCode, "<guid>");
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{actualFileName}\n{normalizedCode}"));
        return Convert.ToHexString(bytes)[..16];
    }
}
