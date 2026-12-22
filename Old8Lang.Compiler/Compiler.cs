using System.Reflection.Emit;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.TypeSystem;

using Old8Lang.Runtime.IlSupport;
using Old8Lang.Runtime.Options;
using Old8Lang.Semantic;
using Old8Lang.Compiler.Roslyn;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Compiler;

/// <summary>
/// Old8Lang编译器，负责将抽象语法树(AST)转换为IL代码并执行
/// </summary>
/// <remarks>
/// 该类是Old8Lang编译器的核心组件，主要负责：
/// - 将AST编译为动态方法
/// - 生成IL代码
/// - 验证IL代码的正确性
/// - 处理编译错误和日志输出
/// - 支持不同级别的日志记录
/// </remarks>
public static class Compiler
{
    /// <summary>
    /// 调试输出开关，默认为关闭
    /// </summary>
    public static bool DebugOutputEnabled
    {
        get => IlCompilerOptions.DebugOutputEnabled;
        set => IlCompilerOptions.DebugOutputEnabled = value;
    }

    /// <summary>
    /// IL代码验证开关，默认为开启
    /// </summary>
    public static bool IlVerificationEnabled
    {
        get => IlCompilerOptions.IlVerificationEnabled;
        set => IlCompilerOptions.IlVerificationEnabled = value;
    }

    /// <summary>
    /// 启用异步状态机 await 编译。
    /// </summary>
    public static bool EnableAsyncStateMachineAwait
    {
        get => IlCompilerOptions.EnableAsyncStateMachineAwait;
        set => IlCompilerOptions.EnableAsyncStateMachineAwait = value;
    }

    /// <summary>
    /// 日志级别枚举，用于控制编译过程中的日志输出
    /// </summary>
    public enum LogLevel
    {
        /// <summary>
        /// 仅输出错误信息
        /// </summary>
        Error,

        /// <summary>
        /// 输出错误和警告信息
        /// </summary>
        Warning,

        /// <summary>
        /// 输出错误、警告和信息
        /// </summary>
        Info,

        /// <summary>
        /// 输出所有信息，包括调试信息
        /// </summary>
        Debug
    }

    /// <summary>
    /// 当前异步执行上下文的日志级别，默认 Error；使用 <see cref="AsyncLocal{T}"/> 隔离并行编译。
    /// </summary>
    private static readonly AsyncLocal<int?> CurrentLogLevelState = new();

    /// <summary>
    /// 当前编译调用显式传入的实例级配置；未传入时回退到静态/AsyncLocal 兼容开关。
    /// </summary>
    private static readonly AsyncLocal<CompilationOptions?> ActiveOptions = new();

    public static LogLevel CurrentLogLevel
    {
        get => (LogLevel)(CurrentLogLevelState.Value ?? (int)LogLevel.Error);
        set => CurrentLogLevelState.Value = (int)value;
    }

    private static bool EffectiveDebugOutput => ActiveOptions.Value?.DebugOutput ?? DebugOutputEnabled;

    internal static bool EffectiveIlVerification => ActiveOptions.Value?.VerifyIl ?? IlVerificationEnabled;

    internal static LogLevel EffectiveLogLevel => ActiveOptions.Value is { } options
        ? options.LogLevel switch
        {
            CompilerLogLevel.Warning => LogLevel.Warning,
            CompilerLogLevel.Info => LogLevel.Info,
            CompilerLogLevel.Debug => LogLevel.Debug,
            _ => LogLevel.Error
        }
        : CurrentLogLevel;

    private static IDisposable PushCompilationOptions(CompilationOptions options)
    {
        var previous = ActiveOptions.Value;
        ActiveOptions.Value = options;
        return new CompilationOptionsScope(() => ActiveOptions.Value = previous);
    }

    private sealed class CompilationOptionsScope(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    /// <summary>
    /// 获取或设置类型推断配置
    /// </summary>
    public static TypeInferenceConfig TypeInferenceConfig => TypeInferenceConfig.Instance;

    /// <summary>
    /// 启用或禁用渐进式类型推断（默认：true）
    /// </summary>
    public static bool EnableTypeInference
    {
        get => TypeInferenceConfig.EnableTypeInference;
        set => TypeInferenceConfig.EnableTypeInference = value;
    }

    /// <summary>
    /// 启用或禁用类型推断调试输出（默认：禁用）
    /// </summary>
    public static bool TypeInferenceDebugOutput
    {
        get => TypeInferenceConfig.DebugOutput;
        set => TypeInferenceConfig.DebugOutput = value;
    }

    /// <summary>
    /// 条件输出调试信息
    /// </summary>
    /// <param name="message">调试信息</param>
    /// <param name="level">日志级别</param>
    internal static void Log(string message, LogLevel level = LogLevel.Info)
    {
        if (!EffectiveDebugOutput && level > LogLevel.Info)
            return;

        if (level > EffectiveLogLevel)
            return;

        string levelPrefix = level switch
        {
            LogLevel.Error => "[编译错误]",
            LogLevel.Warning => "[编译警告]",
            LogLevel.Info => "[编译信息]",
            LogLevel.Debug => "[编译调试]",
            _ => "[编译日志]"
        };

        if (level == LogLevel.Error)
            ExecutionOutput.ErrorWriteLine($"{levelPrefix} {message}");
        else
            ExecutionOutput.WriteLine($"{levelPrefix} {message}");
    }

    /// <summary>
    /// 条件输出格式化调试信息
    /// </summary>
    /// <param name="format">格式化字符串</param>
    /// <param name="level">日志级别</param>
    /// <param name="args">格式化参数</param>
    internal static void LogFormat(string format, LogLevel level = LogLevel.Info, params object[] args)
    {
        if (!EffectiveDebugOutput && level > LogLevel.Info)
            return;

        if (level > EffectiveLogLevel)
            return;

        string levelPrefix = level switch
        {
            LogLevel.Error => "[编译错误]",
            LogLevel.Warning => "[编译警告]",
            LogLevel.Info => "[编译信息]",
            LogLevel.Debug => "[编译调试]",
            _ => "[编译日志]"
        };

        string message = string.Format(format, args);

        if (level == LogLevel.Error)
            ExecutionOutput.ErrorWriteLine($"{levelPrefix} {message}");
        else
            ExecutionOutput.WriteLine($"{levelPrefix} {message}");
    }

    /// <summary>
    /// 生成“把顶层变量写回解释器管理器”的 IL。
    /// 这段代码放在返回标签之后，因此顶层 <c>return</c> 也会经过它。
    /// </summary>
    internal static void EmitGlobalWriteBack(ILGenerator ilGenerator, LocalManager local)
    {
        var writeMethod = typeof(RuntimeGlobalWriter).GetMethod(nameof(RuntimeGlobalWriter.Write))!;

        foreach (var (name, localBuilder) in local.LocalVar)
        {
            if (string.IsNullOrEmpty(name))
            {
                continue;
            }

            ilGenerator.Emit(OpCodes.Ldstr, name);
            if (local.TryGetSharedCapturedLocal(name, out var sharedCaptured))
            {
                // 被共享捕获单元接管的变量，真实值只写进 Cell 数组，
                // 局部槽位在接管后不再更新，必须从 Cell 读取。
                // 顶层 return 可能在创建闭包之前跳到这里，Cell 尚未分配，需回退到局部槽位。
                var cellMissing = ilGenerator.DefineLabel();
                var valueLoaded = ilGenerator.DefineLabel();
                local.EmitLoadSharedCaptureCell(ilGenerator, sharedCaptured);
                ilGenerator.Emit(OpCodes.Brfalse, cellMissing);
                local.EmitLoadSharedCaptureCell(ilGenerator, sharedCaptured);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
                ilGenerator.Emit(OpCodes.Ldelem_Ref);
                ilGenerator.Emit(OpCodes.Br, valueLoaded);
                ilGenerator.MarkLabel(cellMissing);
                ilGenerator.Emit(OpCodes.Ldloc, localBuilder);
                if (localBuilder.LocalType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Box, localBuilder.LocalType);
                }

                ilGenerator.MarkLabel(valueLoaded);
            }
            else
            {
                ilGenerator.Emit(OpCodes.Ldloc, localBuilder);
                if (localBuilder.LocalType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Box, localBuilder.LocalType);
                }
            }

            ilGenerator.Emit(OpCodes.Call, writeMethod);
        }

        // 被具名函数 / lambda 引用的顶层变量存放在全局槽位中，同样写回管理器，
        // 使宿主能够看到函数修改后的最终值。
        if (local.Globals is not null)
        {
            var writeBackMethod = typeof(RuntimeGlobals).GetMethod(nameof(RuntimeGlobals.WriteBack))!;
            foreach (var name in local.Globals.SlotNames)
            {
                ilGenerator.Emit(OpCodes.Ldstr, name);
                ilGenerator.Emit(OpCodes.Call, writeBackMethod);
            }
        }
    }

    /// <summary>
    /// 注册全局静态类到LocalManager中
    /// </summary>
    /// <param name="local">局部变量管理器</param>
    /// <remarks>
    /// 该方法将所有全局静态类实例注册到LocalManager的GlobalStaticClasses字典中，
    /// 使得在 IL 模式下可以像解释模式一样访问这些静态类
    /// </remarks>
    internal static void RegisterGlobalStaticClasses(LocalManager local)
    {
        // 注册异步任务相关静态类
        local.GlobalStaticClasses["Task"] = TaskClassLangValue.GetInstance();
        local.GlobalStaticClasses["Thread"] = ThreadClassLangValue.GetInstance();
        local.GlobalStaticClasses["TaskScheduler"] = TaskSchedulerClassLangValue.GetInstance();
        local.GlobalStaticClasses["CancellationTokenSource"] = CancellationTokenSourceConstructor.GetInstance();
        local.GlobalStaticClasses["TaskCompletionSource"] = TaskCompletionSourceConstructor.GetInstance();

        // 注册测试相关静态类
        local.GlobalStaticClasses["Assert"] = AssertClassLangValue.GetInstance();
        local.GlobalStaticClasses["TestRunner"] = TestRunnerClassLangValue.GetInstance();
        local.GlobalStaticClasses["Mock"] = MockLibClassLangValue.GetInstance();

        Log("全局静态类注册完成", LogLevel.Debug);
    }

    /// <summary>
    /// 将抽象语法树编译为可执行的委托
    /// </summary>
    /// <param name="statement">表示整个程序的块语句</param>
    /// <param name="path">源代码文件路径</param>
    /// <param name="i">关联的解释器实例</param>
    /// <returns>编译后的可执行委托</returns>
    /// <exception cref="CompilerException">当编译或IL验证失败时抛出</exception>
    /// <remarks>
    /// 该方法执行以下步骤：
    /// 1. 创建动态方法和IL生成器
    /// 2. 生成IL代码
    /// 3. 验证IL代码（如果启用）
    /// 4. 创建并返回可执行委托
    /// </remarks>
    public static Action Compile(BlockStatement statement, string path, ILangInterpreter i)
    {
        return Compile(statement, path, i, debugMap: null);
    }

    /// <summary>按实例级配置编译 AST（默认静默，不污染 stdout）。</summary>
    public static Action Compile(BlockStatement statement, string path, ILangInterpreter i, CompilationOptions options)
    {
        return Compile(statement, path, i, options, debugMap: null);
    }

    /// <summary>按实例级配置编译 AST，并记录可选语句位置映射。</summary>
    public static Action Compile(
        BlockStatement statement,
        string path,
        ILangInterpreter i,
        CompilationOptions options,
        IlDebugMap? debugMap)
    {
        ArgumentNullException.ThrowIfNull(options);
        using var writerScope = options.DiagnosticWriter is null
            ? null
            : ExecutionOutput.PushOut(options.DiagnosticWriter);
        using var errorScope = options.DiagnosticWriter is null
            ? null
            : ExecutionOutput.PushError(options.DiagnosticWriter);
        using var optionScope = PushCompilationOptions(options);
        return Compile(statement, path, i, debugMap);
    }

    /// <summary>
    /// 将抽象语法树编译为可执行的委托，并记录语句级 IL 位置映射。
    /// </summary>
    /// <param name="statement">表示整个程序的块语句</param>
    /// <param name="path">源代码文件路径</param>
    /// <param name="i">关联的解释器实例</param>
    /// <param name="debugMap">可选的语句位置映射；提供后由编译器填充</param>
    /// <returns>编译后的可执行委托</returns>
    public static Action Compile(BlockStatement statement, string path, ILangInterpreter i, IlDebugMap? debugMap)
    {
        var previousMap = IlDebugMap.SetCurrent(debugMap);
        var previousSourceProvider = Old8Exception.CurrentSourceContextProvider;
        var previousDeletionScope = DeletionAnalysis.Current.Value;
        if (i is ISourceContextProvider sourceContextProvider)
        {
            Old8Exception.CurrentSourceContextProvider = sourceContextProvider;
        }

        try
        {
            Runtime.Contracts.ContractProgramValidator.ValidateProgram(statement, path);
            var effectiveOptions = ActiveOptions.Value ?? new CompilationOptions();
            if (ResolveIlEngine(effectiveOptions) == IlEngineKind.RoslynCSharp)
            {
                try
                {
                    return RoslynIlCompiler.CompileInMemory(statement, path, i, effectiveOptions, debugMap);
                }
                catch (Exception ex)
                {
                    CompilerCompilationPipeline.LogCompilationFailure(ex, path);
                    throw;
                }
            }

            DeletionAnalysis.Current.Value = DeletionAnalysis.Analyze(statement);
            return CompilerCompilationPipeline.CompileCore(statement, path, i, debugMap);
        }
        finally
        {
            DeletionAnalysis.Current.Value = previousDeletionScope;
            Old8Exception.CurrentSourceContextProvider = previousSourceProvider;
            IlDebugMap.SetCurrent(previousMap);
        }
    }

    /// <summary>
    /// 编译前把导入模块里的扩展方法声明预执行到注册表，使 IL 的方法查找在生成代码时可见。
    /// 只执行模块的声明语句（不含顶层副作用），不会把模块普通变量写入调用方全局。
    /// </summary>
    internal static void PreRegisterImportedExtensionDeclarations(
        BlockStatement root, string currentFilePath, ILangInterpreter interpreter, HashSet<string> visited)
    {
        if (!string.IsNullOrWhiteSpace(currentFilePath))
        {
            try
            {
                visited.Add(Path.GetFullPath(currentFilePath));
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 非法路径交给后续模块解析报错
            }
        }

        PreRegisterImportedExtensionDeclarationsCore(root, currentFilePath, interpreter, visited);
    }

    private static void PreRegisterImportedExtensionDeclarationsCore(
        BlockStatement block, string currentFilePath, ILangInterpreter interpreter, HashSet<string> visited)
    {
        foreach (var statement in block.ImportStatements.Concat(block.OtherStatements))
        {
            if (statement is not ImportStatement import || import.IsDynamicImport)
            {
                continue;
            }

            var moduleName = import.GetImportString();
            if (string.IsNullOrWhiteSpace(moduleName))
            {
                continue;
            }

            if (interpreter.Manager.StandardLibraries.IsStandardLibrary(moduleName))
            {
                var sourceInfo = interpreter.Manager.StandardLibraries.GetLibraryInfo(moduleName);
                if (sourceInfo?.SourceCode is not null)
                {
                    ModuleSystem.StandardLibrary.StandardLibraryLoader.ExecuteSourceModule(moduleName, sourceInfo, interpreter.Manager);
                }

                continue;
            }

            ModuleResolutionResult resolution;
            try
            {
                resolution = new ModuleResolver(interpreter.Manager.StandardLibraries)
                    .ResolveModule(moduleName, currentFilePath);
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                continue;
            }

            if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath))
            {
                continue;
            }

            var resolvedPath = Path.GetFullPath(resolution.ResolvedPath);
            if (!visited.Add(resolvedPath) || !File.Exists(resolvedPath) && !Directory.Exists(resolvedPath))
            {
                continue;
            }

            BlockStatement moduleBlock;
            var manager = interpreter.Manager;
            var originalPath = manager.Path;
            try
            {
                var code = Directory.Exists(resolvedPath)
                    ? Apis.FromDirectory(resolvedPath)
                    : Apis.FromFile(resolvedPath);
                moduleBlock = interpreter.BuildModule(code, resolvedPath);
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 解析失败交由真正的导入流程报告
                continue;
            }
            finally
            {
                manager.Path = originalPath;
            }

            var moduleManager = new VariateManager
            {
                StandardLibraries = manager.StandardLibraries,
                Extensions = manager.Extensions,
                DslPlugins = manager.DslPlugins,
                LangInfo = manager.LangInfo,
                Path = resolvedPath
            };
            try
            {
                moduleBlock.ExecuteDeclarations(moduleManager);
                PreRegisterImportedExtensionDeclarationsCore(moduleBlock, resolvedPath, interpreter, visited);
            }
            finally
            {
                manager.Path = originalPath;
            }
        }
    }

    /// <summary>解析当前应使用的 IL 后端引擎；默认 RoslynCSharp，可用 O8_IL_ENGINE=legacy 回退。</summary>
    public static IlEngineKind ResolveIlEngine(CompilationOptions? options = null)
    {
        if (options?.Engine is { } explicitEngine)
        {
            return explicitEngine;
        }

        if (ActiveOptions.Value?.Engine is { } activeEngine)
        {
            return activeEngine;
        }

        var configured = Environment.GetEnvironmentVariable("O8_IL_ENGINE");
        if (string.IsNullOrWhiteSpace(configured))
        {
            return DefaultIlEngine;
        }

        return configured.Trim().ToLowerInvariant() switch
        {
            "roslyn" or "roslyncsharp" or "csharp" or "cs" => IlEngineKind.RoslynCSharp,
            "legacy" or "legacyemit" or "emit" => IlEngineKind.LegacyEmit,
            _ => DefaultIlEngine
        };
    }

    /// <summary>默认 IL 引擎（R5 起为 RoslynCSharp；保留 O8_IL_ENGINE=legacy 紧急回退）。</summary>
    public static IlEngineKind DefaultIlEngine { get; set; } = IlEngineKind.RoslynCSharp;

    /// <summary>编译整个源文件路径对应的程序入口。</summary>
    public static Action Compile(string path, ILangInterpreter i) =>
        CompilerCompilationPipeline.Compile(path, i);

    /// <summary>应用文件头指令到 IL 编译选项。</summary>
    public static void ApplyHeaderDirectives(FileHeaderDirectives directives) =>
        CompilerCompilationPipeline.ApplyHeaderDirectives(directives);
}

