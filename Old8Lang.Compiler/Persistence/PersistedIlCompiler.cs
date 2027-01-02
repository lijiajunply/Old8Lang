using System.Text.Json;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Interpreter;

namespace Old8Lang.Compiler.Persistence;

/// <summary>
/// 持久化 CLI DLL 编译器入口：统一委托 Roslyn PE+PDB 输出管线。
/// </summary>
public static class PersistedIlCompiler
{
    /// <summary>从源码直接编译生成 CLI DLL。</summary>
    public static DllCompilationResult CompileToDll(
        string sourceCode,
        DllCompilationOptions options,
        ILangInterpreter interpreter,
        string? sourceFilePath = null)
    {
        var ast = interpreter.Build(sourceCode, sourceFilePath ?? "program.old8");
        return CompileToDll(ast, options, interpreter, sourceFilePath);
    }

    /// <summary>从已解析 AST 编译生成标准 .NET CLI .dll 及配套配置文件。</summary>
    public static DllCompilationResult CompileToDll(
        BlockStatement statement,
        DllCompilationOptions options,
        ILangInterpreter interpreter,
        string? sourceFilePath = null)
    {
        return RoslynPersistedCompiler.CompileToDll(statement, options, interpreter, sourceFilePath);
    }

    internal static void WriteRuntimeConfig(string path, string targetFramework)
    {
        var frameworkVersion = Environment.Version;
        var versionStr = $"{frameworkVersion.Major}.{frameworkVersion.Minor}.0";

        var config = new
        {
            runtimeOptions = new
            {
                tfm = targetFramework,
                framework = new
                {
                    name = "Microsoft.NETCore.App",
                    version = versionStr
                }
            }
        };

        var json = JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }

    internal static void WriteDepsJson(string path, string assemblyName, IReadOnlyList<string> dependencyDllNames)
    {
        const string targetName = ".NETCoreApp,Version=v10.0";
        var runtimeAssets = new Dictionary<string, object>
        {
            [$"{assemblyName}.dll"] = new { }
        };

        foreach (var depFile in dependencyDllNames)
        {
            runtimeAssets[depFile] = new { };
        }

        var targets = new Dictionary<string, object>
        {
            [targetName] = new Dictionary<string, object>
            {
                [$"{assemblyName}/1.0.0"] = new
                {
                    runtime = runtimeAssets
                }
            }
        };

        var libraries = new Dictionary<string, object>
        {
            [$"{assemblyName}/1.0.0"] = new
            {
                type = "project",
                serviceable = false,
                sha512 = ""
            }
        };

        var deps = new
        {
            runtimeTarget = new
            {
                name = targetName,
                signature = ""
            },
            compilationOptions = new { },
            targets,
            libraries
        };

        var json = JsonSerializer.Serialize(deps, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(path, json);
    }

    internal static void CopyRequiredRuntimeDependencies(
        string outputDir,
        List<string> copiedDeps,
        bool includeDslHosting)
    {
        var runtimeAssemblyDir = Path.GetDirectoryName(typeof(IlDebugMap).Assembly.Location);
        if (string.IsNullOrEmpty(runtimeAssemblyDir) || !Directory.Exists(runtimeAssemblyDir))
        {
            return;
        }

        string[] requiredDlls =
        [
            "Old8Lang.Runtime.dll",
            "Old8Lang.Compiler.dll",
            "Old8Lang.Core.dll",
            "Old8Lang.Syntax.dll",
            "Old8Lang.Interpreter.dll",
            "Old8Lang.Concurrency.dll",
            "Old8Lang.Observability.dll",
            "Old8Lang.ProjectSystem.dll",
            "Old8Lang.Modules.Abstractions.dll",
            "Old8Lang.Modules.Gui.dll",
            "Old8Lang.Modules.Official.dll",
            "Old8Lang.GuiLib.dll",
            "Old8LangLib.dll",
            "Old8Lang.NetLib.dll",
            "Old8Lang.SerializationLib.dll",
            "Old8Lang.DatabaseLib.dll",
            "Old8Lang.MachineLearningLib.dll"
        ];

        if (includeDslHosting)
        {
            requiredDlls =
            [
                .. requiredDlls,
                "Old8Lang.Hosting.dll",
                "Old8Lang.VirtualMachine.dll"
            ];
        }

        foreach (var dllName in requiredDlls)
        {
            var src = Path.Combine(runtimeAssemblyDir, dllName);
            if (!File.Exists(src))
            {
                continue;
            }

            var dst = Path.Combine(outputDir, dllName);
            if (!string.Equals(Path.GetFullPath(src), Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(src, dst, overwrite: true);
            }
            copiedDeps.Add(dllName);
        }
    }
}
