using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Persistence;

/// <summary>
/// 基于 .NET 10 <see cref="PersistedAssemblyBuilder"/> 的 Old8Lang 持久化 CLI DLL 编译器。
/// 与现有内存 <see cref="DynamicMethod"/> 路径共享核心 <see cref="Visitors.CompilerVisitor"/> IL 生成逻辑，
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
        try
        {
            var outputPath = Path.GetFullPath(options.OutputPath);
            var outputDir = Path.GetDirectoryName(outputPath) ?? Directory.GetCurrentDirectory();
            Directory.CreateDirectory(outputDir);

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
            var execIl = executeMethod.GetILGenerator();
            var returnLabel = execIl.DefineLabel();
            local.ReturnLabel = returnLabel;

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
                var mainIl = mainMethod.GetILGenerator();
                mainIl.Emit(OpCodes.Call, executeMethod);
                mainIl.Emit(OpCodes.Ret);
            }

            // 7. 完成入口类型定型
            entryTypeBuilder.CreateType();

            // 8. 生成 PE 元数据并写入 .dll 文件
            WritePeAssembly(assemblyBuilder, outputPath, options.OutputKind, mainMethod);

            // 9. 生成 .runtimeconfig.json / .deps.json 并复制运行时依赖
            string? runtimeConfigPath = null;
            if (options.GenerateRuntimeConfig && options.OutputKind == DllOutputKind.ConsoleApplication)
            {
                runtimeConfigPath = Path.Combine(outputDir, $"{assemblyName}.runtimeconfig.json");
                WriteRuntimeConfig(runtimeConfigPath, options.TargetFramework);
            }

            var copiedDeps = new List<string>();
            if (options.CopyRuntimeDependencies)
            {
                CopyRequiredRuntimeDependencies(outputDir, copiedDeps);
            }

            string? depsJsonPath = null;
            if (options.GenerateDepsJson)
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
        catch (Exception ex)
        {
            return new DllCompilationResult
            {
                Success = false,
                ErrorMessage = ex.Message
            };
        }
    }

    private static void WritePeAssembly(
        PersistedAssemblyBuilder assemblyBuilder,
        string outputPath,
        DllOutputKind outputKind,
        MethodBuilder? mainMethod)
    {
        var metadataBuilder = assemblyBuilder.GenerateMetadata(out var ilStream, out var mappedFieldData);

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
        NormalizeCoreLibAssemblyReference(peBytes);
        File.WriteAllBytes(outputPath, peBytes);
    }

    /// <summary>
    /// 将 PersistedAssemblyBuilder 发射的 System.Private.CoreLib 程序集引用
    /// 按 ECMA-335 元数据规范原地规范化为 System.Runtime，使生成的 .dll 可被 Roslyn C# 项目直接引用。
    /// </summary>
    private static void NormalizeCoreLibAssemblyReference(byte[] peBytes)
    {
        ReadOnlySpan<byte> coreLibToken = [0x7c, 0xec, 0x85, 0xd7, 0xbe, 0xa7, 0x79, 0x8e];
        ReadOnlySpan<byte> sysRuntimeToken = [0xb0, 0x3f, 0x5f, 0x7f, 0x11, 0xd5, 0x0a, 0x3a];
        ReadOnlySpan<byte> coreLibNameBytes = "System.Private.CoreLib"u8;
        ReadOnlySpan<byte> sysRuntimeNameBytes = "System.Runtime"u8;

        int metadataStartOffset;
        int stringsHeapOffset = -1;
        int blobHeapOffset = -1;
        int targetNameHeapOffset = -1;
        int targetBlobHeapOffset = -1;

        using (var ms = new MemoryStream(peBytes, writable: false))
        using (var peReader = new PEReader(ms))
        {
            if (!peReader.HasMetadata) return;
            var metadataReader = peReader.GetMetadataReader();
            foreach (var handle in metadataReader.AssemblyReferences)
            {
                var aref = metadataReader.GetAssemblyReference(handle);
                if (metadataReader.GetString(aref.Name) == "System.Private.CoreLib")
                {
                    targetNameHeapOffset = MetadataTokens.GetHeapOffset(aref.Name);
                    if (!aref.PublicKeyOrToken.IsNil)
                    {
                        targetBlobHeapOffset = MetadataTokens.GetHeapOffset(aref.PublicKeyOrToken);
                    }
                    break;
                }
            }

            if (targetNameHeapOffset < 0) return;

            var corHeader = peReader.PEHeaders.CorHeader;
            if (corHeader == null) return;
            if (!peReader.PEHeaders.TryGetDirectoryOffset(corHeader.MetadataDirectory, out metadataStartOffset))
            {
                return;
            }

            // 读取 ECMA-335 元数据根的流头，定位 #Strings 与 #Blob 堆的精确文件偏移
            int pos = metadataStartOffset + 12; // Signature(4) + Major(2) + Minor(2) + Reserved(4)
            int versionLen = BitConverter.ToInt32(peBytes, pos);
            pos += 4 + versionLen;
            pos += 2; // Flags
            ushort streamCount = BitConverter.ToUInt16(peBytes, pos);
            pos += 2;

            for (int i = 0; i < streamCount; i++)
            {
                int streamOffset = BitConverter.ToInt32(peBytes, pos);
                pos += 8; // offset(4) + size(4)

                int nameStart = pos;
                while (pos < peBytes.Length && peBytes[pos] != 0) pos++;
                var streamName = System.Text.Encoding.ASCII.GetString(peBytes, nameStart, pos - nameStart);
                pos++; // skip null terminator
                while ((pos - metadataStartOffset) % 4 != 0) pos++; // 4-byte align

                if (streamName == "#Strings")
                {
                    stringsHeapOffset = metadataStartOffset + streamOffset;
                }
                else if (streamName == "#Blob")
                {
                    blobHeapOffset = metadataStartOffset + streamOffset;
                }
            }
        }

        if (stringsHeapOffset >= 0 && targetNameHeapOffset >= 0)
        {
            int fileNameOffset = stringsHeapOffset + targetNameHeapOffset;
            if (peBytes.AsSpan(fileNameOffset, coreLibNameBytes.Length).SequenceEqual(coreLibNameBytes))
            {
                sysRuntimeNameBytes.CopyTo(peBytes.AsSpan(fileNameOffset, sysRuntimeNameBytes.Length));
                peBytes.AsSpan(fileNameOffset + sysRuntimeNameBytes.Length,
                    coreLibNameBytes.Length - sysRuntimeNameBytes.Length).Clear();
            }
        }

        if (blobHeapOffset >= 0 && targetBlobHeapOffset >= 0)
        {
            int fileBlobOffset = blobHeapOffset + targetBlobHeapOffset;
            // 读取 ECMA-335 压缩整数长度（1 字节 <= 127，2 字节 0x80..0xBF 表示 14 位长度）
            int headerBytes;
            int blobLen;
            byte b0 = peBytes[fileBlobOffset];
            if ((b0 & 0x80) == 0)
            {
                headerBytes = 1;
                blobLen = b0;
            }
            else if ((b0 & 0xC0) == 0x80 && fileBlobOffset + 1 < peBytes.Length)
            {
                headerBytes = 2;
                blobLen = ((b0 & 0x3F) << 8) | peBytes[fileBlobOffset + 1];
            }
            else
            {
                headerBytes = 0;
                blobLen = 0;
            }

            if (blobLen == 8 && fileBlobOffset + headerBytes + 8 <= peBytes.Length)
            {
                sysRuntimeToken.CopyTo(peBytes.AsSpan(fileBlobOffset + headerBytes, 8));
            }
            else if (blobLen > 8 && fileBlobOffset + headerBytes + blobLen <= peBytes.Length)
            {
                var sysRuntimePubKey = Assembly.Load("System.Runtime").GetName().GetPublicKey();
                if (sysRuntimePubKey is not null && sysRuntimePubKey.Length == blobLen)
                {
                    sysRuntimePubKey.AsSpan().CopyTo(peBytes.AsSpan(fileBlobOffset + headerBytes, blobLen));
                }
            }
        }
    }

    private static void WriteRuntimeConfig(string path, string targetFramework)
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

    private static void WriteDepsJson(string path, string assemblyName, IReadOnlyList<string> dependencyDllNames)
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

    private static void CopyRequiredRuntimeDependencies(string outputDir, List<string> copiedDeps)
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
            "Old8Lang.Concurrency.dll",
            "Old8Lang.Observability.dll",
            "Old8Lang.ProjectSystem.dll",
            "Old8Lang.Modules.Abstractions.dll",
            "Old8Lang.Modules.Official.dll",
            "Old8LangLib.dll",
            "Old8Lang.NetLib.dll",
            "Old8Lang.SerializationLib.dll",
            "Old8Lang.DatabaseLib.dll",
            "Old8Lang.MachineLearningLib.dll"
        ];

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
