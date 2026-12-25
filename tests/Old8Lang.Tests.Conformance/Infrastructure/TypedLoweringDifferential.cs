using Old8Lang.Compiler.Roslyn;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Options;
using Xunit.Sdk;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// IL 强类型特化差分执行器：同一用例分别以特化开、关执行，比较输出、全局值、文件与错误。
/// 设置环境变量 <c>O8_TEST_IL_DIFF=1</c> 后，全部经 <see cref="IlAdapter"/> 的语料都会参与比较。
/// </summary>
public static class TypedLoweringDifferential
{
    private const string SwitchVariable = "O8_TEST_IL_DIFF";
    private const string LineReportVariable = "O8_TEST_IL_DIFF_LINES";
    private static readonly Lock ReportLock = new();

    public static bool IsEnabled { get; } =
        System.Environment.GetEnvironmentVariable(SwitchVariable) is "1" or "true";

    /// <summary>
    /// 用例统计外部副作用次数（例如向绝对路径文件追加）时置为 <c>true</c>：差分会重复执行程序，计数必然翻倍。
    /// </summary>
    public static readonly AsyncLocal<bool> SuppressForCurrentCase = new();

    /// <summary>以指定开关执行动作；开关随异步上下文流入用例工作线程。</summary>
    public static T WithTypedLowering<T>(bool enabled, Func<T> action)
    {
        var previous = IlCompilerOptions.TypedLoweringEnabled;
        IlCompilerOptions.TypedLoweringEnabled = enabled;
        try
        {
            return action();
        }
        finally
        {
            IlCompilerOptions.TypedLoweringEnabled = previous;
        }
    }

    /// <summary>返回 IL 后端为源码生成的 C# 文本，供形态断言使用。</summary>
    public static string GenerateSource(string source, string fileName = "shape.old8") =>
        RoslynIlCompiler.GenerateSource(new LangInterpreter().Build(source, fileName), fileName);

    /// <summary>对同一棵语法树先生成 C# 文本再编译执行，返回文本与执行后的宿主变量。</summary>
    public static (string Generated, VariateManager Globals) GenerateAndRun(string source, string fileName)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(source, fileName);
        var generated = RoslynIlCompiler.GenerateSource(ast, fileName);
        Old8Lang.Compiler.Compiler.Compile(ast, fileName, interpreter)();
        return (generated, interpreter.Manager);
    }

    public static void Verify(ConformanceCase caseDef, ModeExecutionResult typed,
        Func<ConformanceCase, ModeExecutionResult> execute)
    {
        var dynamic = WithTypedLowering(false, () => execute(caseDef));
        var expected = Describe(dynamic);
        var actual = Describe(typed);
        if (expected != actual)
        {
            // 含时间、线程交错或随机值的用例自身不可重复：两次同形态执行不一致时不作为差分证据。
            if (Describe(execute(caseDef)) != actual ||
                Describe(WithTypedLowering(false, () => execute(caseDef))) != expected)
                return;
            throw new XunitException(
                $"IL 强类型特化与动态形态不一致：{caseDef.CaseId}\n--- 动态\n{expected}\n--- 特化\n{actual}\n--- 源码\n{caseDef.SourceCode}");
        }

        ReportLineDifference(caseDef, dynamic, typed);
    }

    /// <summary>可观察结果的规范文本；错误行列号单独记录，允许特化形态给出更准确的位置。</summary>
    public static string Describe(ModeExecutionResult result)
    {
        var globals = string.Join('\n', result.ObservedGlobals
            .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(static pair => $"{pair.Key}={pair.Value.ToDisplayString()}"));
        var files = string.Join('\n', result.ObservedFiles
            .OrderBy(static pair => pair.Key, StringComparer.Ordinal)
            .Select(static pair => $"{pair.Key}={pair.Value}"));
        var error = result.Diagnostic is { } diagnostic
            ? $"{diagnostic.Stage}|{diagnostic.ExceptionType}|{diagnostic.ErrorCode}|{StripPosition(diagnostic.Message)}"
            : "none";
        return $"status={result.Status}\nstdout={result.Stdout}\nglobals={globals}\nfiles={files}\nerror={error}";
    }

    private static string StripPosition(string message) =>
        System.Text.RegularExpressions.Regex.Replace(message, @"\(\d+:\d+\)|\b\d+:\d+(:\d+)?(\.\d+)?|[0-9a-f]{8}-[0-9a-f-]{27}", "#");

    private static void ReportLineDifference(ConformanceCase caseDef, ModeExecutionResult dynamic,
        ModeExecutionResult typed)
    {
        if (dynamic.Diagnostic is not { } before || typed.Diagnostic is not { } after) return;
        if (before.Line == after.Line && before.Column == after.Column) return;
        if (System.Environment.GetEnvironmentVariable(LineReportVariable) is not { Length: > 0 } path) return;
        lock (ReportLock)
        {
            File.AppendAllText(path,
                $"{caseDef.CaseId}\t{before.ErrorCode}\t{before.Line}:{before.Column}\t{after.Line}:{after.Column}\n");
        }
    }
}
