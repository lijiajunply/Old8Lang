using System.Buffers.Binary;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Semantic;

namespace Old8Lang.Compiler.Persistence;

/// <summary>
/// 基于 .NET 10 <see cref="PersistedAssemblyBuilder"/> 的 Old8Lang 持久化 CLI DLL 编译器。
/// 与现有内存 <see cref="DynamicMethod"/> 路径共享核心 <c>Visitors.CompilerVisitor</c> IL 生成逻辑，
/// 并将顶层函数、用户类、枚举、闭包与全局静态字段发射到标准 .NET CLI .dll 程序集中。
/// </summary>
public static class PersistedIlCompiler
{
    /// <summary>
    /// 从源码直接编译生成 CLI DLL。
    /// </summary>
    public static DllCompilationResult CompileToDll(
        string sourceCode,
        DllCompilationOptions options,
        ILangInterpreter interpreter,
        string? sourceFilePath = null)
    {
        var ast = interpreter.Build(sourceCode, sourceFilePath ?? "program.old8");
        return CompileToDll(ast, options, interpreter, sourceFilePath);
    }

    /// <summary>
    /// 从已解析 AST 编译生成标准 .NET CLI .dll 及配套配置文件。
    /// </summary>
    public static DllCompilationResult CompileToDll(
        BlockStatement statement,
        DllCompilationOptions options,
        ILangInterpreter interpreter,
        string? sourceFilePath = null)
    {
        var engine = Compiler.ResolveIlEngine(new CompilationOptions(Engine: options.Engine));
        if (engine == Old8Lang.Runtime.Contracts.IlEngineKind.RoslynCSharp)
        {
            return Old8Lang.Compiler.Roslyn.RoslynPersistedCompiler.CompileToDll(
                statement, options, interpreter, sourceFilePath);
        }

        var previousDeletionScope = DeletionAnalysis.Current.Value;
        try
        {
            DeletionAnalysis.Current.Value = DeletionAnalysis.Analyze(statement);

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

            if (string.IsNullOrWhiteSpace(assemblyName))
            {
                assemblyName = "Old8Program";
            }

            var entryTypeFullName = string.IsNullOrWhiteSpace(options.Namespace)
                ? options.EntryClassName
                : $"{options.Namespace.Trim()}.{options.EntryClassName}";

            // 1. 创建 .NET 10 持久化程序集构建器与模块
            var assemblyBuilder = new PersistedAssemblyBuilder(
                new AssemblyName(assemblyName),
                typeof(object).Assembly);
            var moduleBuilder = assemblyBuilder.DefineDynamicModule($"{assemblyName}.dll");

            // 2. 创建承载顶层代码、顶层函数与顶层全局静态字段的 public static 入口类
            var entryTypeBuilder = moduleBuilder.DefineType(
                entryTypeFullName,
                TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
                typeof(object));

            // 3. 顶层全局变量分析（在持久化模式下映射为 entryTypeBuilder 的 private static 字段）
            var globalSlots = GlobalVariableAnalysis.Analyze(statement, sourceFilePath ?? "", interpreter);

            // 4. 构建持久化模式 LocalManager
            var local = new LocalManager
            {
                FilePath = sourceFilePath ?? "",
                Interpreter = interpreter,
                Globals = globalSlots,
                DynamicAssembly = assemblyBuilder,
                DynamicModule = moduleBuilder,
                IsPersistedAssemblyMode = true,
                PersistedTypeBuilder = entryTypeBuilder
            };

            using var matchCapture = IlMatchRegistry.BeginPersistenceCapture();

            Compiler.RegisterGlobalStaticClasses(local);

            // 预执行模块别名导入与声明（使标准库模块、装饰器与扩展方法在编译期可见）
            foreach (var importStatement in statement.ImportStatements)
            {
                if (importStatement is ImportStatement import && import.GetModuleAlias() is { } alias)
                {
                    import.Accept(RuntimeVisitors.CreateInterpreter(interpreter.Manager));
                    local.ModuleAliases.Add(alias);
                }
            }

            statement.ExecuteDeclarations(interpreter.Manager);

            // 程序级类型推断
            var typeInferenceConfig = TypeInferenceConfig.Instance;
            if (typeInferenceConfig.EnableTypeInference)
            {
                var inferenceEngine = new TypeInferenceEngine(local);
                inferenceEngine.InferTypes(statement);
            }

            // 收集 catch 块赋值变量
            local.CatchAssignedVariables.UnionWith(CatchAssignmentScanner.Collect(statement));

            // 5. 定义 Execute() 入口方法（公共静态方法，供 Main() 或外部 C# 直接调用）
            var executeMethod = entryTypeBuilder.DefineMethod(
                "Execute",
                MethodAttributes.Public | MethodAttributes.Static,
                typeof(void),
                Type.EmptyTypes);
            var execIl = executeMethod.GetILGenerator(64 * 1024);
            var returnLabel = execIl.DefineLabel();
            local.ReturnLabel = returnLabel;

            // 每次执行前重置持久化模式的注解运行期状态（del 清除/有效注解），
            // 避免同一进程内重复加载持久化产物时互相污染。
            execIl.Emit(OpCodes.Call,
                typeof(RuntimeGlobals).GetMethod(nameof(RuntimeGlobals.ResetPersistedAnnotationState))!);

            foreach (var topLevelStatement in statement.OtherStatements)
            {
                if (topLevelStatement is EnumInit enumInit)
                {
                    enumInit.Accept(new CompilerVisitor(execIl, local));
                }
            }

            // 复用现有 CompilerVisitor 生成全部语句、顶层函数与类定义
            statement.Accept(new CompilerVisitor(execIl, local));
            execIl.MarkLabel(returnLabel);
            execIl.Emit(OpCodes.Ret);

            // 6. 如果是 ConsoleApplication，生成标准 Main(string[] args) 入口点
            MethodBuilder? mainMethod = null;
            if (options.OutputKind == DllOutputKind.ConsoleApplication)
            {
                mainMethod = entryTypeBuilder.DefineMethod(
                    "Main",
                    MethodAttributes.Public | MethodAttributes.Static,
                    typeof(void),
                    [typeof(string[])]);
                var mainIl = mainMethod.GetILGenerator(64 * 1024);
                if (options.EmitDslBootstrap)
                {
                    var bootstrapType = Type.GetType(
                        "Old8Lang.Hosting.DslArtifactBootstrap, Old8Lang.Hosting",
                        throwOnError: true)!;
                    var initialize = bootstrapType.GetMethod(
                        "Initialize",
                        BindingFlags.Public | BindingFlags.Static,
                        binder: null,
                        types: [typeof(string), typeof(string)],
                        modifiers: null)!;
                    var sourceDirectory = string.IsNullOrEmpty(sourceFilePath)
                        ? Directory.GetCurrentDirectory()
                        : Path.GetDirectoryName(Path.GetFullPath(sourceFilePath)) ?? Directory.GetCurrentDirectory();
                    var dependenciesJson = JsonSerializer.Serialize(options.DslDependencies);
                    mainIl.Emit(OpCodes.Ldstr, sourceDirectory);
                    mainIl.Emit(OpCodes.Ldstr, dependenciesJson);
                    mainIl.Emit(OpCodes.Call, initialize);
                }

                mainIl.Emit(OpCodes.Call, executeMethod);
                mainIl.Emit(OpCodes.Ret);
            }

            // 6.5 结构模式编号在编译期分配，必须写入类型初始化器供独立进程恢复。
            if (matchCapture.Entries.Count > 0)
            {
                var typeInitializer = entryTypeBuilder.DefineTypeInitializer();
                var initIl = typeInitializer.GetILGenerator(64 * 1024);
                var registerMethod = typeof(IlMatchRegistry).GetMethod(
                    nameof(IlMatchRegistry.RegisterPersistedStructuralPattern))!;
                foreach (var registration in matchCapture.Entries)
                {
                    initIl.Emit(OpCodes.Ldc_I4, registration.Id);
                    initIl.Emit(OpCodes.Ldstr, registration.DescriptorJson);
                    if (registration.ResolutionsJson is null)
                        initIl.Emit(OpCodes.Ldnull);
                    else
                        initIl.Emit(OpCodes.Ldstr, registration.ResolutionsJson);
                    initIl.Emit(OpCodes.Call, registerMethod);
                }
                initIl.Emit(OpCodes.Ret);
            }

            // 7. 完成入口类型定型
            entryTypeBuilder.CreateType();

            // 8. 生成 PE 元数据并写入内存流或 .dll 文件
            WritePeAssembly(assemblyBuilder, outputPath, options.OutputKind, mainMethod, options.OutputStream);

            // 9. 生成 .runtimeconfig.json / .deps.json 并复制运行时依赖（内存输出不落盘）
            string? runtimeConfigPath = null;
            if (!inMemory && options.GenerateRuntimeConfig && options.OutputKind == DllOutputKind.ConsoleApplication)
            {
                runtimeConfigPath = Path.Combine(outputDir, $"{assemblyName}.runtimeconfig.json");
                WriteRuntimeConfig(runtimeConfigPath, options.TargetFramework);
            }

            var copiedDeps = new List<string>();
            if (!inMemory && options.CopyRuntimeDependencies)
            {
                CopyRequiredRuntimeDependencies(outputDir, copiedDeps, options.EmitDslBootstrap);
            }

            string? depsJsonPath = null;
            if (!inMemory && options.GenerateDepsJson)
            {
                depsJsonPath = Path.Combine(outputDir, $"{assemblyName}.deps.json");
                WriteDepsJson(depsJsonPath, assemblyName, copiedDeps);
            }

            var exportedFunctions = local.PersistedStaticMethods.Keys
                .Select(k => k.Split('$')[0])
                .Distinct(StringComparer.Ordinal)
                .ToList();
            var exportedClasses = local.ClassVar.Keys
                .Where(k => !local.GlobalStaticClasses.ContainsKey(k))
                .Distinct(StringComparer.Ordinal)
                .ToList();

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
        finally
        {
            DeletionAnalysis.Current.Value = previousDeletionScope;
        }
    }

    private static void WritePeAssembly(
        PersistedAssemblyBuilder assemblyBuilder,
        string outputPath,
        DllOutputKind outputKind,
        MethodBuilder? mainMethod,
        Stream? outputStream = null)
    {
        var metadataBuilder = assemblyBuilder.GenerateMetadata(out var ilStream, out var mappedFieldData);

        // 合约程序集必须先加入，确保最终表索引宽度在序列化时已经确定。
        var contracts = new[] { Assembly.Load("System.Runtime"), Assembly.Load("System.Collections") }
            .Select(assembly =>
            {
                var name = assembly.GetName();
                var handle = metadataBuilder.AddAssemblyReference(
                    metadataBuilder.GetOrAddString(name.Name!), name.Version!, default,
                    metadataBuilder.GetOrAddBlob(name.GetPublicKeyToken()!), default, default);
                return (Assembly: assembly, Handle: handle);
            }).ToArray();

        var peHeaderBuilder = outputKind == DllOutputKind.ConsoleApplication
            ? PEHeaderBuilder.CreateExecutableHeader()
            : PEHeaderBuilder.CreateLibraryHeader();

        var entryPointHandle = mainMethod is not null
            ? MetadataTokens.MethodDefinitionHandle(mainMethod.MetadataToken)
            : default;

        var peBuilder = new ManagedPEBuilder(
            header: peHeaderBuilder,
            metadataRootBuilder: new MetadataRootBuilder(metadataBuilder),
            ilStream: ilStream,
            mappedFieldData: mappedFieldData,
            entryPoint: entryPointHandle);

        var peBlob = new BlobBuilder();
        peBuilder.Serialize(peBlob);

        var peBytes = peBlob.ToArray();
        NormalizeCoreLibTypeReferences(peBytes, contracts);
        if (outputStream is not null)
        {
            outputStream.Write(peBytes);
        }
        else
        {
            File.WriteAllBytes(outputPath, peBytes);
        }
    }

    /// <summary>
    /// 按类型选择框架合约；System.Runtime 不导出 List/Dictionary 等集合实现。
    /// 无匹配合约的类型保留 CoreLib 引用，嵌套类型继续经其父 TypeRef 解析。
    /// </summary>
    private static void NormalizeCoreLibTypeReferences(
        byte[] peBytes, (Assembly Assembly, AssemblyReferenceHandle Handle)[] contracts)
    {
        using var stream = new MemoryStream(peBytes, writable: false);
        using var peReader = new PEReader(stream);
        var reader = peReader.GetMetadataReader();
        int tableOffset = peReader.PEHeaders.MetadataStartOffset + reader.GetTableMetadataOffset(TableIndex.TypeRef);
        int rowSize = reader.GetTableRowSize(TableIndex.TypeRef);
        // ResolutionScope 是两位 tag 的 coded index：Module/ModuleRef/AssemblyRef/TypeRef。
        bool wide = new[] { TableIndex.Module, TableIndex.ModuleRef, TableIndex.AssemblyRef, TableIndex.TypeRef }
            .Any(table => reader.GetTableRowCount(table) >= (1 << 14));

        foreach (var handle in reader.TypeReferences)
        {
            var reference = reader.GetTypeReference(handle);
            if (reference.ResolutionScope.Kind != HandleKind.AssemblyReference)
            {
                continue;
            }
            var scope = reader.GetAssemblyReference((AssemblyReferenceHandle)reference.ResolutionScope);
            if (reader.GetString(scope.Name) != "System.Private.CoreLib")
            {
                continue;
            }
            string ns = reader.GetString(reference.Namespace);
            string name = reader.GetString(reference.Name);
            string fullName = string.IsNullOrEmpty(ns) ? name : $"{ns}.{name}";
            foreach (var contract in contracts)
            {
                if (contract.Assembly.GetType(fullName, throwOnError: false) is null)
                {
                    continue;
                }
                int codedIndex = (MetadataTokens.GetRowNumber(contract.Handle) << 2) | 2;
                int offset = tableOffset + (MetadataTokens.GetRowNumber(handle) - 1) * rowSize;
                if (wide)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(peBytes.AsSpan(offset, 4), codedIndex);
                }
                else
                {
                    BinaryPrimitives.WriteUInt16LittleEndian(peBytes.AsSpan(offset, 2), checked((ushort)codedIndex));
                }
                break;
            }
        }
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
        var targetName = ".NETCoreApp,Version=v10.0";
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
        // 从当前加载的 Old8Lang 运行时程序集目录复制必需的运行时依赖
        var runtimeAssemblyDir = Path.GetDirectoryName(typeof(LocalManager).Assembly.Location);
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
