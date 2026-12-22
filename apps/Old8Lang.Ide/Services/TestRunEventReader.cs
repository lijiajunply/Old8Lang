using System.Text;
using Old8Lang.Ide.Core.Testing;

namespace Old8Lang.Ide.Services;

/// <summary>读取测试进程输出的事件流文件并清理其临时文件。</summary>
public static class TestRunEventReader
{
    public static IReadOnlyList<TestRunEventDto> Read(string path)
    {
        try
        {
            return File.Exists(path)
                ? TestProtocol.ParseEvents(File.ReadAllText(path, Encoding.UTF8))
                : [];
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return [];
        }
    }

    public static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 忽略临时文件清理失败
        }
    }
}
