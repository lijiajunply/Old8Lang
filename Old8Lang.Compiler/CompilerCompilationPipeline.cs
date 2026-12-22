using System.Reflection.Emit;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;
using Old8Lang.Semantic;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Compiler.Verification;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Runtime;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Runtime.Options;
using Old8Lang.AST.Visitor;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler;

/// <summary>IL 编译管线：整树编译入口、顶层 await 处理、失败日志与文件头指令应用。</summary>
internal static class CompilerCompilationPipeline
{
    internal static Action CompileCore(BlockStatement statement, string path, ILangInterpreter i, IlDebugMap? debugMap)
    {
        CompilerIlSpecialization.Register(new CompilerIlSpecializationProvider());
        Compiler.LogFormat("开始编译: {0}", Compiler.LogLevel.Debug, path);
        Compiler.LogFormat("语句类型: {0}", Compiler.LogLevel.Debug, statement.GetType().Name);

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
        Compiler.RegisterGlobalStaticClasses(local);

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
        Compiler.Log("预执行声明语句以支持装饰器和扩展方法", Compiler.LogLevel.Debug);
        statement.ExecuteDeclarations(i.Manager);
        Compiler.PreRegisterImportedExtensionDeclarations(statement, path, i,
            new HashSet<string>(StringComparer.Ordinal));

        // 【类型推断】在生成 IL 之前对整棵程序做一次类型推断。
        // 函数参数/返回类型往往只能从调用点与函数体同时得出，
        // 必须看到完整程序；VisitFuncInit 内部的逐函数推断拿不到调用点证据。
        if (TypeInferenceConfig.Instance.EnableTypeInference)
        {
            Compiler.Log("开始程序级类型推断", Compiler.LogLevel.Debug);
            var inferenceEngine = new TypeInferenceEngine(local);
            if (!inferenceEngine.InferTypes(statement))
            {
                Compiler.Log("程序级类型推断未收敛，相关变量回退到动态类型", Compiler.LogLevel.Debug);
            }
        }

        try
        {
            Compiler.Log("开始生成IL代码", Compiler.LogLevel.Debug);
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
            Compiler.Log("IL代码生成完成", Compiler.LogLevel.Debug);

            // 标记返回标签
            ilGenerator.MarkLabel(returnLabel);

            // 顶层变量回写：把编译产物的最终结果写回解释器管理器的全局作用域
            Compiler.EmitGlobalWriteBack(ilGenerator, local);

            // 生成返回指令
            ilGenerator.Emit(OpCodes.Ret);

            // 固化会话内函数值、闭包模板与异步委托槽位
            session.FinalizeSlots();

            // 执行IL代码验证（如果启用）
            if (Compiler.EffectiveIlVerification)
            {
                Compiler.Log("开始验证IL代码", Compiler.LogLevel.Debug);
                var verificationResult = IlVerifier.Verify(dynamicMethod, "OldLangRun");

                if (!verificationResult.IsValid)
                {
                    // IL验证失败，输出详细错误信息
                    foreach (var error in verificationResult.Errors)
                    {
                        if (error is { Code: not null, Message: not null })
                            Compiler.LogFormat("IL验证错误 [{0}]: {1}", Compiler.LogLevel.Error, error.Code, error.Message);
                        if (!string.IsNullOrEmpty(error.Context))
                        {
                            Compiler.LogFormat("上下文: {0}", Compiler.LogLevel.Error, error.Context);
                        }

                        if (!string.IsNullOrEmpty(error.StackTrace))
                        {
                            Compiler.LogFormat("堆栈跟踪: {0}", Compiler.LogLevel.Debug, error.StackTrace);
                        }
                    }

                    var errorMsg = $"IL代码验证失败，共发现 {verificationResult.Errors.Count} 个错误:\n" +
                                   string.Join("\n", verificationResult.Errors.Select(e => $"[{e.Code}] {e.Message} (Context: {e.Context})"));
                    throw new CompilerException(errorMsg, new SourcePosition(0, 0));
                }

                Compiler.Log("IL代码验证通过", Compiler.LogLevel.Debug);
            }
            else
            {
                Compiler.Log("IL代码验证已禁用", Compiler.LogLevel.Debug);
            }

            Compiler.Log("创建委托", Compiler.LogLevel.Debug);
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
                Compiler.Log("编译成功");
            }
            catch (InvalidProgramException ex)
            {
                Compiler.LogFormat("创建委托失败: {0}", Compiler.LogLevel.Error, ex.Message);
                throw new CompilerException($"创建委托失败: {ex.Message}", new SourcePosition(0, 0), ex);
            }

            // 包装委托以捕获并转换运行时异常
            var sessionAssembly = session.DynamicAssembly;
            return () =>
            {
                using var errorScope = Error.Enhanced.LangErrorRuntime.BeginHostScope();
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
                using var nativeCallContextScope = NativeCallContext.Push(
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
                Compiler.LogFormat("位置信息: {0}", Compiler.LogLevel.Error, invalidOpError.Position);
                if (invalidOpError.SourceContext is { Length: > 0 })
                {
                    Compiler.Log("上下文", Compiler.LogLevel.Error);
                    foreach (var line in invalidOpError.SourceContext)
                    {
                        Compiler.LogFormat("  {0}", Compiler.LogLevel.Error, line);
                    }
                }

                if (invalidOpError.Suggestion is not null)
                {
                    Compiler.LogFormat("建议: {0}", Compiler.LogLevel.Error, invalidOpError.Suggestion);
                }
            }
            else if (ex is CompilerException compilerEx)
            {
                Compiler.LogFormat("位置信息: {0}", Compiler.LogLevel.Error, compilerEx.Position);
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
    internal static Action CompileWithTopLevelAwait(BlockStatement statement, string path, ILangInterpreter i)
    {
        Compiler.Log("编译包含顶层 await 的代码", Compiler.LogLevel.Debug);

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
        Compiler.RegisterGlobalStaticClasses(local);

        // 顶层 await 路径同样需要程序级类型推断，保持与同步路径一致的签名推断。
        if (TypeInferenceConfig.Instance.EnableTypeInference)
        {
            var inferenceEngine = new TypeInferenceEngine(local);
            inferenceEngine.InferTypes(statement);
        }

        try
        {
            Compiler.Log("开始生成异步 IL 代码", Compiler.LogLevel.Debug);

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

            Compiler.Log("异步 IL 代码生成完成", Compiler.LogLevel.Debug);

            // 创建异步委托
            var asyncDelegate = (Func<Task>)asyncMethod.CreateDelegate(typeof(Func<Task>));
            Compiler.Log("异步编译成功");

            // 返回一个 Action，该 Action 会同步等待异步方法完成
            return () =>
            {
                using var nativeCallContextScope = NativeCallContext.Push(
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
            Compiler.LogFormat("\n{0}", Compiler.LogLevel.Error, path);
            Compiler.LogFormat("错误类型: {0}", Compiler.LogLevel.Error, ex.GetType().Name);
            Compiler.LogFormat("错误信息: {0}", Compiler.LogLevel.Error, ex.Message);

            if (Compiler.EffectiveLogLevel >= Compiler.LogLevel.Debug && ex.StackTrace is not null)
            {
                Compiler.LogFormat("堆栈跟踪: {0}", Compiler.LogLevel.Error, ex.StackTrace);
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
        Compiler.LogFormat("开始编译文件: {0}", Compiler.LogLevel.Debug, path);

        try
        {
            Compiler.Log("解析代码", Compiler.LogLevel.Debug);
            // 从文件读取代码并解析为AST；必须带上文件路径，否则解释器上下文丢失入口基准目录，
            // 模块体内的相对导入会退化成「相对当前工作目录」。
            var statement = i.Build(Apis.FromFile(path), path);
            Compiler.Log("解析完成", Compiler.LogLevel.Debug);

            // 调用另一个Compile重载方法编译AST
            return Compiler.Compile(statement, path, i);
        }
        catch (Exception ex)
        {
            LogCompilationFailure(ex, path);

            // 尝试获取更详细的位置信息
            if (ex is SyntaxError syntaxError)
            {
                Compiler.LogFormat("位置信息: {0}", Compiler.LogLevel.Error, syntaxError.Position);
                if (syntaxError.SourceContext is { Length: > 0 })
                {
                    Compiler.Log("上下文", Compiler.LogLevel.Error);
                    foreach (var line in syntaxError.SourceContext)
                    {
                        Compiler.LogFormat("  {0}", Compiler.LogLevel.Error, line);
                    }
                }

                if (syntaxError.Suggestion is not null)
                {
                    Compiler.LogFormat("建议: {0}", Compiler.LogLevel.Error, syntaxError.Suggestion);
                }
            }

            throw;
        }
    }

    internal static void LogCompilationFailure(Exception ex, string path)
    {
        Compiler.LogFormat("\n{0}", Compiler.LogLevel.Error, path);
        Compiler.LogFormat("错误类型: {0}", Compiler.LogLevel.Error, ex.GetType().Name);
        Compiler.LogFormat("错误信息: {0}", Compiler.LogLevel.Error, ex.Message);

        // 仅在调试模式下输出完整堆栈跟踪
        if (Compiler.EffectiveLogLevel >= Compiler.LogLevel.Debug && ex.StackTrace is not null)
        {
            Compiler.LogFormat("堆栈跟踪: {0}", Compiler.LogLevel.Error, ex.StackTrace);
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
            Compiler.LogFormat("优化级别设置为: {0}", Compiler.LogLevel.Info, optimizeLevel);
        }
    }
}
