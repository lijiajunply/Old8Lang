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

namespace Old8Lang.AST.Expression.OperationHelpers;

static partial class DotOperatorILHelper
{
    internal static Type GetSyntheticAccessorParameterType(MethodInfo method, Type? owner, LocalManager local)
    {
        if (owner is TypeBuilder tb && local.BuildingClassMethods.TryGetValue(tb, out var pending))
        {
            var entry = pending.FirstOrDefault(m => ReferenceEquals(m.Method, method));
            if (entry is not null && entry.ParameterTypes.Length > 0) return entry.ParameterTypes[0];
        }
        if (method is MethodBuilder) return typeof(object);
        return method.GetParameters().FirstOrDefault()?.ParameterType ?? typeof(object);
    }

    internal static Type GetSyntheticAccessorReturnType(MethodInfo method, Type? owner, LocalManager local)
    {
        if (owner is TypeBuilder tb && local.BuildingClassMethods.TryGetValue(tb, out var pending))
        {
            var entry = pending.FirstOrDefault(m => ReferenceEquals(m.Method, method));
            if (entry is not null) return entry.ReturnType;
        }
        if (method is MethodBuilder) return typeof(void);
        return method.ReturnType;
    }

    internal static void EnsureSyntheticAccessorAccessible(
        MethodInfo method, Type? receiverType, LocalManager local, string memberName, SourcePosition position)
    {
        var isPrivate = method.IsPrivate;
        var isFamily = method.IsFamily || method.IsFamilyOrAssembly;
        if (!isPrivate && !isFamily) return;
        var declaring = receiverType;
        if (local.InClassEnv is not null && declaring is not null && local.InClassEnv == declaring) return;
        if (isFamily && local.InClassEnv is not null && declaring is not null)
        {
            var current = local.InClassEnv.BaseType;
            while (current is not null)
            {
                if (current == declaring) return;
                current = current.BaseType;
            }
        }
        throw new AccessViolationError(position, memberName,
            declaring is null ? "?" : Old8Lang.Runtime.VMReflectionHelper.DescribeTypeName(declaring),
            isPrivate ? "private" : "protected");
    }

    internal static Type GenerateThisMemberAccess(
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        if (right is not LangId rightId)
        {
            new ThisExpression().Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            return local.InClassEnv!;
        }

        // 优先从 FieldVar 中查找字段（支持 TypeBuilder）
        if (local.FieldVar.TryGetValue(rightId.IdName, out var fieldInfo))
        {
            // 找到了字段
        }
        // 如果 FieldVar 中没有，尝试从当前类型或父类中获取
        else if (local.InClassEnv is TypeBuilder classTypeBuilder)
        {
            // 对于 TypeBuilder，尝试从基类中查找字段
            var baseType = classTypeBuilder.BaseType;
            while (baseType is not null && baseType != typeof(object))
            {
                fieldInfo = baseType.GetField(rightId.IdName,
                    BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
                if (fieldInfo is not null) break;
                baseType = baseType.BaseType;
            }
        }
        else
        {
            // 对于已创建的类型，直接获取字段
            fieldInfo = local.InClassEnv!.GetField(rightId.IdName,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
        }

        if (fieldInfo is not null)
        {
            if (fieldInfo.IsStatic)
            {
                ilGenerator.Emit(OpCodes.Ldsfld, fieldInfo);
                return fieldInfo.FieldType;
            }

            new ThisExpression().Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // DynamicMethod 中不能直接引用尚未完成 TypeBuilder 的 FieldBuilder。
            // 捕获 this 的 lambda 在类创建后运行，改由运行期反射读取该字段。
            if (fieldInfo is FieldBuilder && local.TryGetCapturedLocal("this", out _))
            {
                ilGenerator.Emit(OpCodes.Ldstr, rightId.IdName);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(DotOperatorILHelper).GetMethod(nameof(GetDynamicObjectProperty))!);
                if (fieldInfo.FieldType.IsValueType)
                {
                    ilGenerator.Emit(OpCodes.Unbox_Any, fieldInfo.FieldType);
                }
                else if (fieldInfo.FieldType != typeof(object))
                {
                    ilGenerator.Emit(OpCodes.Castclass, fieldInfo.FieldType);
                }

                return fieldInfo.FieldType;
            }

            ilGenerator.Emit(OpCodes.Ldfld, fieldInfo);
            return fieldInfo.FieldType;
        }

        var thisPropGetter = FindSyntheticPropertyAccessor(local.InClassEnv, rightId.IdName, isWrite: false, local, out _);
        if (thisPropGetter is not null)
        {
            EnsureSyntheticAccessorAccessible(thisPropGetter, local.InClassEnv, local, rightId.IdName, rightId.Position);
            new ThisExpression().Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(thisPropGetter.IsStatic || thisPropGetter is System.Reflection.Emit.MethodBuilder ? OpCodes.Call : OpCodes.Callvirt, thisPropGetter);
            return GetSyntheticAccessorReturnType(thisPropGetter, local.InClassEnv, local);
        }

        new ThisExpression().Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 尝试查找属性（仅适用于已创建的类型）
        if (local.InClassEnv is not TypeBuilder)
        {
            var p = local.InClassEnv!.GetProperty(rightId.IdName);
            if (p is not null && p.GetGetMethod() is not null)
            {
                ilGenerator.Emit(OpCodes.Call, p.GetGetMethod()!);
                return p.PropertyType;
            }
        }

        // 如果没有找到字段或属性，返回typeof(object)
        return typeof(object);
    }

    /// <summary>
    /// 解析 <c>GenericClass&lt;T&gt;</c> 这类类型引用对应的「静态外壳」类型。
    /// </summary>
    /// <remarks>
    /// 泛型类的静态成员属于未特化的类本身：IL 在声明泛型类时会为它生成只含静态成员的
    /// 同名类型（见 <c>CompilerVisitor.TryDefineGenericStaticShell</c>），特化类型复用其中的静态字段。
    /// 因此 <c>Holder&lt;int&gt;.count</c> 这类访问要回到外壳类型上找字段。
    /// </remarks>
    internal static Type? TryResolveGenericStaticShell(GenericInstanceExpression node, LocalManager local)
    {
        if (node.BaseExpression is LangId baseId &&
            local.GenericClasses.ContainsKey(baseId.IdName) &&
            local.ClassVar.TryGetValue(baseId.IdName, out var shellType))
        {
            return shellType;
        }

        return null;
    }

    /// <summary>
    /// 生成实例方法调用的IL代码
    /// </summary>
    internal static Type GenerateInstanceMethodCall(
        LangExpression? left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Operation operation)
    {
        if (Old8Lang.Execution.CallSpreadRuntime.HasSpread(instance.Ids))
        {
            var spreadType = TryEmitSpreadInstanceMethodCall(left, instance, ilGenerator, local, leftType, operation);
            if (spreadType is not null)
                return spreadType;
        }

        if (TryResolveModuleQualifiedClass(left, local, out var moduleClassType, out _) &&
            moduleClassType is not null)
        {
            if (TryEmitUserStaticMethodCall(moduleClassType, instance, ilGenerator, local) is { } qualifiedResult)
                return EmitModuleAliasValueType(ilGenerator, qualifiedResult);
        }

        // 静态类命名参数：按统一形参名表（Runtime 的 StaticClassNamedArguments）把
        // 「位置实参 + 命名实参」重排成按形参顺序的位置实参，供下方各分支按序取值。
        if (left is LangId staticClassId && StaticClassNamedArguments.IsStaticClass(staticClassId.IdName))
        {
            instance = StaticClassNamedArguments.ReorderInstance(staticClassId.IdName, instance);
        }

        if (left is LangId { IdName: var timeClass } && TimeValueRuntime.IsStaticClass(timeClass))
        {
            var call = StaticClassNamedArguments.ReorderInstance(timeClass, instance);
            ilGenerator.Emit(OpCodes.Ldstr, timeClass);
            ilGenerator.Emit(OpCodes.Ldstr, call.Id.IdName);
            ilGenerator.Emit(OpCodes.Ldc_I4, call.Ids.Count);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            for (var index = 0; index < call.Ids.Count; index++)
            {
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4, index);
                call.Ids[index].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var argumentType = call.Ids[index].Accept(new TypeInferenceVisitor(local));
                if (argumentType is { IsValueType: true })
                    ilGenerator.Emit(OpCodes.Box, argumentType);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }
            ilGenerator.Emit(OpCodes.Ldc_I4, call.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, call.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, call.Position.FileName ?? string.Empty);
            ilGenerator.Emit(OpCodes.Call,
                typeof(TimeValueRuntime).GetMethod(nameof(TimeValueRuntime.InvokeStaticForIl))!);
            return typeof(object);
        }

        // Task.Factory.StartNew(...)：解释器/虚拟机里 Task.Factory 是 TaskFactory 对象，
        // StartNew 的语义与 Task.Run 一致（在线程池上执行语言函数值）。
        // IL 没有 TaskFactory 值对象：若按 CLR 反射分派会落到 StartNew(Action) 得到无结果的 Task，
        // 后续 .Result 取不到语言值。这里直接按 Task.Run 发射，并按共享形参表重排命名实参。
        if (IsTaskFactoryReceiver(left) && instance.Id.IdName == "StartNew")
        {
            var call = StaticClassNamedArguments.ReorderInstance("Task.Factory", instance);
            if (call.Ids.Count is < 1 or > 2)
            {
                throw new ArgumentError(call.Position,
                    $"StartNew 期望 1-2 个参数,但提供了 {call.Ids.Count} 个");
            }

            // 第二个实参（TaskScheduler）与解释器/虚拟机一致：求值后按类型校验，通过则忽略，
            // 非 TaskScheduler 在运行期抛 TYPE_ERROR（此前 IL 直接丢弃任意类型）。
            for (var i = 1; i < call.Ids.Count; i++)
            {
                EmitTaskSchedulerArgumentCheck(call.Ids[i], ilGenerator, local);
            }

            return GenerateTaskStartNew(new Instance(call.Id, [call.Ids[0]], call.Position),
                ilGenerator, local);
        }

        // TaskFactory 值对象上的 StartNew（f <- Task.Factory; f.StartNew(...)）：
        // 解释器由 TaskFactoryClassLangValue.Dot 承接；IL 没有对应的实例方法表项，
        // 这里与上面的静态链式调用同语义发射（求值接收者保留副作用后丢弃）。
        if (leftType == typeof(TaskFactoryClassLangValue) && instance.Id.IdName == "StartNew")
        {
            var call = StaticClassNamedArguments.ReorderInstance("Task.Factory", instance);
            if (call.Ids.Count is < 1 or > 2)
            {
                throw new ArgumentError(call.Position,
                    $"StartNew 期望 1-2 个参数,但提供了 {call.Ids.Count} 个");
            }

            left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Pop);

            for (var i = 1; i < call.Ids.Count; i++)
            {
                EmitTaskSchedulerArgumentCheck(call.Ids[i], ilGenerator, local);
            }

            return GenerateTaskStartNew(new Instance(call.Id, [call.Ids[0]], call.Position),
                ilGenerator, local);
        }

        // 特殊处理Assert静态方法调用
        if (left is LangId { IdName: "Assert" })
        {
            return AssertIlEmitter.GenerateAssertMethodCall(instance, ilGenerator, local, operation);
        }

        // 特殊处理Task静态方法调用
        if (left is LangId { IdName: "Task" })
        {
            return GenerateTaskStaticMethodCall(instance, ilGenerator, local);
        }

        // TestRunner 的静态方法按语言值分派（接收者是 TestRunnerClassLangValue 单例），
        // 不能走「把类名当 CLR 类型反射」的通用路径，否则运行期报 RuntimeType 找不到方法。
        if (left is LangId { IdName: "TestRunner" })
        {
            return TestRunnerIlEmitter.GenerateTestRunnerStaticMethodCall(instance, ilGenerator, local, operation);
        }

        // 尝试使用StaticClassCompiler处理全局静态类方法调用
        if (left is LangId leftId && StaticClassCompiler.IsSupportedStaticClass(leftId.IdName))
        {
            var methodName = instance.Id.IdName;
            if (StaticClassCompiler.TryCompileStaticMethodCall(
                    leftId.IdName, methodName, instance, ilGenerator, local, out var returnType))
            {
                return returnType!;
            }

            // 如果StaticClassCompiler无法处理这个方法，抛出更有用的错误
            throw new InvalidOperationError(operation, $"方法 '{methodName}' 不支持",
                $"静态类 '{leftId.IdName}' 不支持方法 '{methodName}'。请检查方法名是否正确。");
        }

        // super.method(...) 必须以非虚调用直接绑定到父类实现。若按普通实例方法
        // 进行运行期分派，接收者仍是子类实例，重写的 init/method 会再次进入自身，
        // 例如 Child.init() 中的 super.init() 会无限递归。
        if (left is SuperExpression)
        {
            return GenerateSuperInstanceMethodCall(instance, ilGenerator, local, operation);
        }

        // Lock(value) 在 IL 中保留为 CLR 锁对象；其读取和写入必须经由
        // 原子桥接方法，不能走解释器实例方法注册表。
        if (leftType == typeof(LockedVariableLangValue))
        {
            return GenerateLockedVariableMethodCall(left!, instance, ilGenerator, local, operation);
        }

        // 语言层 GetType() 统一返回语言类型值（等价 TypeOf），不能落到 CLR 的
        // object.GetType()：那会在 IL 模式泄漏 Int32 / List`1 这类宿主类型名。
        if (left is not null && TryEmitLanguageGetTypeCall(left, instance, ilGenerator, local, leftType))
        {
            return typeof(TypeLangValue);
        }

        // 在类定义尚未 CreateType 时，TypeBuilder 无法可靠地枚举当前类正在
        // 构造的方法。对 this 的调用先按签名从父类解析；使用 Callvirt 保留
        // 同签名重写的动态分派，也支持 this.init(...) 和受保护父类方法。
        if (left is ThisExpression or LangId { IdName: "this" } &&
            local.InClassEnv is TypeBuilder buildingType &&
            buildingType.BaseType is { } baseType && baseType != typeof(object))
        {
            var argumentTypes = instance.Ids
                .Select(argument => argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object))
                .ToArray();
            var baseMethod = baseType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(candidate => candidate.Name == instance.Id.IdName)
                .FirstOrDefault(candidate => ParametersMatch(candidate.GetParameters(), argumentTypes));
            if (baseMethod is not null)
            {
                new ThisExpression().Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                foreach (var argument in instance.Ids)
                {
                    argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                }

                ilGenerator.Emit(OpCodes.Callvirt, baseMethod);
                return baseMethod.ReturnType;
            }
        }

        // 用户定义类的静态方法需要直接从类型调用，不能把类名当作局部变量加载。
        // 只对用户类（LangObject 子类）与裸泛型类名尝试：内置值类型的接收者（int/string 等）
        // 若也走这里，会把 object.Equals(object, object) 这类 CLR 静态方法当成
        // 用户静态方法命中，导致 `i.Equals(x, y)` 的多余实参被静默接受。
        // 裸泛型类名的接收者静态类型是 object（默认特化在下方解析），需按类模板名放行。
        if ((left is LangId || left is GenericInstanceExpression { IsFunctionCall: false }) &&
            (IsUserClassReceiver(leftType) || IsBareGenericClassName(left, local)))
        {
            // 泛型类原名作静态接收者（Counter.bump()）：外壳类型只承载静态字段，
            // 其静态方法体在未特化上下文中引用 Counter<T> 会生成无效 IL；可执行的
            // 静态方法只存在于具体特化上。裁决为「默认 object 特化」：全部类型参数
            // 取 object，与解释器（类原名模板）和 VM（默认特化）一样落到共享的静态
            // 存储；不做任何实参类型推断。显式形式 Counter<int>.bump() 不经过这里
            // （左操作数是 GenericInstanceExpression，leftType 已是特化类型）。
            var defaultGenericOwner = left is LangId genericOwner
                ? TryResolveDefaultGenericSpecialization(genericOwner, local, leftType)
                : null;

            if (defaultGenericOwner is not null &&
                TryEmitUserStaticMethodCall(defaultGenericOwner, instance, ilGenerator, local) is { } defaultValueResult)
            {
                return defaultValueResult;
            }

            // 非泛型类的静态方法，或泛型类名解析不到默认特化时，按已解析类型处理。
            if (leftType is not null && leftType != defaultGenericOwner &&
                TryEmitUserStaticMethodCall(leftType, instance, ilGenerator, local) is { } staticResult)
            {
                return staticResult;
            }
        }

        // 普通实例方法调用
        return GenerateRegularInstanceMethodCall(left, instance, ilGenerator, local, leftType, operation);
    }

    /// <summary>
    /// 判断接收者静态类型是否可能承载用户类静态方法（LangObject 子类或类体内的 TypeBuilder）。
    /// </summary>
    private static bool IsUserClassReceiver(Type? receiverType) =>
        receiverType is TypeBuilder || (receiverType is not null && typeof(LangObject).IsAssignableFrom(receiverType));

    /// <summary>
    /// 裸泛型类名（<c>Counter.bump()</c>）的接收者静态类型是 object，
    /// 需按编译器登记的类模板名识别，与内置值类型的同名方法区分开。
    /// </summary>
    private static bool IsBareGenericClassName(LangExpression left, LocalManager local) =>
        left is LangId classId && local.GenericClasses.ContainsKey(classId.IdName);

    /// <summary>
    /// 发射语言层 <c>GetType()</c>：把接收者包装后调用 <see cref="ReflectionHelper.TypeOf"/>，
    /// 返回与全局 <c>TypeOf</c> 相同的语言类型值。
    /// </summary>
    /// <remarks>
    /// 覆盖所有静态类型（基本类型、集合、<c>object</c>、用户类实例），避免落入
    /// CLR <see cref="object.GetType"/> 而泄漏 <c>Int32</c> / <c>List`1</c> 等宿主类型名。
    /// 用户类自己声明了 <c>GetType()</c> 时保留用户方法。
    /// </remarks>
    private static bool TryEmitLanguageGetTypeCall(
        LangExpression left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType)
    {
        if (instance.Id.IdName != "GetType" || instance.Ids.Count != 0 || instance.NamedArgs.Count > 0 ||
            !ShouldEmitLanguageGetType(leftType, local))
        {
            return false;
        }

        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        if (leftType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, leftType);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(ReflectionHelper).GetMethod(nameof(ReflectionHelper.TypeOf))!);
        return true;
    }

    /// <summary>
    /// 判断无参 <c>GetType()</c> 是否按语言语义发射（用户类显式声明同名方法时不拦截）。
    /// </summary>
    private static bool ShouldEmitLanguageGetType(Type? leftType, LocalManager local)
    {
        // 类定义尚未 CreateType：只能查预登记的方法/父类方法。
        // 注意：基类链最终是 LangObject，其 GetMethods() 会带上继承自 System.Object 的
        // GetType；那个 CLR 方法不构成用户声明，不能挡住这里的语言语义。
        if (leftType is TypeBuilder buildingType)
        {
            if (!local.TryResolveBuildingMethod(buildingType, "GetType", 0, null, null,
                    out var pendingMethod, out var completedBaseMethod))
            {
                return true;
            }

            return pendingMethod is null &&
                   (completedBaseMethod is null || completedBaseMethod.DeclaringType == typeof(object));
        }

        if (leftType is not null && typeof(LangObject).IsAssignableFrom(leftType))
        {
            // 排除 System.Object 继承来的 GetType，只保留用户类自身或语言父类的声明。
            return !leftType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance)
                .Any(method => method.Name == "GetType" &&
                               method.GetParameters().Length == 0 &&
                               method.DeclaringType != typeof(object));
        }

        return true;
    }

    /// <summary>
    /// 在给定类型上按「命名实参重排 → 精确签名匹配 → 默认值补全」的顺序解析并发射静态方法调用。
    /// </summary>
    /// <returns>已发射调用时返回返回类型；该类型上不存在匹配的静态方法时返回 null，交由后续分支处理。</returns>
    private static Type? TryEmitUserStaticMethodCall(
        Type ownerType,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local)
    {
        // 类体尚未 CreateType 时无法反射枚举方法（TypeBuilder.GetMethods 抛 NotSupportedException）。
        // 交回 GenerateRegularInstanceMethodCall 的 TypeBuilder 分支，按预登记的 MethodBuilder 发射调用。
        if (ownerType is TypeBuilder tb && !tb.IsCreated())
        {
            return null;
        }

        var staticMethods = ownerType
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(candidate => candidate.Name == instance.Id.IdName)
            .ToArray();

        // 命名实参必须先按形参名重排；普通实参走精确匹配，匹配不到再看默认值登记。
        if (instance.NamedArgs is { Count: > 0 })
        {
            var namedResolution = ResolveCallWithDefaults(ownerType, instance, local, isStatic: true);
            if (namedResolution is not null)
            {
                var (namedMethod, namedArguments, namedTypes) = namedResolution.Value;
                return EmitCheckedStaticMethodCall(
                    namedMethod, namedArguments, namedTypes, ilGenerator, local, instance.Position);
            }
        }

        var argumentTypes = instance.Ids
            .Select(argument => argument.Accept(new TypeInferenceVisitor(local)) ?? typeof(object))
            .ToArray();
        var staticMethod = staticMethods
            .FirstOrDefault(candidate => ParametersMatch(candidate.GetParameters(), argumentTypes));

        // 省略了带默认值的尾部实参：按类定义时的默认值表达式补全。
        if (staticMethod is null && instance.NamedArgs.Count == 0)
        {
            var defaultResolution = ResolveCallWithDefaults(ownerType, instance, local, isStatic: true);
            if (defaultResolution is not null)
            {
                var (defaultMethod, defaultArguments, defaultTypes) = defaultResolution.Value;
                return EmitCheckedStaticMethodCall(
                    defaultMethod, defaultArguments, defaultTypes, ilGenerator, local, instance.Position);
            }
        }

        if (staticMethod is null)
        {
            // 同名同元数的静态方法存在但实参静态类型不匹配：不能回落成实例调用
            // （那会把新构造的接收者留在栈上，生成无效 IL）。改为发射带运行期校验的调用，
            // 让语言层 try/catch 能捕获与其他模式一致的 TYPE_ERROR。
            if (instance.NamedArgs.Count == 0)
            {
                staticMethod = staticMethods
                    .FirstOrDefault(candidate => candidate.GetParameters().Length == instance.Ids.Count);
                if (staticMethod is not null)
                {
                    return EmitCheckedStaticMethodCall(
                        staticMethod, [.. instance.Ids], [.. argumentTypes],
                        ilGenerator, local, instance.Position);
                }
            }

            return null;
        }

        return EmitCheckedStaticMethodCall(
            staticMethod, [.. instance.Ids], [.. argumentTypes], ilGenerator, local, instance.Position);
    }

} 
