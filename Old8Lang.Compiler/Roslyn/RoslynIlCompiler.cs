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
        return RoslynModuleGraph.Transpile(statement, path, interpreter).CSharpSource;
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
        var useCache = options?.UseCache ?? true;
        var useDiskCache = options?.UseDiskCache ?? true;
        var module = RoslynModuleGraph.Transpile(statement, path, interpreter,
            interpreter?.Manager.StandardLibraries);
        return RoslynCompilationCache.GetOrCompile(
            module.CSharpSource,
            assemblyName,
            outputKind,
            OptimizationLevel.Release,
            extraReferences: null,
            sourcePath: null,
            emitPdb,
            useCache,
            useDiskCache,
            () => RoslynCompilerDriver.Compile(
                module.CSharpSource,
                assemblyName,
                outputKind: outputKind,
                optimizationLevel: OptimizationLevel.Release,
                sourcePath: null,
                emitPdb: emitPdb));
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
        Old8Lang.Compiler.Compiler.Log("开始生成IL代码", Old8Lang.Compiler.Compiler.LogLevel.Debug);
        var module = RoslynModuleGraph.Transpile(statement, path, interpreter,
            interpreter.Manager.StandardLibraries);
        Old8Lang.Compiler.Compiler.Log("IL代码生成完成", Old8Lang.Compiler.Compiler.LogLevel.Debug);
        var assemblyName = "Old8LangDynamic_" +
                           Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(module.CSharpSource)))[..16]
                               .ToLowerInvariant();
        var compilation = RoslynCompilationCache.GetOrCompile(
            module.CSharpSource,
            assemblyName,
            OutputKind.DynamicallyLinkedLibrary,
            OptimizationLevel.Release,
            extraReferences: null,
            sourcePath: null,
            emitPdb: true,
            options.UseCache,
            options.UseDiskCache,
            () => RoslynCompilerDriver.Compile(
                module.CSharpSource,
                assemblyName,
                outputKind: OutputKind.DynamicallyLinkedLibrary,
                optimizationLevel: OptimizationLevel.Release,
                sourcePath: null));
        Old8Lang.Compiler.Compiler.Log("IL代码验证通过", Old8Lang.Compiler.Compiler.LogLevel.Debug);

        var loadContext = new CollectibleIlLoadContext(assemblyName);
        var assembly = loadContext.LoadAssembly(compilation.PeBytes, compilation.PdbBytes);
        if (debugMap is not null && Old8Lang.Runtime.Options.IlCompilerOptions.DebugLocationsEnabled)
        {
            RoslynDebugLocations.Populate(debugMap, compilation.PdbBytes, assembly, statement, path);
        }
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

            foreach (var method in moduleType.GetMethods(
                         BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                         BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                debugMap.RegisterMethod(method);
            }

            debugMap.EntryFilePath ??= path;
        }

        var context = new IlExecutionContext(interpreter, path);
        return (() =>
        {
            using var errorScope = Old8Lang.Error.Enhanced.LangErrorRuntime.BeginHostScope();
            var previousVm = Old8Lang.Bytecode.Core.VMContext.CurrentVM;
            Old8Lang.Bytecode.Core.VMContext.CurrentVM =
                new Old8Lang.Runtime.IlSupport.IlVirtualMachineAdapter(interpreter.Manager);
            var previousManager = Old8Lang.Runtime.IlSupport.RuntimeGlobalWriter.InstallContext(interpreter.Manager);
            var previousSourceProvider = Old8Exception.CurrentSourceContextProvider;
            if (interpreter is ISourceContextProvider sourceContextProvider)
            {
                Old8Exception.CurrentSourceContextProvider = sourceContextProvider;
            }

            Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.Clear();
            try
            {
                compiledModule.Execute(context);
                compiledModule.ExportGlobals(interpreter.Manager);
            }
            catch (Old8Exception)
            {
                throw;
            }
            catch (DivideByZeroException ex)
            {
                throw Old8Lang.Runtime.IlSupport.ExceptionWrapper.ToLanguageError(ex);
            }
            catch (FormatException ex)
            {
                throw new CastError(
                    Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0),
                    ex.Message);
            }
            catch (IndexOutOfRangeException ex)
            {
                throw new IndexError(
                    Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0),
                    ex.Message);
            }
            catch (HostArgumentException ex)
            {
                throw new ArgumentError(
                    Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0),
                    ex.Message);
            }
            catch (ArgumentException ex)
            {
                throw new InvalidOperationError(
                    Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0),
                    ex.Message);
            }
            catch (InvalidOperationException ex)
            {
                throw new InvalidOperationError(
                    Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0),
                    ex.Message);
            }
            catch (NullReferenceException ex)
            {
                throw new NullReferenceError(
                    Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0),
                    ex.Message);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                var errorPosition = ex is Old8Lang.Runtime.IlSupport.LangThrownException thrown &&
                                    thrown.Diagnostic?.Record?.Position is { Line: > 0 } thrownPosition
                    ? thrownPosition
                    : Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0);
                throw new Old8Exception(
                    "RUNTIME_ERROR",
                    ex.Message,
                    errorPosition,
                    innerException: ex);
            }
            finally
            {
                Old8Lang.Runtime.IlSupport.RuntimeGlobalWriter.InstallContext(previousManager);
                Old8Lang.Bytecode.Core.VMContext.CurrentVM = previousVm;
                Old8Exception.CurrentSourceContextProvider = previousSourceProvider;
                Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.Clear();
            }
        }, new WeakReference(loadContext));
    }
}
