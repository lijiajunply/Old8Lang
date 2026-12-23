using Old8Lang.Bytecode.Metadata;
using Old8Lang.Execution;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Runtime;
using System.Reflection;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VirtualMachine - 反射和任务
/// </summary>
public partial class VirtualMachine
{
    /// <summary>
    /// 获取 Task
    /// </summary>
    private TaskLangValue GetTask(int taskId)
    {
        if (!_tasks.TryGetValue(taskId, out var task))
        {
            throw new StateError(new SourcePosition(), $"Task ID {taskId} 不存在");
        }

        return task;
    }

    /// <summary>
    /// 辅助方法：解析虚拟机可直接执行的实例方法。
    /// </summary>
    /// <remarks>
    /// 只解析类型本身定义的（原生）方法：扩展方法由 <see cref="TryGetVmExtensionMethod"/>
    /// 从本字节码文件登记的私有表中兜底，避免同进程其他运行残留的全局扩展包装器
    /// 抢先于原生方法，或回调到别的 VirtualMachine 实例。
    /// </remarks>
    private static IInstanceMethod? ResolveVmInstanceMethod(
        InstanceMethodRegistry registry,
        Type objectType,
        string methodName,
        int argCount)
    {
        // 原生 CLR 类型（VM 中 string 就是 System.String）与语言等价类型
        // （StringLangValue 等）都可能是原生方法的登记位置，放在同一次优先级比较里。
        var equivalentType = VMTypeMapper.GetEquivalentLangType(objectType);
        return registry.ResolveMethodByArity(
            [objectType, equivalentType], methodName, argCount, includeExtensions: false);
    }

    private static object?[] ReorderVmNamedArguments(
        IInstanceMethod instanceMethod,
        object?[] positionalArgs,
        string[] namedArgNames,
        object?[]? namedArgValues,
        SourcePosition position)
    {
        var parameterNames = instanceMethod.ParameterNames;
        if (parameterNames is null || parameterNames.Length == 0)
            throw new ArgumentError(position, $"方法 '{instanceMethod.Names[0]}' 不支持命名参数");

        if (positionalArgs.Length > parameterNames.Length)
            throw new ArgumentError(position, $"方法 '{instanceMethod.Names[0]}' 的位置参数过多");

        var slots = new object?[parameterNames.Length];
        var filled = new bool[parameterNames.Length];
        for (var i = 0; i < positionalArgs.Length; i++)
        {
            slots[i] = positionalArgs[i];
            filled[i] = true;
        }

        for (var i = 0; i < namedArgNames.Length; i++)
        {
            var parameterIndex = Array.IndexOf(parameterNames, namedArgNames[i]);
            if (parameterIndex == -1)
                throw new ArgumentError(position,
                    $"方法 '{instanceMethod.Names[0]}' 没有名为 '{namedArgNames[i]}' 的参数");
            if (filled[parameterIndex])
                throw new ArgumentError(position,
                    $"参数 '{namedArgNames[i]}' 已经通过位置参数提供");
            slots[parameterIndex] = namedArgValues is not null && i < namedArgValues.Length
                ? namedArgValues[i]
                : null;
            filled[parameterIndex] = true;
        }

        for (var i = 0; i < instanceMethod.MinParameterCount; i++)
        {
            if (!filled[i])
                throw new ArgumentError(position,
                    $"方法 '{instanceMethod.Names[0]}' 的必需参数 '{parameterNames[i]}' 未提供");
        }

        var ordered = new List<object?>(parameterNames.Length);
        for (var i = 0; i < slots.Length; i++)
        {
            if (filled[i]) ordered.Add(slots[i]);
        }

        return [.. ordered];
    }

    public UnionPatternResolution? ResolveUnionPatternType(string typeName) =>
        ResolveVmUnionPatternType(typeName);

    public bool TryGetPropertyValue(object instance, string propertyName, SourcePosition position, out object? value)
    {
        value = null;
        if (instance is not Metadata.BytecodeObjectInstance bytecodeObject)
            return false;
        var className = bytecodeObject.Metadata?.Name ?? bytecodeObject.ClassName;
        var classMetadata = bytecodeObject.Metadata ?? FindClassMetadata(className);
        if (classMetadata is null)
            return false;
        var accessor = FindPropertyGetterInHierarchy(classMetadata, propertyName);
        if (accessor is null)
            return false;
        var (declaringClass, getter) = accessor.Value;
        if (getter.AccessModifier != AccessModifier.Public)
        {
            var allowDerived = getter.AccessModifier == AccessModifier.Protected;
            if (!IsAccessAllowedFromCallStack(declaringClass.Name, allowDerived))
            {
                var modifierName = getter.AccessModifier == AccessModifier.Private ? "private" : "protected";
                throw new AccessViolationError(position, propertyName, declaringClass.Name, modifierName);
            }
        }

        value = ExecuteFunction(getter.Function, [bytecodeObject]);
        return true;
    }

    public object? InvokeInstanceMethod(object instance, string methodName, object?[] args)
    {
        if (instance is not Metadata.BytecodeObjectInstance bytecodeObject)
            throw new NotSupportedException($"对象 '{instance.GetType().Name}' 不支持语言方法 '{methodName}'");
        var className = bytecodeObject.Metadata?.Name ?? bytecodeObject.ClassName;
        var classMetadata = bytecodeObject.Metadata ?? FindClassMetadata(className);
        if (classMetadata is null)
            throw new InvalidOperationException($"找不到类元数据 '{className}'");
        var classFile = ResolveClassFile(classMetadata) ?? _bytecodeFile;
        foreach (var (candidate, candidateFile) in GetClassHierarchyWithFiles(classMetadata, classFile))
        {
            var method = candidate.Methods.FirstOrDefault(m => m.Name == methodName && !m.IsStatic);
            if (method is null) continue;
            var methodArgs = new object?[args.Length + 1];
            methodArgs[0] = bytecodeObject;
            Array.Copy(args, 0, methodArgs, 1, args.Length);
            return ExecuteFunctionAndGetResult(method.Function, methodArgs, candidateFile.ConstantPool);
        }
        throw new InvalidOperationException($"类 '{className}' 中找不到方法 '{methodName}'");
    }

    private object? InvokeTypeMethod(object obj, string methodName, object?[] args,
        string[]? namedArgNames = null, object?[]? namedArgValues = null, SourcePosition callPosition = default)
    {
        if (obj == null)
        {
            // 与解释器/IL 一致：空引用的 ToStr() 返回 "null"，
            // GetType() 与 TypeOf(null) 一样给出语言类型值 Null。
            if (methodName == "ToStr" && args.Length == 0)
            {
                return "null";
            }

            if (methodName == "GetType" && args.Length == 0)
            {
                return new TypeLangValue("Null");
            }

            throw new NullReferenceError(new SourcePosition(), methodName);
        }

        // 语言错误当值转字符串时只返回裸消息：默认 Exception.ToString() 会带上
        // 「Old8Lang.Error.Xxx: [CODE] …」前缀与错误码/时间等装饰。
        if (obj is Old8Exception old8Error &&
            args.Length == 0 &&
            methodName is "ToStr" or "toStr" or "ToString" or "toString")
        {
            return old8Error.FriendlyMessage;
        }

        // 历史语言用法 number.Sqrt()：与 Math.Sqrt 相同，负数要报错而不是 NaN。
        if (methodName == "Sqrt" && args.Length == 0 &&
            obj is double or int or long or float or decimal)
        {
            try
            {
                return IlNumericHelper.Sqrt(Convert.ToDouble(obj, System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (ArgumentException ex)
            {
                // 该快路径绕过实例方法层，需与解释器一致包装成语言错误。
                throw new InvalidOperationError(new SourcePosition(), $"Sqrt 方法调用失败: {ex.Message}");
            }
        }

        // VM 的元组字面量是右嵌套原生 Tuple，实例方法注册在 TupleLangValue 上。
        // 先按 VM 的元组编码展平并转成语言值，再按普通实例方法分派：这样
        // Get/ToList 拿到 TupleLangValue，All/Filter/Map 的 lambda 也会走
        // ExecuteInVMInternal（vm.CallFunctionObject），而不是解释器路径。
        if (obj is System.Runtime.CompilerServices.ITuple nativeTuple)
        {
            // FlattenVmTuple 按 VmTupleShape 登记的直接元素展开，嵌套元组元素不会被摊平，
            // null 元素也就无需再过滤掉。
            var tupleItems = FlattenVmTuple(nativeTuple)
                .Select(item => (LangExpression)IlValueBridge.Wrap(item))
                .ToList();
            var tupleValue = new TupleLangValue(tupleItems);
            tupleValue.Accept(AST.Visitor.RuntimeVisitors.CreateInterpreter(
                new Interpreter.VariateManager()));
            return InvokeTypeMethod(tupleValue, methodName, args);
        }

        if (obj is AST.Expression.ModuleObjects.UnifiedModule module)
        {
            var manager = new Interpreter.VariateManager { StandardLibraries = _standardLibraries };
            var arguments = args.Select(value => (LangExpression)
                (value as LangValueType ?? LangValueType.ObjToValue(value))).ToList();
            var named = new List<NamedArgument>();
            for (var i = 0; namedArgNames is not null && namedArgValues is not null && i < namedArgNames.Length; i++)
            {
                var namedValue = namedArgValues[i];
                named.Add(new NamedArgument(namedArgNames[i],
                    (namedValue as LangValueType ??
                                                  LangValueType.ObjToValue(namedValue))));
            }

            var call = new Instance(
                new LangId(methodName), arguments, named, callPosition);
            return UnwrapToVmValue(module.Dot(call, manager));
        }

        // Mock 对象的方法（Call / RecordCall / GetCallCount ...）只实现于
        // MockObjectLangValue.Dot，实例方法注册表里没有它；这里先转回语言值再交给 Dot，
        // 与解释器走同一条分派逻辑。
        if (obj is MockObjectLangValue mockObject)
        {
            var manager = new Interpreter.VariateManager();
            var arguments = args.Select(value => (LangExpression)
                (value as LangValueType ?? LangValueType.ObjToValue(value))).ToList();
            var named = new List<NamedArgument>();
            for (var i = 0; namedArgNames is not null && namedArgValues is not null && i < namedArgNames.Length; i++)
            {
                named.Add(new NamedArgument(namedArgNames[i],
                    (namedArgValues[i] as LangValueType ??
                                                  LangValueType.ObjToValue(namedArgValues[i]))));
            }

            var call = new Instance(new LangId(methodName), arguments, named);
            return UnwrapToVmValue(mockObject.Dot(call, manager));
        }

        // 模块导出的原生类引用（如 VectorN.Unit(3, 1)）与原生对象：统一交给 Runtime 的原生派发，
        // 由 NativeAnyLangValue 处理静态方法、构造与元数校验，三模式共享同一套语义。
        if (obj is AST.Expression.Intermediates.NativeAnyLangValue nativeReceiver)
        {
            var manager = new Interpreter.VariateManager { StandardLibraries = _standardLibraries };
            var arguments = args.Select(value => (LangExpression)
                (value as LangValueType ?? LangValueType.ObjToValue(value))).ToList();
            var named = new List<NamedArgument>();
            for (var i = 0; namedArgNames is not null && namedArgValues is not null && i < namedArgNames.Length; i++)
            {
                var namedValue = namedArgValues[i];
                named.Add(new NamedArgument(namedArgNames[i],
                    (namedValue as LangValueType ??
                                                  LangValueType.ObjToValue(namedValue))));
            }

            var call = new Instance(new LangId(methodName), arguments, named);
            return UnwrapToVmValue(nativeReceiver.Dot(call, manager));
        }

        // TaskFactory 值对象（f <- Task.Factory; f.StartNew(...)）：解释器由
        // TaskFactoryClassLangValue.Dot 承接，依赖 VariateManager；虚拟机改为复用静态类
        // 实现，命名实参按 Task.Factory.StartNew 的共享形参表重排，三模式语义一致。
        if (obj is TaskFactoryClassLangValue && methodName == "StartNew")
        {
            var factoryArgs = args;
            if (namedArgNames is { Length: > 0 })
            {
                var namedPairs = namedArgNames
                    .Select((name, index) => (name, Value: (namedArgValues?[index])))
                    .ToList();
                if (!StaticClassNamedArguments.TryReorder("Task.Factory.StartNew", args, namedPairs, null,
                        out var orderedArgs, out var reorderError))
                {
                    throw new ArgumentError(callPosition, reorderError);
                }

                factoryArgs = [.. orderedArgs];
            }

            return InvokeTaskFactoryStartNew(factoryArgs, callPosition);
        }

        // 用户类实例的扩展方法按语言类名登记，不参与 .NET 类型分派
        if (obj is Metadata.BytecodeObjectInstance bytecodeObject)
        {
            var classExtension = TryGetVmClassExtensionMethod(bytecodeObject, methodName);
            if (classExtension != null)
            {
                return classExtension.ExecuteInVM(obj, args);
            }
        }

        // 类型本身定义的方法（含内置原生方法）优先，扩展方法只做兜底，
        // 与 Grammar §5.6「扩展方法的优先级低于类型本身定义的方法」一致。
        // 实例方法注册表也先于 CLR 属性：字典的 Keys/Values 属性会先命中属性分支，
        // 把宿主的 KeyCollection/ValueCollection 泄漏成语言值。只有注册表没有同名
        // 零参方法时才退回属性访问。
        var registry = InstanceMethodRegistry.Instance;

        if (namedArgNames is { Length: > 0 } &&
            AsyncSequenceCatalog.TryGet(methodName, out _))
        {
            var orderedArgs = AsyncSequenceInstanceRuntime.ReorderNamedArguments(
                methodName, args, namedArgNames, namedArgValues);
            var namedMethod = ResolveVmInstanceMethod(registry, obj.GetType(), methodName, orderedArgs.Length);
            if (namedMethod is not null)
            {
                try
                {
                    return namedMethod.ExecuteInVM(obj, orderedArgs);
                }
                catch (NotSupportedException)
                {
                    // 回落到后续通用 CLR 分派
                }
            }
        }

        if (namedArgNames is { Length: > 0 } &&
            LazySequenceCatalog.TryGet(methodName, out _))
        {
            var orderedArgs = LazySequenceInstanceRuntime.ReorderNamedArguments(
                methodName, args, namedArgNames, namedArgValues);
            var namedMethod = ResolveVmInstanceMethod(registry, obj.GetType(), methodName, orderedArgs.Length);
            if (namedMethod is not null)
            {
                try
                {
                    return namedMethod.ExecuteInVM(obj, orderedArgs);
                }
                catch (NotSupportedException)
                {
                    // 回落到后续通用 CLR 分派
                }
            }
        }

        var namedCount = namedArgNames?.Length ?? 0;
        var instanceMethod = ResolveVmInstanceMethod(registry, obj.GetType(), methodName, args.Length + namedCount);

        if (instanceMethod != null)
        {
            var effectiveArgs = namedArgNames is { Length: > 0 }
                ? ReorderVmNamedArguments(instanceMethod, args, namedArgNames, namedArgValues, callPosition)
                : args;
            try
            {
                // 使用实例方法系统执行
                var result = instanceMethod.ExecuteInVM(obj, effectiveArgs);
                return result;
            }
            catch (NotSupportedException)
            {
                // 如果实例方法不支持 VM 模式，继续使用旧的扩展方法系统
            }
        }

        // 注册表声明了同名语言实例方法、但实参超出声明形参：按语言口径报参数错误，
        // 不能继续回落 CLR 同名方法（如 int.ToString(string) 的格式化重载）。
        if (instanceMethod is null &&
            registry.TryGetDeclaredMaxArgumentCount([obj.GetType(), VMTypeMapper.GetEquivalentLangType(obj.GetType())],
                methodName, out var declaredMaxArgumentCount) &&
            args.Length > declaredMaxArgumentCount)
        {
            throw new ArgumentError(callPosition,
                $"方法 '{methodName}' 期望最多 {declaredMaxArgumentCount} 个参数，实际提供了 {args.Length} 个");
        }

        // 如果没有参数，再尝试作为属性访问
        if (args.Length == 0)
        {
            var objType = obj.GetType();
            var property = objType.GetProperty(methodName);
            if (property != null && property.CanRead)
            {
                return property.GetValue(obj);
            }
        }

        // 原生方法与属性都未命中时，回退到本字节码文件登记的扩展方法。
        var vmExtensionMethod = TryGetVmExtensionMethod(obj.GetType(), methodName);
        if (vmExtensionMethod != null)
        {
            return vmExtensionMethod.ExecuteInVM(obj, args);
        }

        Type? extensionType = null;
        MethodInfo? method = null;
        // Old8Lang 类型已经通过 InstanceMethods 系统处理，不需要在这里处理

        // 如果找到扩展类型，尝试查找扩展方法
        if (extensionType != null)
        {
            var allMethods = extensionType.GetMethods().Where(x => x.Name == methodName).ToArray();
            if (allMethods.Length > 0)
            {
                // 预期参数数量 = 传入参数数量 + 1 (扩展方法的第一个参数是对象本身)
                var expectedParamCount = args.Length + 1;

                // 查找参数数量和类型都匹配的方法
                method = allMethods.FirstOrDefault(x =>
                {
                    var parameters = x.GetParameters();
                    if (parameters.Length != expectedParamCount) return false;

                    // 检查第一个参数（扩展方法的 'this' 参数）类型兼容性
                    if (obj != null && !parameters[0].ParameterType.IsInstanceOfType(obj))
                    {
                        return false;
                    }

                    return true;
                });

                // 如果没找到，查找有可选参数的方法
                if (method == null)
                {
                    method = allMethods.FirstOrDefault(x =>
                    {
                        var parameters = x.GetParameters();
                        if (parameters.Length < expectedParamCount) return false;

                        // 检查除了第一个参数（对象本身）之外，剩余的参数是否都是可选的
                        for (int i = expectedParamCount; i < parameters.Length; i++)
                        {
                            if (!parameters[i].IsOptional && !parameters[i].HasDefaultValue)
                                return false;
                        }

                        return true;
                    });
                }

                // 如果还是没找到，使用第一个方法
                method ??= allMethods[0];
            }
        }

        // 如果没有找到扩展方法，尝试在类型本身上查找实例方法
        if (method == null)
        {
            var objType = obj.GetType();

            // 特殊处理：将 ToStr 映射到 ToString
            var actualMethodName = methodName == "ToStr" ? "ToString" : methodName;

            var allInstanceMethods = objType.GetMethods().Where(x => x.Name == actualMethodName).ToArray();
            if (allInstanceMethods.Length > 0)
            {
                // 实参超出全部同名重载的形参上限：按语言口径报参数错误，
                // 避免回落到 allInstanceMethods[0] 后泄漏宿主 TargetParameterCountException。
                if (!typeof(LangObject).IsAssignableFrom(objType) &&
                    !allInstanceMethods.Any(x => x.GetParameters() is [.., var last] &&
                                                 last.GetCustomAttribute<ParamArrayAttribute>() is not null) &&
                    args.Length > allInstanceMethods.Max(x => x.GetParameters().Length))
                {
                    var declaredMax = allInstanceMethods.Max(x => x.GetParameters().Length);
                    throw new ArgumentError(callPosition,
                        $"方法 '{methodName}' 期望最多 {declaredMax} 个参数，实际提供了 {args.Length} 个");
                }

                // 对于实例方法，预期参数数量 = 传入参数数量
                var expectedParamCount = args.Length;
                method = allInstanceMethods.FirstOrDefault(x => x.GetParameters().Length == expectedParamCount)
                         ?? allInstanceMethods[0];
            }
        }

        // 如果找不到方法，抛出异常（类型名用语言口径，避免泄露 Int32 / List`1 这类 .NET 名）
        if (method == null)
        {
            throw new MethodNotFoundError(new SourcePosition(), methodName, GetValueTypeName(obj));
        }

        // 准备方法调用参数
        var parameters = method.GetParameters();
        var invokeArgs = new List<object?>();

        // 对于静态方法（扩展方法），第一个参数是对象本身
        if (method.IsStatic && parameters.Length > 0)
        {
            invokeArgs.Add(obj);
        }

        // 添加传入的参数，并进行类型转换
        int startIndex = invokeArgs.Count; // 记录参数起始位置
        invokeArgs.AddRange(args);

        // 类型转换：将 C# 原始类型转换为 Old8Lang 类型（如果需要）
        for (int i = startIndex; i < invokeArgs.Count && i < parameters.Length; i++)
        {
            var arg = invokeArgs[i];
            var paramType = parameters[i].ParameterType;

            // 如果参数期望 LangValueType，但传入的是 C# 原始类型，则进行转换
            if (paramType == typeof(LangValueType) || paramType.IsSubclassOf(typeof(LangValueType)))
            {
                if (arg is not LangValueType)
                {
                    invokeArgs[i] = ConvertToLangValueType(arg);
                }
            }
        }

        // 补充缺失的可选参数
        if (invokeArgs.Count < parameters.Length)
        {
            for (int i = invokeArgs.Count; i < parameters.Length; i++)
            {
                if (parameters[i].IsOptional || parameters[i].HasDefaultValue)
                {
                    invokeArgs.Add(parameters[i].DefaultValue);
                }
            }
        }

        // 调用方法
        object? invokeInstance = method.IsStatic ? null : obj;
        try
        {
            return method.Invoke(invokeInstance, [.. invokeArgs]);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            // 反射调用会把被调用方法抛出的异常包装成 TargetInvocationException，
            // 其 Message 只有 "Exception has been thrown by the target of an invocation."，
            // 真实原因在 InnerException 中。宿主绑定校验异常需要转成带调用位置的语言错误，
            // 其余异常直接抛出内部异常（保留原始调用栈与既有语义）。
            var inner = ex.InnerException;
            if (inner is HostArgumentException hostArgumentException)
            {
                throw new ArgumentError(callPosition, hostArgumentException.Message);
            }

            if (inner is HostInvalidOperationException hostInvalidOperationException)
            {
                throw new InvalidOperationError(callPosition, hostInvalidOperationException.Message,
                    hostInvalidOperationException);
            }

            if (inner is not Old8Exception and not VmException and not DivideByZeroException
                and not FormatException and not IndexOutOfRangeException and not NullReferenceException
                and not ArgumentException)
            {
                throw new InvalidOperationError(callPosition, inner.Message, innerException: inner);
            }

            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(inner).Throw();
            throw;
        }
        catch (TargetParameterCountException)
        {
            // 兜底：实参个数与选中的 CLR 重载不符时不得泄漏宿主异常。
            throw new ArgumentError(callPosition,
                $"方法 '{methodName}' 期望最多 {parameters.Length} 个参数，实际提供了 {args.Length} 个");
        }
    }
}
