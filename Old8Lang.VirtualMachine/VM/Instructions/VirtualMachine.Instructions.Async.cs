using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Runtime;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 按运行期绑定解析需要闭包环境的异步函数（捕获外层局部变量的嵌套 async func）。
    /// </summary>
    private bool TryResolveAsyncClosureBinding(
        CallFrame frame,
        string funcName,
        out ClosureEnvironment? closureEnvironment,
        out ConstantPool? closureConstantPool)
    {
        closureEnvironment = null;
        closureConstantPool = null;

        if (frame.ClosureEnvironment is not null &&
            frame.ClosureEnvironment.TryGetValue(funcName, out var closureFunc))
        {
            if (closureFunc is ClosureValue closureValue)
            {
                closureEnvironment = closureValue.CapturedVariables;
                closureConstantPool = closureValue.ConstantPool;
                return true;
            }
        }

        if (TryGetGlobalValue(funcName, out var globalFunc) && globalFunc is ClosureValue globalClosure)
        {
            closureEnvironment = globalClosure.CapturedVariables;
            closureConstantPool = globalClosure.ConstantPool;
            return true;
        }

        return false;
    }

    /// <summary>
    /// 解析异步调用目标：优先按当前帧所属字节码文件（模块函数）的函数索引/名称查找，
    /// 再回退主文件与已加载模块，避免模块内 async 调用误落到主文件函数表。
    /// </summary>
    private FunctionMetadata? ResolveAsyncCallFunction(
        CallFrame frame,
        string funcName,
        int functionIndexHint,
        out ClosureEnvironment? closureEnvironment,
        out ConstantPool? closureConstantPool)
    {
        closureEnvironment = null;
        closureConstantPool = null;

        var definingFile = frame.DefiningFile ??
                           (frame.Function is not null
                               ? ResolveFunctionBytecodeFile(frame.Function, frame.ConstantPool)
                               : null);
        if (functionIndexHint >= 0)
        {
            if (definingFile is not null && functionIndexHint < definingFile.Functions.Count)
            {
                var indexed = definingFile.Functions[functionIndexHint];
                if (indexed.Name == funcName && !indexed.NeedsClosureEnvironment &&
                    (!indexed.IsNameRebound || IsAsyncGlobalBindingUsableForFunction(funcName, indexed)))
                    return indexed;
            }

            if (functionIndexHint < _bytecodeFile.Functions.Count)
            {
                var indexed = _bytecodeFile.Functions[functionIndexHint];
                if (indexed.Name == funcName && !indexed.NeedsClosureEnvironment &&
                    (!indexed.IsNameRebound || IsAsyncGlobalBindingUsableForFunction(funcName, indexed)))
                    return indexed;
            }
        }

        if (ResolveLocalAsyncClosure(frame, funcName, functionIndexHint, definingFile,
                out closureEnvironment, out closureConstantPool) is { } localClosure)
            return localClosure;

        // 捕获外层局部变量的异步函数按闭包绑定解析，调用与默认参数求值都要带上捕获环境。
        if (frame.ClosureEnvironment is not null &&
            frame.ClosureEnvironment.TryGetValue(funcName, out var closureFunc))
        {
            if (closureFunc is FunctionMetadata closureMetadata)
                return closureMetadata;
            if (closureFunc is ClosureValue closureValue)
            {
                closureEnvironment = closureValue.CapturedVariables;
                closureConstantPool = closureValue.ConstantPool;
                return closureValue.Function;
            }
        }

        if (TryGetGlobalValue(funcName, out var globalFunc))
        {
            if (globalFunc is FunctionMetadata globalMetadata)
                return globalMetadata;
            if (globalFunc is ClosureValue globalClosure)
            {
                closureEnvironment = globalClosure.CapturedVariables;
                closureConstantPool = globalClosure.ConstantPool;
                return globalClosure.Function;
            }
        }

        if (definingFile is not null)
        {
            foreach (var candidate in definingFile.Functions)
            {
                if (candidate.Name == funcName && !candidate.NeedsClosureEnvironment && !candidate.IsNameRebound)
                    return candidate;
            }
        }

        if (_functionByName.TryGetValue(funcName, out var cachedFunction) &&
            !cachedFunction.NeedsClosureEnvironment && !cachedFunction.IsNameRebound)
            return cachedFunction;

        foreach (var loadedModuleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var module = _moduleRegistry.GetModule(loadedModuleName);
            if (module is null)
                continue;
            foreach (var candidate in module.BytecodeFile.Functions)
            {
                if (candidate.Name == funcName && !candidate.NeedsClosureEnvironment && !candidate.IsNameRebound)
                    return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// 执行异步支持指令
    /// </summary>
    private void ExecuteAsyncOperation(Instruction instruction, CallFrame frame)
    {
        switch (instruction.OpCode)
        {
            case OpCode.NewTask:
            {
                // 栈顶: func, argCount
                var funcObj = Stack.PopObject();
                var argCount = Stack.PopInt32();

                // 弹出参数
                var args = new object?[argCount];
                for (int i = argCount - 1; i >= 0; i--)
                {
                    args[i] = Stack.PopObject();
                }

                FunctionMetadata function;
                if (funcObj is int funcIndex)
                {
                    function = _bytecodeFile.Functions[funcIndex];
                }
                else if (funcObj is string funcName)
                {
                    function = _bytecodeFile.Functions.FirstOrDefault(f => f.Name == funcName)
                               ?? throw new MethodNotFoundError(GetPosition(instruction), funcName);
                }
                else if (funcObj is FunctionMetadata funcMeta)
                {
                    function = funcMeta;
                }
                else
                {
                    throw new TypeError(GetPosition(instruction),
                        $"Invalid function for NewTask: {DescribeValueType(funcObj)}");
                }

                // 创建并启动任务前开启全局槽位并发模式，保证无撕裂
                _globalsState.IsConcurrent = true;
                var task = Task.Run(() =>
                {
                    using var taskScope = LangErrorRuntime.BeginTaskScope();
                    var asyncVm = CreateWorkerVirtualMachine();
                    var result = asyncVm.ExecuteFunctionAndGetResult(function, args);
                    return asyncVm.ConvertResultToLangValue(result);
                });

                Stack.PushRef(new TaskLangValue(task));
            }
                break;

            case OpCode.CallAsync:
            {
                // 操作数:
                // - [argCount, funcName] / [argCount, funcName, funcIndex]
                // - [positionalCount, namedCount, funcName, namedArgNames[]] / +funcIndex
                var operands = (object[])instruction.Operand!;
                string funcName;
                int functionIndexHint;
                object?[] args;
                FunctionMetadata? function = null;
                ClosureEnvironment? closureEnvironment = null;
                ConstantPool? closureConstantPool = null;
                bool argsAlreadyNormalizedAndValidated = false;

                if (operands.Length >= 4)
                {
                    int positionalCount = (int)operands[0];
                    int namedCount = (int)operands[1];
                    funcName = (string)operands[2];
                    string[] namedArgNames = (string[])operands[3];
                    functionIndexHint = operands.Length > 4 && operands[4] is int namedIdx ? namedIdx : -1;

                    var namedArgValues = new object?[namedCount];
                    for (int i = namedCount - 1; i >= 0; i--)
                    {
                        namedArgValues[i] = Stack.PopObject();
                    }

                    var positionalArgs = new object?[positionalCount];
                    for (int i = positionalCount - 1; i >= 0; i--)
                    {
                        positionalArgs[i] = Stack.PopObject();
                    }

                    var namedFunction = ResolveAsyncCallFunction(frame, funcName, functionIndexHint,
                        out var namedClosureEnvironment, out var namedClosureConstantPool);
                    if (namedFunction == null)
                    {
                        ThrowAsyncCallResolutionFailure(instruction, funcName);
                    }

                    if (namedClosureEnvironment is null && namedFunction.NeedsClosureEnvironment &&
                        !TryResolveAsyncClosureBinding(frame, funcName, out namedClosureEnvironment,
                            out namedClosureConstantPool))
                    {
                        throw new NameError(GetPosition(instruction), funcName);
                    }

                    args = ArrangeArgumentsWithNamed(namedFunction, positionalArgs, namedArgNames, namedArgValues, GetPosition(instruction));
                    args = NormalizeArguments(namedFunction, args, GetPosition(instruction),
                        namedClosureEnvironment, namedClosureConstantPool);
                    ValidateParameterTypes(namedFunction, args, instruction);
                    function = namedFunction;
                    closureEnvironment = namedClosureEnvironment;
                    closureConstantPool = namedClosureConstantPool;
                    argsAlreadyNormalizedAndValidated = true;
                }
                else
                {
                    int argCount = (int)operands[0];
                    funcName = (string)operands[1];
                    functionIndexHint = operands.Length > 2 && operands[2] is int idx ? idx : -1;

                    args = new object?[argCount];
                    for (int i = argCount - 1; i >= 0; i--)
                    {
                        args[i] = Stack.PopObject();
                    }
                }

                if (function == null)
                {
                    function = ResolveAsyncCallFunction(frame, funcName, functionIndexHint,
                        out closureEnvironment, out closureConstantPool);
                }

                if (function == null)
                {
                    ThrowAsyncCallResolutionFailure(instruction, funcName);
                }

                if (closureEnvironment is null && function.NeedsClosureEnvironment &&
                    !TryResolveAsyncClosureBinding(frame, funcName, out closureEnvironment,
                        out closureConstantPool))
                {
                    throw new NameError(GetPosition(instruction), funcName);
                }

                // 带装饰器的异步函数：调用点必须走运行期全局绑定（包装器可能是异步闭包或同步包装器）
                if (function.IsDecorated &&
                    _globals.TryGetValue(funcName, out var decoratedSlot) &&
                    decoratedSlot.Value != null)
                {
                    var decoratedObj = decoratedSlot.Value;
                    if (decoratedObj is ClosureValue decoratedClosure)
                    {
                        var decoratedArgs = NormalizeArguments(decoratedClosure.Function, args, GetPosition(instruction),
                            decoratedClosure.CapturedVariables, decoratedClosure.ConstantPool);
                        ValidateParameterTypes(decoratedClosure.Function, decoratedArgs, instruction);
                        InvokeResolvedFunction(decoratedClosure.Function, decoratedArgs,
                            decoratedClosure.CapturedVariables, decoratedClosure.ConstantPool);
                        break;
                    }

                    if (decoratedObj is FunctionMetadata decoratedMeta)
                    {
                        var decoratedArgs = NormalizeArguments(decoratedMeta, args, GetPosition(instruction));
                        ValidateParameterTypes(decoratedMeta, decoratedArgs, instruction);
                        InvokeResolvedFunction(decoratedMeta, decoratedArgs, null, null);
                        break;
                    }
                }

                if (!argsAlreadyNormalizedAndValidated)
                {
                    args = NormalizeArguments(function, args, GetPosition(instruction),
                        closureEnvironment, closureConstantPool);
                    ValidateParameterTypes(function, args, instruction);
                }

                // 创建并启动任务前开启全局槽位并发模式，保证无撕裂
                StartAsyncFunctionTask(function, args, closureEnvironment, closureConstantPool);
            }
                break;

            case OpCode.Await:
            case OpCode.AwaitUncancellable:
            {
                // 栈顶: TaskLangValue 或 VMThreadLangValue
                var value = Stack.PopObject();
                var ignoreCancellation = instruction.OpCode == OpCode.AwaitUncancellable;
                if (!ignoreCancellation)
                    StructuredCancellationToken.ThrowIfCancellationRequested();
                if (value is TaskLangValue taskValue)
                {
                    // 首个实际挂起点：目标未完成时才放行发起 async 调用的线程（eager 启动契约）；
                    // 已完成的任务继续同步执行，不把线程池排队时机当成语言顺序。
                    if (!taskValue.Task.IsCompleted)
                    {
                        AsyncStartupContext.Signal();
                    }

                    // 阻塞等待任务完成；同时链接任务自身的外部取消令牌与所在 async scope 令牌。
                    var waitToken = ignoreCancellation ? CancellationToken.None : StructuredCancellationToken;
                    var result = AwaitLanguageTask(taskValue, waitToken, ignoreCancellation, frame);
                    Stack.PushObject(UnwrapToVmValue(result));
                }
                else if (value is VMThreadLangValue vmThreadValue)
                {
                    if (vmThreadValue.IsAlive())
                    {
                        AsyncStartupContext.Signal();
                    }

                    // 等待虚拟机线程完成
                    var result = vmThreadValue.Join();
                    Stack.PushObject(UnwrapToVmValue(result));
                }
                else if (value is Task task)
                {
                    if (!task.IsCompleted)
                    {
                        AsyncStartupContext.Signal();
                    }

                    try
                    {
                        if (!ignoreCancellation && StructuredCancellationToken.CanBeCanceled)
                        {
                            task.WaitAsync(StructuredCancellationToken).GetAwaiter().GetResult();
                        }
                        else
                        {
                            task.GetAwaiter().GetResult();
                        }
                    }
                    // 宿主任务自身取消或超时是可捕获的失败；脚本作用域触发的取消仍原样传播。
                    catch (Exception ex) when (ex is not (Old8Exception or ILanguageThrow) &&
                                               (ex is not OperationCanceledException || task.IsCanceled &&
                                                   (ignoreCancellation || !StructuredCancellationToken.IsCancellationRequested)))
                    {
                        throw ex is OperationCanceledException && NativeAsyncSequenceRuntime.IsSequenceTask(task)
                            ? new OperationCancelledError(GetPosition(instruction), "await", ex)
                            : HostTaskBridge.TranslateFault(ex, GetPosition(instruction));
                    }

                    Stack.PushObject(UnwrapToVmValue(HostTaskBridge.ReadResult(task)));
                }
                else
                {
                    throw new TypeError(GetPosition(instruction),
                        $"await 只能用于 Task 或 VMThreadLangValue 类型，实际类型为 {DescribeValueType(value)}");
                }
            }
                break;

            case OpCode.NewAsyncGenerator:
            {
                // 创建异步生成器
                // 操作数: funcIndex (int)
                var funcIndex = Convert.ToInt32(instruction.Operand);

                if (funcIndex < 0 || funcIndex >= _bytecodeFile.Functions.Count)
                {
                    throw new MethodNotFoundError(GetPosition(instruction),
                        $"函数索引 {funcIndex} 超出范围");
                }

                var function = _bytecodeFile.Functions[funcIndex];

                // 验证是否是异步生成器函数
                if (!function.IsAsync || !function.IsGenerator)
                {
                    throw new TypeError(GetPosition(instruction),
                        $"函数 {function.Name} 不是异步生成器函数");
                }

                // 创建异步生成器状态（无参数）
                var asyncGeneratorId = _nextAsyncGeneratorId++;
                var asyncGeneratorState = new AsyncGeneratorState(function)
                {
                    ConstantPool = frame.ConstantPool ?? _bytecodeFile.ConstantPool,
                    ClosureEnvironment = frame.ClosureEnvironment
                };
                _asyncGenerators[asyncGeneratorId] = asyncGeneratorState;

                // 创建异步生成器对象并压入栈
                var asyncGeneratorValue = new BytecodeAsyncGeneratorLangValue(asyncGeneratorId, this);
                Stack.PushRef(asyncGeneratorValue);
            }
                break;

            case OpCode.CallAsyncGenerator:
            {
                // 调用异步生成器函数
                // 操作数: [argCount, funcName] / [argCount, funcName, funcIndex]
                var operands = (object[])instruction.Operand!;
                int argCount = (int)operands[0];
                string funcName = (string)operands[1];
                int functionIndexHint = operands.Length > 2 && operands[2] is int idx ? idx : -1;

                // 弹出参数
                var args = new object?[argCount];
                for (int i = argCount - 1; i >= 0; i--)
                {
                    args[i] = Stack.PopObject();
                }

                FunctionMetadata? function = null;
                ClosureEnvironment? asyncClosureEnvironment = null;
                ConstantPool? asyncClosureConstantPool = null;
                if (!TryResolveModuleFunction(frame, funcName, functionIndexHint, out function,
                        out asyncClosureEnvironment, out asyncClosureConstantPool))
                {
                    if (functionIndexHint >= 0 && functionIndexHint < _bytecodeFile.Functions.Count)
                    {
                        var indexedFunction = _bytecodeFile.Functions[functionIndexHint];
                        if (indexedFunction.Name == funcName)
                        {
                            function = indexedFunction;
                        }
                    }

                    function ??= _functionByName.GetValueOrDefault(funcName);
                }
                if (function == null)
                {
                    throw new MethodNotFoundError(GetPosition(instruction), funcName);
                }

                args = NormalizeArguments(function, args, GetPosition(instruction),
                    asyncClosureEnvironment, asyncClosureConstantPool);
                ValidateParameterTypes(function, args, instruction);

                // 验证是否是异步生成器函数
                if (!function.IsAsync || !function.IsGenerator)
                {
                    throw new TypeError(GetPosition(instruction),
                        $"函数 {funcName} 不是异步生成器函数");
                }

                // 创建异步生成器状态
                var asyncGeneratorId = _nextAsyncGeneratorId++;
                var asyncGeneratorState = new AsyncGeneratorState(function, args)
                {
                    ConstantPool = ResolveConstantPool(function, asyncClosureConstantPool),
                    ClosureEnvironment = asyncClosureEnvironment
                };
                _asyncGenerators[asyncGeneratorId] = asyncGeneratorState;

                // 创建异步生成器对象并压入栈
                var asyncGeneratorValue = new BytecodeAsyncGeneratorLangValue(asyncGeneratorId, this);
                Stack.PushRef(asyncGeneratorValue);
            }
                break;


            case OpCode.AwaitYield:
            case OpCode.Yield:
            {
                // Yield操作：生成器返回一个值并暂停执行
                // 1. 从栈中弹出要yield的值
                var yieldVmValue = Stack.Pop();
                var yieldValue = yieldVmValue.ToObject();

                // 2. 检查是否是异步生成器
                if (frame.AsyncGeneratorId.HasValue)
                {
                    var generatorId = frame.AsyncGeneratorId.Value;
                    if (_asyncGenerators.TryGetValue(generatorId, out var generatorState))
                    {
                        // 保存状态
                        var stackArray = Stack.ToObjectArrayTopToBottom();
                        var stackCopy = new Stack<LangValueType>();
                        foreach (var item in stackArray.Reverse())
                        {
                            if (item is LangValueType langValue)
                                stackCopy.Push(langValue);
                        }

                        generatorState.SaveState(
                            frame.IP,
                            CopyLocalsToObjects(frame.Locals, frame.LocalCount),
                            stackCopy
                        );
                        generatorState.DeferredActions = frame.SnapshotDeferredActions();
                        generatorState.DeferredStarts = frame.SnapshotDeferStarts();

                        generatorState.CurrentValue = ConvertResultToLangValue(yieldValue);

                        // 将值压回栈顶
                        Stack.Push(yieldVmValue);

                        // 暂停执行
                        frame.IP = frame.Function.Instructions.Count;
                    }
                }
                // 3. 检查是否是普通生成器
                else if (frame.GeneratorId.HasValue)
                {
                    var generatorId = frame.GeneratorId.Value;
                    if (_generators.TryGetValue(generatorId, out var generatorState))
                    {
                        // 3. 保存当前执行状态
                        var stackArray = Stack.ToObjectArrayTopToBottom();
                        var stackCopy = new Stack<LangValueType>();
                        foreach (var item in stackArray.Reverse())
                        {
                            if (item is LangValueType langValue)
                                stackCopy.Push(langValue);
                        }

                        generatorState.SaveState(
                            frame.IP, // 保存下一条指令的位置
                            CopyLocalsToObjects(frame.Locals, frame.LocalCount),
                            stackCopy
                        );
                        generatorState.DeferredActions = frame.SnapshotDeferredActions();
                        generatorState.DeferredStarts = frame.SnapshotDeferStarts();

                        // 4. 设置当前yield的值
                        generatorState.CurrentValue = ConvertResultToLangValue(yieldValue);

                        // 5. 将yield的值压回栈顶（作为MoveNext的返回值）
                        Stack.Push(yieldVmValue);

                        // 6. 通过返回来暂停执行（设置IP到函数末尾）
                        frame.IP = frame.Function.Instructions.Count;
                    }
                }
            }
                break;


        }
    }
}
