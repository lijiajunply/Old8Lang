using System.Text.RegularExpressions;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// CLI 阶段判定：与 TestFiles/Conformance/run_conformance_tests.py 的 detect_stage 保持同一套标记。
/// Parse / Compile / Execute 之外的输出一率返回 Unknown，调用方必须判失败，禁止默认当成执行期错误。
/// </summary>
public static class CliStageDetector
{
    private static readonly Regex AnsiPattern = new(@"\x1b\[[0-9;]*m", RegexOptions.Compiled);
    private static readonly Regex SyntaxTypePattern = new(@"错误类型\s*[:：]\s*SyntaxError\b", RegexOptions.Compiled);
    private static readonly Regex ErrorCodePattern = new(@"\[([A-Z][A-Z0-9_]+)\]", RegexOptions.Compiled);
    private static readonly Regex ErrorTypePattern = new(@"错误类型\s*[:：]\s*([A-Za-z_][A-Za-z0-9_.]*)", RegexOptions.Compiled);
    private static readonly string[] VmCompileMarkers = ["BytecodeCompiler", "BytecodeVisitor", "字节码编译失败"];
    private static readonly string[] VmRuntimeMarkers = ["VmException", "VirtualMachine", "虚拟机执行错误"];

    public static ExecutionStage Detect(string stdout, string stderr, bool succeeded)
    {
        if (succeeded)
        {
            return ExecutionStage.Execute;
        }

        var text = AnsiPattern.Replace((stdout ?? "") + "\n" + (stderr ?? ""), "");

        if (text.Contains("[SYNTAX_ERROR]", StringComparison.Ordinal) || SyntaxTypePattern.IsMatch(text))
        {
            return ExecutionStage.Parse;
        }

        if (VmCompileMarkers.Any(marker => text.Contains(marker, StringComparison.Ordinal)))
        {
            return ExecutionStage.Compile;
        }

        if (text.Contains("[编译错误]", StringComparison.Ordinal) ||
            text.Contains("CompilerException", StringComparison.Ordinal) ||
            text.Contains("IL代码验证失败", StringComparison.Ordinal))
        {
            return ExecutionStage.Compile;
        }

        if (VmRuntimeMarkers.Any(marker => text.Contains(marker, StringComparison.Ordinal)) ||
            ErrorCodePattern.IsMatch(text) ||
            ErrorTypePattern.IsMatch(text))
        {
            return ExecutionStage.Execute;
        }

        return ExecutionStage.Unknown;
    }
}
