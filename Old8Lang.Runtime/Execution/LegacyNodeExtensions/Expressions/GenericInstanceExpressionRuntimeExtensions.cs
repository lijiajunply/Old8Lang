using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Specialization;
using Old8Lang.AST.Visitor;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Expression;
/// <summary>
/// GenericInstanceExpression 的执行/编译辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
internal static class GenericInstanceExpressionRuntimeExtensions
{
    /// <summary>
    /// 发射泛型显式类型实参与实参的运行期校验：不匹配时抛语言级 TYPE_ERROR，
    /// 由调用处 try/catch 捕获（与解释器/虚拟机一致）。返回是否存在静态不匹配。
    /// </summary>
    private static bool EmitGenericArgumentValidation(
        ILGenerator ilGenerator,
        GenericInstanceExpression node,
        List<LangId>? parameterIds,
        Dictionary<string, Type> typeMapping,
        GenericTypeResolver resolver,
        Type[] argumentTypes,
        LocalBuilder[] argumentLocals)
    {
        _ = argumentLocals;
        if (parameterIds is not { } declaredParameters || argumentTypes.Length == 0)
            return false;

        var hasMismatch = false;
        var count = Math.Min(declaredParameters.Count, argumentTypes.Length);
        for (var i = 0; i < count; i++)
        {
            var annotation = declaredParameters[i].AssumptionType;
            if (string.IsNullOrWhiteSpace(annotation))
                continue;

            var trimmed = annotation.Trim();
            var isNullable = trimmed.EndsWith('?');
            var baseName = isNullable ? trimmed[..^1].Trim() : trimmed;
            var expected = typeMapping.TryGetValue(baseName, out var mapped)
                ? mapped
                : resolver.ResolveType(baseName);
            var actual = argumentTypes[i];

            // 编译期无法确定的类型（object / void / 未知引用）交给运行期检查。
            if (expected == typeof(object) || expected == typeof(void))
                continue;

            if (actual == typeof(object) || expected.IsAssignableFrom(actual))
                continue;

            // 可空引用类型的空值在 IL 中以 object 表示，保持既有宽松兼容。
            if (isNullable && !expected.IsValueType)
                continue;

            // 数值拓宽与解释器一致：int/char 可传给 double，char 可传给 int。
            if (actual == typeof(int) && expected == typeof(double))
                continue;

            if (actual == typeof(char) && (expected == typeof(int) || expected == typeof(double)))
                continue;

            hasMismatch = true;
            ilGenerator.Emit(OpCodes.Ldstr, GenericArgumentTypeName(expected));
            ilGenerator.Emit(OpCodes.Ldstr, GenericArgumentTypeName(actual));
            ilGenerator.Emit(OpCodes.Ldstr, declaredParameters[i].IdName);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Column);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowParameterMismatchAt))!);
            ilGenerator.Emit(OpCodes.Pop);
        }

        return hasMismatch;
    }

    private static void EmitDefaultValue(ILGenerator ilGenerator, Type type)
    {
        if (type == typeof(void))
            return;
        if (!type.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Ldnull);
            return;
        }

        var temp = ilGenerator.DeclareLocal(type);
        ilGenerator.Emit(OpCodes.Ldloca, temp);
        ilGenerator.Emit(OpCodes.Initobj, type);
        ilGenerator.Emit(OpCodes.Ldloc, temp);
    }

    private static string GenericArgumentTypeName(Type type)
    {
        // 容器类型用解释器的叫法，便于三模式错误信息对齐。
        if (type == typeof(object[])) return "array";
        if (type == typeof(List<object>)) return "list";
        if (type == typeof(Dictionary<object, object>)) return "dict";
        return IlTypeErrors.TypeName(type);
    }

    /// <summary>
    /// 按 init 形参类型转换已压栈的实参（栈上接收者在最下面）。
    /// </summary>
    private static void EmitInitArgumentConversions(
        ILGenerator ilGenerator,
        MethodInfo initMethod,
        Type[] argumentTypes,
        Type[]? explicitParameterTypes = null)
    {
        Type[] parameterTypes;
        if (explicitParameterTypes is not null)
        {
            parameterTypes = explicitParameterTypes;
        }
        else
        {
            try
            {
                parameterTypes = [.. initMethod.GetParameters().Select(p => p.ParameterType)];
            }
            catch (NotSupportedException)
            {
                // 未 CreateType 的 MethodBuilder 无法枚举形参，调用方应传显式类型。
                return;
            }
        }

        if (parameterTypes.Length != argumentTypes.Length) return;

        var needed = false;
        for (var i = 0; i < parameterTypes.Length; i++)
        {
            if (NeedInitConversion(argumentTypes[i], parameterTypes[i])) needed = true;
        }

        if (!needed) return;

        var locals = new LocalBuilder[argumentTypes.Length];
        for (var i = argumentTypes.Length - 1; i >= 0; i--)
        {
            locals[i] = ilGenerator.DeclareLocal(argumentTypes[i]);
            ilGenerator.Emit(OpCodes.Stloc, locals[i]);
        }

        for (var i = 0; i < argumentTypes.Length; i++)
        {
            ilGenerator.Emit(OpCodes.Ldloc, locals[i]);
            EmitInitArgumentConversion(ilGenerator, argumentTypes[i], parameterTypes[i]);
        }
    }

    private static void EmitInitArgumentConversion(ILGenerator ilGenerator, Type from, Type to)
    {
        if (from == to) return;

        if (to == typeof(object))
        {
            if (from.IsValueType) ilGenerator.Emit(OpCodes.Box, from);
        }
        else if (to.IsValueType)
        {
            if (from == typeof(object))
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, to);
            }
            else if (IsNumericInitType(from) && IsNumericInitType(to))
            {
                ilGenerator.Emit(to == typeof(double) ? OpCodes.Conv_R8 :
                    to == typeof(float) ? OpCodes.Conv_R4 :
                    to == typeof(long) ? OpCodes.Conv_I8 : OpCodes.Conv_I4);
            }
        }
        else if (!to.IsValueType && !to.IsAssignableFrom(from))
        {
            // 实参静态类型更宽（例如 object 槽承载的泛型实例）传给具体引用类型形参。
            ilGenerator.Emit(OpCodes.Castclass, to);
        }
    }

    private static bool NeedInitConversion(Type from, Type to)
    {
        if (from == to) return false;
        if (to == typeof(object)) return from.IsValueType;
        if (to.IsValueType) return from == typeof(object) || IsNumericInitType(from) || IsNumericInitType(to);
        return !to.IsValueType && !to.IsAssignableFrom(from);
    }

    private static bool IsNumericInitType(Type type) =>
        type == typeof(int) || type == typeof(long) || type == typeof(short) || type == typeof(byte) ||
        type == typeof(double) || type == typeof(float);
    extension(GenericInstanceExpression node)
    {
        /// <summary>
        /// 将 ParsedTypeAnnotation 转换为 ITypeInfo
        /// </summary>
        internal ITypeInfo? ConvertParsedTypeToTypeInfo(ParsedTypeAnnotation parsedType, TypeAnnotationManager typeAnnotationManager, VariateManager manager)
        {
            // 可空类型、联合类型、交叉类型保留完整的类型名称字符串。
            // 类型推断阶段使用 NullableTypeInfo / UnionTypeInfo 表达语义；交叉类型暂无专用类型信息。
            if (parsedType.IsNullable || parsedType.IsUnion || parsedType.IsIntersection)
            {
                // 使用完整的类型名称（包括可空标记、联合、交叉等）
                var fullTypeName = parsedType.GetFullName();
                // 尝试从 TypeFamily 获取
                var existingType = typeAnnotationManager.GetTypeFamily().GetType(fullTypeName);
                if (existingType != null)
                {
                    return existingType;
                }
                // 如果不存在，创建一个 PrimitiveTypeInfo 作为占位符
                // 这样可以保留类型名称信息，供后续使用
                return new PrimitiveTypeInfo(fullTypeName);
            }

            // 处理泛型类型
            if (parsedType is { IsGeneric: true, GenericArguments: not null })
            {
                var baseType = typeAnnotationManager.GetTypeFamily().GetType(parsedType.BaseType);
                if (baseType is GenericTypeInfo genericType)
                {
                    var typeArgs = new Dictionary<string, ITypeInfo>();
                    for (int i = 0; i < parsedType.GenericArguments.Count && i < genericType.TypeParameters.Count; i++)
                    {
                        var paramName = genericType.TypeParameters[i];
                        var argType = node.ConvertParsedTypeToTypeInfo(parsedType.GenericArguments[i], typeAnnotationManager, manager);
                        if (argType != null)
                        {
                            typeArgs[paramName] = argType;
                        }
                    }
                    return genericType.Instantiate(typeArgs);
                }
            }

            // 优先从当前泛型上下文（泛型函数 / 泛型类方法）解析类型参数
            if (manager.CurrentFunctionTypeArgumentMapping is { Count: > 0 } currentMapping &&
                currentMapping.TryGetValue(parsedType.BaseType, out var mappedTypeInfo))
            {
                return mappedTypeInfo;
            }

            // 处理基本类型
            var typeInfo = typeAnnotationManager.GetTypeFamily().GetType(parsedType.BaseType);
            if (typeInfo != null)
            {
                return typeInfo;
            }

            // 尝试从 manager 中获取用户定义的类
            var value = manager.GetAny(new LangId(parsedType.BaseType));
            if (value is TypeTemplate tt)
            {
                // 创建 ClassTypeInfo 代理
                return new ClassTypeInfo(
                    tt.ClassName,
                    baseType: null, // 暂时为 null，因为需要递归解析父类
                    interfaceNames: tt.ImplementsNames
                );
            }

            return null;
        }

        /// <summary>
        /// 创建类型参数映射
        /// </summary>
        internal Dictionary<string, Type> CreateTypeMapping(List<GenericParameter>? genericParameters, LocalManager local)
        {
            var typeMapping = new Dictionary<string, Type>();
            var resolver = local.CurrentGenericTypeResolver ??
                           new GenericTypeResolver(new Dictionary<string, Type>(), local, local.Interpreter);

            if (genericParameters is not null)
            {
                for (int i = 0; i < Math.Min(node.TypeArguments.Count, genericParameters.Count); i++)
                {
                    var genericParamName = genericParameters[i].Name;
                    var typeArgumentName = node.TypeArguments[i];
                    var type = resolver.ResolveType(typeArgumentName) ?? typeof(object);
                    typeMapping[genericParamName] = type;
                }
            }
            else
            {
                // 如果没有泛型参数信息，使用默认映射
                for (int i = 0; i < node.TypeArguments.Count; i++)
                {
                    var typeArgumentName = node.TypeArguments[i];
                    var type = resolver.ResolveType(typeArgumentName) ?? typeof(object);
                    var genericParamName = $"T{i + 1}";
                    typeMapping[genericParamName] = type;
                }
            }

            return typeMapping;
        }

        /// <summary>
        /// 处理泛型函数调用
        /// </summary>
        internal void HandleGenericFunctionCall(ILGenerator ilGenerator, LocalManager local, string funcName)
        {
            // 获取泛型函数定义
            var genericFunc = local.GenericFunctions[funcName];

            // 创建类型参数映射，并保留显式类型实参的源类型名（避免 list<User>/list<int> 特化冲突）
            var typeMapping = node.CreateTypeMapping(genericFunc.GenericParameters, local);
            var contextResolver = local.CurrentGenericTypeResolver;
            var sourceTypeNames = new Dictionary<string, string>(StringComparer.Ordinal);
            if (genericFunc.GenericParameters is not null)
            {
                var count = Math.Min(node.TypeArguments.Count, genericFunc.GenericParameters.Count);
                for (var i = 0; i < count; i++)
                {
                    var typeArgument = node.TypeArguments[i].Trim();
                    sourceTypeNames[genericFunc.GenericParameters[i].Name] = contextResolver is not null
                        ? contextResolver.ResolveSourceTypeName(typeArgument)
                        : typeArgument;
                }
            }

            // 构建特化键
            // 使用 GenericTypeResolver 来解析类型名称，获取正确的 Type.Name
            var resolver = new GenericTypeResolver(typeMapping, local, local.Interpreter, sourceTypeNames);
            var typeArgNames = node.TypeArguments
                .Select((t, i) => genericFunc.GenericParameters is not null && i < genericFunc.GenericParameters.Count &&
                                  sourceTypeNames.TryGetValue(genericFunc.GenericParameters[i].Name, out var sourceName)
                    ? sourceName
                    : resolver.ResolveType(t)?.Name ?? "Object")
                .ToArray();
            var specializationKey = CompilerIlSpecialization.BuildSpecializationKey(funcName, typeArgNames);

            // 检查是否已经存在特化方法
            if (!local.GenericSpecializations.TryGetValue(specializationKey, out var specializedMethod))
            {
                // 创建新的特化方法
                specializedMethod = CompilerIlSpecialization.CreateSpecialization(
                    genericFunc, typeMapping, local, sourceTypeNames);
            }

            LocalBuilder? moduleBridgeDelegate;
            MethodInfo? moduleBridgeInvoke = null;

            // 生成所有调用参数的IL代码（记录类型，供按形参转换）
            var argumentTypes = Array.Empty<Type>();
            var argumentLocals = Array.Empty<LocalBuilder>();
            if (node.CallArguments is not null)
            {
                IReadOnlyDictionary<string, ITypeInfo>? explicitTypeArguments = null;
                if (sourceTypeNames.Count > 0)
                {
                    explicitTypeArguments = sourceTypeNames.ToDictionary(
                        pair => pair.Key,
                        pair => (ITypeInfo)new PrimitiveTypeInfo(pair.Value),
                        StringComparer.Ordinal);
                }

                argumentTypes = new Type[node.CallArguments.Count];
                argumentLocals = new LocalBuilder[node.CallArguments.Count];
                for (var i = 0; i < node.CallArguments.Count; i++)
                {
                    var arg = node.CallArguments[i];
                    List<ITypeInfo?>? expectedLambdaParamTypes = null;
                    if (arg is FuncLangValue or LambdaExpression &&
                        genericFunc.Ids is not null && i < genericFunc.Ids.Count)
                    {
                        var resolvedNames = GenericTypeInference.ResolveFunctionParameterTypes(
                            genericFunc.Ids[i].AssumptionType, explicitTypeArguments);
                        if (resolvedNames is not null)
                        {
                            expectedLambdaParamTypes = [.. resolvedNames.Select(name => (ITypeInfo?)new PrimitiveTypeInfo(name))];
                        }
                    }

                    if (expectedLambdaParamTypes is not null)
                    {
                        local.ExpectedLambdaParamTypeInfos.Push(expectedLambdaParamTypes);
                    }

                    try
                    {
                        arg.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                    }
                    finally
                    {
                        if (expectedLambdaParamTypes is not null)
                        {
                            local.ExpectedLambdaParamTypeInfos.Pop();
                        }
                    }

                    argumentTypes[i] = arg.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    argumentLocals[i] = ilGenerator.DeclareLocal(argumentTypes[i]);
                    ilGenerator.Emit(OpCodes.Stloc, argumentLocals[i]);
                }
            }

            // 显式类型实参与实参不匹配：发射可被 try/catch 捕获的运行期 TYPE_ERROR，
            // 保持解释器/VM 一致的动态错误语义，也不让无效类型进入特化调用栈。
            var hasGenericArgumentMismatch = EmitGenericArgumentValidation(ilGenerator, node, genericFunc.Ids,
                typeMapping, resolver, argumentTypes, argumentLocals);
            if (hasGenericArgumentMismatch)
            {
                EmitDefaultValue(ilGenerator, specializedMethod.ReturnType);
                return;
            }

            // 类方法体是动态程序集模块里的 MethodBuilder，ILGenerator 无法为另一模块的
            // DynamicMethod 特化导入 Call 令牌（"Unable to import a global method or field
            // from a different module"）。先把同签名委托压到栈底，实参照常加载，最后 Invoke。
            // 委托经 RuntimeConstantRegistry 在运行期取回，生成代码只嵌整数 id。
            if (specializedMethod is DynamicMethod &&
                local.InClassEnv is not null &&
                !local.IsInDynamicMethod &&
                local.AsyncStateMachineGenerator is null)
            {
                var bridgeSignature = specializedMethod.GetParameters()
                    .Select(parameter => parameter.ParameterType)
                    .Concat([specializedMethod.ReturnType])
                    .ToArray();
                if (bridgeSignature.Length <= 17 &&
                    !bridgeSignature.Any(static type => type.IsByRef || type.IsPointer))
                {
                    var bridgeDelegateType = System.Linq.Expressions.Expression.GetDelegateType(bridgeSignature);
                    var bridgeId = RuntimeConstantRegistry.Register(
                        specializedMethod.CreateDelegate(bridgeDelegateType));
                    moduleBridgeDelegate = ilGenerator.DeclareLocal(bridgeDelegateType);
                    ilGenerator.Emit(OpCodes.Ldc_I4, bridgeId);
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(RuntimeConstantRegistry)
                            .GetMethod(nameof(RuntimeConstantRegistry.Get))!);
                    ilGenerator.Emit(OpCodes.Castclass, bridgeDelegateType);
                    ilGenerator.Emit(OpCodes.Stloc, moduleBridgeDelegate);
                    ilGenerator.Emit(OpCodes.Ldloc, moduleBridgeDelegate);
                    moduleBridgeInvoke = bridgeDelegateType.GetMethod("Invoke");
                }
            }

            // 从局部变量恢复实参，供按形参转换与调用。
            foreach (var localBuilder in argumentLocals)
                ilGenerator.Emit(OpCodes.Ldloc, localBuilder);

            // 特化方法的形参可能比实参宽（例如 `T?` 解析成 object，而实参是原生 int），
            // 不转换会生成无效 IL。
            EmitInitArgumentConversions(ilGenerator, specializedMethod, argumentTypes);

            // 调用特化方法：类方法体经委托桥接，其余作用域保持直调。
            if (moduleBridgeInvoke is not null)
            {
                ilGenerator.Emit(OpCodes.Callvirt, moduleBridgeInvoke);
            }
            else
            {
                ilGenerator.Emit(OpCodes.Call, specializedMethod);
            }
        }

        /// <summary>
        /// 处理泛型类实例化
        /// </summary>
        internal void HandleGenericClassInstantiation(ILGenerator ilGenerator, LocalManager local, string className)
        {
            // 获取泛型类模板
            var typeTemplate = local.GenericClasses[className];

            // 创建类型参数映射
            var typeMapping = node.CreateTypeMapping(typeTemplate.GenericParameters, local);

            // 创建或获取特化类型
            var specializedType = CompilerIlSpecialization.CreateGenericClassSpecialization(typeTemplate, typeMapping, local);

            // 创建实例
            var constructor = specializedType is TypeBuilder
                ? local.GenericClassConstructors.GetValueOrDefault(specializedType)
                : specializedType.GetConstructor(Type.EmptyTypes);
            if (constructor is null)
            {
                throw new InvalidOperationError(node, $"找不到类 {className} 的无参构造函数");
            }

            ilGenerator.Emit(OpCodes.Newobj, constructor);

            // 如果使用了调用语法（带括号），调用 init 方法（包括无参 init）
            if (node.IsFunctionCall)
            {
                var argCount = node.CallArguments?.Count ?? 0;

                // 先检查是否存在 init 方法；无参调用且类未定义 init 时直接使用无参构造结果
                if (argCount == 0)
                {
                    var zeroArgInit = specializedType is TypeBuilder
                        ? local.GenericClassInitializers.GetValueOrDefault(specializedType)
                        : specializedType.GetMethod("init", Type.EmptyTypes) ?? specializedType.GetMethod("init");

                    if (zeroArgInit is null)
                    {
                        return;
                    }
                }

                var instanceLocal = ilGenerator.DeclareLocal(specializedType);
                ilGenerator.Emit(OpCodes.Stloc, instanceLocal);

                // 先求值实参并存入局部变量，避免参数表达式求值期间持有未配对的守卫或栈操作数。
                var argTypes = new Type[argCount];
                var argLocals = new LocalBuilder[argCount];
                for (int i = 0; i < argCount; i++)
                {
                    var argument = node.CallArguments![i];
                    var argType = argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                    argTypes[i] = argType;
                    argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                    argLocals[i] = ilGenerator.DeclareLocal(argType);
                    ilGenerator.Emit(OpCodes.Stloc, argLocals[i]);
                }

                // 查找 init 方法
                // 尝试查找任何名为 init 的方法（忽略参数类型精确匹配，依赖运行时/CLR检查或后续改进）
                // 这是一个简单的回退策略，更严谨的做法是实现完整的重载解析
                var initMethod = specializedType is TypeBuilder
                    ? local.GenericClassInitializers.GetValueOrDefault(specializedType)
                    : specializedType.GetMethod("init", argTypes) ?? specializedType.GetMethod("init");

                if (initMethod is null)
                {
                    throw new InvalidOperationError(node, $"找不到类 {className} 的匹配 init 方法");
                }

                // init 的形参类型可能比实参宽（例如泛型字段写成 T? 时形参解析成 object，
                // 而实参是原生 int）。不转换会让 JIT 判为无效 IL。
                // TypeBuilder 特化的 MethodBuilder 在 CreateType 前不能 GetParameters，
                // 这里从泛型模板 + 类型映射解析形参类型。
                var initTemplate = typeTemplate.Variates
                    .Select(pair => pair.Value)
                    .OfType<FuncLangValue>()
                    .FirstOrDefault(func => func.Id?.IdName == "init");
                var initResolver = new GenericTypeResolver(typeMapping, local, local.Interpreter);
                Type[]? initParameterTypes;
                if (initTemplate?.Ids is { } initParams)
                {
                    initParameterTypes = initResolver.ResolveParameterTypes(initParams);
                    // 显式类型实参与构造实参不匹配：运行期抛可捕获的 TYPE_ERROR，
                    // 与解释器/VM 的动态语义一致；验证失败时不继续执行 init。
                    if (EmitGenericArgumentValidation(ilGenerator, node, initParams, typeMapping, initResolver,
                            argTypes, argLocals))
                    {
                        EmitDefaultValue(ilGenerator, specializedType);
                        return;
                    }
                }
                else
                {
                    try
                    {
                        initParameterTypes = [.. initMethod.GetParameters().Select(p => p.ParameterType)];
                    }
                    catch (NotSupportedException)
                    {
                        initParameterTypes = null;
                    }
                }

                ilGenerator.Emit(OpCodes.Ldloc, instanceLocal);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Execution.PropertyInitGuard).GetMethod(
                        nameof(Execution.PropertyInitGuard.Begin))!);
                ilGenerator.Emit(OpCodes.Ldloc, instanceLocal);
                for (int i = 0; i < argCount; i++)
                {
                    ilGenerator.Emit(OpCodes.Ldloc, argLocals[i]);
                    if (initParameterTypes is not null && i < initParameterTypes.Length)
                        EmitInitArgumentConversion(ilGenerator, argTypes[i], initParameterTypes[i]);
                }

                ilGenerator.Emit(OpCodes.Callvirt, initMethod);

                // 如果 init 方法有返回值（虽然通常是 void），需要弹出
                if (initMethod.ReturnType != typeof(void))
                {
                    ilGenerator.Emit(OpCodes.Pop);
                }

                ilGenerator.Emit(OpCodes.Ldloc, instanceLocal);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Execution.PropertyInitGuard).GetMethod(
                        nameof(Execution.PropertyInitGuard.End))!);
                ilGenerator.Emit(OpCodes.Ldloc, instanceLocal);
            }
        }
    }
}
