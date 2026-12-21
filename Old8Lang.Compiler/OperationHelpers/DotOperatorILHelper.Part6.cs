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
    internal static bool TryEmitSpreadConstructorCall(Type classType, Instance node,
        ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        var candidates = CollectSpreadMethodCandidates("init", classType, local, false);
        if (candidates.Count == 0)
            return false;

        var ctor = classType.GetConstructor(Type.EmptyTypes);
        if (ctor is null)
            return false;

        ilGenerator.Emit(OpCodes.Newobj, ctor);
        var receiverLocal = ilGenerator.DeclareLocal(classType);
        ilGenerator.Emit(OpCodes.Stloc, receiverLocal);

        var positionalLocal = ilGenerator.DeclareLocal(typeof(List<object?>));
        ilGenerator.Emit(OpCodes.Newobj, typeof(List<object?>).GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Stloc, positionalLocal);

        var addArgument = typeof(Old8Lang.Execution.CallSpreadRuntime)
            .GetMethod(nameof(Old8Lang.Execution.CallSpreadRuntime.AddArgument))!;
        foreach (var argument in node.Ids)
        {
            ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
            if (argument is SpreadElementExpression spread)
            {
                CompilerVisitor.EmitBoxedArgument(spread.Expression, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
            }
            else
            {
                CompilerVisitor.EmitBoxedArgument(argument, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
            }
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
            if (position.FileName is null)
                ilGenerator.Emit(OpCodes.Ldnull);
            else
                ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
            ilGenerator.Emit(OpCodes.Call, addArgument);
        }

        var namedArgs = node.NamedArgs ?? [];
        var namedNamesLocal = ilGenerator.DeclareLocal(typeof(string[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(string));
        ilGenerator.Emit(OpCodes.Stloc, namedNamesLocal);
        var namedValuesLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, namedValuesLocal);
        for (var i = 0; i < namedArgs.Count; i++)
        {
            ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            ilGenerator.Emit(OpCodes.Ldstr, namedArgs[i].Name);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
            ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            CompilerVisitor.EmitBoxedArgument(namedArgs[i].Value, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var setId = IlSpreadCallRuntime.RegisterSet(candidates.ToArray());
        ilGenerator.Emit(OpCodes.Ldc_I4, setId);
        ilGenerator.Emit(OpCodes.Ldloc, receiverLocal);
        if (classType.IsValueType)
            ilGenerator.Emit(OpCodes.Box, classType);
        ilGenerator.Emit(OpCodes.Ldloc, positionalLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedNamesLocal);
        ilGenerator.Emit(OpCodes.Ldloc, namedValuesLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        if (position.FileName is null)
            ilGenerator.Emit(OpCodes.Ldnull);
        else
            ilGenerator.Emit(OpCodes.Ldstr, position.FileName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlSpreadCallRuntime).GetMethod(nameof(IlSpreadCallRuntime.InvokeInitGuarded))!);
        ilGenerator.Emit(OpCodes.Pop);
        ilGenerator.Emit(OpCodes.Ldloc, receiverLocal);
        ilGenerator.Emit(OpCodes.Call,
            typeof(Old8Lang.Execution.ObjectInitializerRuntime).GetMethod(
                nameof(Old8Lang.Execution.ObjectInitializerRuntime.ValidateRequired))!);
        ilGenerator.Emit(OpCodes.Pop);
        ilGenerator.Emit(OpCodes.Ldloc, receiverLocal);
        return true;
    }

    private static List<IlSpreadCallRuntime.Candidate> CollectSpreadMethodCandidates(
        string methodName, Type? leftType, LocalManager local, bool isStaticCall)
    {
        var candidates = new List<IlSpreadCallRuntime.Candidate>();

        if (leftType is TypeBuilder buildingType)
        {
            Type? current = buildingType;
            while (current is TypeBuilder currentBuilder)
            {
                if (local.BuildingClassMethods.TryGetValue(currentBuilder, out var pendingMethods))
                {
                    foreach (var pending in pendingMethods)
                    {
                        if (pending.Name != methodName || pending.IsStatic != isStaticCall)
                            continue;
                        AddPendingCandidate(candidates, pending, currentBuilder, local);
                    }
                }
                current = currentBuilder.BaseType;
            }

            if (current is not null && current != typeof(object))
                AddCompletedMethodCandidates(candidates, current, methodName, local, isStaticCall);
            return candidates;
        }

        if (leftType is not null && leftType != typeof(object))
            AddCompletedMethodCandidates(candidates, leftType, methodName, local, isStaticCall);
        return candidates;
    }

    private static void AddPendingCandidate(List<IlSpreadCallRuntime.Candidate> candidates, PendingClassMethod pending,
        TypeBuilder declaringType, LocalManager local)
    {
        var paramCount = pending.ParameterTypes.Length;
        var hasDefault = new bool[paramCount];
        var defaults = new object?[paramCount];
        if (local.TryGetClassMethodDefaults(declaringType, pending.Name, paramCount, out var defaultExpressions))
        {
            for (var i = 0; i < paramCount; i++)
            {
                var expression = defaultExpressions[i];
                if (expression is null)
                    continue;
                if (!CompilerVisitor.TryEvaluateSpreadDefault(expression, out var value))
                    throw new InvalidOperationError(
                        new SourcePosition(), $"IL 模式实参展开暂不支持非常量默认参数 '{pending.ParameterNames[i]}'");
                hasDefault[i] = true;
                defaults[i] = value;
            }
        }

        candidates.Add(new IlSpreadCallRuntime.Candidate(
            pending.Name, pending.ParameterTypes, pending.ParameterNames, hasDefault, defaults,
            FindParamsIndex(pending.ParameterTypes), pending.IsStatic, null, declaringType, pending.ReturnType));
    }

    private static void AddCompletedMethodCandidates(List<IlSpreadCallRuntime.Candidate> candidates, Type type,
        string methodName, LocalManager local, bool isStaticCall)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                   BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
        foreach (var method in type.GetMethods(flags))
        {
            if (method.Name != methodName || method.IsStatic != isStaticCall)
                continue;
            var parameters = method.GetParameters();
            if (parameters.Any(parameter => parameter.ParameterType.IsByRef))
                continue;

            var parameterTypes = parameters.Select(parameter => parameter.ParameterType).ToArray();
            var parameterNames = parameters.Select((parameter, index) =>
                string.IsNullOrEmpty(parameter.Name) ? $"arg{index}" : parameter.Name!).ToArray();
            var hasDefault = new bool[parameters.Length];
            var defaults = new object?[parameters.Length];
            if (local.TryGetClassMethodDefaults(type, methodName, parameters.Length, out var defaultExpressions))
            {
                for (var i = 0; i < parameters.Length; i++)
                {
                    var expression = defaultExpressions[i];
                    if (expression is null)
                        continue;
                    if (!CompilerVisitor.TryEvaluateSpreadDefault(expression, out var value))
                        throw new InvalidOperationError(
                            new SourcePosition(), $"IL 模式实参展开暂不支持非常量默认参数 '{parameterNames[i]}'");
                    hasDefault[i] = true;
                    defaults[i] = value;
                }
            }

            candidates.Add(new IlSpreadCallRuntime.Candidate(
                methodName, parameterTypes, parameterNames, hasDefault, defaults,
                FindParamsIndex(parameterTypes), method.IsStatic, method, type, method.ReturnType));
        }
    }

    private static int FindParamsIndex(Type[] parameterTypes)
    {
        for (var i = 0; i < parameterTypes.Length; i++)
        {
            if (parameterTypes[i].GetCustomAttribute<ParamArrayAttribute>() is not null)
                return i;
        }
        return -1;
    }

    internal static Type GenerateRegularInstanceMethodCall(
        LangExpression? left,
        Instance instance,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Operation operation)
    {
        // 历史语言用法允许 number.Sqrt()；CLR 只提供 Math.Sqrt(double)。
        if (instance.Id.IdName == "Sqrt" && instance.Ids.Count == 0 &&
            leftType is not null && IsNumericType(leftType))
        {
            left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            if (leftType != typeof(double))
            {
                ilGenerator.Emit(OpCodes.Conv_R8);
            }

            // 与 Math.Sqrt(...) 同一语义：负数抛「平方根函数的参数必须是非负数」，
            // 不能直接 Math.Sqrt 返回 NaN。
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlNumericHelper).GetMethod(nameof(IlNumericHelper.Sqrt))!);
            return typeof(double);
        }

        // 集合索引和未标注的类字段在 IL 中可能只能得到 object。
        // 这时不能在编译期用 object 查找成员；保留接收者和实参，在运行期按实际 CLR 类型分派。
        if (leftType == typeof(object))
        {
            return GenerateDynamicObjectMethodCall(left!, instance, ilGenerator, local);
        }

        // 异步生成器/异步序列静态类型（IAsyncEnumerable 等）直接调用异步链方法时，
        // 与解释器/VM 一样按真实接收者走共享原生分派。
        if (leftType is not null &&
            Runtime.AsyncSequenceInstanceRuntime.IsAsyncMethodName(instance.Id.IdName) &&
            IsAsyncSequenceStaticReceiver(leftType))
        {
            return GenerateDynamicObjectMethodCall(left!, instance, ilGenerator, local);
        }

        if (leftType is not null && IsBusinessClassType(leftType) &&
            BusinessErrorRuntime.IsReservedMember(instance.Id.IdName))
        {
            return EmitBusinessErrorMethodCall(left!, instance, ilGenerator, local, operation);
        }

        // 查询绑定变量（join ... into g / select ... into h）统一声明为语言值基类，
        // 分组结果在运行期是 ListLangValue。基类上查不到集合实例方法，
        // 这里按运行期实际值回退到语言层集合的计数语义（与解释器 Count() 一致）。
        if (leftType == typeof(LangValueType) && instance.NamedArgs.Count == 0 &&
            instance.Ids.Count == 0 && instance.Id.IdName == "Count")
        {
            left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(RuntimeLangValueCount))!);
            return typeof(int);
        }

        // 类体内部对自身方法的调用（this.method()）：
        // 优先从 LocalManager 预登记的 MethodBuilder（及已完成的父类方法）直接发射 callvirt/call，
        // 避免反射分派开销；若位于 DynamicMethod 闭包/异步状态机或目标为函数值字段，则安全回退动态分派。
        if (leftType is TypeBuilder buildingType && !buildingType.IsCreated())
        {
            if (TryEmitBuildingClassMethodCall(left!, instance, ilGenerator, local, buildingType, operation,
                    out var directReturnType))
            {
                return directReturnType;
            }

            return GenerateDynamicObjectMethodCall(left!, instance, ilGenerator, local);
        }

        // 原生 List<object> 高频操作（Add / Count / Length / IsEmpty）优先走 IlFastCollectionHelper，
        // 避免 ListAddMethod.EmitNativeListAdd 二次求值并调用 IlValueBridge.Wrap 包装成 LangValueType。
        if (leftType == typeof(List<object>) &&
            instance.NamedArgs.Count == 0 &&
            instance.Id.IdName is "Add" or "add" or "Count" or "Length" or "IsEmpty" &&
            TryEmitFastNativeCollectionHelper(left!, instance, ilGenerator, local, leftType, out var directFastReturnType, skipExpectedReturnCheck: true))
        {
            return directFastReturnType;
        }

        // 首先尝试从实例方法注册表中查找
        // 注意：IL 代码生成不经过解释器的实例方法分派，某些程序（例如只用到 Thread 的
        // 原生 Dot 分派、从没触发过解释器实例方法查找的程序）不会初始化注册表，
        // 这里必须显式确保初始化，否则会查不到任何实例方法。
        var instanceMethod = InstanceMethodTypeResolver.ResolveInstanceMethod(
            leftType!, instance, local, out var mappedType, out var orderedInstanceArgs);

        if (instanceMethod != null)
        {
            // 使用实例方法系统生成 IL；命名参数由声明支持的实现保持源码求值顺序
            if (instance.NamedArgs.Count > 0 &&
                instanceMethod is IIlNamedArgumentSourceOrderInstanceMethod sourceOrderMethod)
            {
                sourceOrderMethod.GenerateIlWithNamedArguments(left!, instance, ilGenerator, local);
            }
            else
            {
                instanceMethod.GenerateIl(left!, orderedInstanceArgs, ilGenerator, local, operation.Position);
            }

            var returnReceiverType = instanceMethod is ExtensionMethodWrapper ? leftType! : mappedType;
            return instanceMethod.GetReturnType(returnReceiverType, orderedInstanceArgs, local);
        }

        // TaskFactory 值对象没有对应的 CLR 类型可反射：除 StartNew 与 LangValueType 通用实例方法
        // 之外的成员名，在解释器/VM 都属于「方法未找到」。这里发射运行期桩，让语言 try/catch
        // 能捕获 METHOD_NOT_FOUND_ERROR，而不是落到 CLR 反射并在编译期中断。
        if (leftType == typeof(TaskFactoryClassLangValue))
        {
            left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Pop);
            ilGenerator.Emit(OpCodes.Ldstr, "TaskFactoryClass");
            ilGenerator.Emit(OpCodes.Ldstr, instance.Id.IdName);
            ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, instance.Position.Column);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowMethodNotFound))!);
            return typeof(object);
        }

        // 注册表里有对应语言方法、但该方法只有解释器实现（未实现 IIlNativeValueInstanceMethod）时，
        // 在运行期桥接回解释器实现，避免原生 List<T> / T[] / Dictionary<K,V> 接收者报「方法未找到」。
        if (leftType is not null &&
            TryEmitIlBridgeInstanceMethodCall(left!, instance, ilGenerator, local, leftType, out var bridgeReturnType))
        {
            return bridgeReturnType;
        }

        // 注册表声明了同名语言实例方法、但实参个数超出声明的形参：编译期按语言口径
        // 报参数错误，不能回落 CLR 同名重载（如 int.ToString(string) 的格式化重载），
        // 否则多余实参会静默生效。错误码与解释器/VM 统一为 ARGUMENT_ERROR。
        var providedArgumentCount = instance.Ids.Count + instance.NamedArgs.Count;
        if (ScopedInstanceMethodResolver.TryGetDeclaredMaxArgumentCount(
                local.Interpreter?.Manager.Extensions, [mappedType], instance.Id.IdName,
                out var declaredMaxArgumentCount) &&
            providedArgumentCount > declaredMaxArgumentCount)
        {
            throw new ArgumentError(operation.Position,
                $"方法 '{instance.Id.IdName}' 期望最多 {declaredMaxArgumentCount} 个参数，实际提供了 {providedArgumentCount} 个");
        }

        // 带命名实参的实例方法调用：按 CLR 方法形参名重排实参后再发射调用。
        if (leftType is not null && instance.NamedArgs is { Count: > 0 })
        {
            return GenerateNamedArgumentInstanceMethodCall(left!, instance, ilGenerator, local, leftType, operation);
        }

        // 如果实例方法注册表中没有找到，继续使用原有的逻辑
        left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var types = new List<Type>();
        foreach (var instanceId in instance.Ids)
        {
            instanceId.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var idType = instanceId.Accept(new TypeInferenceVisitor(local));
            // 不装箱，保持原始类型
            types.Add(idType!);
        }

        // 特殊处理Old8Lang的ToStr()方法
        // ToStr()是Old8Lang的扩展方法，在 IL 模式下将其映射到.NET的ToString()
        if (instance.Id.IdName == "ToStr" && instance.Ids.Count == 0)
        {
            // 调用ToString()方法
            var toStringMethod = typeof(object).GetMethod("ToString", Type.EmptyTypes)!;

            // 如果左侧是值类型，需要先装箱
            if (leftType!.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Box, leftType);
            }

            // 空引用的 ToStr() 与解释器一致返回 "null"，不再抛 NRE。
            var nonNullLabel = ilGenerator.DefineLabel();
            var doneLabel = ilGenerator.DefineLabel();
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Brtrue, nonNullLabel);
            ilGenerator.Emit(OpCodes.Pop);
            ilGenerator.Emit(OpCodes.Ldstr, "null");
            ilGenerator.Emit(OpCodes.Br, doneLabel);
            ilGenerator.MarkLabel(nonNullLabel);
            ilGenerator.Emit(OpCodes.Callvirt, toStringMethod);
            ilGenerator.MarkLabel(doneLabel);
            return typeof(string);
        }

        // 特殊处理Old8Lang的Count()方法
        // Count()在Old8Lang中是方法，但在.NET的List<T>和T[]中是属性
        if (instance.Id.IdName == "Count" && instance.Ids.Count == 0)
        {
            // 如果是泛型集合类型，使用Count属性
            if (leftType!.IsGenericType && leftType.GetGenericTypeDefinition() == typeof(List<>))
            {
                // 获取Count属性
                var countProperty = leftType.GetProperty("Count")!;
                ilGenerator.Emit(OpCodes.Callvirt, countProperty.GetGetMethod()!);
                return typeof(int);
            }

            // 如果是数组类型，使用Length属性
            if (leftType.IsArray)
            {
                // 获取Length属性
                var lengthProperty = leftType.GetProperty("Length")!;
                ilGenerator.Emit(OpCodes.Callvirt, lengthProperty.GetGetMethod()!);
                return typeof(int);
            }

            // 其它实现 ICollection 的集合（字典等）同样用 Count 属性
            if (typeof(ICollection).IsAssignableFrom(leftType) && !leftType.IsValueType)
            {
                var collectionCount = typeof(ICollection).GetProperty(nameof(ICollection.Count))!.GetGetMethod()!;
                ilGenerator.Emit(OpCodes.Callvirt, collectionCount);
                return typeof(int);
            }
        }

        // 特殊处理Old8Lang的Length()方法
        // Length()在Old8Lang中是方法，但在.NET的数组中是属性
        if (instance.Id.IdName == "Length" && instance.Ids.Count == 0)
        {
            // 如果是数组类型，使用Length属性
            if (leftType!.IsArray)
            {
                // 获取Length属性
                var lengthProperty = leftType.GetProperty("Length")!;
                ilGenerator.Emit(OpCodes.Callvirt, lengthProperty.GetGetMethod()!);
                return typeof(int);
            }

            // 如果是泛型集合类型，使用Count属性
            if (leftType.IsGenericType && leftType.GetGenericTypeDefinition() == typeof(List<>))
            {
                // 获取Count属性
                var countProperty = leftType.GetProperty("Count")!;
                ilGenerator.Emit(OpCodes.Callvirt, countProperty.GetGetMethod()!);
                return typeof(int);
            }
        }

        // 尝试查找精确匹配的方法
        // 如果没有找到精确匹配，尝试查找参数数量匹配的方法
        var m = leftType!.GetMethod(instance.Id.IdName, [.. types]) ?? leftType.GetMethods()
            .FirstOrDefault(method =>
                method.Name == instance.Id.IdName &&
                method.GetParameters().Length == instance.Ids.Count);

        // 如果找到了方法，检查参数类型是否需要拆箱
        if (m != null)
        {
            var parameters = m.GetParameters();
            // 如果参数类型不匹配（例如栈上是 object，但方法期望 int），需要进行类型转换
            for (int i = 0; i < parameters.Length && i < types.Count; i++)
            {
                var paramType = parameters[i].ParameterType;
                var stackType = types[i];

                // 如果栈上是 object，但方法期望值类型，需要拆箱
                if (stackType == typeof(object) && paramType.IsValueType)
                {
                    // 需要重新生成参数加载代码，这次不装箱
                    // 但这很复杂，因为参数已经在栈上了
                    // 暂时跳过这个优化
                }
            }
        }

        if (m is null)
        {
            // 同名 CLR 实例方法存在、但没有形参个数匹配的重载：按语言口径报参数错误。
            // 否则多余实参要么被首个重载静默截断，要么被当作「方法未找到」的宿主异常。
            // 用户类（LangObject 子类）保持原有「方法未找到」口径，不受内置值的影响。
            if (instance.NamedArgs.Count == 0 && !typeof(LangObject).IsAssignableFrom(leftType!))
            {
                var sameNameMethods = leftType!.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                    .Where(candidate => candidate.Name == instance.Id.IdName)
                    .ToArray();
                if (sameNameMethods.Length > 0 &&
                    !sameNameMethods.Any(candidate => candidate.GetParameters() is [.., var last] &&
                                                      last.GetCustomAttribute<ParamArrayAttribute>() is not null) &&
                    instance.Ids.Count > sameNameMethods.Max(candidate => candidate.GetParameters().Length))
                {
                    var maxDeclared = sameNameMethods.Max(candidate => candidate.GetParameters().Length);
                    throw new ArgumentError(operation.Position,
                        $"方法 '{instance.Id.IdName}' 期望最多 {maxDeclared} 个参数，实际提供了 {instance.Ids.Count} 个");
                }
            }

            // 省略了带默认值的尾部实参：按登记表补全（接收者与已提供实参已在栈上）。
            if (instance.NamedArgs.Count == 0)
            {
                var defaultResolution = ResolveCallWithDefaults(leftType!, instance, local, isStatic: false);
                if (defaultResolution is not null)
                {
                    var (defaultMethod, defaultArguments, _) = defaultResolution.Value;
                    for (var i = instance.Ids.Count; i < defaultArguments.Length; i++)
                    {
                        defaultArguments[i].Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                        types.Add(defaultArguments[i].Accept(new TypeInferenceVisitor(local)) ?? typeof(object));
                    }

                    m = defaultMethod;
                }
            }

            // 尝试查找扩展方法
            Type? extensionType = null;

            if (extensionType != null)
            {
                // 扩展方法的第一个参数是 this 参数（实例本身）
                // 对于泛型类型，需要使用扩展方法期望的类型
                Type firstParamType = leftType;

                // 如果是 List<T>，转换为 List<object?>
                if (leftType.IsGenericType && leftType.GetGenericTypeDefinition() == typeof(List<>))
                {
                    firstParamType = typeof(List<object?>);
                }
                // 如果是 Dictionary<TKey, TValue>，转换为 Dictionary<object, object?>
                else if (leftType.IsGenericType && leftType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
                {
                    firstParamType = typeof(Dictionary<object, object?>);
                }
                // 如果是 ValueTuple，使用 ITuple
                else if (leftType.FullName?.StartsWith("System.ValueTuple") == true)
                {
                    firstParamType = typeof(System.Runtime.CompilerServices.ITuple);
                }

                var extensionTypes = new Type[types.Count + 1];
                extensionTypes[0] = firstParamType;
                types.CopyTo(extensionTypes, 1);

                // 查找精确匹配的扩展方法
                // 如果没有找到精确匹配，尝试查找参数数量匹配的扩展方法
                m = extensionType.GetMethod(instance.Id.IdName, extensionTypes) ?? extensionType.GetMethods()
                    .FirstOrDefault(method =>
                        method.Name == instance.Id.IdName &&
                        method.GetParameters().Length == instance.Ids.Count + 1); // +1 因为扩展方法有 this 参数

                // 如果找到了扩展方法，且左操作数是值类型但扩展方法期望引用类型（如接口），需要装箱
                if (m != null && leftType.IsValueType && !m.GetParameters()[0].ParameterType.IsValueType)
                {
                    // 我们需要装箱 'left'，它在栈的深处，参数之下。
                    // 保存参数
                    var argLocals = new LocalBuilder[types.Count];
                    for (int i = types.Count - 1; i >= 0; i--)
                    {
                        argLocals[i] = ilGenerator.DeclareLocal(types[i]);
                        ilGenerator.Emit(OpCodes.Stloc, argLocals[i]);
                    }

                    // 装箱 left
                    ilGenerator.Emit(OpCodes.Box, leftType);

                    // 恢复参数
                    for (int i = 0; i < types.Count; i++)
                    {
                        ilGenerator.Emit(OpCodes.Ldloc, argLocals[i]);
                    }
                }
            }

            if (m is null)
            {
                // 函数值字段当方法调用（如 `this.validator(x)` 或 `obj.callback(x)`，常见于泛型类特化或 object/function 字段）
                var callableField = leftType.GetField(
                    instance.Id.IdName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (callableField is not null &&
                    (callableField.FieldType == typeof(object) ||
                     typeof(Delegate).IsAssignableFrom(callableField.FieldType) ||
                     typeof(FuncLangValue).IsAssignableFrom(callableField.FieldType) ||
                     typeof(AsyncFuncLangValue).IsAssignableFrom(callableField.FieldType)))
                {
                    // 当前栈：[left, arg0, arg1, ..., argN-1]
                    var argLocals = new LocalBuilder[types.Count];
                    for (int i = types.Count - 1; i >= 0; i--)
                    {
                        argLocals[i] = ilGenerator.DeclareLocal(types[i]);
                        ilGenerator.Emit(OpCodes.Stloc, argLocals[i]);
                    }

                    ilGenerator.Emit(OpCodes.Ldfld, callableField);
                    if (callableField.FieldType.IsValueType)
                    {
                        ilGenerator.Emit(OpCodes.Box, callableField.FieldType);
                    }

                    ilGenerator.Emit(OpCodes.Ldc_I4, types.Count);
                    ilGenerator.Emit(OpCodes.Newarr, typeof(object));
                    for (int i = 0; i < types.Count; i++)
                    {
                        ilGenerator.Emit(OpCodes.Dup);
                        ilGenerator.Emit(OpCodes.Ldc_I4, i);
                        ilGenerator.Emit(OpCodes.Ldloc, argLocals[i]);
                        if (types[i].IsValueType)
                        {
                            ilGenerator.Emit(OpCodes.Box, types[i]);
                        }
                        ilGenerator.Emit(OpCodes.Stelem_Ref);
                    }

                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.InvokeFunctionValue))!);
                    return typeof(object);
                }

                // 语言类实例缺少方法：报 METHOD_NOT_FOUND_ERROR，与解释器/虚拟机同一错误码。
                if (typeof(LangObject).IsAssignableFrom(leftType))
                {
                    throw new MethodNotFoundError(operation, instance.Id.IdName, leftType.Name);
                }

                // 方法未找到，抛出异常
                throw new InvalidOperationError(operation, $"方法 '{instance.Id.IdName}' 未找到",
                    $"无法在类型 '{leftType.Name}' 中找到方法 '{instance.Id.IdName}'，参数类型为: {string.Join(", ", types.Select(t => t.Name))}");
            }
        }

        // 实参在查找方法前已按「原始类型」压栈，但形参可能是 object（未标注类型的参数）
        // 或更窄的数值类型。直接 callvirt 会生成无效 IL（把未装箱的 int 当 object 传），
        // 因此需要时把实参落到局部变量，再按形参类型重新加载。
        EmitInstanceArgumentConversions(ilGenerator, m, types);

        // 对于实例方法使用 Callvirt，对于静态方法（包括扩展方法）使用 Call
        ilGenerator.Emit(m.IsStatic ? OpCodes.Call : OpCodes.Callvirt, m);

        return m.ReturnType;
    }

} 
