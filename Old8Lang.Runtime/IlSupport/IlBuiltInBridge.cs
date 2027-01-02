using System.Collections;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译代码的内建函数/实例方法调用桥：直接调用注册表的纯 C# 执行入口，不执行 AST 解释器。
/// </summary>
public static partial class IlBuiltInBridge
{
    public static object? InvokeGlobal(string name, object?[] arguments, SourcePosition position, IRuntimeContext? manager = null)
    {
        var effectiveContext = manager ?? RuntimeGlobalWriter.CurrentContext;
        var previousVm = Old8Lang.Bytecode.Core.VMContext.CurrentVM;
        var installWriterContext = effectiveContext is not null &&
                                   !ReferenceEquals(RuntimeGlobalWriter.CurrentContext, effectiveContext);
        IDisposable? writerScope = installWriterContext
            ? RuntimeGlobalWriter.PushContext(effectiveContext,
                effectiveContext as IModuleGlobalStore ?? RuntimeGlobalWriter.CurrentGlobals)
            : null;
        if (effectiveContext is not null && previousVm is null)
        {
            Old8Lang.Bytecode.Core.VMContext.CurrentVM = new IlVirtualMachineAdapter(effectiveContext);
        }

        try
        {
            return InvokeGlobalCore(name, arguments, position, effectiveContext);
        }
        catch (Old8Exception)
        {
            throw;
        }
        catch (LangThrownException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            throw GlobalFunctionIlBoundary.WrapHostException(
                ex, name, position.Line, position.Column, position.FileName);
        }
        finally
        {
            if (effectiveContext is not null && previousVm is null)
            {
                Old8Lang.Bytecode.Core.VMContext.CurrentVM = previousVm;
            }

            writerScope?.Dispose();
        }
    }

    /// <summary>创建带显式元素类型实参的 Set（Set&lt;T&gt; 的 IL 入口）。</summary>
    public static object? CreateSet(string? elementType, object?[] arguments, SourcePosition position)
    {
        var values = new List<LangValueType>(arguments.Length);
        foreach (var argument in arguments)
            values.Add(argument is LangValueType langValue ? langValue : IlValueBridge.Wrap(argument));
        return Old8Lang.GlobalFunctions.Implementations.SetFunction.CreateFromArguments(values, elementType, position);
    }

    private static object? InvokeGlobalCore(string name, object?[] arguments, SourcePosition position, IRuntimeContext? manager = null)
    {
        if (name is "Spawn" or "spawn" && arguments.Length > 0)
        {
            var spawnThread = Old8Lang.GlobalFunctions.Implementations.SpawnFunction.SpawnHelper(
                IlValueBridge.Wrap(arguments[0]),
                [.. arguments.Skip(1).Select(IlValueBridge.Wrap)]);
            spawnThread.ExternalManager = manager?.ToLegacyManager();
            return spawnThread;
        }

        if (name == "TaskCompletionSource")
        {
            if (arguments.Length != 0)
            {
                throw new ArgumentError(position,
                    $"TaskCompletionSource 构造函数期望 0 个参数，但提供了 {arguments.Length} 个");
            }

            return IlCompletionSourceHelper.CreateTaskCompletionSource();
        }

        if (name == "CancellationTokenSource")
        {
            if (arguments.Length > 1)
            {
                throw new ArgumentError(position,
                    $"CancellationTokenSource 构造函数期望 0 或 1 个参数，但提供了 {arguments.Length} 个");
            }

            if (arguments.Length == 0) return IlCompletionSourceHelper.CreateCancellationTokenSource();
            return IlCompletionSourceHelper.CreateCancellationTokenSourceWithDelay(
                IlDynamicIntrinsics.ToInt(arguments[0]));
        }

        if (LangErrorTypes.IsConstructible(name))
        {
            return IlErrorIntrinsics.Construct(name, arguments,
                [], position);
        }

        GlobalFunctionInitializer.Initialize();
        var group = GlobalFunctionRegistry.Instance.GetOverloadGroup(name);
        if (group is null)
        {
            throw new NameError(position, name);
        }

        var function = ResolveGlobal(group, name, arguments, position);
        return function.ExecuteInVM(arguments);
    }

    private static IGlobalFunction ResolveGlobal(OverloadGroup group, string name, object?[] arguments, SourcePosition position)
    {
        if (group.Overloads.Count == 1)
        {
            var only = group.Overloads[0];
            if (arguments.Length < only.MinParameterCount ||
                (only.MaxParameterCount >= 0 && arguments.Length > only.MaxParameterCount))
            {
                throw new ArgumentError(position,
                    $"{name} 函数参数数量不匹配：提供了 {arguments.Length} 个参数");
            }
            return only;
        }

        var expressions = arguments
            .Select(argument => (LangExpression)new BridgedArgumentExpression(IlValueBridge.Wrap(argument)))
            .ToList();
        var resolved = group.ResolveOverload(expressions);
        if (resolved is not null)
        {
            return resolved;
        }

        var byCount = group.Overloads.FirstOrDefault(function =>
            arguments.Length >= function.MinParameterCount &&
            (function.MaxParameterCount < 0 || arguments.Length <= function.MaxParameterCount));
        if (byCount is not null)
        {
            return byCount;
        }

        throw new ArgumentError(position,
            $"{name} 函数参数数量不匹配：提供了 {arguments.Length} 个参数");
    }

    public static object? InvokeInstance(
        object? receiver,
        string methodName,
        object?[] arguments,
        SourcePosition position,
        IRuntimeContext? manager = null,
        KeyValuePair<string, object?>[]? namedArguments = null,
        string? callerClassName = null,
        string[]? callerClassChain = null)
    {
        if (receiver is null)
        {
            if (arguments.Length == 0 && (namedArguments is null || namedArguments.Length == 0) &&
                methodName is "ToStr" or "toString" or "ToString" or "toStr")
            {
                return "null";
            }

            throw new NullReferenceError(position, $"无法调用 null 的方法 '{methodName}'");
        }

        var effectiveContext = manager ?? RuntimeGlobalWriter.CurrentContext;
        var previousVm = Old8Lang.Bytecode.Core.VMContext.CurrentVM;
        var installWriterContext = effectiveContext is not null &&
                                   !ReferenceEquals(RuntimeGlobalWriter.CurrentContext, effectiveContext);
        IDisposable? writerScope = installWriterContext
            ? RuntimeGlobalWriter.PushContext(effectiveContext,
                effectiveContext as IModuleGlobalStore ?? RuntimeGlobalWriter.CurrentGlobals)
            : null;
        if (effectiveContext is not null && previousVm is null)
        {
            Old8Lang.Bytecode.Core.VMContext.CurrentVM = new IlVirtualMachineAdapter(effectiveContext);
        }

        try
        {
            return InvokeInstanceCore(receiver, methodName, arguments, position, effectiveContext, namedArguments, callerClassName, callerClassChain);
        }
        catch (OverflowError error) when (methodName is "Sum" or "sum" && error.Position.Line <= 0 && error.OriginalMessage == "数值溢出: 整数求和")
        {
            throw new OverflowError(position, "整数求和");
        }
        catch (Old8Exception)
        {
            throw;
        }
        catch (LangThrownException)
        {
            throw;
        }
        catch (IlControlSignalException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            if (ex is IndexOutOfRangeException)
            {
                throw new IndexError(position, ex.Message);
            }
            if (ex is FormatException)
            {
                throw new CastError(position, ex.Message);
            }
            throw new InvalidOperationError(position,
                $"执行实例方法 '{methodName}' 时发生错误: {ex.Message}");
        }
        finally
        {
            if (effectiveContext is not null && previousVm is null)
            {
                Old8Lang.Bytecode.Core.VMContext.CurrentVM = previousVm;
            }

            writerScope?.Dispose();
        }
    }

    private static object? InvokeInstanceCore(
        object? receiver,
        string methodName,
        object?[] arguments,
        SourcePosition position,
        IRuntimeContext? manager = null,
        KeyValuePair<string, object?>[]? namedArguments = null,
        string? callerClassName = null,
        string[]? callerClassChain = null)
    {
        if (TryInvokeAsyncSequence(receiver, methodName, arguments, namedArguments))
        {
            return AsyncSequenceInstanceRuntime.InvokeDynamicNamed(
                receiver, methodName, arguments,
                namedArguments?.Select(static pair => pair.Key).ToArray(),
                namedArguments?.Select(static pair => pair.Value).ToArray());
        }

        if (receiver is Old8Lang.Runtime.NativeLazySequenceValue or LazySequenceLangValue or IlSyncGenerator)
        {
            if (methodName is "ToDictionary" or "ToLookup" && arguments.Length == 1)
            {
                throw new InvalidOperationError(position, $"方法 '{methodName}' 需要提供两个选择器");
            }

            var lazyNames = namedArguments?.Select(static pair => pair.Key).ToArray();
            var lazyValues = namedArguments?.Select(static pair => pair.Value).ToArray();
            return LazySequenceInstanceRuntime.InvokeDynamicNamed(receiver, methodName, arguments,
                lazyNames, lazyValues);
        }

        if (methodName == "AsLazy" && arguments.Length == 0 &&
            (namedArguments is null || namedArguments.Length == 0))
        {
            return LazySequenceInstanceRuntime.InvokeDynamicNamed(receiver, methodName, arguments, null, null);
        }

        if (receiver is LangValueType langReceiver && methodName == "TypeToString" &&
            arguments.Length == 0 && (namedArguments is null || namedArguments.Length == 0))
        {
            return langReceiver.TypeToString();
        }
        if (receiver is Old8Lang.AST.Expression.StaticValues.TaskFactoryClassLangValue)
        {
            if (methodName == "StartNew")
            {
                return IlTaskIntrinsics.InvokeTaskFactory(receiver, methodName, arguments,
                    namedArguments ?? [], position);
            }

            if (methodName is not ("ToStr" or "toString" or "ToString" or "toStr" or
                "ToHash" or "toHash" or "ToInt" or "toInt" or "ToDouble" or "toDouble" or
                "ToBool" or "toBool"))
            {
                throw new MethodNotFoundError(position, methodName, "TaskFactoryClass");
            }
        }

        if (receiver is Old8Lang.AST.Expression.StaticValues.TaskCompletionSourceLangValue completionSource)
        {
            switch (methodName)
            {
                case "SetResult":
                    return IlCompletionSourceHelper.SetResult(completionSource,
                        arguments.ElementAtOrDefault(0));
                case "TrySetResult":
                    return IlCompletionSourceHelper.TrySetResult(completionSource,
                        arguments.ElementAtOrDefault(0));
                case "SetException":
                    return IlCompletionSourceHelper.SetException(completionSource,
                        arguments.ElementAtOrDefault(0));
                case "TrySetException":
                    return IlCompletionSourceHelper.TrySetException(completionSource,
                        arguments.ElementAtOrDefault(0));
                case "SetCanceled":
                    return IlCompletionSourceHelper.SetCanceled(completionSource);
                case "TrySetCanceled":
                    return IlCompletionSourceHelper.TrySetCanceled(completionSource);
            }
        }

        if (receiver is not null &&
            LangErrorBridge.TryInvokeMember(receiver, methodName, arguments,
                namedArguments?.Select(static pair => pair.Key).ToArray(),
                namedArguments?.Select(static pair => pair.Value).ToArray(),
                position, out var errorResult))
        {
            return errorResult;
        }

        if (receiver is NativeAnyLangValue or NativeStaticAny)
        {
            return IlStandardLibraryIntrinsics.InvokeNativeMember(
                (LangValueType)receiver, methodName, arguments, namedArguments ?? [], manager ?? RuntimeContexts.CreateIsolated(),
                position);
        }

        if (receiver is Old8Lang.AST.Expression.Value.LockedVariableLangValue lockedVariable)
        {
            switch (methodName)
            {
                case "Get":
                    return lockedVariable.GetIlValue();
                case "Set":
                    lockedVariable.SetIlValue(arguments.ElementAtOrDefault(0));
                    return null;
                case "Update":
                    return lockedVariable.UpdateIlValue(arguments.ElementAtOrDefault(0));
                case "Increment":
                    return lockedVariable.IncrementIlValue();
                case "Decrement":
                    return lockedVariable.DecrementIlValue();
                case "Add":
                    return lockedVariable.AddIlValue(arguments.ElementAtOrDefault(0));
                default:
                    return InvokeInstance(lockedVariable.GetLockedValue(), methodName, arguments, position,
                        manager, namedArguments);
            }
        }

        if (receiver is IlClassInstance classInstance)
        {
            ValidateIlMethodAccess(classInstance, methodName, callerClassName, callerClassChain, position);
            var classCall = new IlCallArguments(arguments, namedArguments ?? []);
            if (classInstance.TryInvokeMethodValue(methodName, classCall, out var classResult))
            {
                return classResult;
            }

            if (methodName is "GetType" or "getType" && arguments.Length == 0)
            {
                return new Old8Lang.AST.Expression.Value.TypeLangValue(classInstance.ClassName);
            }

            if (classInstance.TryGetField(methodName, out var fieldValue))
            {
                return IlDynamicIntrinsics.InvokeCallable(fieldValue, arguments, namedArguments ?? [], position);
            }

            if (arguments.Length == 0 && (namedArguments is null || namedArguments.Length == 0))
            {
                if (methodName is "ToStr" or "toStr" or "ToString" or "toString")
                {
                    return IlValueBridge.Wrap(receiver).ToDisplayString();
                }

                if (methodName is "ToHash" or "toHash")
                {
                    return receiver.GetHashCode();
                }

                if (methodName is "ToBool" or "toBool")
                {
                    return true;
                }
            }

            if (IlExtensionBridge.TryInvoke(manager, receiver, methodName, arguments, position, out var classExtension))
            {
                return classExtension;
            }

            throw new MethodNotFoundError(position, methodName, classInstance.ClassName);
        }

        if (receiver is not null && methodName is "CompareTo" or "compareTo" && arguments.Length == 1)
        {
            if (TryCompareScalar(receiver, arguments[0], out var comparison))
            {
                return comparison;
            }
        }

        if (receiver is Old8Lang.AST.Expression.Value.TupleLangValue tupleReceiver &&
            arguments.Length == 0 && (namedArguments is null || namedArguments.Length == 0) &&
            methodName is "ToStr" or "toStr" or "ToString" or "toString")
        {
            return VMValueFormatter.ToDisplayString(tupleReceiver);
        }

        if (receiver is not null &&
            IlNativeCollectionBridge.TryInvoke(receiver, methodName, arguments, null, out var nativeResult))
        {
            return nativeResult;
        }

        InstanceMethodInitializer.EnsureInitialized();
        var wrappedReceiver = IlValueBridge.Wrap(receiver);
        var expressions = arguments
            .Select(argument => (LangExpression)new BridgedArgumentExpression(IlValueBridge.Wrap(argument)))
            .ToList();
        var types = new List<Type> { wrappedReceiver.GetType() };
        if (receiver is not null)
        {
            var nativeType = receiver.GetType();
            if (!types.Contains(nativeType))
            {
                types.Add(nativeType);
            }
        }

        var namedArgumentsList = (namedArguments ?? [])
            .Select(argument => new NamedArgument(argument.Key,
                new BridgedArgumentExpression(IlValueBridge.Wrap(argument.Value)), position))
            .ToList();
        var method = ScopedInstanceMethodResolver.ResolveMethodWithNamedArguments(
            manager?.ToLegacyManager().Extensions, types, methodName, expressions, namedArgumentsList, position,
            out var orderedExpressions);
        if (method is null)
        {
            if (IlExtensionBridge.TryInvoke(manager, receiver, methodName, arguments, position, out var extensionResult))
            {
                return extensionResult;
            }

            if (wrappedReceiver is NativeAnyLangValue or
                NativeStaticAny)
            {
                return IlStandardLibraryIntrinsics.InvokeNativeMember(
                    wrappedReceiver, methodName, arguments, namedArguments ?? [], manager ?? RuntimeContexts.CreateIsolated(),
                    position);
            }

            if (wrappedReceiver is DateTimeLangValue or TimeSpanLangValue or ThreadLangValue or
                TaskLangValue or Old8Lang.AST.Expression.Value.TypeLangValue)
            {
                try
                {
                    var languageArguments = arguments
                        .Select(argument => (LangExpression)new BridgedArgumentExpression(IlValueBridge.Wrap(argument)))
                        .ToList();
                    var languageNamed = (namedArguments ?? [])
                        .Select(argument => new NamedArgument(argument.Key,
                            new BridgedArgumentExpression(IlValueBridge.Wrap(argument.Value)), position))
                        .ToList();
                    var instance = new Instance(new LangId(methodName, position: position), languageArguments,
                        languageNamed, position);
                    return IlDynamicIntrinsics.UnwrapResult(
                        wrappedReceiver.Dot(instance, manager ?? RuntimeContexts.CreateIsolated()));
                }
                catch (AttributeError)
                {
                    // fall through to standard attribute error
                }
            }

            throw new AttributeError(position, methodName, wrappedReceiver.TypeToString());
        }

        if (receiver is Old8Lang.AST.Expression.Value.TypeLangValue)
        {
            return method.ExecuteInVM(receiver, arguments);
        }

        if (method is Old8Lang.InstanceMethods.Implementations.Generic.LangListToArrayMethod)
        {
            return Old8Lang.InstanceMethods.Implementations.Generic.LangListToArrayMethod
                .ToArrayNativeHelper(wrappedReceiver);
        }

        var result = method.Execute(wrappedReceiver, orderedExpressions, manager ?? RuntimeContexts.CreateIsolated(), position);
        if (result is Old8Lang.AST.Expression.Value.TaskLangValue taskResult &&
            methodName is "Then" or "Catch" or "Finally")
        {
            taskResult.UseUnderlyingStatus = true;
        }
        return IlDynamicIntrinsics.UnwrapResult(result);
    }

    private static bool TryCompareScalar(object left, object? right, out int comparison)
    {
        comparison = 0;
        if (right is null) return false;
        if (left is char leftChar && right is char rightChar)
        {
            comparison = leftChar.CompareTo(rightChar);
            return true;
        }

        if (left is string leftString && right is string rightString)
        {
            comparison = string.CompareOrdinal(leftString, rightString);
            return true;
        }

        if (left is bool leftBool && right is bool rightBool)
        {
            comparison = leftBool.CompareTo(rightBool);
            return true;
        }

        if (TryToNumber(left, out var leftNumber) && TryToNumber(right, out var rightNumber))
        {
            comparison = leftNumber.CompareTo(rightNumber);
            return true;
        }

        return false;
    }

    private static bool TryToNumber(object value, out double number)
    {
        switch (value)
        {
            case int intValue: number = intValue; return true;
            case long longValue: number = longValue; return true;
            case short shortValue: number = shortValue; return true;
            case byte byteValue: number = byteValue; return true;
            case sbyte sbyteValue: number = sbyteValue; return true;
            case double doubleValue: number = doubleValue; return true;
            case float floatValue: number = floatValue; return true;
            case decimal decimalValue: number = (double)decimalValue; return true;
            default: number = 0; return false;
        }
    }

    private static bool TryInvokeAsyncSequence(object? receiver, string methodName,
        object?[] arguments, KeyValuePair<string, object?>[]? namedArguments)
    {
        if (!AsyncSequenceInstanceRuntime.IsAsyncMethodName(methodName))
        {
            return false;
        }

        var canStart = methodName == "AsAsync" &&
                       AsyncSequenceInstanceRuntime.CanHandleAsAsync(receiver);
        var isAsync = AsyncSequenceInstanceRuntime.IsAsyncReceiver(receiver);
        return canStart || isAsync;
    }

    public static object? InvokeErrorStatic(string owner, string method, object?[] arguments,
        KeyValuePair<string, object?>[] namedArguments, SourcePosition position) =>
        IlBuiltInErrorAndAssertHelper.InvokeErrorStatic(owner, method, arguments, namedArguments, position);

    public static object? ThrowInvalidOperation(string message, SourcePosition position) =>
        throw new InvalidOperationError(position, message);

    public static object? ThrowMethodNotFound(string className, string methodName, SourcePosition position) =>
        throw new MethodNotFoundError(position, methodName, className);

    public static object? ThrowAttributeError(string typeName, string memberName, SourcePosition position) =>
        throw new AttributeError(position, memberName, typeName);

    public static object? ThrowFieldNotDeclared(string className, string memberName, SourcePosition position) =>
        throw new FieldNotDeclaredError(new NullLangValue(position), memberName, className);

    public static object? InvokeAssert(string methodName, object?[] arguments, SourcePosition position) =>
        IlBuiltInErrorAndAssertHelper.InvokeAssert(methodName, arguments, position);

    public static object? GetMember(object? receiver, string memberName, SourcePosition position, IRuntimeContext? manager = null) =>
        IlBuiltInMemberAccessHelper.GetMember(receiver, memberName, position, manager);

    public static object? CastToClass(object? value, string className,
        Func<IlCallArguments, object?> factory, SourcePosition position) =>
        IlBuiltInMemberAccessHelper.CastToClass(value, className, factory, position);
}
