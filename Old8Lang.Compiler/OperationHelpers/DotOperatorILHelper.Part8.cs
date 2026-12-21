using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Runtime;
using System.Collections;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Specialization;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.LangParser;

using Old8Lang.AST.Visitor;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Expression.OperationHelpers;

static partial class DotOperatorILHelper
{
    internal static bool IsNumericType(Type type) => type == typeof(int) || type == typeof(double) ||
                                                     type == typeof(float) || type == typeof(long) ||
                                                     type == typeof(short) || type == typeof(byte);

    private static bool IsAsyncSequenceStaticReceiver(Type type)
    {
        if (type == typeof(NativeAsyncSequenceValue) ||
            type == typeof(AsyncSequenceLangValue) ||
            type == typeof(IAsyncSequenceProvider) ||
            type == typeof(IlAsyncGeneratorStream) ||
            typeof(IAsyncSequenceProvider).IsAssignableFrom(type) ||
            typeof(IlAsyncGeneratorStream).IsAssignableFrom(type))
        {
            return true;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>))
        {
            return true;
        }

        return typeof(IEnumerable<Type>).IsAssignableFrom(type) &&
               type.GetInterfaces().Any(candidate =>
                   candidate.IsGenericType &&
                   candidate.GetGenericTypeDefinition() == typeof(IAsyncEnumerable<>));
    }

    /// <summary>
    /// 为静态类型未知的接收者生成运行期实例方法调用。
    /// </summary>
    internal static Type GenerateDynamicObjectMethodCall(
        LangExpression left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var receiverType = left.Accept(new TypeInferenceVisitor(local));
        if (receiverType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, receiverType);
        }

        // 动态集合接收者保留运行期 guard；0/1 实参无需先分配 object[]。
        // 命名实参与其它元数沿用既有分派。
        if (instance.NamedArgs.Count == 0 &&
            ((instance.Ids.Count == 0 && instance.Id.IdName is "Count" or "Length" or "IsEmpty") ||
             (instance.Ids.Count == 1 && instance.Id.IdName is "Add" or "add")))
        {
            ilGenerator.Emit(OpCodes.Ldstr, instance.Id.IdName);
            if (instance.Ids.Count == 1)
            {
                var argument = instance.Ids[0];
                argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var argumentType = argument.Accept(new TypeInferenceVisitor(local));
                if (argumentType is { IsValueType: true }) ilGenerator.Emit(OpCodes.Box, argumentType);
            }
            ilGenerator.Emit(OpCodes.Call, typeof(DotOperatorILHelper).GetMethod(
                instance.Ids.Count == 0 ? nameof(InvokeDynamicObjectMethod0) : nameof(InvokeDynamicObjectMethod1))!);
            return typeof(object);
        }

        ilGenerator.Emit(OpCodes.Ldstr, instance.Id.IdName);
        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Ids.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));

        for (var index = 0; index < instance.Ids.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            instance.Ids[index].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = instance.Ids[index].Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, argumentType);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        if (instance.NamedArgs.Count > 0)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4, instance.NamedArgs.Count);
            ilGenerator.Emit(OpCodes.Newarr, typeof(string));
            for (var index = 0; index < instance.NamedArgs.Count; index++)
            {
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4, index);
                ilGenerator.Emit(OpCodes.Ldstr, instance.NamedArgs[index].Name);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }

            ilGenerator.Emit(OpCodes.Ldc_I4, instance.NamedArgs.Count);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            for (var index = 0; index < instance.NamedArgs.Count; index++)
            {
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4, index);
                var namedArgument = instance.NamedArgs[index].Value;
                namedArgument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var namedArgumentType = namedArgument.Accept(new TypeInferenceVisitor(local));
                if (namedArgumentType is { IsValueType: true })
                {
                    ilGenerator.Emit(OpCodes.Box, namedArgumentType);
                }

                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }

            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(InvokeDynamicObjectMethodNamed))!);
            return typeof(object);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(DotOperatorILHelper).GetMethod(nameof(InvokeDynamicObjectMethod))!);
        return typeof(object);
    }

    // 只快取原生 List<object?> 的已有行为；其他类型继续交给通用语言分派。
    // 无静态缓存、无持有集合的额外对象，别名和逃逸仍共享原集合。
    public static object? InvokeDynamicObjectMethod0(object? receiver, string methodName)
    {
        if (receiver is List<object?> list)
        {
            switch (methodName)
            {
                case "Count": case "Length": return list.Count;
                case "IsEmpty": return list.Count == 0;
            }
        }
        return InvokeDynamicObjectMethod(receiver, methodName, []);
    }

    public static object? InvokeDynamicObjectMethod1(object? receiver, string methodName, object? argument)
    {
        if (receiver is List<object?> list && methodName is "Add" or "add")
        {
            argument = argument is LangValueType value ? IlValueBridge.Unwrap(value) : argument;
            // 与解释器 ListLangValue.Add 的锁语义保持一致：并发模式下 List<T> 的
            // _size 读改写在多线程 Add 时会丢失元素。
            lock (list)
            {
                list.Add(argument);
            }

            return argument;
        }
        return InvokeDynamicObjectMethod(receiver, methodName, [argument]);
    }

    /// <summary>
    /// 使用运行期 CLR 类型调用对象方法，供静态类型为 <see cref="object"/> 的链式访问使用。
    /// </summary>
    public static object? InvokeDynamicObjectMethod(object? receiver, string methodName, object?[] arguments)
    {
        return InvokeDynamicObjectMethodCore(receiver, methodName, arguments);
    }

    public static object? InvokeDynamicObjectMethodNamed(object? receiver, string methodName, object?[] arguments,
        string?[]? namedNames, object?[]? namedValues)
    {
        if (LangErrorBridge.GetErrorCapture(receiver) is not null)
        {
            var position = IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
            if (BusinessErrorRuntime.GetState(receiver) is not null)
            {
                if (LangErrorBridge.TryInvokeMember(receiver, methodName, arguments,
                        namedNames, namedValues, position, out var businessResult))
                    return businessResult;
            }
            else
            {
                return LangErrorBridge.InvokeMemberOrThrow(receiver, methodName, arguments,
                    namedNames, namedValues, position);
            }
        }

        if (Runtime.AsyncSequenceInstanceRuntime.IsAsyncMethodName(methodName) &&
            (Runtime.AsyncSequenceInstanceRuntime.IsAsyncReceiver(receiver) ||
             (methodName == "AsAsync" && Runtime.AsyncSequenceInstanceRuntime.CanHandleAsAsync(receiver))))
        {
            return Runtime.AsyncSequenceInstanceRuntime.InvokeDynamicNamed(
                receiver, methodName, arguments, namedNames, namedValues);
        }

        if (Runtime.LazySequenceInstanceRuntime.IsLazyReceiver(receiver))
        {
            return Runtime.LazySequenceInstanceRuntime.InvokeDynamicNamed(
                receiver, methodName, arguments, namedNames, namedValues);
        }

        return InvokeDynamicObjectMethod(receiver, methodName, arguments);
    }

    private static object? InvokeDynamicObjectMethodCore(object? receiver, string methodName, object?[] arguments)
    {
        if (LangErrorBridge.GetErrorCapture(receiver) is not null)
        {
            var position = IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
            if (BusinessErrorRuntime.GetState(receiver) is not null)
            {
                if (LangErrorBridge.TryInvokeMember(receiver, methodName, arguments, null, null,
                        position, out var businessResult))
                    return businessResult;
            }
            else
            {
                return LangErrorBridge.InvokeMemberOrThrow(receiver, methodName, arguments, null, null, position);
            }
        }

        // 语言层 GetType() 与全局 TypeOf 等价；null 也给出 "Null"，不落到 CLR 反射。
        if (methodName == "GetType" && arguments.Length == 0)
        {
            return ReflectionHelper.TypeOf(receiver);
        }

        if (receiver is null)
        {
            // 与解释器/VM 一致：空引用的 ToStr() 返回 "null"。
            if (methodName == "ToStr" && arguments.Length == 0)
            {
                return "null";
            }

            throw new NullReferenceException($"无法在 null 上调用方法 '{methodName}'");
        }

        if (methodName == "ToStr" && arguments.Length == 0)
        {
            return Runtime.VMValueFormatter.ToDisplayString(receiver);
        }

        if (Runtime.AsyncSequenceInstanceRuntime.IsAsyncMethodName(methodName) &&
            (Runtime.AsyncSequenceInstanceRuntime.IsAsyncReceiver(receiver) ||
             (methodName == "AsAsync" && Runtime.AsyncSequenceInstanceRuntime.CanHandleAsAsync(receiver))))
        {
            return Runtime.AsyncSequenceInstanceRuntime.InvokeDynamic(receiver, methodName, arguments);
        }

        if (Runtime.LazySequenceInstanceRuntime.IsLazyReceiver(receiver))
        {
            return Runtime.LazySequenceInstanceRuntime.InvokeDynamic(receiver, methodName, arguments);
        }

        // 用户类实例（LangObject 子类）自身没有同名方法时，回退到按类名登记的扩展方法。
        if (receiver is LangObject classReceiver)
        {
            var wrappedArguments = arguments
                .Select(argument => (LangExpression)IlValueBridge.Wrap(argument))
                .ToList();
            var receiverClassName = classReceiver.GetType().Name;
            var extensionScope = Old8Lang.Runtime.IlSupport.RuntimeGlobalWriter.CurrentManager?.Extensions;
            var classExtension = extensionScope?.ResolveClassMethod(
                receiverClassName, methodName, wrappedArguments, local: null);
            if (classExtension is null &&
                Old8Lang.Execution.UnionRuntime.TryGetUnionParts(classReceiver, out var unionClassName, out _, out _, out _) &&
                !string.Equals(unionClassName, receiverClassName, StringComparison.Ordinal))
            {
                classExtension = extensionScope?.ResolveClassMethod(
                    unionClassName, methodName, wrappedArguments, local: null);
            }
            if (classExtension is ExtensionMethodWrapper wrapper)
            {
                return ExtensionMethodWrapper.InvokeNativeExtension(wrapper, classReceiver, arguments);
            }
        }

        if (receiver is IDictionary dictionary &&
            methodName.Equals("GetOrElse", StringComparison.OrdinalIgnoreCase) && arguments.Length == 2)
        {
            return dictionary.Contains(arguments[0]!) ? dictionary[arguments[0]!] : arguments[1];
        }

        var type = receiver.GetType();
        if (arguments.Length == 0 && methodName is "Count" or "Length")
        {
            // 静态类型为 object 的元组（切片结果、字典键值对）是原生 ValueTuple，
            // 其 Length 只以 ITuple 显式实现存在，反射查不到属性。
            if (receiver is System.Runtime.CompilerServices.ITuple dynamicTuple)
            {
                return dynamicTuple.Length;
            }

            var property = type.GetProperty(methodName, BindingFlags.Public | BindingFlags.Instance);
            if (property?.CanRead == true)
            {
                return property.GetValue(receiver);
            }

            // Old8Lang 的集合同时允许 Count()/Length()；CLR List<T> 仅公开 Count。
            if (receiver is ICollection collection)
            {
                return collection.Count;
            }
        }

        // 字典索引后的集合静态类型为 object；数组本身没有 Old8Lang 的 Reduce CLR 方法。
        // 在运行期重新桥接为语言值，复用已验证的 Reduce helper。兼容历史的
        // Reduce(initialValue, reducer) 调用形式，同时保留 API 文档的 reducer-first 形式。
        if (methodName.Equals("Reduce", StringComparison.OrdinalIgnoreCase) && arguments.Length == 2 &&
            receiver is IEnumerable)
        {
            var collection = IlValueBridge.Wrap(receiver);
            var first = IlValueBridge.Wrap(arguments[0]);
            var second = IlValueBridge.Wrap(arguments[1]);
            if (first is FuncLangValue)
            {
                return InstanceMethods.Implementations.Generic.LangListReduceMethod
                    .ReduceWithInitialHelper(collection, first, second);
            }

            if (second is FuncLangValue)
            {
                return InstanceMethods.Implementations.Generic.LangListReduceMethod
                    .ReduceWithInitialHelper(collection, second, first);
            }
        }

        // 锁定包装器（R02）：动态接收者也要提供与解释器一致的成员矩阵；
        // CLR 方法名是 *IlValue，按语言成员名反射找不到，需显式分派。
        if (receiver is LockedVariableLangValue lockedVariable)
        {
            switch (methodName)
            {
                case "Get" when arguments.Length == 0:
                    return lockedVariable.GetIlValue();
                case "Set" when arguments.Length == 1:
                    lockedVariable.SetIlValue(arguments[0]);
                    return null;
                case "Update" when arguments.Length == 1:
                    return lockedVariable.UpdateIlValue(arguments[0]);
                case "Increment" when arguments.Length == 0:
                    return lockedVariable.IncrementIlValue();
                case "Decrement" when arguments.Length == 0:
                    return lockedVariable.DecrementIlValue();
                case "Add" when arguments.Length == 1:
                    return lockedVariable.AddIlValue(arguments[0]);
                default:
                    // 解释器把未知成员转发给内部值处理，动态路径保持同一语义。
                    return InvokeDynamicObjectMethod(lockedVariable.GetIlValue(), methodName, arguments);
            }
        }

        // 静态类型为 object 的运行期值是语言值（如 Thread.Join 返回的结果）：
        // 用解释器的实例方法表分派，保证 list.Count() / list.Add() 等与解释器一致。
        // 装箱 char（字符串 for-in 的元素、动态 char 槽位）也走这里：System.Char 上
        // 没有语言的实例方法（ToUpper/ToInt 等在 CLR 里是静态方法），按反射调用会报
        // 「方法未找到」，与解释器、VM 的 Char 语义不一致。
        var languageReceiver = receiver as LangValueType ?? WrapDynamicCharReceiver(receiver);
        if (languageReceiver is not null)
        {
            // IL 代码生成不经过解释器的实例方法分派；动态分派同样要先确保注册表已初始化。
            InstanceMethodInitializer.EnsureInitialized();
            var wrappedArguments = arguments
                .Select(argument => (LangExpression)IlValueBridge.Wrap(argument))
                .ToList();
            var runtimeExtensionScope = Old8Lang.Runtime.IlSupport.RuntimeGlobalWriter.CurrentManager?.Extensions;
            var instanceMethod = ScopedInstanceMethodResolver
                .ResolveMethod(runtimeExtensionScope, languageReceiver.GetType(), methodName, wrappedArguments, local: null);

            if (instanceMethod is not null)
            {
                var manager = Old8Lang.Runtime.IlSupport.RuntimeGlobalWriter.CurrentManager ??
                              new Interpreter.VariateManager();
                var result = instanceMethod.Execute(languageReceiver, wrappedArguments, manager, new SourcePosition());
                // VoidLangValue 保留语言值形态：解包成原生 null 后，后续 ToStr()/字符串拼接
                // 会按 NullLangValue 语义得到 "null"，与解释器的空字符串不一致。
                return result is VoidLangValue ? result : IlValueBridge.Unwrap(result);
            }

            // 注册表声明了同名语言方法、但实参超出声明形参：按语言口径报参数错误，
            // 不能继续回落 CLR 同名方法（如 int.ToString(string) 的格式化重载）。
            if (ScopedInstanceMethodResolver.TryGetDeclaredMaxArgumentCount(
                    Old8Lang.Runtime.IlSupport.RuntimeGlobalWriter.CurrentManager?.Extensions, [languageReceiver.GetType()],
                    methodName, out var declaredMaxArgumentCount) &&
                arguments.Length > declaredMaxArgumentCount)
            {
                throw new ArgumentError(new SourcePosition(),
                    $"方法 '{methodName}' 期望最多 {declaredMaxArgumentCount} 个参数，实际提供了 {arguments.Length} 个");
            }
        }

        // 字典索引或动态变量得到的集合静态类型是 object；运行期再判定它是否为原生集合，
        // 是则复用语言实例方法桥接，保证与解释器一致的方法集合（Chunk / GroupBy / Permutations 等）。
        if ((receiver is Array || receiver is IDictionary || receiver is IList) &&
            IlNativeCollectionBridge.TryInvoke(receiver, methodName, arguments, methodType: null,
                out var languageResult))
        {
            return languageResult;
        }

        // 同名 CLR 实例方法存在、但没有形参个数匹配的重载：按语言口径报参数错误，
        // 避免静默截断（Equals(a, b) 命中 object.Equals(object, object) 式的误判）。
        if (!typeof(LangObject).IsAssignableFrom(type))
        {
            // 内置值类型映射到语言类型后，先按注册表声明的形参上限判定，
            // 保证动态接收者与静态类型接收者的报错口径一致。
            var mappedLanguageType = InstanceMethodTypeResolver.MapToLangValueType(type);
            if (ScopedInstanceMethodResolver.TryGetDeclaredMaxArgumentCount(
                    Old8Lang.Runtime.IlSupport.RuntimeGlobalWriter.CurrentManager?.Extensions, [mappedLanguageType], methodName,
                    out var declaredLanguageMax) &&
                arguments.Length > declaredLanguageMax)
            {
                throw new ArgumentError(new SourcePosition(),
                    $"方法 '{methodName}' 期望最多 {declaredLanguageMax} 个参数，实际提供了 {arguments.Length} 个");
            }

            var sameNameMethods = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(candidate => candidate.Name == methodName)
                .ToArray();
            if (sameNameMethods.Length > 0 &&
                !sameNameMethods.Any(candidate => candidate.GetParameters() is [.., var last] &&
                                                  last.GetCustomAttribute<ParamArrayAttribute>() is not null) &&
                arguments.Length > sameNameMethods.Max(candidate => candidate.GetParameters().Length))
            {
                var declaredMax = sameNameMethods.Max(candidate => candidate.GetParameters().Length);
                throw new ArgumentError(new SourcePosition(),
                    $"方法 '{methodName}' 期望最多 {declaredMax} 个参数，实际提供了 {arguments.Length} 个");
            }
        }

        var method = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(candidate => candidate.Name == methodName && ParametersMatch(candidate.GetParameters(), arguments))
            .OrderBy(candidate => candidate.GetParameters().Length)
            .FirstOrDefault();

        // 若精确匹配未命中，尝试安全的数值拓宽匹配（如 int -> double / long，与解释器/VM 的原生调用一致）。
        var usedNumericWidening = false;
        if (method is null)
        {
            method = type.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .Where(candidate => candidate.Name == methodName &&
                                    ParametersMatch(candidate.GetParameters(), arguments, allowNumericWidening: true))
                .OrderBy(candidate => candidate.GetParameters().Length)
                .FirstOrDefault();
            usedNumericWidening = method is not null;
        }

        // 类体内的 this.method() 走这里分派：语言层的 private 方法在 CLR 上是私有方法，
        // 只在公有方法里找不到时再退到非公有成员，避免误绑到基类的内部方法。
        method ??= type.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
            .Where(candidate => candidate.Name == methodName && ParametersMatch(candidate.GetParameters(), arguments))
            .OrderBy(candidate => candidate.GetParameters().Length)
            .FirstOrDefault();

        if (method is null)
        {
            method = type.GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(candidate => candidate.Name == methodName &&
                                    ParametersMatch(candidate.GetParameters(), arguments, allowNumericWidening: true))
                .OrderBy(candidate => candidate.GetParameters().Length)
                .FirstOrDefault();
            usedNumericWidening = method is not null;
        }

        if (method is null)
        {
            // 类体内（含泛型类特化）通过 `this.field(args)` 调用函数值字段
            var field = type.GetField(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (field is not null)
            {
                var fieldValue = field.GetValue(receiver);
                if (fieldValue is Delegate or FuncLangValue or AsyncFuncLangValue)
                {
                    return IlValueBridge.InvokeFunctionValue(fieldValue, arguments);
                }
            }

            var property = type.GetProperty(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (property?.CanRead == true)
            {
                var propValue = property.GetValue(receiver);
                if (propValue is Delegate or FuncLangValue or AsyncFuncLangValue)
                {
                    return IlValueBridge.InvokeFunctionValue(propValue, arguments);
                }
            }

            // 语言类实例缺少方法：与解释器/虚拟机一致报 METHOD_NOT_FOUND_ERROR，
            // 让 catch 能拿到带有 ErrorCode 的语言错误对象。
            if (receiver is LangObject)
            {
                InstanceMethodInitializer.EnsureInitialized();
                var wrappedArguments = arguments
                    .Select(argument => (LangExpression)IlValueBridge.Wrap(argument))
                    .ToList();
                var builtinMethod = ScopedInstanceMethodResolver
                    .ResolveMethod(Old8Lang.Runtime.IlSupport.RuntimeGlobalWriter.CurrentManager?.Extensions,
                        [typeof(LangValueType)], methodName, wrappedArguments, local: null);
                if (builtinMethod is not null)
                {
                    var manager = Old8Lang.Runtime.IlSupport.RuntimeGlobalWriter.CurrentManager ??
                                  new Interpreter.VariateManager();
                    var builtinResult = builtinMethod.Execute(IlValueBridge.Wrap(receiver), wrappedArguments,
                        manager, new SourcePosition());
                    return builtinResult is VoidLangValue ? builtinResult : IlValueBridge.Unwrap(builtinResult);
                }

                throw new MethodNotFoundError(new LangId(methodName), methodName, type.Name);
            }

            throw new MissingMethodException(type.FullName, methodName);
        }

        var invokeArguments = usedNumericWidening
            ? ConvertWidenedArguments(method.GetParameters(), arguments)
            : arguments;

        try
        {
            return method.Invoke(receiver, invokeArguments);
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            var inner = exception.InnerException;
            // 原生 CLR 对象实例方法抛出的普通宿主异常（非 Old8Exception / 常见系统映射异常）：
            // 与解释器 NativeAnyLangValue.Dot 一致映射为 InvalidOperationError，并捕获当前 IL 源码位置。
            if (receiver is not LangObject &&
                receiver is not LangValueType &&
                inner is not Old8Exception and not DivideByZeroException and not FormatException
                    and not IndexOutOfRangeException and not NullReferenceException
                    and not HostArgumentException and not ArgumentException)
            {
                var pos = Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(0, 0);
                throw new InvalidOperationError(pos, inner.Message, innerException: inner);
            }

            ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
    }

} 
