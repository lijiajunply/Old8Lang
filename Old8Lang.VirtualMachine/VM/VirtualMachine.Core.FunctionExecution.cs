using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;

namespace Old8Lang.Bytecode.VM;

partial class VirtualMachine
{
    // 异常展开、finally/defer 清理和生成器恢复都需要在触发保护后继续执行一段时间。
    // 在运行时探针之上额外预留一段栈，避免刚越过阈值时在清理路径耗尽宿主栈。
    private const int VmStackReserveBytes = 128 * 1024;

    /// <summary>本实例是否曾触发递归保护，包括被语言层捕获的错误。</summary>
    public bool RecursionLimitReached { get; private set; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool HasVmStackSpace()
    {
        Span<byte> reserve = stackalloc byte[VmStackReserveBytes];
        var hasSpace = RuntimeHelpers.TryEnsureSufficientExecutionStack();
        TouchStackReserve(reserve);
        return hasSpace;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void TouchStackReserve(Span<byte> reserve)
    {
        reserve[0] = 1;
    }

    private bool HasVmStackSpaceForCall()
    {
        // 递归错误展开期间复用先前预留的余量完成 finally/defer 清理；
        // 不再叠加一份新的预留，否则清理入口本身就会再次触发保护。
        return GetThreadState().RecursionUnwinding
            ? RuntimeHelpers.TryEnsureSufficientExecutionStack()
            : HasVmStackSpace();
    }

    private void EnsureVmStackSpace(FunctionMetadata function)
    {
        if (!HasVmStackSpaceForCall())
            ThrowRecursionError(function);
    }

    private void ThrowRecursionError(FunctionMetadata function)
    {
        RecursionLimitReached = true;
        GetThreadState().RecursionUnwinding = true;
        throw new RecursionError(
            new Old8Lang.AST.Expression.LangId(function.Name, position: function.DeclarationPosition),
            "递归调用耗尽可用栈空间，请检查递归终止条件或改用迭代");
    }

    private void ExecuteFrame(CallFrame frame, VmStack? cachedStack = null)
    {
        // 每个语言函数帧隔离处理器上下文：被调函数看不到调用方的活跃 catch 处理器，
        // 帧内压入的处理器在退出时回收；无活跃处理器时该作用域零分配。
        using var functionScope = LangErrorRuntime.BeginFunctionScope();
        var stack = cachedStack ?? Stack;
        var callStack = CallStack;
        // 根调用（本线程 VM 调用栈为空）注册惰性帧来源：错误记录构建调用栈时才展开当前帧栈，
        // 避免逐调用登记共享调用栈（热路径曾因此产生每帧约 300B 的分配）。
        using var rootFrameProvider = callStack.Count == 0
            ? Old8Exception.PushExternalFrameProvider(SnapshotActiveCallStack)
            : null;
        callStack.Push(frame);
        // 记录帧入口的求值栈深度：调用方在压入本次调用实参之前已存在的操作数位于该深度之下。
        // 异常被本帧 catch 捕获时按此截断，丢弃异常发生前压入的临时值（见 HandleException）。
        frame.OperandStackBase = stack.Count;
        frame.ErrorHandlerDepthBase = LangErrorRuntime.GetHandlerDepth();
        if (_toolingEnabled)
        {
            OnFrameEnter(frame);
        }
        var contractFunction = frame.Function;
        var hasContracts = contractFunction.Contract is not null || contractFunction.OwnerContract is not null;
        var completedNormally = false;
        try
        {
            if (!HasVmStackSpaceForCall())
                ThrowRecursionError(frame.Function);
            if (hasContracts)
                RunFunctionEntryContracts(frame);

            if (EnterFunction(frame.Function, out var observedTier) is { } compiled)
            {
                var compiledDefiningFile = frame.DefiningFile ??
                                           ResolveFunctionBytecodeFile(frame.Function, frame.ConstantPool);
                var compiledConstantPool = frame.ConstantPool ?? compiledDefiningFile.ConstantPool;
                _delegateExecutions++;
                bool hasValue = compiled.Body(
                    compiled,
                    this,
                    frame.Locals,
                    frame.ClosureEnvironment,
                    compiledConstantPool,
                    compiledDefiningFile,
                    out var compiledReturnValue);
                if (hasValue)
                {
                    stack.Push(compiledReturnValue);
                }

                frame.LeftReturnValue = hasValue;
                frame.IP = frame.Function.Instructions.Count;
            }
            else
            {
                ExecuteFrameLoop(frame, stack, observedTier);
            }

            if (!frame.LeftReturnValue)
            {
                stack.PushRef(VoidLangValue.Instance);
            }

            completedNormally = true;
        }
        finally
        {
            frame.AbortAllObjectInitializations();
            try
            {
                if (!completedNormally && GetThreadState().RecursionUnwinding)
                {
                    ExecuteRecursionFinallys(frame, frame.Function);
                }

                if (frame.HasDeferredInstructions)
                {
                    ExecuteDefers(frame);
                }

                if (completedNormally && hasContracts)
                {
                    RunFunctionExitContracts(frame, stack);
                }
            }
            finally
            {
                LangErrorRuntime.TrimHandlers(frame.ErrorHandlerDepthBase);
                if (_toolingEnabled)
                {
                    OnFrameExit(frame);
                }
                callStack.Pop();
                if (callStack.Count == 0)
                {
                    GetThreadState().RecursionUnwinding = false;
                }
                ReturnLocalsBuffer(frame);
                ReturnCallFrame(frame);
            }
        }
    }

    /// <summary>
    /// 调用函数
    /// </summary>
    private void CallFunction(
        FunctionMetadata function,
        object?[] arguments,
        ConstantPool? constantPool = null,
        ModuleGlobals? moduleGlobals = null)
    {
        var processedArguments = NormalizeArguments(function, arguments, new SourcePosition(), null, constantPool, moduleGlobals);
        var locals = RentLocalsBuffer(function.LocalCount);

        var frame = RentCallFrame(function, locals, function.LocalCount, usesPooledLocals: function.LocalCount > 0);
        var resolvedPool = ResolveConstantPool(function, constantPool);
        frame.Arguments = processedArguments;
        frame.ConstantPool = resolvedPool;
        frame.DefiningFile = ResolveFunctionBytecodeFile(function, resolvedPool);
        if (moduleGlobals is not null)
            frame.ClosureEnvironment = AttachModuleGlobalsEnvironment(null, moduleGlobals);

        // 将参数复制到局部变量槽(前N个局部变量是参数)
        for (int i = 0; i < processedArguments.Length && i < function.LocalCount; i++)
        {
            frame.Locals[i] = VmValue.FromObject(processedArguments[i]);
        }

        ExecuteFrame(frame);
    }

    /// <summary>
    /// 公共方法：执行指定的函数（用于扩展方法等场景）
    /// </summary>
    public object? ExecuteFunction(FunctionMetadata function, object?[] arguments)
    {
        // 保存当前栈状态
        var stackSnapshot = Stack.Count;

        try
        {
            // 调用函数
            CallFunction(function, arguments);

            // 如果栈上有返回值，弹出并返回
            if (Stack.Count > stackSnapshot)
            {
                return Stack.PopObject();
            }

            return null;
        }
        finally
        {
            // 递归错误直接穿过边界，只在 finally 中恢复栈，避免逐层 catch 重抛。
            while (Stack.Count > stackSnapshot)
            {
                Stack.PopDiscard();
            }
        }
    }

    /// <summary>
    /// 把定义模块的全局存储挂到方法调用帧的闭包环境中：
    /// 局部捕获/形参与接收者字段沿用原有优先级，模块顶层变量按模块共享单元读取与写回。
    /// </summary>
    private static ClosureEnvironment? AttachModuleGlobalsEnvironment(
        ClosureEnvironment? existing,
        ModuleGlobals? moduleGlobals)
    {
        if (moduleGlobals is null)
            return existing;

        var moduleEnv = moduleGlobals.CreateFunctionEnvironment();
        if (existing is null || existing.IsEmpty)
            return moduleEnv;

        return existing.WithFallbackParent(moduleEnv);
    }

    private LoadedModule? FindLoadedModuleForFile(BytecodeFile? file)
    {
        if (file is null || ReferenceEquals(file, _bytecodeFile))
            return null;

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var module = _moduleRegistry.GetModule(moduleName);
            if (module is not null && ReferenceEquals(module.BytecodeFile, file))
                return module;
        }

        return null;
    }

    /// <summary>
    /// 调用闭包函数（带捕获变量）
    /// </summary>
    private void CallClosureFunction(FunctionMetadata function, object?[] arguments, ClosureEnvironment capturedVariables, ConstantPool? constantPool = null)
    {
        var processedArguments = NormalizeArguments(function, arguments, new SourcePosition(), capturedVariables, constantPool);
        var locals = RentLocalsBuffer(function.LocalCount);

        var frame = RentCallFrame(function, locals, function.LocalCount, usesPooledLocals: function.LocalCount > 0);
        var resolvedPool = ResolveConstantPool(function, constantPool);
        frame.Arguments = processedArguments;
        frame.ClosureEnvironment = capturedVariables;
        frame.ConstantPool = resolvedPool;
        frame.DefiningFile = ResolveFunctionBytecodeFile(function, resolvedPool);

        // 将参数复制到局部变量槽(前N个局部变量是参数)
        for (int i = 0; i < processedArguments.Length && i < function.LocalCount; i++)
        {
            frame.Locals[i] = VmValue.FromObject(processedArguments[i]);
        }

        ExecuteFrame(frame);
    }

    /// <summary>
    /// 取当前帧自行声明的嵌套异步闭包（按函数索引提示），使同名嵌套异步函数重入时
    /// 使用本帧的捕获环境而非被其他调用覆盖的全局槽位。
    /// </summary>
    private FunctionMetadata? ResolveLocalAsyncClosure(
        CallFrame frame,
        string funcName,
        int functionIndexHint,
        BytecodeFile? definingFile,
        out ClosureEnvironment? closureEnvironment,
        out ConstantPool? closureConstantPool)
    {
        closureEnvironment = null;
        closureConstantPool = null;
        if (functionIndexHint < 0 || frame.LocalClosures is not { } localClosures)
            return null;

        FunctionMetadata? candidate = null;
        if (definingFile is not null && (uint)functionIndexHint < (uint)definingFile.Functions.Count)
            candidate = definingFile.Functions[functionIndexHint];
        if ((candidate is null || !localClosures.ContainsKey(candidate)) &&
            (uint)functionIndexHint < (uint)_bytecodeFile.Functions.Count)
            candidate = _bytecodeFile.Functions[functionIndexHint];
        if (candidate is null || candidate.Name != funcName ||
            !localClosures.TryGetValue(candidate, out var closure))
            return null;

        closureEnvironment = closure.CapturedVariables;
        closureConstantPool = closure.ConstantPool;
        return closure.Function;
    }

    private object?[] NormalizeArguments(
        FunctionMetadata function,
        object?[] arguments,
        SourcePosition position,
        ClosureEnvironment? closureEnvironment = null,
        ConstantPool? constantPool = null,
        ModuleGlobals? moduleGlobals = null)
    {
        int paramsIndex = function.ParamsParameterIndex;
        int totalParamCount = function.Parameters.Count;
        if (paramsIndex >= totalParamCount)
        {
            return arguments;
        }

        var hasPlaceholder = false;
        for (int i = 0; i < arguments.Length; i++)
        {
            if (ReferenceEquals(arguments[i], OmittedDefaultArgument))
            {
                hasPlaceholder = true;
                break;
            }
        }

        // 无 params 参数：多余实参一律拒绝（与解释器 / IL 的 ARGUMENT_ERROR 一致），
        // 参数不足时补默认值；非常量默认值在此调用初始化函数求值。
        if (paramsIndex < 0)
        {
            if (arguments.Length > totalParamCount)
            {
                throw new ArgumentError(position,
                    $"函数 '{function.Name}' 期望最多 {totalParamCount} 个参数，但实际提供了 {arguments.Length} 个参数");
            }

            if (arguments.Length == totalParamCount && !hasPlaceholder)
            {
                return arguments;
            }

            var normalized = new object?[totalParamCount];
            Array.Copy(arguments, normalized, arguments.Length);
            for (int i = 0; i < totalParamCount; i++)
            {
                var provided = i < arguments.Length && !ReferenceEquals(arguments[i], OmittedDefaultArgument);
                if (provided)
                    continue;

                if (function.HasDefaultValueAt(i))
                {
                    normalized[i] = ResolveDefaultArgument(function, i, arguments, closureEnvironment,
                        constantPool, moduleGlobals);
                }
                else
                {
                    throw new ArgumentError(position, $"函数 {function.Name} 的参数 '{function.Parameters[i]}' 未提供值且没有默认值");
                }
            }

            return normalized;
        }

        int regularParamCount = paramsIndex;
        if (arguments.Length < regularParamCount)
        {
            throw new ArgumentError(position, $"函数 '{function.Name}' 至少需要 {regularParamCount} 个参数，但实际提供了 {arguments.Length} 个参数");
        }

        // 参数数量与声明一致时，视为可能已归一化（兼容旧调用路径）
        if (arguments.Length == totalParamCount && !hasPlaceholder)
        {
            return arguments;
        }

        // 命名参数排列（ArrangeArgumentsWithNamed）已按声明补齐槽位：其中 params 槽位
        // 已经是打包好的数组，只有缺省的非恒定默认值留下占位符。此时只需替换占位符，
        // 不能再把既有 params 数组当作单个实参二次打包。
        if (arguments.Length == totalParamCount && hasPlaceholder)
        {
            var arranged = new object?[totalParamCount];
            Array.Copy(arguments, arranged, totalParamCount);
            for (int i = 0; i < totalParamCount; i++)
            {
                if (!ReferenceEquals(arranged[i], OmittedDefaultArgument))
                    continue;
                if (function.HasDefaultValueAt(i))
                {
                    arranged[i] = ResolveDefaultArgument(function, i, arguments, closureEnvironment,
                        constantPool, moduleGlobals);
                    continue;
                }
                throw new ArgumentError(position, $"函数 {function.Name} 的参数 '{function.Parameters[i]}' 未提供值且没有默认值");
            }
            return arranged;
        }

        var normalizedArgs = new object?[totalParamCount];
        for (int i = 0; i < regularParamCount; i++)
        {
            normalizedArgs[i] = arguments[i];
        }

        for (int i = 0; i < regularParamCount; i++)
        {
            if (!ReferenceEquals(normalizedArgs[i], OmittedDefaultArgument))
                continue;
            if (function.HasDefaultValueAt(i))
            {
                normalizedArgs[i] = ResolveDefaultArgument(function, i, arguments, closureEnvironment,
                    constantPool, moduleGlobals);
            }
            else
            {
                throw new ArgumentError(position, $"函数 {function.Name} 的参数 '{function.Parameters[i]}' 未提供值且没有默认值");
            }
        }

        for (int i = regularParamCount; i < totalParamCount; i++)
        {
            if (i == paramsIndex)
            {
                int paramsArgCount = Math.Max(0, arguments.Length - regularParamCount);
                var paramsArray = new object?[paramsArgCount];
                if (paramsArgCount > 0)
                {
                    Array.Copy(arguments, regularParamCount, paramsArray, 0, paramsArgCount);
                }

                normalizedArgs[i] = paramsArray;
                continue;
            }

            if (ReferenceEquals(normalizedArgs[i], OmittedDefaultArgument) || i >= arguments.Length)
            {
                if (function.HasDefaultValueAt(i))
                {
                    normalizedArgs[i] = ResolveDefaultArgument(function, i, arguments, closureEnvironment,
                        constantPool, moduleGlobals);
                    continue;
                }

                throw new ArgumentError(position, $"函数 {function.Name} 的参数 '{function.Parameters[i]}' 未提供值且没有默认值");
            }
        }

        return normalizedArgs;
    }

    /// <summary>
    /// 调用函数对象（用于 spawn 等场景）
    /// </summary>
    /// <param name="funcObj">函数对象（ClosureValue 或 FunctionMetadata 或函数索引）</param>
    /// <param name="arguments">函数参数</param>
    /// <returns>函数的返回值（如果有）</returns>
    public object? CallFunctionObject(object? funcObj, object?[] arguments)
    {
        // 保存当前虚拟机上下文（可能已经被设置）
        var previousVM = VMContext.CurrentVM;

        // 设置当前虚拟机上下文（对于新线程或嵌套调用）
        VMContext.CurrentVM = this;

        // 记录调用前的栈与帧基线：调用只消费本次调用产生的值，
        // 不能弹出调用者仍留在操作数栈上的值，异常时也不能把残留留给下一次调用。
        var stackBaseline = Stack.Count;
        var frameBaseline = CallStack.Count;

        try
        {
            if (funcObj is ClosureValue closure)
            {
                // 闭包：调用闭包的函数，传递捕获的变量与定义模块常量池
                CallClosureFunction(closure.Function, arguments, closure.CapturedVariables,
                    ResolveConstantPool(closure.Function, closure.ConstantPool));
            }
            else if (funcObj is FunctionMetadata function)
            {
                // 函数元数据：直接调用
                CallFunction(function, arguments, ResolveConstantPool(function, null));
            }
            else if (funcObj is int funcIndex)
            {
                // 函数索引：从字节码文件中获取函数
                if (funcIndex >= 0 && funcIndex < _bytecodeFile.Functions.Count)
                {
                    var func = _bytecodeFile.Functions[funcIndex];
                    CallFunction(func, arguments, _bytecodeFile.ConstantPool);
                }
                else
                {
                    throw new Exception($"无效的函数索引: {funcIndex}");
                }
            }
            else
            {
                throw new Exception($"无效的函数对象类型: {DescribeValueType(funcObj)}");
            }

            if (Stack.Count < stackBaseline)
            {
                throw new InvalidOperationException(
                    "虚拟机调用函数后操作数栈低于调用前基线，无法安全恢复调用者状态。");
            }

            if (Stack.Count == stackBaseline)
            {
                return null;
            }

            return Stack.PopObject();
        }
        catch (Exception ex) when (ex is not RecursionError)
        {
            if (Stack.Count < stackBaseline)
                throw new InvalidOperationException(
                    "虚拟机调用函数异常后操作数栈低于调用前基线，无法安全恢复调用者状态。", ex);
            throw;
        }
        finally
        {
            // ExecuteFrame 的 finally 已归还本次调用的帧；防御性清理未归位的残留
            while (CallStack.Count > frameBaseline)
            {
                var frame = CallStack.Pop();
                ReturnLocalsBuffer(frame);
                ReturnCallFrame(frame);
            }

            // 递归错误直接穿过回调边界，避免每层 catch 重抛再次占用宿主栈。
            while (Stack.Count > stackBaseline) Stack.PopDiscard();
            // 恢复之前的虚拟机上下文（而不是清理）
            VMContext.CurrentVM = previousVM;
        }
    }

    /// <summary>
    /// 解析函数元数据所属字节码文件的常量池：优先使用闭包自身携带的常量池，
    /// 其次按主字节码文件、已加载模块的顺序匹配定义模块。
    /// </summary>
    private ConstantPool? ResolveConstantPool(FunctionMetadata function, ConstantPool? preferred)
    {
        if (preferred is not null)
        {
            return preferred;
        }

        if (_bytecodeFile.Functions.Contains(function))
        {
            return _bytecodeFile.ConstantPool;
        }

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var module = _moduleRegistry.GetModule(moduleName);
            if (module is not null && module.BytecodeFile.Functions.Contains(function))
            {
                return module.BytecodeFile.ConstantPool;
            }
        }

        return null;
    }

    /// <summary>
    /// 解析函数元数据所属的字节码文件：先按函数在函数表中的归属匹配，
    /// 再按常量池引用匹配定义模块；均未命中时回落到主字节码文件。
    /// </summary>
    private BytecodeFile ResolveFunctionBytecodeFile(FunctionMetadata function, ConstantPool? constantPool)
    {
        if (_bytecodeFile.Functions.Contains(function))
        {
            return _bytecodeFile;
        }

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var module = _moduleRegistry.GetModule(moduleName);
            if (module is not null && module.BytecodeFile.Functions.Contains(function))
            {
                return module.BytecodeFile;
            }
        }

        if (constantPool is not null)
        {
            foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
            {
                var module = _moduleRegistry.GetModule(moduleName);
                if (module is not null && ReferenceEquals(module.BytecodeFile.ConstantPool, constantPool))
                {
                    return module.BytecodeFile;
                }
            }
        }

        return _bytecodeFile;
    }

    public void EnableConcurrentGlobals()
    {
        _globalsState.IsConcurrent = true;
    }

    public object? ExecuteFunctionObjectInWorker(object? funcObj, object?[] arguments)
    {
        var workerVm = CreateWorkerVirtualMachine();
        return workerVm.CallFunctionObject(funcObj, arguments);
    }
} 
