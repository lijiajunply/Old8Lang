using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Transpilation;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Compiler.Roslyn;

/// <summary>Roslyn C# 转译后端的内存执行入口。</summary>
public static class RoslynIlCompiler
{
    /// <summary>生成当前程序对应的 C# 14 源码（用于 --dump-csharp / --emit-csharp）。</summary>
    public static string GenerateSource(BlockStatement statement, string path,
        ILangInterpreter? interpreter = null)
    {
        _ = interpreter;
        return new CSharpTranspiler(statement, path).Transpile().CSharpSource;
    }

    /// <summary>将 AST 转译为 C# 并由 Roslyn 编译为 PE/PDB 字节（供 ILVerify 与 build-dll 复用）。</summary>
    public static RoslynCompilationResult CompileToAssembly(
        BlockStatement statement,
        string path,
        ILangInterpreter? interpreter,
        CompilationOptions? options = null,
        OutputKind outputKind = OutputKind.DynamicallyLinkedLibrary,
        string assemblyName = "Old8LangGenerated",
        bool emitPdb = true)
    {
        _ = options;
        var module = new CSharpTranspiler(statement, path).Transpile();
        return RoslynCompilerDriver.Compile(
            module.CSharpSource,
            assemblyName,
            outputKind: outputKind,
            optimizationLevel: OptimizationLevel.Release,
            sourcePath: null,
            emitPdb: emitPdb);
    }

    /// <summary>将 AST 转译为 C#、由 Roslyn 编译到内存程序集并返回可执行委托。</summary>
    public static Action CompileInMemory(
        BlockStatement statement,
        string path,
        ILangInterpreter interpreter,
        CompilationOptions options,
        IlDebugMap? debugMap) =>
        CompileInMemoryCollectible(statement, path, interpreter, options, debugMap).Execute;

    /// <summary>编译并返回可执行委托与加载上下文的弱引用（用于可回收性测试）。</summary>
    public static (Action Execute, WeakReference LoadContext) CompileInMemoryCollectible(
        BlockStatement statement,
        string path,
        ILangInterpreter interpreter,
        CompilationOptions options,
        IlDebugMap? debugMap)
    {
        var module = new CSharpTranspiler(statement, path).Transpile();
        var assemblyName = "Old8LangDynamic_" +
                           Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(module.CSharpSource)))[..16]
                               .ToLowerInvariant();
        var compilation = RoslynCompilerDriver.Compile(
            module.CSharpSource,
            assemblyName,
            outputKind: OutputKind.DynamicallyLinkedLibrary,
            optimizationLevel: OptimizationLevel.Release,
            sourcePath: null);

        var loadContext = new CollectibleIlLoadContext(assemblyName);
        var assembly = loadContext.LoadAssembly(compilation.PeBytes, compilation.PdbBytes);
        var moduleType = assembly.GetType(module.EntryTypeFullName, throwOnError: true)!;
        if (Activator.CreateInstance(moduleType) is not IOld8CompiledModule compiledModule)
        {
            throw new CompilerException(
                $"Roslyn 生成的模块类型 {module.EntryTypeFullName} 未实现 IOld8CompiledModule",
                new SourcePosition(0, 0));
        }

        if (debugMap is not null)
        {
            var executeMethod = moduleType.GetMethod(nameof(IOld8CompiledModule.Execute),
                BindingFlags.Public | BindingFlags.Instance);
            if (executeMethod is not null)
            {
                debugMap.Method ??= executeMethod;
                debugMap.RegisterMethod(executeMethod);
            }

            debugMap.EntryFilePath ??= path;
        }

        var context = new IlExecutionContext(interpreter, path);
        return (() =>
        {
            using var errorScope = Old8Lang.Error.Enhanced.LangErrorRuntime.BeginHostScope();
            var previousManager = Old8Lang.Runtime.IlSupport.RuntimeGlobalWriter.InstallContext(interpreter.Manager);
            try
            {
                compiledModule.Execute(context);
                compiledModule.ExportGlobals(interpreter.Manager);
            }
            finally
            {
                Old8Lang.Runtime.IlSupport.RuntimeGlobalWriter.InstallContext(previousManager);
            }
        }, new WeakReference(loadContext));
    }
}
