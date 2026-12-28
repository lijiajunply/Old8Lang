using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Interop;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;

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

                    if (TryAttachFunctionSignature(argValue, function.ParameterTypes[i], out var annotatedArg))
                        locals[i] = annotatedArg;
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

                if (i < function.LocalCount &&
                    TryAttachFunctionSignature(argValue, function.ParameterTypes[i], out var annotatedArg))
                    locals[i] = annotatedArg;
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

    private bool IsMainFileFrame(CallFrame frame) =>
        frame.DefiningFile is null || ReferenceEquals(frame.DefiningFile, _bytecodeFile);

    /// <summary>
    /// 模块函数在导入方虚拟机里执行时，按它自己文件的函数表解析索引；拿去查主文件会命中同名函数。
    /// 装饰过的函数和捕获外层变量的函数仍走按名绑定。
    /// </summary>
    private bool TryResolveModuleFunction(
        CallFrame frame, string name, int index, [NotNullWhen(true)] out FunctionMetadata? function,
        out ClosureEnvironment? closureEnvironment, out ConstantPool? constantPool)
    {
        function = null;
        closureEnvironment = null;
        constantPool = null;
        if (IsMainFileFrame(frame) || frame.DefiningFile is not { } file || (uint)index >= (uint)file.Functions.Count ||
            file.Functions[index] is not { IsDecorated: false, NeedsClosureEnvironment: false } indexed ||
            indexed.Name != name)
        {
            return false;
        }

        function = indexed;
        closureEnvironment = AttachModuleGlobalsEnvironment(null, FindLoadedModuleForFile(file)?.Globals);
        constantPool = file.ConstantPool;
        return true;
    }

    private void ExecuteCallInstruction(Instruction instruction, CallFrame frame)
    {
        var operands = (object[])instruction.Operand!;
        var position = GetPosition(instruction);

        // 无命名参数: [argCount, funcName] / [argCount, funcName, funcIndex]
        if (operands.Length is 2 or 3)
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
                    (value as LangValueType ?? LangValueType.ObjToValue(value))).ToList();
                var result = nativeFunction.Run(
                    new Interpreter.VariateManager { StandardLibraries = _standardLibraries },
                    expressions, null, position);
                Stack.PushObject(UnwrapToVmValue(result));
                return;
            }

            if (TryResolveModuleFunction(frame, funcName, functionIndexHint, out var function, out var closureEnvironment,
                    out var closureConstantPool) ||
                TryResolveCallableFunction(frame, funcName, functionIndexHint, position, out function, out closureEnvironment,
                    out closureConstantPool))
            {
                if (frame.ClosureEnvironment is null or { IsEmpty: true })
                {
                    // 具名函数通常不登记全局槽，按索引绑定时直接缓存函数，不依赖槽位存在。
                    var isIndexBound = !function.IsDecorated && !function.NeedsClosureEnvironment &&
                                       (uint)functionIndexHint < (uint)_bytecodeFile.Functions.Count &&
                                       ReferenceEquals(_bytecodeFile.Functions[functionIndexHint], function);
                    if (isIndexBound)
                    {
                        instruction.InlineCache = new GlobalCallInlineCache(
                            VmValue.FromReference(function), argCount, _globalsOwnerId);
                    }
                    // 模块函数还需要模块存储和常量池，这里的缓存放不下，每次重新解析。
                    else if (IsMainFileFrame(frame) && _globals.TryGetValue(funcName, out var callGlobalSlot))
                    {
                        instruction.InlineCache = new GlobalCallInlineCache(callGlobalSlot, argCount, _globalsOwnerId);
                    }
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
                    : NormalizeArguments(function, resolvedArgs, position, closureEnvironment,
                        closureConstantPool);
                ValidateParameterTypes(function, normalizedArgs, instruction);
                InvokeResolvedFunction(function, normalizedArgs, closureEnvironment, closureConstantPool);
                return;
            }

            var fallbackArgs = PopArguments(argCount);

            // import { Vector2 } from "Vector"：导入的原生类按构造调用，每次得到独立对象
            if (TryGetGlobalValue(funcName, out var nativeClassObj) &&
                nativeClassObj is NativeAnyLangValue nativeClass)
            {
                var holder = nativeClass.CreateInstanceHolder();
                holder.New([.. fallbackArgs.Select(item => item is LangValueType langItem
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
            if (TryInvokeVmConstructor(funcName, fallbackArgs, position, out var constructed))
            {
                Stack.PushObject(constructed);
                return;
            }

            var globalFunction = GlobalFunctionRegistry.Instance.TryGetFunction(funcName);
            if (globalFunction != null)
            {
                Stack.PushObject(InvokeGlobalFunction(globalFunction, funcName, fallbackArgs, instruction));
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

        if (!TryResolveModuleFunction(frame, namedFuncName, namedFunctionIndexHint, out var namedFunction,
                out var namedClosureEnvironment, out var namedClosureConstantPool) &&
            !TryResolveCallableFunction(frame, namedFuncName, namedFunctionIndexHint, position, out namedFunction,
                out namedClosureEnvironment, out namedClosureConstantPool))
        {
            if (TryInvokeNamedGlobalFunction(namedFuncName, positionalArgs, namedArgNames, namedArgValues, instruction,
                    out var namedGlobalResult))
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

        var arrangedArgs = ArrangeArgumentsWithNamed(namedFunction, positionalArgs, namedArgNames, namedArgValues, GetPosition(instruction));
        var normalizedNamedArgs = NormalizeArguments(namedFunction, arrangedArgs, position,
            namedClosureEnvironment, namedClosureConstantPool);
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
            args = ArrangeArgumentsWithNamed(staticMethod.Function, args, namedArgNames, namedArgValues, GetPosition(instruction));
        }

        args = NormalizeArguments(staticMethod.Function, args, GetPosition(instruction));
        ValidateParameterTypes(staticMethod.Function, args, instruction);
        CallFunction(staticMethod.Function, args);
        return true;
    }

    /// <summary>
    /// 命名参数调用全局函数：按 <see cref="IGlobalFunction.ParameterNames"/> 重排后走原生
    /// <see cref="IGlobalFunction.ExecuteInVM"/>，避免落到解释器语义或丢失 IL/VM 原生列表状态。
    /// </summary>
    private bool TryInvokeNamedGlobalFunction(
        string name,
        object?[] positionalArgs,
        string[] namedArgNames,
        object?[] namedArgValues,
        Instruction instruction,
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

            result = InvokeGlobalFunction(overload, name, [.. ordered], instruction);
            return true;
        }

        return false;
    }
}

