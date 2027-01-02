using System.Text.RegularExpressions;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Bytecode.VM;
using Old8Lang.Error;

namespace Old8Lang.Playground.Core;

/// <summary>把执行过程中的异常转换为诊断。</summary>
internal static partial class PlaygroundErrors
{
    // 单线程 wasm 无法阻塞等待时的系统消息。部分全局函数只转述消息而不保留原异常，因此按文字识别。
    private const string BlockedWait = "Cannot wait on monitors on this runtime";

    public static PlaygroundDiagnostic Convert(Exception exception)
    {
        exception = Unwrap(exception);
        var position = PositionOf(exception);
        for (var current = exception; current is not null; current = current.InnerException)
        {
            var message = current.Message.Contains(BlockedWait, StringComparison.Ordinal) ? "浏览器中不支持阻塞等待"
                : current is PlatformNotSupportedException ? $"浏览器不支持此操作：{current.Message}"
                : null;
            if (message is not null)
            {
                return new PlaygroundDiagnostic(PlaygroundSeverity.Error, PlaygroundErrorCodes.Unsupported,
                    message, position.Line, position.Column);
            }
        }

        return exception switch
        {
            Old8Exception error => new PlaygroundDiagnostic(PlaygroundSeverity.Error, error.ErrorCode,
                Plain(error.OriginalMessage), position.Line, position.Column, error.Suggestion),
            CompilerException error => new PlaygroundDiagnostic(PlaygroundSeverity.Error, "COMPILER_ERROR",
                Plain(error.Message), position.Line, position.Column),
            _ => new PlaygroundDiagnostic(PlaygroundSeverity.Error, PlaygroundErrorCodes.Internal,
                Plain(exception.Message), 0, 0),
        };
    }

    public static string InvalidBytecodeMessage(Exception exception)
    {
        var message = exception.Message.Replace('\r', ' ').Replace('\n', ' ');
        return $"无效或损坏的字节码文件：{AnsiSequence().Replace(message, string.Empty)}";
    }

    private static Exception Unwrap(Exception exception) => exception switch
    {
        VmException { Value: ErrorLangValue value } => value.EnsureException(),
        VmException { Value: Old8Exception error } => error,
        _ => exception,
    };

    private static SourcePosition PositionOf(Exception exception) => exception switch
    {
        Old8Exception error => error.Position,
        CompilerException error => error.Position,
        _ => default,
    };

    // 外层错误可能把内层错误的终端格式文本整段并入说明。
    private static string Plain(string message) => AnsiSequence().Replace(message, string.Empty);

    [GeneratedRegex(@"\x1b\[[0-9;]*m")]
    private static partial Regex AnsiSequence();
}
