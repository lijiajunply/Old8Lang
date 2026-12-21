using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.Dsl;
using System.Buffers;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode.VM;

partial class VirtualMachine
{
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
            if (hasContracts)
                RunFunctionEntryContracts(frame);
            bool executedCompiled = false;
            if (!_toolingEnabled && !_globalsState.IsConcurrent &&
                Environment.CurrentManagedThreadId == _ownerThreadId)
            {
                var instructionArray = frame.Function.GetInstructionArray();
                if (TryGetCompiledFunction(frame.Function, instructionArray, out var compiled))
                {
                    var compiledDefiningFile = frame.DefiningFile ??
                                               ResolveFunctionBytecodeFile(frame.Function, frame.ConstantPool);
                    var compiledConstantPool = frame.ConstantPool ?? compiledDefiningFile.ConstantPool;
                    bool hasValue = compiled!.Body(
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
                    executedCompiled = true;
                }
            }

            if (!executedCompiled)
            {
                ExecuteFrameLoop(frame, stack);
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
        var processedArguments = NormalizeArguments(function, arguments, new SourcePosition());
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
        catch
        {
            // 恢复栈状态
            while (Stack.Count > stackSnapshot)
            {
                Stack.PopDiscard();
            }
            throw;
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
        var processedArguments = NormalizeArguments(function, arguments, new SourcePosition());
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

    private object?[] NormalizeArguments(FunctionMetadata function, object?[] arguments, SourcePosition position)
    {
        int paramsIndex = function.ParamsParameterIndex;
        int totalParamCount = function.Parameters.Count;
        if (paramsIndex >= totalParamCount)
        {
            return arguments;
        }

        // 无 params 参数：多余实参一律拒绝（与解释器 / IL 的 ARGUMENT_ERROR 一致），
        // 参数不足时补默认值。
        if (paramsIndex < 0)
        {
            if (arguments.Length > totalParamCount)
            {
                throw new ArgumentError(position,
                    $"函数 '{function.Name}' 期望最多 {totalParamCount} 个参数，但实际提供了 {arguments.Length} 个参数");
            }

            if (arguments.Length >= totalParamCount)
            {
                return arguments;
            }

            var normalized = new object?[totalParamCount];
            Array.Copy(arguments, normalized, arguments.Length);
            for (int i = arguments.Length; i < totalParamCount; i++)
            {
                if (i < function.DefaultValues.Count && function.DefaultValues[i] != null)
                {
                    normalized[i] = function.DefaultValues[i];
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
        if (arguments.Length == totalParamCount)
        {
            return arguments;
        }

        var normalizedArgs = new object?[totalParamCount];
        for (int i = 0; i < regularParamCount; i++)
        {
            normalizedArgs[i] = arguments[i];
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

            if (i < function.DefaultValues.Count && function.DefaultValues[i] != null)
            {
                normalizedArgs[i] = function.DefaultValues[i];
                continue;
            }

            throw new ArgumentError(position, $"函数 {function.Name} 的参数 '{function.Parameters[i]}' 未提供值且没有默认值");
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

            // 返回本次调用产生的栈顶值，并丢弃本次调用可能残留的临时值
            var result = Stack.PopObject();
            while (Stack.Count > stackBaseline)
            {
                Stack.PopDiscard();
            }
            return result;
        }
        catch (Exception ex)
        {
            // ExecuteFrame 的 finally 已归还本次调用的帧；防御性清理未归位的残留
            while (CallStack.Count > frameBaseline)
            {
                var frame = CallStack.Pop();
                ReturnLocalsBuffer(frame);
                ReturnCallFrame(frame);
            }

            while (Stack.Count > stackBaseline)
            {
                Stack.PopDiscard();
            }

            if (Stack.Count < stackBaseline)
            {
                throw new InvalidOperationException(
                    "虚拟机调用函数异常后操作数栈低于调用前基线，无法安全恢复调用者状态。", ex);
            }

            throw;
        }
        finally
        {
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
