using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Verification;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;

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
    /// 当前日志级别，默认为 Info
    /// </summary>
    public static LogLevel CurrentLogLevel { get; set; } = LogLevel.Error;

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
    private static void Log(string message, LogLevel level = LogLevel.Info)
    {
        if (!DebugOutputEnabled && level > LogLevel.Info)
            return;

        if (level > CurrentLogLevel)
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
    private static void LogFormat(string format, LogLevel level = LogLevel.Info, params object[] args)
    {
        if (!DebugOutputEnabled && level > LogLevel.Info)
            return;

        if (level > CurrentLogLevel)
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
    private static void EmitGlobalWriteBack(ILGenerator ilGenerator, LocalManager local)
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
        ArgumentNullException.ThrowIfNull(options);
        var previousDebug = DebugOutputEnabled;
        var previousVerify = IlVerificationEnabled;
        var previousLevel = CurrentLogLevel;
        using var writerScope = options.DiagnosticWriter is null
            ? null
            : ExecutionOutput.PushOut(options.DiagnosticWriter);
        using var errorScope = options.DiagnosticWriter is null
            ? null
            : ExecutionOutput.PushError(options.DiagnosticWriter);
        try
        {
            DebugOutputEnabled = options.DebugOutput;
            IlVerificationEnabled = options.VerifyIl;
            CurrentLogLevel = options.LogLevel switch
            {
                CompilerLogLevel.Error => LogLevel.Error,
                CompilerLogLevel.Warning => LogLevel.Warning,
                CompilerLogLevel.Info => LogLevel.Info,
                CompilerLogLevel.Debug => LogLevel.Debug,
                _ => LogLevel.Error
            };
            return Compile(statement, path, i, debugMap: null);
        }
        finally
        {
            DebugOutputEnabled = previousDebug;
            IlVerificationEnabled = previousVerify;
            CurrentLogLevel = previousLevel;
        }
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
            Old8Lang.Runtime.Contracts.ContractProgramValidator.ValidateProgram(statement, path);
            DeletionAnalysis.Current.Value = DeletionAnalysis.Analyze(statement);
            return CompileCore(statement, path, i, debugMap);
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
    private static void PreRegisterImportedExtensionDeclarations(
        BlockStatement root, string currentFilePath, ILangInterpreter interpreter, HashSet<string> visited)
    {
        if (!string.IsNullOrWhiteSpace(currentFilePath))
        {
            try
            {
                visited.Add(Path.GetFullPath(currentFilePath));
            }
            catch (Exception)
            {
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
                    Old8Lang.ModuleSystem.StandardLibrary.StandardLibraryLoader.ExecuteSourceModule(moduleName, sourceInfo, interpreter.Manager);
                }

                continue;
            }

            ModuleResolutionResult resolution;
            try
            {
                resolution = new ModuleResolver(interpreter.Manager.StandardLibraries)
                    .ResolveModule(moduleName, currentFilePath);
            }
            catch (Exception)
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
            catch (Exception)
            {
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

    private static Action CompileCore(BlockStatement statement, string path, ILangInterpreter i, IlDebugMap? debugMap)
    {
        LogFormat("开始编译: {0}", LogLevel.Debug, path);
        LogFormat("语句类型: {0}", LogLevel.Debug, statement.GetType().Name);

        // 分析哪些顶层变量会被函数体访问，需要作为运行期全局槽位共享。
        var globals = GlobalVariableAnalysis.Analyze(statement, path, i);

        // 顶层 lock(全局标识符) 的锁定标记提前登记（T10）：函数体先于顶层语句编译，
        // 顺序登记会漏掉函数体里对同名全局的 del 检查。
        foreach (var lockedName in LockedBindingAnalysis.CollectTopLevelLockedNames(statement))
        {
            if (globals.IsSlot(lockedName) || globals.IsGlobal(lockedName))
            {
                globals.LockedNames.Add(lockedName);
            }
        }

        // 创建动态方法，用于生成和执行IL代码
        var session = new CompilationSession();
        var dynamicMethod = new DynamicMethod("OldLangRun", null, null, true);
        var ilGenerator = dynamicMethod.GetILGenerator();
        var local = new LocalManager()
        {
            FilePath = path,
            Interpreter = i,
            Globals = globals,
            IsTopLevelScope = true,
            CompilationSession = session,
            SessionModuleProvider = session.GetOrCreateDynamicModule
        };

        // 创建主程序返回标签，用于处理顶层 return 语句
        var returnLabel = ilGenerator.DefineLabel();
        local.ReturnLabel = returnLabel;

        // 注册全局静态类
        RegisterGlobalStaticClasses(local);

        // 【模块别名支持】IL 模式没有模块对象，先把带别名的导入注册到解释器作用域，
        // 这样下面的 ExecuteModule 编译期求值（以及运行时的动态回退）都能找到别名。
        foreach (var importStatement in statement.ImportStatements)
        {
            if (importStatement is ImportStatement { } import && import.GetModuleAlias() is { } alias)
            {
                import.Accept(RuntimeVisitors.CreateInterpreter(i.Manager));
                local.ModuleAliases.Add(alias);
            }
        }

        // 【装饰器 / 扩展方法支持】在编译之前，用解释器预执行声明类语句
        // （函数、类、枚举、扩展方法），让装饰器与扩展方法在编译期可见。
        // 注意：不能执行普通顶层语句，否则 PrintLine / 文件写入等副作用会随编译产物再发生一次。
        Log("预执行声明语句以支持装饰器和扩展方法", LogLevel.Debug);
        statement.ExecuteDeclarations(i.Manager);
        PreRegisterImportedExtensionDeclarations(statement, path, i,
            new HashSet<string>(StringComparer.Ordinal));

        // 【类型推断】在生成 IL 之前对整棵程序做一次类型推断。
        // 函数参数/返回类型往往只能从调用点与函数体同时得出，
        // 必须看到完整程序；VisitFuncInit 内部的逐函数推断拿不到调用点证据。
        if (TypeInferenceConfig.Instance.EnableTypeInference)
        {
            Log("开始程序级类型推断", LogLevel.Debug);
            var inferenceEngine = new TypeInferenceEngine(local);
            if (!inferenceEngine.InferTypes(statement))
            {
                Log("程序级类型推断未收敛，相关变量回退到动态类型", LogLevel.Debug);
            }
        }

        try
        {
            Log("开始生成IL代码", LogLevel.Debug);
            // catch 块里被赋值的变量需要 object 槽位承载异常值，先按语句树收集。
            local.CatchAssignedVariables.UnionWith(CatchAssignmentScanner.Collect(statement));

            // 函数可能先于枚举声明被编译（函数体里写 ResultType.Success 会解析不到类型）；
            // 先把顶层枚举定义注册进 local.ClassVar，VisitEnumInit 后续会因已存在而跳过。
            foreach (var topLevelStatement in statement.OtherStatements)
            {
                if (topLevelStatement is EnumInit enumInit)
                {
                    enumInit.Accept(new CompilerVisitor(ilGenerator, local));
                }
            }
            // 宿主级 IL 生成统一通过 Visitor 调度器进入，旧 AST GenerateIl 仅保留逐节点迁移兼容。
            ExecutionModeDispatcher.GenerateIl(statement, ilGenerator, local);
            Log("IL代码生成完成", LogLevel.Debug);

            // 标记返回标签
            ilGenerator.MarkLabel(returnLabel);

            // 顶层变量回写：把编译产物的最终结果写回解释器管理器的全局作用域
            EmitGlobalWriteBack(ilGenerator, local);

            // 生成返回指令
            ilGenerator.Emit(OpCodes.Ret);

            // 固化会话内函数值、闭包模板与异步委托槽位
            session.FinalizeSlots();

            // 执行IL代码验证（如果启用）
            if (IlVerificationEnabled)
            {
                Log("开始验证IL代码", LogLevel.Debug);
                var verificationResult = IlVerifier.Verify(dynamicMethod, "OldLangRun");

                if (!verificationResult.IsValid)
                {
                    // IL验证失败，输出详细错误信息
                    foreach (var error in verificationResult.Errors)
                    {
                        if (error is { Code: not null, Message: not null })
                            LogFormat("IL验证错误 [{0}]: {1}", LogLevel.Error, error.Code, error.Message);
                        if (!string.IsNullOrEmpty(error.Context))
                        {
                            LogFormat("上下文: {0}", LogLevel.Error, error.Context);
                        }

                        if (!string.IsNullOrEmpty(error.StackTrace))
                        {
                            LogFormat("堆栈跟踪: {0}", LogLevel.Debug, error.StackTrace);
                        }
                    }

                    var errorMsg = $"IL代码验证失败，共发现 {verificationResult.Errors.Count} 个错误:\n" +
                                   string.Join("\n", verificationResult.Errors.Select(e => $"[{e.Code}] {e.Message} (Context: {e.Context})"));
                    throw new CompilerException(errorMsg, new SourcePosition(0, 0));
                }

                Log("IL代码验证通过", LogLevel.Debug);
            }
            else
            {
                Log("IL代码验证已禁用", LogLevel.Debug);
            }

            Log("创建委托", LogLevel.Debug);
            Action oldLangRun;
            try
            {
                // 创建可执行委托
                oldLangRun = (Action)dynamicMethod.CreateDelegate(typeof(Action));
                if (debugMap != null)
                {
                    debugMap.Method ??= dynamicMethod;
                    debugMap.EntryFilePath ??= path;
                }
                Log("编译成功");
            }
            catch (InvalidProgramException ex)
            {
                LogFormat("创建委托失败: {0}", LogLevel.Error, ex.Message);
                throw new CompilerException($"创建委托失败: {ex.Message}", new SourcePosition(0, 0), ex);
            }

            // 包装委托以捕获并转换运行时异常
            var sessionAssembly = session.DynamicAssembly;
            return () =>
            {
                using var errorScope = Old8Lang.Error.Enhanced.LangErrorRuntime.BeginHostScope();
                // 顶层变量回写需要知道当前线程的解释器实例；
                // 全局槽位每次执行前重置，避免上一次运行的值残留。
                var previousWriterContext = RuntimeGlobalWriter.InstallContext(i.Manager);
                var previousSessionAssembly = RuntimeGlobalWriter.CurrentSessionAssembly;
                RuntimeGlobalWriter.CurrentSessionAssembly = sessionAssembly;
                var previousSourceProvider = Old8Exception.CurrentSourceContextProvider;
                if (i is ISourceContextProvider sourceContextProvider)
                {
                    Old8Exception.CurrentSourceContextProvider = sourceContextProvider;
                }

                RuntimeGlobals.Initialize(globals.GetSlotTypes());
                IlExecutionLocationTracker.Clear();
                using var nativeCallContextScope = Old8Lang.Runtime.NativeCallContext.Push(
                    new IlNativeCallContext(i.Manager.StandardLibraries));
                try
                {
                    oldLangRun();
                }
                catch (DivideByZeroException ex)
                {
                    // 与解释器/虚拟机一致：ZERO_DIVISION_ERROR，而不是通用 RUNTIME_ERROR。
                    throw ExceptionWrapper.ToLanguageError(ex);
                }
                catch (Old8Exception)
                {
                    // 已经是Old8Exception，直接重新抛出
                    throw;
                }
                catch (FormatException ex)
                {
                    // 字符串解析失败等转换错误：与解释器/虚拟机一致报 CAST_ERROR，而不是通用 RUNTIME_ERROR。
                    throw new CastError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0), ex.Message);
                }
                catch (IndexOutOfRangeException ex)
                {
                    throw new IndexError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0), ex.Message);
                }
                catch (HostArgumentException ex)
                {
                    throw new ArgumentError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0), ex.Message);
                }
                catch (ArgumentException ex)
                {
                    // 与解释器实例方法边界一致：宿主参数异常包装为 INVALID_OPERATION_ERROR。
                    throw new InvalidOperationError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0), ex.Message);
                }
                catch (InvalidOperationException ex)
                {
                    throw new InvalidOperationError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0), ex.Message);
                }
                catch (NullReferenceException ex)
                {
                    throw new NullReferenceError(IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0), ex.Message);
                }
                catch (Exception ex)
                {
                    // 将其他.NET异常包装为Old8Exception；位置取最近一次语句标记。
                    throw new Old8Exception(
                        "RUNTIME_ERROR",
                        ex.Message,
                        IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0),
                        innerException: ex);
                }
                finally
                {
                    RuntimeGlobalWriter.CurrentSessionAssembly = previousSessionAssembly;
                    RuntimeGlobalWriter.InstallContext(previousWriterContext);
                    Old8Exception.CurrentSourceContextProvider = previousSourceProvider;
                    IlExecutionLocationTracker.Clear();
                }
            };
        }
        catch (Exception ex)
        {
            LogCompilationFailure(ex, path);

            // 尝试获取更详细的位置信息
            if (ex is InvalidOperationError invalidOpError)
            {
                LogFormat("位置信息: {0}", LogLevel.Error, invalidOpError.Position);
                if (invalidOpError.SourceContext is { Length: > 0 })
                {
                    Log("上下文", LogLevel.Error);
                    foreach (var line in invalidOpError.SourceContext)
                    {
                        LogFormat("  {0}", LogLevel.Error, line);
                    }
                }

                if (invalidOpError.Suggestion is not null)
                {
                    LogFormat("建议: {0}", LogLevel.Error, invalidOpError.Suggestion);
                }
            }
            else if (ex is CompilerException compilerEx)
            {
                LogFormat("位置信息: {0}", LogLevel.Error, compilerEx.Position);
            }

            throw;
        }
    }

    /// <summary>
    /// 编译包含顶层 await 的代码
    /// </summary>
    /// <param name="statement">表示整个程序的块语句</param>
    /// <param name="path">源代码文件路径</param>
    /// <param name="i">关联的解释器实例</param>
    /// <returns>编译后的可执行委托</returns>
    /// <remarks>
    /// 该方法将顶层代码包装成异步方法，然后同步等待其完成
    /// </remarks>
    private static Action CompileWithTopLevelAwait(BlockStatement statement, string path, ILangInterpreter i)
    {
        Log("编译包含顶层 await 的代码", LogLevel.Debug);

        // 创建一个返回 Task 的动态方法
        var session = new CompilationSession();
        var asyncMethod = new DynamicMethod("OldLangRunAsync", typeof(Task), null, true);
        var ilGenerator = asyncMethod.GetILGenerator();
        var local = new LocalManager()
        {
            FilePath = path,
            Interpreter = i,
            CompilationSession = session,
            SessionModuleProvider = session.GetOrCreateDynamicModule
        };

        // 注册全局静态类
        RegisterGlobalStaticClasses(local);

        // 顶层 await 路径同样需要程序级类型推断，保持与同步路径一致的签名推断。
        if (TypeInferenceConfig.Instance.EnableTypeInference)
        {
            var inferenceEngine = new TypeInferenceEngine(local);
            inferenceEngine.InferTypes(statement);
        }

        try
        {
            Log("开始生成异步 IL 代码", LogLevel.Debug);

            // 生成语句的 IL 代码
            local.CatchAssignedVariables.UnionWith(CatchAssignmentScanner.Collect(statement));
            ExecutionModeDispatcher.GenerateIl(statement, ilGenerator, local);

            // 清空栈（如果有值的话）
            // 注意：BlockStatement.GenerateIl 通常不会在栈上留下值
            // 但为了安全起见，我们不做任何假设

            // 返回一个已完成的 Task
            // 注意：这是简化实现，实际的 await 会在语句内部处理
            ilGenerator.Emit(OpCodes.Call, typeof(Task).GetMethod("get_CompletedTask")!);
            ilGenerator.Emit(OpCodes.Ret);

            session.FinalizeSlots();

            Log("异步 IL 代码生成完成", LogLevel.Debug);

            // 创建异步委托
            var asyncDelegate = (Func<Task>)asyncMethod.CreateDelegate(typeof(Func<Task>));
            Log("异步编译成功", LogLevel.Info);

            // 返回一个 Action，该 Action 会同步等待异步方法完成
            return () =>
            {
                using var nativeCallContextScope = Old8Lang.Runtime.NativeCallContext.Push(
                    new IlNativeCallContext(i.Manager.StandardLibraries));
                try
                {
                    // 使用 GetAwaiter().GetResult() 同步等待
                    // 这会保留异常堆栈信息
                    asyncDelegate().GetAwaiter().GetResult();
                }
                catch (Old8Exception)
                {
                    // 已经是Old8Exception，直接重新抛出
                    throw;
                }
                catch (Exception ex)
                {
                    // 将其他.NET异常包装为Old8Exception
                    throw new Old8Exception(
                        "RUNTIME_ERROR",
                        ex.Message,
                        new SourcePosition(0, 0),
                        innerException: ex);
                }
            };
        }
        catch (Exception ex)
        {
            // 处理编译过程中的异常
            LogFormat("\n{0}", LogLevel.Error, path);
            LogFormat("错误类型: {0}", LogLevel.Error, ex.GetType().Name);
            LogFormat("错误信息: {0}", LogLevel.Error, ex.Message);

            if (CurrentLogLevel >= LogLevel.Debug && ex.StackTrace is not null)
            {
                LogFormat("堆栈跟踪: {0}", LogLevel.Error, ex.StackTrace);
            }

            throw;
        }
    }

    /// <summary>
    /// 从文件路径编译Old8Lang代码
    /// </summary>
    /// <param name="path">Old8Lang源代码文件路径</param>
    /// <param name="i">关联的解释器实例</param>
    /// <returns>编译后的可执行委托</returns>
    /// <exception cref="CompilerException">当编译失败时抛出</exception>
    /// <remarks>
    /// 该方法执行以下步骤：
    /// 1. 从文件读取源代码
    /// 2. 解析源代码生成抽象语法树
    /// 3. 调用另一个Compile重载方法编译AST
    /// </remarks>
    public static Action Compile(string path, ILangInterpreter i)
    {
        LogFormat("开始编译文件: {0}", LogLevel.Debug, path);

        try
        {
            Log("解析代码", LogLevel.Debug);
            // 从文件读取代码并解析为AST；必须带上文件路径，否则解释器上下文丢失入口基准目录，
            // 模块体内的相对导入会退化成「相对当前工作目录」。
            var statement = i.Build(Apis.FromFile(path), path);
            Log("解析完成", LogLevel.Debug);

            // 调用另一个Compile重载方法编译AST
            return Compile(statement, path, i);
        }
        catch (Exception ex)
        {
            LogCompilationFailure(ex, path);

            // 尝试获取更详细的位置信息
            if (ex is SyntaxError syntaxError)
            {
                LogFormat("位置信息: {0}", LogLevel.Error, syntaxError.Position);
                if (syntaxError.SourceContext is { Length: > 0 })
                {
                    Log("上下文", LogLevel.Error);
                    foreach (var line in syntaxError.SourceContext)
                    {
                        LogFormat("  {0}", LogLevel.Error, line);
                    }
                }

                if (syntaxError.Suggestion is not null)
                {
                    LogFormat("建议: {0}", LogLevel.Error, syntaxError.Suggestion);
                }
            }

            throw;
        }
    }

    private static void LogCompilationFailure(Exception ex, string path)
    {
        LogFormat("\n{0}", LogLevel.Error, path);
        LogFormat("错误类型: {0}", LogLevel.Error, ex.GetType().Name);
        LogFormat("错误信息: {0}", LogLevel.Error, ex.Message);

        // 仅在调试模式下输出完整堆栈跟踪
        if (CurrentLogLevel >= LogLevel.Debug && ex.StackTrace is not null)
        {
            LogFormat("堆栈跟踪: {0}", LogLevel.Error, ex.StackTrace);
        }
    }

    /// <summary>
    /// 应用文件头指令到编译器配置
    /// </summary>
    /// <param name="directives">文件头指令集合</param>
    public static void ApplyHeaderDirectives(FileHeaderDirectives directives)
    {
        IlCompilerOptions.ApplyHeaderDirectives(directives);

        // 处理 optimize 指令 (保留用于将来)
        if (directives.HasDirective("optimize"))
        {
            var optimizeLevel = directives.GetIntDirective("optimize");
            // 优化级别处理逻辑将来实现
            LogFormat("优化级别设置为: {0}", LogLevel.Info, optimizeLevel);
        }
    }
}
