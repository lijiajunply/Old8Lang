using Old8Lang.Runtime;
using Old8Lang.Error;

namespace Old8Lang.App.Commands;

/// <summary>编辑器请求的单行位置记录，独立于面向用户的彩色错误详情。</summary>
internal static class EditorDiagnostic
{
    public static void Report(Exception exception, string entry)
    {
        if (Environment.GetEnvironmentVariable("OLD8_EDITOR_DIAGNOSTICS") != "1") return;
        SourcePosition position;
        string message;
        switch (exception)
        {
            case Old8Exception error:
                position = error.Position;
                message = $"[{error.ErrorCode}] {error.OriginalMessage}";
                break;
            case CompilerException error:
                position = error.Position;
                message = error.Message.Split('\n').FirstOrDefault(line => line.StartsWith("错误信息:", StringComparison.Ordinal))
                    ?? error.Message;
                break;
            default:
                return;
        }

        if (position.Line < 1 || position.Column < 0) return;
        var file = string.IsNullOrWhiteSpace(position.FileName) ? entry : position.FileName;
        if (!Path.IsPathFullyQualified(file) && file != entry)
            file = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(entry))!, file);
        if (!File.Exists(file) || file.Contains('\n') || file.Contains('\r')) return;
        var location = new SourcePosition(position.Line, position.Column, Path.GetFullPath(file));
        ExecutionOutput.ErrorWriteLine($"[Old8Lang] {location}: {message.Split('\n', '\r')[0]}");
    }
}
