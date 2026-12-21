using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Interop;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.InstanceMethods.Core;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VirtualMachine - 调用分发与解析
/// </summary>
public partial class VirtualMachine
{
    private static readonly object ModuleSymbolMissing = new();
    private static readonly object ModuleSymbolNull = new();

    private object?[] PopArguments(int argCount)
    {
        var args = new object?[argCount];
        for (int i = argCount - 1; i >= 0; i--)
        {
            args[i] = Stack.PopObject();
        }

        return args;
    }

    private static int ParseFunctionIndex(object[] operands, int index)
    {
        if (operands.Length <= index || operands[index] is not int functionIndex)
        {
            return -1;
        }

        return functionIndex;
    }

    private static bool CanSkipNormalizeForPositionalCall(FunctionMetadata function, int argCount)
    {
        return function.ParamsParameterIndex < 0 && argCount == function.Parameters.Count;
    }

    private bool TryInvokeResolvedFunctionPositionalFastFromStack(
        FunctionMetadata function,
        int argCount,
        FunctionMetadata.FastParameterTypeKind[] fastTypeKinds,
        ClosureEnvironment? closureEnvironment,
        ConstantPool? closureConstantPool,
        Instruction instruction,
        bool skipReceiverTypeCheck = false,
        VmStack? stack = null,
        ModuleGlobals? moduleGlobals = null)
    {
        var evalStack = stack ?? Stack;
        var locals = RentLocalsBuffer(function.LocalCount);
        var fastFrame = RentCallFrame(function, locals, function.LocalCount, usesPooledLocals: function.LocalCount > 0);
        var resolvedPool = ResolveConstantPool(function, closureConstantPool);
        fastFrame.ClosureEnvironment = AttachModuleGlobalsEnvironment(closureEnvironment, moduleGlobals);
        fastFrame.ConstantPool = resolvedPool;
        fastFrame.DefiningFile = ResolveFunctionBytecodeFile(function, resolvedPool);

        var hasFastTypeChecks = function.ParameterTypes.Count > 0 && fastTypeKinds.Length >= argCount;
        if (function.LocalCount >= argCount)
        {
            if (!hasFastTypeChecks)
            {
                for (var i = argCount - 1; i >= 0; i--)
                {
                    locals[i] = evalStack.Pop();
                }
            }
            else
            {
                for (var i = argCount - 1; i >= 0; i--)
                {
                    var argValue = evalStack.Pop();
                    locals[i] = argValue;

                    if (i == 0 && skipReceiverTypeCheck)
                    {
                        continue;
                    }

                    var fastTypeKind = fastTypeKinds[i];
                    if (fastTypeKind == FunctionMetadata.FastParameterTypeKind.None)
                    {
                        continue;
                    }

                    bool matched = fastTypeKind == FunctionMetadata.FastParameterTypeKind.Other
                        ? CheckTypeMatch(function.ParameterTypes[i], argValue)
                        : FastTypeMatches(fastTypeKind, argValue);

                    if (!matched)
                    {
                        var expectedType = function.ParameterTypes[i];
                        var actualType = GetValueTypeName(argValue);
                        var paramName = i < function.Parameters.Count ? function.Parameters[i] : $"参数{i}";
                        throw new TypeError(
                            GetPosition(instruction),
                            expectedType,
                            actualType,
                            $"参数 '{paramName}' 类型不匹配"
                        );
                    }
                }
            }
        }
        else
        {
            for (var i = argCount - 1; i >= 0; i--)
            {
                var argValue = evalStack.Pop();
                if (i < function.LocalCount)
                {
                    locals[i] = argValue;
                }

                if (!hasFastTypeChecks || (i == 0 && skipReceiverTypeCheck))
                {
                    continue;
                }

                var fastTypeKind = fastTypeKinds[i];
                if (fastTypeKind == FunctionMetadata.FastParameterTypeKind.None)
                {
                    continue;
                }

                bool matched = fastTypeKind == FunctionMetadata.FastParameterTypeKind.Other
                    ? CheckTypeMatch(function.ParameterTypes[i], argValue)
                    : FastTypeMatches(fastTypeKind, argValue);

                if (!matched)
                {
                    var expectedType = function.ParameterTypes[i];
                    var actualType = GetValueTypeName(argValue);
                    var paramName = i < function.Parameters.Count ? function.Parameters[i] : $"参数{i}";
                    throw new TypeError(
                        GetPosition(instruction),
                        expectedType,
                        actualType,
                        $"参数 '{paramName}' 类型不匹配"
                    );
                }
            }
        }

        ExecuteFrame(fastFrame, evalStack);
        return true;
    }

    /// <summary>
    /// 类构造函数内联缓存命中后的零装箱快速路径：直接按预计算布局分配对象，
    /// 并从求值栈将构造参数直接写入池化 init 帧的 Locals[1..argCount]。
    /// </summary>
    private void InvokeClassConstructorFastFromStack(
        ClassConstructorInlineCache ctorCache,
        Instruction instruction,
        VmStack stack)
    {
        var obj = AllocateObjectInstanceFromLayout(ctorCache.Class, ctorCache.Layout);
        var initMethod = ctorCache.InitMethod;
        if (initMethod == null)
        {
            stack.PushRef(obj);
            return;
        }

        var initFunc = initMethod.Function;
        int argCount = ctorCache.ArgCount;
        var locals = RentLocalsBuffer(initFunc.LocalCount);
        var initFrame = RentCallFrame(initFunc, locals, initFunc.LocalCount, usesPooledLocals: initFunc.LocalCount > 0);
        var initPool = ResolveConstantPool(initFunc, null);
        initFrame.ConstantPool = initPool;
        initFrame.DefiningFile = ResolveFunctionBytecodeFile(initFunc, initPool);
        if (initFunc.LocalCount > 0)
        {
            locals[0] = VmValue.FromReference(obj);
        }

        var fastTypeKinds = ctorCache.InitFastParamKinds!;
        var hasFastTypeChecks = initFunc.ParameterTypes.Count > 0 && fastTypeKinds.Length >= argCount + 1;

        for (int i = argCount; i >= 1; i--)
        {
            var argValue = stack.Pop();
            if (i < initFunc.LocalCount)
            {
                locals[i] = argValue;
            }

            if (!hasFastTypeChecks)
            {
                continue;
            }

            var fastTypeKind = fastTypeKinds[i];
            if (fastTypeKind == FunctionMetadata.FastParameterTypeKind.None)
            {
                continue;
            }

            bool matched = fastTypeKind == FunctionMetadata.FastParameterTypeKind.Other
                ? CheckTypeMatch(initFunc.ParameterTypes[i], argValue)
                : FastTypeMatches(fastTypeKind, argValue);

            if (!matched)
            {
                ReturnLocalsBuffer(initFrame);
                ReturnCallFrame(initFrame);
                var expectedType = initFunc.ParameterTypes[i];
                var actualType = GetValueTypeName(argValue);
                var paramName = i < initFunc.Parameters.Count ? initFunc.Parameters[i] : $"参数{i}";
                throw new TypeError(
                    GetPosition(instruction),
                    expectedType,
                    actualType,
                    $"参数 '{paramName}' 类型不匹配"
                );
            }
        }

        ExecuteFrame(initFrame, stack);
        stack.PopDiscard(); // 丢弃 init 的 void 返回值
        stack.PushRef(obj);
    }

    private void ExecuteCallInstruction(Instruction instruction, CallFrame frame)
    {
        var operands = (object[])instruction.Operand!;
        var position = GetPosition(instruction);

        // 无命名参数: [argCount, funcName] / [argCount, funcName, funcIndex]
        if (operands.Length == 2 || operands.Length == 3)
        {
            int argCount = (int)operands[0];
            string funcName = (string)operands[1];
            int functionIndexHint = ParseFunctionIndex(operands, 2);

            // extern 函数优先保持原有行为
            if (TryGetGlobalValue(funcName, out var externFuncObj) &&
                externFuncObj is ExternFunctionWrapper externFunc)
            {
                var externArgs = PopArguments(argCount);
                var result = externFunc.Invoke(externArgs);
                Stack.PushObject(result);
                return;
            }

            if (externFuncObj is FuncLangValue { Method: not null } nativeFunction)
            {
                var nativeArgs = PopArguments(argCount);
                var expressions = nativeArgs.Select(value => (AST.LangExpression)
                    (value as AST.Expression.LangValueType ?? AST.Expression.LangValueType.ObjToValue(value))).ToList();
                var result = nativeFunction.Run(
                    new Interpreter.VariateManager { StandardLibraries = _standardLibraries },
                    expressions, null, position);
                Stack.PushObject(UnwrapToVmValue(result));
                return;
            }

            if (TryResolveCallableFunction(frame, funcName, functionIndexHint, position, out var function, out var closureEnvironment,
                    out var closureConstantPool))
            {
                if (frame.ClosureEnvironment is null or { IsEmpty: true } &&
                    _globals.TryGetValue(funcName, out var callGlobalSlot))
                {
                    instruction.InlineCache = new GlobalCallInlineCache(callGlobalSlot, argCount, _globalsOwnerId);
                }

                if (!function.IsAsync &&
                    !function.IsGenerator &&
                    function.TryGetPositionalFastCallTypeKinds(argCount, out var fastTypeKinds) &&
                    TryInvokeResolvedFunctionPositionalFastFromStack(
                        function,
                        argCount,
                        fastTypeKinds,
                        closureEnvironment,
                        closureConstantPool,
                        instruction))
                {
                    return;
                }

                var resolvedArgs = PopArguments(argCount);
                var normalizedArgs = CanSkipNormalizeForPositionalCall(function, resolvedArgs.Length)
                    ? resolvedArgs
                    : NormalizeArguments(function, resolvedArgs, position);
                ValidateParameterTypes(function, normalizedArgs, instruction);
                InvokeResolvedFunction(function, normalizedArgs, closureEnvironment, closureConstantPool);
                return;
            }

            var fallbackArgs = PopArguments(argCount);

            // import { Vector2 } from "Vector"：导入的原生类按构造调用，每次得到独立对象
            if (TryGetGlobalValue(funcName, out var nativeClassObj) &&
                nativeClassObj is AST.Expression.Intermediates.NativeAnyLangValue nativeClass)
            {
                var holder = nativeClass.CreateInstanceHolder();
                holder.New([.. fallbackArgs.Select(item => item is AST.Expression.LangValueType langItem
                    ? Apis.ListToObjects([langItem]).First()
                    : item)!]);
                Stack.PushObject(UnwrapToVmValue(holder));
                return;
            }
            if (TryResolveClassByName(funcName, frame, out var classMetadata))
            {
                EnsureVmBusinessRegistration(classMetadata);
                if (frame.ClosureEnvironment is null or { IsEmpty: true } &&
                    !_globals.ContainsKey(funcName) &&
                    !classMetadata.IsAbstract &&
                    !classMetadata.IsInterface &&
                    !classMetadata.IsMixin)
                {
                    var layout = GetOrBuildClassLayout(classMetadata, ResolveClassFile(classMetadata));
                    var initMethod = SelectInheritedInitMethod(classMetadata, fallbackArgs);
                    // 同名同元数的多个 init 重载不能只按类与元数缓存；
                    // 业务异常（含延迟判定）构造需要保证基部初始化与校验，不能走无校验的构造缓存。
                    var canCacheConstructor =
                        CountAcceptingOverloads(classMetadata, "init", argCount, 1) <= 1 &&
                        classMetadata.IsBusinessExceptionClass == false;
                    if (canCacheConstructor && initMethod == null && argCount == 0)
                    {
                        instruction.InlineCache = new ClassConstructorInlineCache(
                            classMetadata, layout, null, null, 0, _globalsOwnerId);
                    }
                    else if (canCacheConstructor && initMethod != null &&
                             !initMethod.Function.IsAsync &&
                             !initMethod.Function.IsGenerator &&
                             initMethod.Function.TryGetPositionalFastCallTypeKinds(argCount + 1, out var initKinds))
                    {
                        instruction.InlineCache = new ClassConstructorInlineCache(
                            classMetadata, layout, initMethod, initKinds, argCount, _globalsOwnerId);
                    }
                }

                var obj = CreateObjectInstance(classMetadata, fallbackArgs, position);
                Stack.PushRef(obj);
                return;
            }

            // 虚拟机专属的静态类「构造函数」形式（CancellationTokenSource() / TaskCompletionSource()）
            if (TryInvokeVmConstructor(funcName, fallbackArgs, out var constructed))
            {
                Stack.PushObject(constructed);
                return;
            }

            var globalFunction = GlobalFunctionRegistry.Instance.TryGetFunction(funcName);
            if (globalFunction != null)
            {
                Stack.PushObject(globalFunction.ExecuteInVM(fallbackArgs));
                return;
            }

            // 类体内裸静态方法名：帧函数名为 "类名.方法名"，回落到该类的静态方法表
            if (TryInvokeEnclosingClassStaticMethod(frame, funcName, fallbackArgs, null, null, instruction))
            {
                return;
            }

            // 枚举模板不是可调用对象：与解释器一致抛出可捕获的语言诊断，而不是名称未定义。
            if (TryGetGlobalValue(funcName, out var enumTemplateObj) &&
                enumTemplateObj is AST.Expression.AnyValues.EnumTemplate)
            {
                throw new InvalidOperationError(position, $"对象 '{funcName}' (类型: Value) 不可调用");
            }

            throw new NameError(position, funcName);
        }

        int positionalCount = (int)operands[0];
        int namedCount = (int)operands[1];
        string namedFuncName = (string)operands[2];
        string[] namedArgNames = (string[])operands[3];
        int namedFunctionIndexHint = ParseFunctionIndex(operands, 4);

        var namedArgValues = PopArguments(namedCount);
        var positionalArgs = PopArguments(positionalCount);

        if (!TryResolveCallableFunction(frame, namedFuncName, namedFunctionIndexHint, position, out var namedFunction,
                out var namedClosureEnvironment, out var namedClosureConstantPool))
        {
            if (TryInvokeNamedGlobalFunction(namedFuncName, positionalArgs, namedArgNames, namedArgValues, out var namedGlobalResult))
            {
                Stack.PushObject(namedGlobalResult);
                return;
            }

            ThrowIfUnknownNamedGlobalArgument(namedFuncName, namedArgNames, position);

            if (TryInvokeEnclosingClassStaticMethod(frame, namedFuncName, positionalArgs, namedArgNames, namedArgValues, instruction))
            {
                return;
            }

            throw new NameError(position, namedFuncName);
        }

        var arrangedArgs = ArrangeArgumentsWithNamed(namedFunction, positionalArgs, namedArgNames, namedArgValues);
        var normalizedNamedArgs = NormalizeArguments(namedFunction, arrangedArgs, position);
        ValidateParameterTypes(namedFunction, normalizedNamedArgs, instruction);
        InvokeResolvedFunction(namedFunction, normalizedNamedArgs, namedClosureEnvironment, namedClosureConstantPool);
    }

    /// <summary>
    /// 类体内裸静态方法名回落：字节码把类方法编译为「类名.方法名」，
    /// 当前帧的类前缀若在该类静态方法表中命中同名方法，则按显式
    /// <c>ClassName.method(...)</c> 的同一路径调用。调用点就在类体内，private 可见。
    /// </summary>
    private bool TryInvokeEnclosingClassStaticMethod(CallFrame frame, string methodName, object?[] args,
        string[]? namedArgNames, object?[]? namedArgValues, Instruction instruction)
    {
        var frameName = frame.Function?.Name;
        if (string.IsNullOrEmpty(frameName))
        {
            return false;
        }

        var separator = frameName.LastIndexOf('.');
        if (separator <= 0 || separator == frameName.Length - 1)
        {
            return false;
        }

        var enclosingClassName = frameName[..separator];
        if (!TryResolveClassByName(enclosingClassName, frame, out var classMetadata))
        {
            return false;
        }

        var staticMethodOwner = FindStaticMethodInHierarchy(classMetadata, methodName, args,
            namedArgNames?.Length ?? 0, out var staticMethod);
        if (staticMethodOwner is null || staticMethod is null)
        {
            return false;
        }

        if (namedArgNames is { Length: > 0 } && namedArgValues is not null)
        {
            args = ArrangeArgumentsWithNamed(staticMethod.Function, args, namedArgNames, namedArgValues);
        }

        ValidateParameterTypes(staticMethod.Function, args, instruction);
        CallFunction(staticMethod.Function, args);
        return true;
    }

    /// <summary>
    /// 命名参数调用全局函数：按 <see cref="IGlobalFunction.ParameterNames"/> 重排后走原生
    /// <see cref="IGlobalFunction.ExecuteInVM"/>，避免落到解释器语义或丢失 IL/VM 原生列表状态。
    /// </summary>
    private static bool TryInvokeNamedGlobalFunction(
        string name,
        object?[] positionalArgs,
        string[] namedArgNames,
        object?[] namedArgValues,
        out object? result)
    {
        result = null;
        var group = GlobalFunctionRegistry.Instance.GetOverloadGroup(name);
        if (group is null)
        {
            return false;
        }

        foreach (var overload in group.Overloads)
        {
            var parameterNames = overload.ParameterNames;
            if (parameterNames is null || parameterNames.Length == 0 || positionalArgs.Length > parameterNames.Length)
            {
                continue;
            }

            var ordered = new List<object?>(parameterNames.Length);
            var used = new bool[parameterNames.Length];
            for (var i = 0; i < positionalArgs.Length; i++)
            {
                ordered.Add(positionalArgs[i]);
                used[i] = true;
            }

            var matched = true;
            for (var i = 0; i < namedArgNames.Length; i++)
            {
                var index = Array.FindIndex(parameterNames,
                    parameter => string.Equals(parameter, namedArgNames[i], StringComparison.Ordinal));
                if (index < 0 || used[index])
                {
                    matched = false;
                    break;
                }

                while (ordered.Count <= index)
                {
                    ordered.Add(null);
                }

                ordered[index] = namedArgValues[i];
                used[index] = true;
            }

            if (!matched)
            {
                continue;
            }

            if (ordered.Count < overload.MinParameterCount ||
                (overload.MaxParameterCount != -1 && ordered.Count > overload.MaxParameterCount))
            {
                continue;
            }

            result = overload.ExecuteInVM(ordered.ToArray());
            return true;
        }

        return false;
    }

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
            Stack.PushObject(CallNativeFunction(staticMethod.QualifiedName, args));
            return;
        }

        if (funcObj is ClosureValue closure)
        {
            InvokeResolvedFunction(closure.Function, args, closure.CapturedVariables, closure.ConstantPool);
            return;
        }

        if (funcObj is FunctionMetadata functionMetadata)
        {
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
        var startupSignal = new AsyncStartupSignal();
        var completion = new TaskCompletionSource<LangValueType>(
            TaskCreationOptions.RunContinuationsAsynchronously);

        var executionThread = new Thread(() =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            // 工作线程上的语言执行与主执行入口同样处于宿主作用域内，
            // 等待失败的语言异常才能按业务错误原样透传给上层 catch，而不是被压成 CustomError。
            using var hostScope = LangErrorRuntime.BeginHostScope();
            AsyncStartupContext.Active = startupSignal;
            try
            {
                var asyncVm = CreateWorkerVirtualMachine();
                var result = closureEnvironment != null
                    ? asyncVm.ExecuteClosureAndGetResult(function, args, closureEnvironment, resolvedConstantPool)
                    : asyncVm.ExecuteFunctionAndGetResult(function, args, resolvedConstantPool);
                completion.SetResult(asyncVm.ConvertResultToLangValue(result));
            }
            catch (System.Exception ex)
            {
                completion.SetException(NormalizeAsyncTaskException(ex));
            }
            finally
            {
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

        Stack.PushRef(new TaskLangValue(completion.Task));
    }

    private System.Exception NormalizeAsyncTaskException(System.Exception ex)
    {
        NoteRawTaskPayload(ex);
        if (ex is not VmException vmException)
            return ex;

        // 语言错误对象与业务异常按共享记录跨任务传播；原始载荷保持既有包装以兼容旧行为。
        switch (vmException.Value)
        {
            case ErrorLangValue error:
                // 快路径 throw 的发出点位置登记在本任务线程上，跨任务前先并入载荷
                LangErrorBridge.FoldPendingVmThrowPosition(error);
                return error.EnsureException();
            case Old8Exception old8:
                return old8;
            case { } business when Old8Lang.Error.Enhanced.BusinessErrorRuntime.GetState(business) is not null:
                var capture = LangErrorBridge.GetErrorCapture(business);
                if (capture is not null)
                    return new Old8Lang.Compiler.Helpers.LangThrownException(business,
                        new ErrorLangValue(capture.Body, capture.Record), capture);
                return ex;
            default:
                return ex;
        }
    }

    private void NoteRawTaskPayload(System.Exception ex)
    {
        for (System.Exception? current = ex; current is not null; current = current.InnerException)
        {
            if (current is not VmException vmException)
                continue;

            var raw = vmException.Value;
            var payload = ToStaticClassArgument(raw);
            // 结构错误与业务异常已有自己的跨任务载体；只有原始载荷需要在这里保留抛出点。
            var capture = raw is ErrorLangValue or Old8Exception ||
                          (raw is not null && Old8Lang.Error.Enhanced.BusinessErrorRuntime.GetState(raw) is not null)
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

    private bool TryGetModuleSymbolCached(string moduleName, string symbolName, out object? symbol)
    {
        var key = (moduleName, symbolName);
        if (_moduleSymbolCache.TryGetValue(key, out var cached))
        {
            if (ReferenceEquals(cached, ModuleSymbolMissing))
            {
                symbol = null;
                return false;
            }

            symbol = ReferenceEquals(cached, ModuleSymbolNull) ? null : cached;
            return true;
        }

        try
        {
            symbol = _moduleRegistry.GetModuleSymbol(moduleName, symbolName);
            _moduleSymbolCache[key] = symbol ?? ModuleSymbolNull;
            return true;
        }
        catch
        {
            _moduleSymbolCache[key] = ModuleSymbolMissing;
            symbol = null;
            return false;
        }
    }

    /// <summary>
    /// 锁定变量成员派发（R02）：以解释器 Dot 语义为基线做薄适配。
    /// 原子操作复用 <see cref="LockedVariableLangValue"/> 的后端无关核心方法，
    /// Update 回调按 VM 既有函数值调用契约执行，不拆成 Get+Set。
    /// </summary>
    private object? InvokeLockedVariableMember(
        LockedVariableLangValue lockedVar,
        string methodName,
        object?[] args,
        Instruction instruction)
    {
        switch (methodName)
        {
            case "Get" when args.Length == 0:
                return IlValueBridge.Unwrap(lockedVar.GetLockedValue());
            case "Set" when args.Length == 1:
                lockedVar.SetValue(IlValueBridge.Wrap(args[0]));
                return VoidLangValue.Instance;
            case "Update" when args.Length == 1:
            {
                // 只接受函数值；int 是 CallFunctionObject 的内部函数索引约定，不是用户可传的回调。
                var callback = args[0];
                if (callback is not (ClosureValue or FunctionMetadata))
                {
                    throw new TypeError(GetPosition(instruction), "Function", DescribeValueType(callback));
                }

                // VM 栈与回调实参都用原生 CLR 值；Core 的输入输出是 LangValueType，需双向桥接。
                return IlValueBridge.Unwrap(lockedVar.UpdateCore(current =>
                    IlValueBridge.Wrap(CallFunctionObject(callback, [IlValueBridge.Unwrap(current)]))));
            }
            case "Increment" when args.Length == 0:
                return IlValueBridge.Unwrap(lockedVar.IncrementCore());
            case "Decrement" when args.Length == 0:
                return IlValueBridge.Unwrap(lockedVar.DecrementCore());
            case "Add" when args.Length == 1:
                return IlValueBridge.Unwrap(lockedVar.AddCore(IlValueBridge.Wrap(args[0])));
            default:
            {
                // 解释器把未列出的成员转发给内部值处理（Lock("abc").ToStr() 等），
                // 这里解包后按普通实例方法分派，保持三种模式的成员集合一致。
                var inner = IlValueBridge.Unwrap(lockedVar.GetLockedValue());
                if (inner is null)
                {
                    if (methodName == "ToStr" && args.Length == 0)
                        return "null";

                    throw new NullReferenceError(GetPosition(instruction), methodName);
                }

                return InvokeTypeMethod(inner, methodName, args);
            }
        }
    }
}
