using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Compiler.Verification;

/// <summary>单条 ECMA-335 IL 校验问题。</summary>
public sealed record IlVerificationIssue(string MethodName, string Message, int Offset = 0);

/// <summary>ECMA-335 IL 校验结果。</summary>
public sealed record IlVerificationResult(bool IsValid, IReadOnlyList<IlVerificationIssue> Issues)
{
    public static IlVerificationResult Success { get; } = new(true, []);

    public string ErrorSummary => string.Join("; ", Issues.Select(issue =>
        issue.Offset > 0
            ? $"{issue.MethodName} IL_{issue.Offset:X4}: {issue.Message}"
            : $"{issue.MethodName}: {issue.Message}"));
}

/// <summary>
/// 基于 <c>PersistedAssemblyBuilder</c> 内存 PE 与 <c>ILVerify</c> 的 ECMA-335 全方法 IL 校验服务。
/// 覆盖入口方法、用户类方法、闭包与异步状态机全部方法定义，不依赖执行覆盖。
/// </summary>
public static class EcmaIlVerificationService
{
    public static IlVerificationResult Verify(
        BlockStatement statement,
        ILangInterpreter interpreter,
        string? sourceFilePath = null,
        IlEngineKind? engine = null)
        => VerifyLoaded(interpreter, statement, sourceFilePath, engine);

    public static IlVerificationResult Verify(
        ILangInterpreter interpreter,
        string sourceCode,
        string? sourceFilePath = null,
        IlEngineKind? engine = null)
    {
        var ast = interpreter.Build(sourceCode, sourceFilePath ?? "verify.old8", new PreprocessorSymbols());
        return VerifyLoaded(interpreter, ast, sourceFilePath, engine);
    }

    private static IlVerificationResult VerifyLoaded(
        ILangInterpreter interpreter,
        BlockStatement statement,
        string? sourceFilePath,
        IlEngineKind? engine)
    {
        var resolvedEngine = engine ?? Compiler.ResolveIlEngine();
        if (resolvedEngine == IlEngineKind.RoslynCSharp)
        {
            try
            {
                var roslyn = RoslynIlCompiler.CompileToAssembly(
                    statement,
                    sourceFilePath ?? "verify.old8",
                    interpreter,
                    options: null,
                    outputKind: Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary,
                    assemblyName: "Old8VerifyProgram",
                    emitPdb: true);
                return VerifyAssemblyBytes(roslyn.PeBytes);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return new IlVerificationResult(false,
                [
                    new IlVerificationIssue("<compile>", ex.Message)
                ]);
            }
        }

        using var peStream = new MemoryStream();
        var compileResult = PersistedIlCompiler.CompileToDll(
            statement,
            new DllCompilationOptions
            {
                OutputPath = "Old8VerifyProgram.dll",
                OutputStream = peStream,
                OutputKind = DllOutputKind.ClassLibrary,
                AssemblyName = "Old8VerifyProgram",
                GenerateRuntimeConfig = false,
                GenerateDepsJson = false,
                CopyRuntimeDependencies = false,
                EmitDslBootstrap = false
            },
            interpreter,
            sourceFilePath);
        if (!compileResult.Success || peStream.Length == 0)
        {
            return new IlVerificationResult(false,
            [
                new IlVerificationIssue("<compile>", compileResult.ErrorMessage ?? "持久化 IL 程序集生成失败")
            ]);
        }

        return VerifyAssemblyBytes(peStream.ToArray());
    }

    public static IlVerificationResult VerifyAssemblyBytes(byte[] peBytes)
    {
        var issues = new List<IlVerificationIssue>();
        var resolver = new FileResolver(peBytes);
        try
        {
            var verifier = new ILVerify.Verifier(resolver, new ILVerify.VerifierOptions
            {
                IncludeMetadataTokensInErrorMessages = true,
                SanityChecks = true
            });
            var systemModule = typeof(object).Assembly.GetName().Name ?? "System.Private.CoreLib";
            verifier.SetSystemModuleName(new AssemblyNameInfo(systemModule));

            using var peReader = new PEReader(new MemoryStream(peBytes, writable: false));
            var metadata = peReader.GetMetadataReader();
            foreach (var result in verifier.Verify(peReader))
            {
                var methodName = ResolveMethodName(metadata, result.Method);
                var offset = 0;
                if (result.TryGetArgumentValue<int>("Offset", out var offsetArg))
                {
                    offset = offsetArg;
                }
                var detail = $"{result.Message} [{result.Code}]";
                if (result.TryGetArgumentValue<string>("Found", out var found))
                {
                    detail += $" found={found}";
                }
                if (result.TryGetArgumentValue<string>("Expected", out var expected))
                {
                    detail += $" expected={expected}";
                }
                if (result.TryGetArgumentValue<int>("Token", out var token))
                {
                    detail += $" token=0x{token:X8}";
                }
                issues.Add(new IlVerificationIssue(methodName, detail, offset));
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            issues.Add(new IlVerificationIssue("<assembly>", ex.Message));
        }
        finally
        {
            resolver.Dispose();
        }

        return new IlVerificationResult(issues.Count == 0, issues);
    }

    private static string ResolveMethodName(MetadataReader metadata, MethodDefinitionHandle handle)
    {
        if (handle.IsNil)
        {
            return "<module>";
        }

        var method = metadata.GetMethodDefinition(handle);
        var methodName = metadata.GetString(method.Name);
        var declaringType = method.GetDeclaringType();
        if (declaringType.IsNil)
        {
            return methodName;
        }

        var type = metadata.GetTypeDefinition(declaringType);
        var typeName = metadata.GetString(type.Name);
        var ns = metadata.GetString(type.Namespace);
        return string.IsNullOrEmpty(ns) ? $"{typeName}.{methodName}" : $"{ns}.{typeName}.{methodName}";
    }

    private sealed class FileResolver : ILVerify.IResolver, IDisposable
    {
        private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, PEReader> _cache = new(StringComparer.OrdinalIgnoreCase);
        private readonly byte[] _targetBytes;
        private readonly string? _targetName;

        public FileResolver(byte[] targetBytes)
        {
            _targetBytes = targetBytes;
            using (var pe = new PEReader(new MemoryStream(targetBytes, writable: false)))
            {
                _targetName = pe.GetMetadataReader().GetString(pe.GetMetadataReader().GetAssemblyDefinition().Name);
            }

            var runtimeDir = Path.GetDirectoryName(typeof(object).Assembly.Location);
            AddDirectory(runtimeDir);
            AddDirectory(AppContext.BaseDirectory);
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var location = assembly.Location;
                if (!string.IsNullOrEmpty(location) && File.Exists(location))
                {
                    _files[Path.GetFileNameWithoutExtension(location)] = location;
                }
            }
        }

        private void AddDirectory(string? directory)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(directory, "*.dll"))
            {
                _files[Path.GetFileNameWithoutExtension(file)] = file;
            }
        }

        public PEReader ResolveAssembly(AssemblyNameInfo assemblyName)
        {
            var name = assemblyName.Name;
            if (_cache.TryGetValue(name, out var cached))
            {
                return cached;
            }

            if (string.Equals(name, _targetName, StringComparison.OrdinalIgnoreCase))
            {
                var selfReader = new PEReader(new MemoryStream(_targetBytes, writable: false));
                _cache[name] = selfReader;
                return selfReader;
            }

            if (_files.TryGetValue(name, out var path))
            {
                var reader = new PEReader(File.OpenRead(path));
                _cache[name] = reader;
                return reader;
            }

            return null!;
        }

        public PEReader ResolveModule(AssemblyNameInfo referencingAssembly, string fileName)
            => ResolveAssembly(new AssemblyNameInfo(Path.GetFileNameWithoutExtension(fileName)));

        public void Dispose()
        {
            foreach (var reader in _cache.Values)
            {
                reader.Dispose();
            }
            _cache.Clear();
        }
    }
}
