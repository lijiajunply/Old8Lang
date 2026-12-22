using System.Text;

namespace Old8Lang.Ide.Core.Documents;

/// <summary>
/// 同目录临时文件 + 原子替换写回：保留原文件的 BOM 风格与 Unix 权限位；
/// 写入或替换失败时不动原文件，并把临时文件清理掉。
/// </summary>
public static class AtomicFile
{
    public static void Save(string path, string text)
    {
        var bytes = EncodeLikeOriginal(path, text);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))
                        ?? throw new IOException($"无法确定文件所在目录：{path}");
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");

        UnixFileMode? originalMode = null;
        if (!OperatingSystem.IsWindows() && File.Exists(path))
        {
            originalMode = File.GetUnixFileMode(path);
        }

        try
        {
            using (var stream = new FileStream(
                       tempPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None,
                       4096,
                       FileOptions.WriteThrough))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            if (!OperatingSystem.IsWindows() && originalMode is { } mode)
            {
                File.SetUnixFileMode(tempPath, mode);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    public static async Task SaveAsync(string path, string text, CancellationToken cancellationToken = default)
    {
        var bytes = EncodeLikeOriginal(path, text);
        var directory = Path.GetDirectoryName(Path.GetFullPath(path))
                        ?? throw new IOException($"无法确定文件所在目录：{path}");
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");

        UnixFileMode? originalMode = null;
        if (!OperatingSystem.IsWindows() && File.Exists(path))
        {
            originalMode = File.GetUnixFileMode(path);
        }

        try
        {
            await using (var stream = new FileStream(
                             tempPath,
                             FileMode.CreateNew,
                             FileAccess.Write,
                             FileShare.None,
                             4096,
                             FileOptions.WriteThrough | FileOptions.Asynchronous))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!OperatingSystem.IsWindows() && originalMode is { } mode)
            {
                File.SetUnixFileMode(tempPath, mode);
            }

            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            TryDelete(tempPath);
            throw;
        }
    }

    /// <summary>
    /// 按原文件推断编码：UTF-8 带/不带 BOM、UTF-16 LE/BE；默认 UTF-8 无 BOM。
    /// </summary>
    public static Encoding DetectEncoding(byte[] bytes)
    {
        if (bytes is [0xEF, 0xBB, 0xBF, ..])
        {
            return new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        }

        if (bytes is [0xFF, 0xFE, ..])
        {
            return new UnicodeEncoding(bigEndian: false, byteOrderMark: true);
        }

        if (bytes is [0xFE, 0xFF, ..])
        {
            return new UnicodeEncoding(bigEndian: true, byteOrderMark: true);
        }

        return new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
    }

    public static byte[] EncodeLikeOriginal(string path, string text)
    {
        Encoding encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        if (File.Exists(path))
        {
            try
            {
                var head = new byte[3];
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                var read = stream.Read(head, 0, head.Length);
                if (read == 3)
                {
                    encoding = DetectEncoding(head);
                }
                else if (read >= 2)
                {
                    encoding = DetectEncoding(head[..read]);
                }
            }
            catch (IOException)
            {
                // 读不到原文件时按无 BOM UTF-8 处理
            }
        }

        var preamble = encoding.GetPreamble();
        var body = encoding.GetBytes(text);
        if (preamble.Length == 0 || text.StartsWith('\uFEFF'))
        {
            return body;
        }

        var result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException caughtException) { System.Diagnostics.Trace.TraceWarning("{0}", caughtException); }
    }
}
