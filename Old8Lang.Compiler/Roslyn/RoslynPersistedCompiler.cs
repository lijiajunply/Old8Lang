using System.Text.Json;
using Microsoft.CodeAnalysis;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Persistence;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Compiler.Roslyn.Transpilation;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.Compiler.Roslyn;

/// <summary>Roslyn 持久化 CLI DLL 编译管线：真实 C# 转译 + Roslyn PE/PDB 输出。</summary>
public static class RoslynPersistedCompiler
{
    public static DllCompilationResult CompileToDll(
        BlockStatement statement,
        DllCompilationOptions options,
        ILangInterpreter interpreter,
        string? sourceFilePath = null)
    {
        try
        {
            var inMemory = options.OutputStream is not null;
            var outputPath = inMemory ? options.OutputPath : Path.GetFullPath(options.OutputPath);
            var outputDir = inMemory
                ? string.Empty
                : Path.GetDirectoryName(outputPath) ?? Directory.GetCurrentDirectory();
            if (!inMemory)
            {
                Directory.CreateDirectory(outputDir);
            }

            var assemblyName = string.IsNullOrWhiteSpace(options.AssemblyName)
                ? Path.GetFileNameWithoutExtension(outputPath)
                : options.AssemblyName.Trim();
            if (string.IsNullOrWhiteSpace(assemblyName)) assemblyName = "Old8Program";

            var sourcePath = sourceFilePath ?? "program.old8";
            var sourceDirectory = string.IsNullOrEmpty(sourceFilePath)
                ? Directory.GetCurrentDirectory()
                : Path.GetDirectoryName(Path.GetFullPath(sourceFilePath)) ?? Directory.GetCurrentDirectory();
            var dependenciesJson = JsonSerializer.Serialize(options.DslDependencies);
            var persisted = new RoslynPersistedOptions(
                options.Namespace,
                options.EntryClassName,
                options.OutputKind,
                options.EmitDslBootstrap,
                sourcePath,
                sourceDirectory,
                dependenciesJson);

            var module = RoslynModuleGraph.Transpile(
                statement,
                sourcePath,
                interpreter,
                interpreter.Manager.StandardLibraries,
                persisted);

            var extraReferences = new List<string>();
            AddAssemblyReference(extraReferences, "Old8Lang.Interpreter");
            AddAssemblyReference(extraReferences, "Old8Lang.Modules.Official");
            if (options.EmitDslBootstrap)
            {
                AddAssemblyReference(extraReferences, "Old8Lang.Hosting");
            }

            var outputKind = options.OutputKind == DllOutputKind.ConsoleApplication
                ? OutputKind.ConsoleApplication
                : OutputKind.DynamicallyLinkedLibrary;
            var compilation = RoslynCompilationCache.GetOrCompile(
                module.CSharpSource,
                assemblyName,
                outputKind,
                OptimizationLevel.Release,
                extraReferences,
                sourceFilePath,
                emitPdb: true,
                options.UseCache,
                options.UseDiskCache,
                () => RoslynCompilerDriver.Compile(
                    module.CSharpSource,
                    assemblyName,
                    outputKind: outputKind,
                    optimizationLevel: OptimizationLevel.Release,
                    extraReferences: extraReferences,
                    sourcePath: sourceFilePath,
                    emitPdb: true));

            if (options.OutputStream is not null)
            {
                options.OutputStream.Write(compilation.PeBytes);
            }
            else
            {
                File.WriteAllBytes(outputPath, compilation.PeBytes);
                if (compilation.PdbBytes is not null)
                {
                    File.WriteAllBytes(Path.ChangeExtension(outputPath, ".pdb"), compilation.PdbBytes);
                }
            }

            string? runtimeConfigPath = null;
            if (!inMemory && options.GenerateRuntimeConfig &&
                options.OutputKind == DllOutputKind.ConsoleApplication)
            {
                runtimeConfigPath = Path.Combine(outputDir, $"{assemblyName}.runtimeconfig.json");
                PersistedIlCompiler.WriteRuntimeConfig(runtimeConfigPath, options.TargetFramework);
            }

            var copiedDeps = new List<string>();
            if (!inMemory && options.CopyRuntimeDependencies)
            {
                PersistedIlCompiler.CopyRequiredRuntimeDependencies(
                    outputDir, copiedDeps, options.EmitDslBootstrap);
            }

            string? depsJsonPath = null;
            if (!inMemory && options.GenerateDepsJson)
            {
                depsJsonPath = Path.Combine(outputDir, $"{assemblyName}.deps.json");
                PersistedIlCompiler.WriteDepsJson(depsJsonPath, assemblyName, copiedDeps);
            }

            var (exportedFunctions, exportedClasses) = CollectExports(statement);
            var entryTypeFullName = string.IsNullOrWhiteSpace(options.Namespace)
                ? options.EntryClassName
                : $"{options.Namespace.Trim()}.{options.EntryClassName}";
            return new DllCompilationResult
            {
                Success = true,
                DllPath = outputPath,
                RuntimeConfigPath = runtimeConfigPath,
                DepsJsonPath = depsJsonPath,
                EntryTypeFullName = entryTypeFullName,
                ExportedFunctions = exportedFunctions,
                ExportedClasses = exportedClasses,
                CopiedDependencies = copiedDeps
            };
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return new DllCompilationResult
            {
                Success = false,
                ErrorMessage = ex.Message
            };
        }
    }

    private static void AddAssemblyReference(List<string> references, string assemblyName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (!string.Equals(assembly.GetName().Name, assemblyName, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(assembly.Location) && File.Exists(assembly.Location))
            {
                references.Add(assembly.Location);
                return;
            }
        }

        var candidate = Path.Combine(AppContext.BaseDirectory, assemblyName + ".dll");
        if (File.Exists(candidate)) references.Add(candidate);
    }

    private static (List<string> Functions, List<string> Classes) CollectExports(BlockStatement statement)
    {
        var functions = new List<string>();
        var classes = new List<string>();
        foreach (var child in statement.ImportStatements.Concat(statement.OtherStatements))
        {
            switch (child)
            {
                case FuncInit { Id: not null } func:
                    if (!functions.Contains(func.Id.IdName, StringComparer.Ordinal))
                        functions.Add(func.Id.IdName);
                    break;
                case AsyncFuncInit { Id: not null } asyncFunc:
                    if (!functions.Contains(asyncFunc.Id.IdName, StringComparer.Ordinal))
                        functions.Add(asyncFunc.Id.IdName);
                    break;
                case ClassInit classInit:
                    if (!classes.Contains(classInit.ClassName, StringComparer.Ordinal))
                        classes.Add(classInit.ClassName);
                    break;
            }
        }

        return (functions, classes);
    }
}
