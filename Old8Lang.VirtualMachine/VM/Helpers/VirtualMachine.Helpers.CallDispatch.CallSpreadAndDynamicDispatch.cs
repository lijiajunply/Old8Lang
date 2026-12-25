using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.Helpers.CallDispatch.</summary>
public partial class VirtualMachine
{

    /// <summary>
    /// 命名参数全局函数没有匹配到任何重载时，若某个参数名不属于任何重载，
    /// 报参数名错误而不是笼统的「方法未找到」。
    /// </summary>
    private static void ThrowIfUnknownNamedGlobalArgument(
        string name,
        string[] namedArgNames,
        SourcePosition position)
    {
        var group = GlobalFunctionRegistry.Instance.GetOverloadGroup(name);
        if (group is null)
        {
            return;
        }

        var knownNames = new HashSet<string>(
            group.Overloads
                .Where(overload => overload.ParameterNames is { Length: > 0 })
                .SelectMany(overload => overload.ParameterNames!),
            StringComparer.Ordinal);
        if (knownNames.Count == 0)
        {
            return;
        }

        foreach (var argumentName in namedArgNames)
        {
            if (!knownNames.Contains(argumentName))
            {
                throw new ArgumentError(position,
                    $"全局函数 '{name}' 没有名为 '{argumentName}' 的参数。" +
                    $"可用的参数名称: {string.Join(", ", knownNames)}");
            }
        }
    }

    private void ExecuteCallSpreadInstruction(Instruction instruction, CallFrame frame)
    {
        var operands = (object[])instruction.Operand!;
        int kind = (int)operands[0];
        int rawPositionalCount = (int)operands[1];
        int namedCount = (int)operands[2];
        string funcName = (string)operands[3];
        string[] namedArgNames = (string[])operands[4];
        int functionIndexHint = ParseFunctionIndex(operands, 5);
        string spreadFlags = (string)operands[6];

        var namedArgValues = namedCount > 0 ? PopArguments(namedCount) : [];
        var rawPositional = rawPositionalCount > 0 ? PopArguments(rawPositionalCount) : [];
        object? callable = kind is 1 or 2 or 3 ? Stack.PopObject() : null;

        var expanded = CallSpreadRuntime.ExpandObjectPositional(rawPositional, spreadFlags, GetPosition(instruction));

        if (kind == 1)
        {
            Stack.PushObject(callable);
            foreach (var value in expanded)
            {
                Stack.PushObject(value);
            }

            ExecuteCallDynamicInstruction(new Instruction(OpCode.CallDynamic, expanded.Count)
            {
                SourceFile = instruction.SourceFile,
                LineNumber = instruction.LineNumber,
                ColumnNumber = instruction.ColumnNumber
            });
            return;
        }

        if (kind is 2 or 3)
        {
            Stack.PushObject(callable);
            foreach (var value in expanded)
            {
                Stack.PushObject(value);
            }

            foreach (var value in namedArgValues)
            {
                Stack.PushObject(value);
            }

            var methodName = funcName;
            int totalArgCount = expanded.Count + namedCount + 1;
            object[] methodOperands = namedCount > 0
                ? [totalArgCount, methodName, namedArgNames]
                : [totalArgCount, methodName];
            ExecuteExceptionOperation(new Instruction(kind == 2 ? OpCode.CallMethod : OpCode.CallSuperMethod, methodOperands)
            {
                SourceFile = instruction.SourceFile,
                LineNumber = instruction.LineNumber,
                ColumnNumber = instruction.ColumnNumber
            }, frame);
            return;
        }

        foreach (var value in expanded)
        {
            Stack.PushObject(value);
        }

        foreach (var value in namedArgValues)
        {
            Stack.PushObject(value);
        }

        object[] callOperands = namedCount > 0
            ? functionIndexHint >= 0
                ? [expanded.Count, namedCount, funcName, namedArgNames, functionIndexHint]
                : [expanded.Count, namedCount, funcName, namedArgNames]
            : functionIndexHint >= 0
                ? [expanded.Count, funcName, functionIndexHint]
                : [expanded.Count, funcName];
        var synthetic = new Instruction(OpCode.Call, callOperands)
        {
            SourceFile = instruction.SourceFile,
            LineNumber = instruction.LineNumber,
            ColumnNumber = instruction.ColumnNumber
        };
        ExecuteCallInstruction(synthetic, frame);
    }

    private void ExecuteCallDynamicInstruction(Instruction instruction)
    {
        int argCount = instruction.IntOperand;

        // 零分配快速路径：纯位置调用普通闭包/函数时，直接从类型化栈弹出 VmValue 写入池化 Locals，
        // 避免每次调用分配 new object?[argCount] 并避免基础类型装箱。
        if (Stack.Count > argCount)
        {
            var peekFunc = Stack.PeekAt(argCount);
            if (peekFunc.Kind == VmValueKind.Object)
            {
                if (peekFunc.ObjectRef is ClosureValue fastClosure &&
                    !fastClosure.Function.HasDeclaredFunctionSignature &&
                    !fastClosure.Function.IsGenerator &&
                    !fastClosure.Function.IsAsync &&
                    CanSkipNormalizeForPositionalCall(fastClosure.Function, argCount))
                {
                    var funcMeta = fastClosure.Function;
                    var locals = RentLocalsBuffer(funcMeta.LocalCount);
                    var fastFrame = RentCallFrame(funcMeta, locals, funcMeta.LocalCount, usesPooledLocals: funcMeta.LocalCount > 0);
                    var fastPool = ResolveConstantPool(funcMeta, fastClosure.ConstantPool);
                    fastFrame.ClosureEnvironment = fastClosure.CapturedVariables;
                    fastFrame.ConstantPool = fastPool;
                    fastFrame.DefiningFile = ResolveFunctionBytecodeFile(funcMeta, fastPool);

                    for (int i = argCount - 1; i >= 0; i--)
                    {
                        var argVal = Stack.Pop();
                        if (i < funcMeta.LocalCount)
                        {
                            fastFrame.Locals[i] = argVal;
                        }
                    }

                    Stack.PopDiscard(); // 弹出闭包对象
                    ExecuteFrame(fastFrame);
                    return;
                }

                if (peekFunc.ObjectRef is FunctionMetadata fastFunc &&
                    !fastFunc.HasDeclaredFunctionSignature &&
                    !fastFunc.IsGenerator &&
                    !fastFunc.IsAsync &&
                    CanSkipNormalizeForPositionalCall(fastFunc, argCount))
                {
                    var locals = RentLocalsBuffer(fastFunc.LocalCount);
                    var fastFrame = RentCallFrame(fastFunc, locals, fastFunc.LocalCount, usesPooledLocals: fastFunc.LocalCount > 0);
                    var fastPool = ResolveConstantPool(fastFunc, null);
                    fastFrame.ConstantPool = fastPool;
                    fastFrame.DefiningFile = ResolveFunctionBytecodeFile(fastFunc, fastPool);

                    for (int i = argCount - 1; i >= 0; i--)
                    {
                        var argVal = Stack.Pop();
                        if (i < fastFunc.LocalCount)
                        {
                            fastFrame.Locals[i] = argVal;
                        }
                    }

                    Stack.PopDiscard(); // 弹出函数对象
                    ExecuteFrame(fastFrame);
                    return;
                }
            }
        }

        var args = PopArguments(argCount);
        var funcObj = Stack.PopObject();

        // 静态类方法被当作函数值保存后调用（f <- Task.Delay; await f(10)）
        if (funcObj is VmStaticMethodValue staticMethod)
        {
            Stack.PushObject(CallNativeFunction(staticMethod.QualifiedName, args, instruction));
            return;
        }

        if (funcObj is ClosureValue closure)
        {
            if (closure.Function.HasDeclaredFunctionSignature)
                ValidateParameterTypes(closure.Function, args, instruction);
            InvokeResolvedFunction(closure.Function, args, closure.CapturedVariables, closure.ConstantPool);
            return;
        }

        if (funcObj is FunctionMetadata functionMetadata)
        {
            if (functionMetadata.HasDeclaredFunctionSignature)
                ValidateParameterTypes(functionMetadata, args, instruction);
            InvokeResolvedFunction(functionMetadata, args, null, null);
            return;
        }

        throw new TypeError(GetPosition(instruction), $"尝试调用非函数对象: {DescribeValueType(funcObj)}");
    }

    private void InvokeResolvedFunction(FunctionMetadata function, object?[] args,
        ClosureEnvironment? closureEnvironment, ConstantPool? closureConstantPool)
    {
        if (function.IsGenerator)
        {
            PushGeneratorForFunction(function, args);
            return;
        }

        if (function.IsAsync)
        {
            StartAsyncFunctionTask(function, args, closureEnvironment, closureConstantPool);
            return;
        }

        if (closureEnvironment != null)
        {
            CallClosureFunction(function, args, closureEnvironment, closureConstantPool);
        }
        else
        {
            CallFunction(function, args, ResolveConstantPool(function, closureConstantPool));
        }
    }

    private void StartAsyncFunctionTask(
        FunctionMetadata function,
        object?[] args,
        ClosureEnvironment? closureEnvironment,
        ConstantPool? closureConstantPool)
    {
        _globalsState.IsConcurrent = true;
        var resolvedConstantPool = ResolveConstantPool(function, closureConstantPool);

        // eager 启动：异步函数体在专用线程上立即开始，发起调用的线程等到
        // 「同步段结束」——首次真正阻塞的等待点或执行体完成——再继续。
        // 这样同步段副作用先于调用返回可见；已完成目标的 await 不视为挂起点。
        var scopeCancellationToken = Old8Lang.Execution.StructuredConcurrencyRuntime.CurrentScopeToken;
        var startupSignal = new AsyncStartupSignal();
        var completion = new TaskCompletionSource<LangValueType>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var executionThread = new Thread(() =>
        {
            using var taskTokenScope = Old8Lang.Execution.StructuredConcurrencyRuntime.EnterTask(scopeCancellationToken);
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            using var inheritedScopeGuard = Old8Lang.Execution.StructuredConcurrencyRuntime.SuppressInheritedScope();
            // 工作线程上的语言执行与主执行入口同样处于宿主作用域内，
            // 等待失败的语言异常才能按业务错误原样透传给上层 catch，而不是被压成 CustomError。
            using var hostScope = LangErrorRuntime.BeginHostScope();
            // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
            AsyncStartupContext.Active = startupSignal;
            try
            {
                var asyncVm = CreateWorkerVirtualMachine();
                asyncVm.StructuredCancellationToken = scopeCancellationToken;
                var result = closureEnvironment != null
                    ? asyncVm.ExecuteClosureAndGetResult(function, args, closureEnvironment, resolvedConstantPool)
                    : asyncVm.ExecuteFunctionAndGetResult(function, args, resolvedConstantPool);
                completion.SetResult(asyncVm.ConvertResultToLangValue(result));
            }
            catch (OperationCanceledException) when (scopeCancellationToken.IsCancellationRequested)
            {
                completion.SetCanceled(scopeCancellationToken);
            }
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                completion.SetException(NormalizeAsyncTaskException(ex));
            }
            finally
            {
                // ReSharper disable once AccessToDisposedClosure // 生命周期由外层 await/同步回收保证，闭包不在 Dispose 后访问
                startupSignal.Signal();
                AsyncStartupContext.Active = null;
            }
        })
        {
            IsBackground = true,
            Name = "old8lang-async"
        };

        executionThread.Start();
        startupSignal.WaitUntilStarted();
        startupSignal.Dispose();

        var taskLangValue = new TaskLangValue(completion.Task);
        Old8Lang.Execution.StructuredConcurrencyRuntime.RegisterTask(taskLangValue);
        Stack.PushRef(taskLangValue);
    }

    private Exception NormalizeAsyncTaskException(Exception ex)
    {
        NoteRawTaskPayload(ex);
        if (ex is not VmException vmException)
            return ex;

        // 语言错误对象与业务异常按共享记录跨任务传播；原始载荷连同抛出记录原样传播。
        switch (vmException.Value)
        {
            case ErrorLangValue error:
                // 快路径 throw 的发出点位置登记在本任务线程上，跨任务前先并入载荷
                LangErrorBridge.FoldPendingVmThrowPosition(error);
                return error.EnsureException();
            case Old8Exception old8:
                return old8;
            case { } business when BusinessErrorRuntime.GetState(business) is not null:
                var capture = LangErrorBridge.GetErrorCapture(business);
                if (capture is not null)
                    return new LangThrownException(business,
                        new ErrorLangValue(capture.Body, capture.Record), capture);
                return ex;
            default:
            {
                // 原始载荷（字符串、集合、null 等）跨任务后仍按原值绑定，不能退化成 CustomError。
                var info = ex.Data[TaskWhenAllCollector.TaskPayloadDataKey] as TaskPayloadInfo;
                var payload = info?.Payload ?? ToStaticClassArgument(vmException.Value);
                var rawCapture = info?.Capture ??
                                 LangErrorRuntime.CreateRawThrowDiagnostic(payload, new SourcePosition());
                var thrown = vmException.Value is null
                    ? new LangThrownException(payload, rawCapture)
                    : new LangThrownException(vmException.Value, payload, rawCapture);
                foreach (System.Collections.DictionaryEntry entry in ex.Data)
                    thrown.Data[entry.Key] = entry.Value;
                return thrown;
            }
        }
    }

    private void NoteRawTaskPayload(Exception ex)
    {
        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            if (current is not VmException vmException)
                continue;

            var raw = vmException.Value;
            var payload = ToStaticClassArgument(raw);
            // 结构错误与业务异常已有自己的跨任务载体；只有原始载荷需要在这里保留抛出点。
            var capture = raw is ErrorLangValue or Old8Exception ||
                          (raw is not null && BusinessErrorRuntime.GetState(raw) is not null)
                ? null
                : LangErrorBridge.CaptureVmException(raw, new SourcePosition());
            current.Data[TaskWhenAllCollector.TaskPayloadDataKey] = new TaskPayloadInfo(payload, capture);
        }
    }

    private void PushGeneratorForFunction(FunctionMetadata function, object?[] args)
    {
        if (function.IsAsync)
        {
            var asyncGeneratorId = _nextAsyncGeneratorId++;
            _asyncGenerators[asyncGeneratorId] = new AsyncGeneratorState(function, args);
            Stack.PushRef(new BytecodeAsyncGeneratorLangValue(asyncGeneratorId, this));
            return;
        }

        var generatorId = _nextGeneratorId++;
        _generators[generatorId] = new GeneratorState(function, args);
        Stack.PushRef(new BytecodeGeneratorLangValue(generatorId, this));
    }

    private bool TryResolveCallableFunction(CallFrame frame, string funcName, int functionIndexHint,
        SourcePosition position, [NotNullWhen(true)] out FunctionMetadata? function, out ClosureEnvironment? closureEnvironment,
        out ConstantPool? closureConstantPool)
    {
        function = null;
        closureEnvironment = null;
        closureConstantPool = null;

        // 新协议优先：函数索引命中时快速直达
        //
        // 两类函数例外，必须走下面的绑定查找：
        // 1. 带装饰器的函数：装饰器在运行期把包装后的函数写回同名全局变量，
        //    函数体本身已经不是调用该名字时应该执行的东西。若按索引直达，
        //    装饰器会被静默绕过（@twice 包装的 inc(10) 得到 11）。
        // 2. 捕获了外层局部变量的嵌套具名函数：捕获值按值快照存在声明的那个
        //    ClosureValue 里，索引快捷路径给出的裸 FunctionMetadata 不带环境，
        //    函数体里对被捕获变量的读取会退化成查全局表并报「名称未定义」。
        var isDecoratedFunction = false;
        if (functionIndexHint >= 0 && functionIndexHint < _bytecodeFile.Functions.Count)
        {
            var indexedFunction = _bytecodeFile.Functions[functionIndexHint];
            if (indexedFunction.Name == funcName)
            {
                if (!indexedFunction.IsDecorated && !indexedFunction.NeedsClosureEnvironment)
                {
                    function = indexedFunction;
                    return true;
                }

                isDecoratedFunction = indexedFunction.IsDecorated;
            }
        }

        if (frame.ClosureEnvironment != null && frame.ClosureEnvironment.TryGetValue(funcName, out var closureFunc))
        {
            if (closureFunc is FunctionMetadata closureFunction)
            {
                function = closureFunction;
                return true;
            }

            if (closureFunc is ClosureValue closureValue)
            {
                function = closureValue.Function;
                closureEnvironment = closureValue.CapturedVariables;
                closureConstantPool = closureValue.ConstantPool;
                return true;
            }
        }

        if (TryGetGlobalValue(funcName, out var funcObj))
        {
            if (funcObj is FunctionMetadata globalFunction)
            {
                function = globalFunction;
                return true;
            }

            if (funcObj is ClosureValue globalClosure)
            {
                function = globalClosure.Function;
                closureEnvironment = globalClosure.CapturedVariables;
                closureConstantPool = globalClosure.ConstantPool;
                return true;
            }

            // 带装饰器的函数，其全局绑定就是调用该名字时该执行的东西。
            // 绑定不是函数说明装饰器写错了（例如返回了 123），此时若继续往下退回
            // 原函数，用户只会看到装饰器“不生效”，拿不到任何提示。
            if (isDecoratedFunction)
            {
                throw new TypeError(position,
                    $"装饰器返回值不是函数，无法调用 '{funcName}'（实际类型: {DescribeValueType(funcObj)}）");
            }
        }

        if (_functionByName.TryGetValue(funcName, out var cachedFunction))
        {
            function = cachedFunction;
            return true;
        }

        foreach (var loadedModuleName in _moduleRegistry.GetLoadedModuleNames())
        {
            if (!TryGetModuleSymbolCached(loadedModuleName, funcName, out var symbol))
            {
                continue;
            }

            if (symbol is FunctionMetadata moduleFunction)
            {
                function = moduleFunction;
                return true;
            }

            if (symbol is ClosureValue moduleClosure)
            {
                function = moduleClosure.Function;
                closureEnvironment = moduleClosure.CapturedVariables;
                closureConstantPool = moduleClosure.ConstantPool;
                return true;
            }
        }

        return false;
    }

    private bool TryResolveClassByName(string className, CallFrame? frame, [NotNullWhen(true)] out ClassMetadata? classMetadata)
    {
        var definingFile = frame is null ? null : ResolveFrameBytecodeFile(frame);
        if (definingFile is not null && !ReferenceEquals(definingFile, _bytecodeFile))
        {
            // 模块内函数构造/引用类时先按声明文件自身及其导入依赖解析，
            // 避免多个模块导出同名类时按已加载模块顺序串用身份。
            var localClass = definingFile.Classes.FirstOrDefault(candidate => candidate.Name == className);
            if (localClass is not null)
            {
                classMetadata = localClass;
                return true;
            }

            if (definingFile.Dependencies.Count > 0)
            {
                var dependency = ResolveSymbolFromDependencies(className, definingFile);
                if (dependency.Matched)
                {
                    if (dependency.Symbol is ClassMetadata dependencyClass && dependency.File is not null)
                    {
                        classMetadata = dependencyClass;
                        return true;
                    }

                    classMetadata = null;
                    return false;
                }
            }
        }

        return TryResolveClassByName(className, out classMetadata);
    }

    private bool TryResolveClassByName(string className, [NotNullWhen(true)] out ClassMetadata? classMetadata)
    {
        classMetadata = null;

        if (TryGetGlobalValue(className, out var globalValue) && globalValue is ClassMetadata globalClassMetadata)
        {
            classMetadata = globalClassMetadata;
            return true;
        }

        if (_classByName.TryGetValue(className, out var cachedClassMetadata))
        {
            classMetadata = cachedClassMetadata;
            return true;
        }

        foreach (var loadedModuleName in _moduleRegistry.GetLoadedModuleNames())
        {
            if (!TryGetModuleSymbolCached(loadedModuleName, className, out var symbol))
            {
                continue;
            }

            if (symbol is ClassMetadata moduleClassMetadata)
            {
                classMetadata = moduleClassMetadata;
                return true;
            }
        }

        return false;
    }
}
