using System.Text;
using Old8Lang.Interpreter;

namespace Old8Lang.Benchmarks.Benchmarks.Interpreter.Verification;

/// <summary>
/// 实例级输出捕获，避免验证探针污染控制台或依赖全局 Console 重定向。
/// </summary>
public sealed class InterpreterOutputCapture : AbsOutputProvider
{
    private readonly StringBuilder _standardOutput = new();
    private readonly StringBuilder _standardError = new();

    public string StandardOutput => _standardOutput.ToString();

    public string StandardError => _standardError.ToString();

    public override void WriteLine(string? text)
    {
        _standardOutput.Append(text ?? string.Empty);
        _standardOutput.Append('\n');
    }

    public override void Write(string text)
    {
        _standardOutput.Append(text);
    }

    public override void Error(string text)
    {
        _standardError.Append(text);
        _standardError.Append('\n');
    }

    public override string ReadLine() => string.Empty;

    public override void Clear() => _standardOutput.Clear();
}
