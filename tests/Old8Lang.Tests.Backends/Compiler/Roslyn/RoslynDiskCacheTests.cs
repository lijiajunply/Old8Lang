using Old8Lang.Compiler;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Microsoft.CodeAnalysis;
using CompilationOptions = Old8Lang.Compiler.CompilationOptions;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Runtime.Options;

namespace Old8Lang.Tests.Backends.Compiler.Roslyn;

[Collection("Sequential")]
public class RoslynDiskCacheTests
{
    private static Action Compile(string code, string fileName, bool useCache = true, bool useDiskCache = true,
        PreprocessorSymbols? symbols = null)
    {
        var interpreter = new LangInterpreter();
        var ast = interpreter.Build(code, fileName, symbols ?? new PreprocessorSymbols());
        return Old8Lang.Compiler.Compiler.Compile(ast, fileName, interpreter,
            new CompilationOptions(Engine: IlEngineKind.RoslynCSharp,
                UseCache: useCache, UseDiskCache: useDiskCache));
    }

    private static string WithTempCache(Action action)
    {
        var directory = Path.Combine(Path.GetTempPath(), $"o8_roslyn_cache_{Guid.NewGuid():N}");
        var previous = Environment.GetEnvironmentVariable("O8_IL_CACHE_DIR");
        try
        {
            Environment.SetEnvironmentVariable("O8_IL_CACHE_DIR", directory);
            RoslynCompilationCache.ClearMemoryCache();
            RoslynCompilationCache.ResetStats();
            action();
            return directory;
        }
        finally
        {
            Environment.SetEnvironmentVariable("O8_IL_CACHE_DIR", previous);
            try
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                                                  or ArgumentException or NotSupportedException
                                                  or System.Security.SecurityException or ObjectDisposedException)
            {
                // 临时目录清理失败不影响断言。
            }
        }
    }

    [Fact]
    public void L1AndL2Cache_HitAndNoCacheBypasses()
    {
        WithTempCache(() =>
        {
            const string code = "a <- 1 + 2\n";
            const string path = "cache_l1_l2.old8";
            Compile(code, path)();
            Assert.Equal(0, RoslynCompilationCache.L1Hits);
            Assert.Equal(0, RoslynCompilationCache.L2Hits);
            Assert.Equal(1, RoslynCompilationCache.Compilations);

            Compile(code, path)();
            Assert.Equal(1, RoslynCompilationCache.L1Hits);
            Assert.Equal(1, RoslynCompilationCache.Compilations);

            RoslynCompilationCache.ClearMemoryCache();
            Compile(code, path)();
            Assert.Equal(1, RoslynCompilationCache.L2Hits);
            Assert.Equal(1, RoslynCompilationCache.Compilations);
            var files = Directory.GetFiles(RoslynCompilationCache.CacheDirectory, "*.dll");
            Assert.Single(files);
            Assert.True(File.Exists(Path.ChangeExtension(files[0], ".pdb")));

            Compile(code, path, useCache: false, useDiskCache: false)();
            Assert.Equal(2, RoslynCompilationCache.Compilations);
        });
    }

    [Fact]
    public void CacheKeyChanges_OnMainSourceChange()
    {
        WithTempCache(() =>
        {
            Compile("a <- 1\n", "cache_source.old8")();
            Assert.Equal(1, RoslynCompilationCache.Compilations);
            Compile("a <- 2\n", "cache_source.old8")();
            Assert.Equal(2, RoslynCompilationCache.Compilations);
            Assert.Equal(2, Directory.GetFiles(RoslynCompilationCache.CacheDirectory, "*.dll").Length);
        });
    }

    [Fact]
    public void CacheKeyChanges_OnImportedModuleChange()
    {
        WithTempCache(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), $"o8_cache_import_{Guid.NewGuid():N}");
            Directory.CreateDirectory(directory);
            try
            {
                var mainPath = Path.Combine(directory, "main.old8");
                var libPath = Path.Combine(directory, "lib.old8");
                const string main = "import \"./lib.old8\"\nresult <- value\n";
                File.WriteAllText(mainPath, main);
                File.WriteAllText(libPath, "value <- 1\n");
                Compile(main, mainPath)();
                Assert.Equal(1, RoslynCompilationCache.Compilations);

                File.WriteAllText(libPath, "value <- 2\n");
                Compile(main, mainPath)();
                Assert.Equal(2, RoslynCompilationCache.Compilations);
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
        });
    }

    [Fact]
    public void CacheKeyChanges_OnPreprocessorSymbolChange()
    {
        WithTempCache(() =>
        {
            const string code = "#if FLAG\nresult <- 1\n#else\nresult <- 2\n#endif\n";
            Compile(code, "cache_symbol.old8", symbols: new PreprocessorSymbols(["FLAG"]))();
            Assert.Equal(1, RoslynCompilationCache.Compilations);
            Compile(code, "cache_symbol.old8", symbols: new PreprocessorSymbols())();
            Assert.Equal(2, RoslynCompilationCache.Compilations);
        });
    }

    [Fact]
    public void CacheKeyChanges_OnExternalReferenceTimestampOrSizeChange()
    {
        WithTempCache(() =>
        {
            var referencePath = Path.Combine(Path.GetTempPath(), $"o8_cache_ref_{Guid.NewGuid():N}.dll");
            try
            {
                File.WriteAllBytes(referencePath, [1, 2, 3]);
                var compileCount = 0;
                RoslynCompilationResult Compile()
                {
                    compileCount++;
                    return new RoslynCompilationResult(
                        [1, 2, 3],
                        null,
                        "probe",
                        []);
                }

                RoslynCompilationCache.GetOrCompile("probe", "CacheProbeAssembly",
                    OutputKind.DynamicallyLinkedLibrary, OptimizationLevel.Release,
                    [referencePath], null, emitPdb: false, useCache: true, useDiskCache: true, Compile);
                Assert.Equal(1, compileCount);

                RoslynCompilationCache.GetOrCompile("probe", "CacheProbeAssembly",
                    OutputKind.DynamicallyLinkedLibrary, OptimizationLevel.Release,
                    [referencePath], null, emitPdb: false, useCache: true, useDiskCache: true, Compile);
                Assert.Equal(1, compileCount);

                RoslynCompilationCache.ClearMemoryCache();
                File.WriteAllBytes(referencePath, [1, 2, 3, 4]);
                File.SetLastWriteTimeUtc(referencePath, DateTime.UtcNow.AddSeconds(5));
                RoslynCompilationCache.GetOrCompile("probe", "CacheProbeAssembly",
                    OutputKind.DynamicallyLinkedLibrary, OptimizationLevel.Release,
                    [referencePath], null, emitPdb: false, useCache: true, useDiskCache: true, Compile);
                Assert.Equal(2, compileCount);
            }
            finally
            {
                if (File.Exists(referencePath)) File.Delete(referencePath);
            }
        });
    }

    [Fact]
    public void CacheKeyChanges_OnFunctionProfilingToggle()
    {
        WithTempCache(() =>
        {
            const string code = "func work(x:int) -> int { return x + 1 }\nresult <- work(1)\n";
            var previous = IlCompilerOptions.FunctionProfilingEnabled;
            try
            {
                IlCompilerOptions.FunctionProfilingEnabled = false;
                Compile(code, "cache_perf.old8");
                Assert.Equal(1, RoslynCompilationCache.Compilations);
                IlCompilerOptions.FunctionProfilingEnabled = true;
                Compile(code, "cache_perf.old8");
                Assert.Equal(2, RoslynCompilationCache.Compilations);
            }
            finally
            {
                IlCompilerOptions.FunctionProfilingEnabled = previous;
            }
        });
    }
}
