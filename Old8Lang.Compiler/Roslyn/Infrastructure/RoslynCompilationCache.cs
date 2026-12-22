using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Emit;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Compiler.Roslyn.Infrastructure;

/// <summary>
/// Roslyn 转译产物的两级缓存：L1 进程内并发缓存 + L2 磁盘 SHA256 缓存。
/// 缓存键由生成源码、编译选项与运行时版本构成，任何源码/选项变化都会重新编译。
/// </summary>
public static class RoslynCompilationCache
{
    private const string CacheFormatVersion = "o8-roslyn-cache-v2";
    private static readonly ConcurrentDictionary<string, CachedCompilation> L1 = new(StringComparer.Ordinal);
    private static long _l1Hits;
    private static long _l2Hits;
    private static long _compilations;

    private sealed record CachedCompilation(byte[] PeBytes, byte[]? PdbBytes);

    public static long L1Hits => Interlocked.Read(ref _l1Hits);
    public static long L2Hits => Interlocked.Read(ref _l2Hits);
    public static long Compilations => Interlocked.Read(ref _compilations);

    public static void ClearMemoryCache() => L1.Clear();

    public static void ResetStats()
    {
        Interlocked.Exchange(ref _l1Hits, 0);
        Interlocked.Exchange(ref _l2Hits, 0);
        Interlocked.Exchange(ref _compilations, 0);
    }

    public static string CacheDirectory
    {
        get
        {
            var configured = Environment.GetEnvironmentVariable("O8_IL_CACHE_DIR");
            if (!string.IsNullOrWhiteSpace(configured)) return configured;
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, ".old8lang", "il-cache");
        }
    }

    public static RoslynCompilationResult GetOrCompile(
        string source,
        string assemblyName,
        OutputKind outputKind,
        OptimizationLevel optimizationLevel,
        IEnumerable<string>? extraReferences,
        string? sourcePath,
        bool emitPdb,
        bool useCache,
        bool useDiskCache,
        Func<RoslynCompilationResult> compile)
    {
        if (!useCache)
        {
            Interlocked.Increment(ref _compilations);
            return compile();
        }

        var key = ComputeKey(source, assemblyName, outputKind, optimizationLevel, extraReferences,
            sourcePath, emitPdb);
        if (L1.TryGetValue(key, out var memoryHit))
        {
            Interlocked.Increment(ref _l1Hits);
            return CreateResult(memoryHit, source);
        }

        if (useDiskCache && TryReadDisk(key, emitPdb, out var diskHit))
        {
            Interlocked.Increment(ref _l2Hits);
            L1.TryAdd(key, diskHit);
            return CreateResult(diskHit, source);
        }

        Interlocked.Increment(ref _compilations);
        var compiled = compile();
        if (!compiled.Success) return compiled;
        var cached = new CachedCompilation(compiled.PeBytes, compiled.PdbBytes);
        L1.TryAdd(key, cached);
        if (useDiskCache) TryWriteDisk(key, cached);
        return compiled;
    }

    private static RoslynCompilationResult CreateResult(CachedCompilation cached, string source) =>
        new(cached.PeBytes, cached.PdbBytes, source, []);

    private static string ComputeKey(string source, string assemblyName, OutputKind outputKind,
        OptimizationLevel optimizationLevel, IEnumerable<string>? extraReferences, string? sourcePath,
        bool emitPdb)
    {
        var builder = new StringBuilder(source.Length + 512);
        builder.Append(CacheFormatVersion).Append('\n')
            .Append(typeof(object).Assembly.GetName().Version).Append('\n')
            .Append(typeof(RoslynCompilationCache).Assembly.ManifestModule.ModuleVersionId).Append('\n')
            .Append(typeof(IOld8CompiledModule).Assembly.ManifestModule.ModuleVersionId).Append('\n')
            .Append(assemblyName).Append('\n')
            .Append((int)outputKind).Append('\n')
            .Append((int)optimizationLevel).Append('\n')
            .Append(emitPdb ? '1' : '0').Append('\n')
            .Append(sourcePath ?? string.Empty).Append('\n');
        if (extraReferences is not null)
        {
            foreach (var reference in extraReferences.OrderBy(static path => path, StringComparer.Ordinal))
            {
                builder.Append(reference).Append('\n');
                try
                {
                    var info = new FileInfo(reference);
                    if (info.Exists)
                    {
                        builder.Append(info.Length).Append(':')
                            .Append(info.LastWriteTimeUtc.Ticks).Append('\n');
                    }
                    else
                    {
                        builder.Append("missing\n");
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                                      or NotSupportedException or ArgumentException
                                                      or System.Security.SecurityException)
                {
                    builder.Append("unreadable\n");
                }
            }
        }

        builder.Append(source);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static bool TryReadDisk(string key, bool emitPdb, out CachedCompilation result)
    {
        result = null!;
        try
        {
            var directory = CacheDirectory;
            var pePath = Path.Combine(directory, key + ".dll");
            if (!File.Exists(pePath)) return false;
            byte[] pe;
            try
            {
                pe = File.ReadAllBytes(pePath);
            }
            catch (IOException)
            {
                return false;
            }

            byte[]? pdb = null;
            if (emitPdb)
            {
                var pdbPath = Path.Combine(directory, key + ".pdb");
                if (!File.Exists(pdbPath)) return false;
                try
                {
                    pdb = File.ReadAllBytes(pdbPath);
                }
                catch (IOException)
                {
                    return false;
                }
            }

            if (pe.Length == 0) return false;
            result = new CachedCompilation(pe, pdb);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or NotSupportedException or ArgumentException
                                              or System.Security.SecurityException)
        {
            return false;
        }
    }

    private static void TryWriteDisk(string key, CachedCompilation compilation)
    {
        try
        {
            var directory = CacheDirectory;
            Directory.CreateDirectory(directory);
            WriteAtomic(Path.Combine(directory, key + ".dll"), compilation.PeBytes);
            if (compilation.PdbBytes is { Length: > 0 } pdb)
            {
                WriteAtomic(Path.Combine(directory, key + ".pdb"), pdb);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                              or NotSupportedException or ArgumentException
                                              or System.Security.SecurityException)
        {
            // 缓存写入失败不影响编译执行。
        }
    }

    private static void WriteAtomic(string path, byte[] bytes)
    {
        var tempPath = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(tempPath, bytes);
            File.Move(tempPath, path, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                                  or NotSupportedException or ArgumentException
                                                  or System.Security.SecurityException)
            {
                // 清理临时文件失败忽略。
            }
        }
    }
}
