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
    /// <summary>
    /// 动态接收者是装箱 <see cref="char"/> 时包装成语言 Char 值，供实例方法表分派；
    /// 其它接收者返回 <c>null</c>，保持原有反射分派路径。
    /// </summary>
    private static LangValueType? WrapDynamicCharReceiver(object? receiver) =>
        receiver is char ? IlValueBridge.Wrap(receiver) : null;

    internal static bool ParametersMatch(ParameterInfo[] parameters, object?[] arguments,
        bool allowNumericWidening = false)
    {
        if (parameters.Length != arguments.Length)
        {
            return false;
        }

        for (var index = 0; index < parameters.Length; index++)
        {
            var argument = arguments[index];
            var parameterType = parameters[index].ParameterType;
            if (argument is null)
            {
                if (parameterType.IsValueType && Nullable.GetUnderlyingType(parameterType) is null)
                {
                    return false;
                }

                continue;
            }

            if (parameterType.IsInstanceOfType(argument))
            {
                continue;
            }

            if (allowNumericWidening && CanWidenNumeric(argument, parameterType))
            {
                continue;
            }

            return false;
        }

        return true;
    }

    private static bool CanWidenNumeric(object argument, Type parameterType)
    {
        var targetType = Nullable.GetUnderlyingType(parameterType) ?? parameterType;
        if (targetType == typeof(double))
        {
            return argument is sbyte or byte or short or ushort or int or uint or long or ulong or float;
        }

        if (targetType == typeof(float))
        {
            return argument is sbyte or byte or short or ushort or int or uint or long or ulong;
        }

        if (targetType == typeof(long))
        {
            return argument is sbyte or byte or short or ushort or int or uint;
        }

        if (targetType == typeof(int))
        {
            return argument is sbyte or byte or short or ushort;
        }

        return false;
    }

    private static object?[] ConvertWidenedArguments(ParameterInfo[] parameters, object?[] arguments)
    {
        var converted = new object?[arguments.Length];
        for (var index = 0; index < arguments.Length; index++)
        {
            var argument = arguments[index];
            var parameterType = parameters[index].ParameterType;
            if (argument is null || parameterType.IsInstanceOfType(argument))
            {
                converted[index] = argument;
                continue;
            }

            var targetType = Nullable.GetUnderlyingType(parameterType) ?? parameterType;
            converted[index] = Convert.ChangeType(argument, targetType, System.Globalization.CultureInfo.InvariantCulture);
        }

        return converted;
    }

    /// <summary>
    /// <c>super.field</c> 读/写前先判父类存在：没有父类时在访问点发射可被语言 catch 的
    /// INVALID_OPERATION_ERROR（与解释器/虚拟机同码同文）。有父类时返回 true，由调用方
    /// 继续按原有字段访问路径发射。
    /// </summary>
    internal static bool EmitSuperFieldParentGuard(
        ILGenerator ilGenerator,
        LocalManager local,
        LangExpression operation,
        SourcePosition position)
    {
        var currentType = local.InClassEnv;
        if (currentType is null)
        {
            throw new InvalidOperationError(operation, "super 只能在具有父类的实例方法中使用");
        }

        var parentType = currentType.BaseType;
        if (parentType is not null && parentType != typeof(object) && parentType != typeof(LangObject))
        {
            return true;
        }

        ilGenerator.Emit(OpCodes.Ldstr, ResolveLanguageClassName(currentType, local));
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowNoParentClass))!);
        return false;
    }

    private static bool IsBusinessClassType(Type? type) =>
        type is not null && (type == typeof(BusinessErrorObject) ||
                             BusinessErrorRuntime.TryGetInfo(type, out _));

    private static SourcePosition ResolveErrorMemberPosition(int line, int column, string? fileName) =>
        line > 0
            ? new SourcePosition(line, column, string.IsNullOrEmpty(fileName) ? null : fileName)
            : IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();

    public static object? ReadBusinessErrorMember(object? receiver, string propertyName,
        int line, int column, string? fileName)
    {
        var position = ResolveErrorMemberPosition(line, column, fileName);
        return LangErrorBridge.ReadMember(receiver, propertyName, position);
    }

    public static object? InvokeBusinessErrorMember(object? receiver, string methodName, object?[] arguments,
        string?[]? namedNames, object?[]? namedValues, int line, int column, string? fileName)
    {
        var position = ResolveErrorMemberPosition(line, column, fileName);
        return LangErrorBridge.InvokeMemberOrThrow(receiver, methodName, arguments, namedNames, namedValues,
            position);
    }

    private static Type EmitBusinessErrorMethodCall(LangExpression left, Instance instance,
        ILGenerator ilGenerator, LocalManager local, Operation operation)
    {
        left.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var receiverType = left.Accept(new TypeInferenceVisitor(local));
        if (receiverType is { IsValueType: true })
            ilGenerator.Emit(OpCodes.Box, receiverType);

        ilGenerator.Emit(OpCodes.Ldstr, instance.Id.IdName);
        ilGenerator.Emit(OpCodes.Ldc_I4, instance.Ids.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var index = 0; index < instance.Ids.Count; index++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            var argument = instance.Ids[index];
            argument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argumentType = argument.Accept(new TypeInferenceVisitor(local));
            if (argumentType is { IsValueType: true })
                ilGenerator.Emit(OpCodes.Box, argumentType);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        if (instance.NamedArgs is { Count: > 0 } namedArgs)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
            ilGenerator.Emit(OpCodes.Newarr, typeof(string));
            for (var index = 0; index < namedArgs.Count; index++)
            {
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4, index);
                ilGenerator.Emit(OpCodes.Ldstr, namedArgs[index].Name);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }

            ilGenerator.Emit(OpCodes.Ldc_I4, namedArgs.Count);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            for (var index = 0; index < namedArgs.Count; index++)
            {
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4, index);
                var namedArgument = namedArgs[index].Value;
                namedArgument.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var namedArgumentType = namedArgument.Accept(new TypeInferenceVisitor(local));
                if (namedArgumentType is { IsValueType: true })
                    ilGenerator.Emit(OpCodes.Box, namedArgumentType);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }
        }
        else
        {
            ilGenerator.Emit(OpCodes.Ldnull);
            ilGenerator.Emit(OpCodes.Ldnull);
        }

        var position = operation.Position.Line > 0 ? operation.Position : instance.Position;
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, position.Column);
        ilGenerator.Emit(OpCodes.Ldstr, position.FileName ?? string.Empty);
        ilGenerator.Emit(OpCodes.Call,
            typeof(DotOperatorILHelper).GetMethod(nameof(InvokeBusinessErrorMember))!);
        return typeof(object);
    }

    /// <summary>
    /// 生成字段和属性访问的IL代码
    /// </summary>
    internal static Type GenerateFieldOrPropertyAccess(
        LangExpression? left,
        LangId id,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Operation operation)
    {
        // super.field：没有父类的类里使用 super 与 super.method() 同口径，
        // 在访问点抛运行期 INVALID_OPERATION_ERROR，而不是落到 LangObject 反射报 ATTRIBUTE_ERROR。
        if (left is SuperExpression &&
            !EmitSuperFieldParentGuard(ilGenerator, local, operation, id.Position))
        {
            return typeof(object);
        }

        var isModuleQualifiedClass = TryResolveModuleQualifiedClass(left, local, out var resolvedModuleClassType, out _);
        if (isModuleQualifiedClass && resolvedModuleClassType is not null)
        {
            leftType = resolvedModuleClassType;
        }

        if (left is LangId { IdName: var timeClass } && TimeValueRuntime.IsStaticClass(timeClass))
        {
            ilGenerator.Emit(OpCodes.Ldstr, timeClass);
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Ldc_I4, 0);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            ilGenerator.Emit(OpCodes.Ldc_I4, id.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, id.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, id.Position.FileName ?? string.Empty);
            ilGenerator.Emit(OpCodes.Call,
                typeof(TimeValueRuntime).GetMethod(nameof(TimeValueRuntime.InvokeStaticForIl))!);
            return typeof(object);
        }

        if (leftType == typeof(LockedVariableLangValue) && id.IdName == "Value")
        {
            left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(LockedVariableLangValue).GetMethod(nameof(LockedVariableLangValue.GetIlValue))!);
            return typeof(object);
        }

        // 锁定变量的其他成员访问与解释器一致：转发给内部值。静态类型只有包装器，
        // 成员是否存在只能运行期判定，未知成员按内部值的类型报 ATTRIBUTE_ERROR。
        if (leftType == typeof(LockedVariableLangValue))
        {
            left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            // 传入成员访问处的位置：运行期报 ATTRIBUTE_ERROR 时不能退回 0:0。
            ilGenerator.Emit(OpCodes.Ldc_I4, id.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, id.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, id.Position.FileName ?? "");
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(GetLockedVariableProperty))!);
            return typeof(object);
        }

        // 检查是否是枚举类型的静态成员访问
        if (leftType is not null && leftType.IsEnum)
        {
            // 枚举成员访问：直接加载枚举值（整数）
            var field = leftType.GetField(id.IdName);
            if (field is null)
            {
                // 与解释器/虚拟机同口径：缺失成员是 NAME_ERROR，消息为「名称 'Color.Yellow' 未定义」。
                // IL 在编译期发现，因而由编译包装层报告，但错误码与消息保持一致。
                throw new NameError(operation, $"{leftType.Name}.{id.IdName}");
            }

            // 获取枚举成员的值（整数）
            var enumValue = field.GetRawConstantValue();
            if (enumValue is int intValue)
            {
                // 直接加载整数常量
                ilGenerator.Emit(OpCodes.Ldc_I4, intValue);
            }
            else
            {
                throw new InvalidOperationError(operation, $"无法获取枚举成员 {id.IdName} 的值");
            }

            // 与解释器/虚拟机一致：枚举值保留枚举身份（as string 取成员名、
            // 跨枚举比较能区分类型），显示/ToStr/type()/比较等按 int 处理的地方
            // 已在各自助手内补齐。
            return leftType;
        }

        // union 无负载标签：稳定标签名写入隐藏存储后返回实例。
        if ((left is LangId || left is GenericInstanceExpression { IsFunctionCall: false } || isModuleQualifiedClass) &&
            leftType is not null &&
            Old8Lang.Execution.UnionRuntime.TryGetIlUnion(leftType, out _))
        {
            ilGenerator.Emit(OpCodes.Ldtoken, leftType);
            ilGenerator.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Ldc_I4, operation.Position.Line > 0 ? operation.Position.Line : id.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, operation.Position.Column > 0 ? operation.Position.Column : id.Position.Column);
            ilGenerator.Emit(OpCodes.Call,
                typeof(Old8Lang.Execution.UnionRuntime).GetMethod(nameof(Old8Lang.Execution.UnionRuntime.CreateIlNullaryUnion))!);
            return typeof(object);
        }

        // 用户定义类的静态字段/属性访问。这里不能先加载 left：类名仅用于
        // 类型解析，在运行期没有对应的局部变量。
        if (left is GenericInstanceExpression { IsFunctionCall: false } &&
            local.FieldVar.TryGetValue(id.IdName, out var genericStaticField) && genericStaticField.IsStatic)
        {
            ilGenerator.Emit(OpCodes.Ldsfld, genericStaticField);
            return genericStaticField.FieldType;
        }

        if ((left is LangId || left is GenericInstanceExpression { IsFunctionCall: false } || isModuleQualifiedClass) &&
            leftType is not null)
        {
            // TypeBuilder 在 CreateType 前不支持 GetField；当前类的字段已经由
            // ClassInit 放进 FieldVar，可直接复用 FieldBuilder。
            FieldInfo? staticField = leftType is TypeBuilder && leftType == local.InClassEnv
                ? local.FieldVar.GetValueOrDefault(id.IdName)
                : leftType.GetField(id.IdName,
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
            if (staticField is not null && !staticField.IsStatic)
            {
                staticField = null;
            }

            // 泛型类的静态字段属于未特化的类本身：特化类型不各存一份，
            // Holder<int>.count 要落到同名外壳类型的静态字段上（跨特化共享）。
            if (staticField is null &&
                left is GenericInstanceExpression { IsFunctionCall: false } staticOwner &&
                TryResolveGenericStaticShell(staticOwner, local) is { } shellType)
            {
                var shellField = shellType.GetField(id.IdName,
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                if (shellField is { IsStatic: true })
                {
                    ilGenerator.Emit(OpCodes.Ldsfld, shellField);
                    return shellField.FieldType;
                }
            }

            if (staticField is not null)
            {
                ilGenerator.Emit(OpCodes.Ldsfld, staticField);
                return isModuleQualifiedClass
                    ? EmitModuleAliasValueType(ilGenerator, staticField.FieldType)
                    : staticField.FieldType;
            }

            // 未完成的 TypeBuilder 不支持反射查询属性；该路径随后会按实例字段
            // 的运行期反射回退处理。
            if (leftType is not TypeBuilder)
            {
                var staticProperty = leftType.GetProperty(id.IdName,
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy);
                var staticGetter = staticProperty?.GetGetMethod();
                if (staticGetter is not null && staticGetter.IsStatic)
                {
                    ilGenerator.Emit(OpCodes.Call, staticGetter);
                    return isModuleQualifiedClass
                        ? EmitModuleAliasValueType(ilGenerator, staticProperty!.PropertyType)
                        : staticProperty!.PropertyType;
                }
            }
        }

        // 普通实例成员访问
        left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 可选链（?.）只保护它直接作用的那一跳：`b?.child.tag` 里 child 为 null 时，
        // 随后的普通 `.` 直接在 null 上 ldfld，泄漏宿主 NullReferenceException（RUNTIME_ERROR）。
        // 这里对引用类型接收者补一次语言级空引用检查，统一成 NULL_REFERENCE_ERROR。
        if (operation.Left is Operation { Opera: LangTokenType.QuestionDot } &&
            leftType is { IsValueType: false } && leftType != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.GuardNonNullReceiver))!);
        }

        if (leftType is not null && IsBusinessClassType(leftType) &&
            BusinessErrorRuntime.IsReservedMember(id.IdName))
        {
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Ldc_I4, id.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, id.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, id.Position.FileName ?? string.Empty);
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(ReadBusinessErrorMember))!);
            return typeof(object);
        }

        // 泛型类特化尚未完成时，参数类型可能是当前的 TypeBuilder（例如
        // ComparableBox<T>.compare(other: ComparableBox<T>)）。DynamicMethod
        // 不能可靠地把该未完成类型的 FieldBuilder 直接作为 ldfld 操作数；
        // 运行期通过反射读取，并按字段的已知类型还原栈值，避免生成无效 IL。
        if (leftType is TypeBuilder && local.FieldVar.TryGetValue(id.IdName, out var pendingField))
        {
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(GetDynamicObjectProperty))!);
            if (pendingField.FieldType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, pendingField.FieldType);
            }
            else if (pendingField.FieldType != typeof(object))
            {
                ilGenerator.Emit(OpCodes.Castclass, pendingField.FieldType);
            }

            return pendingField.FieldType;
        }

        // 字典或列表索引的静态类型是 object 时，在运行期解析成员；否则嵌套
        // 集合（例如 person["scores"].Length）无法进入下方的 CLR 属性分支。
        if (leftType == typeof(object))
        {
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(GetDynamicObjectProperty))!);
            return typeof(object);
        }

        // 原生 Task 的 Result 不能直接调用 CLR getter：失败时抛 AggregateException，
        // 与解释器/VM 的语言错误口径不一致。统一经 TaskLangValue.GetTaskResultForIl 读取。
        if (leftType is not null && typeof(Task).IsAssignableFrom(leftType) &&
            leftType != typeof(Task) && id.IdName == "Result")
        {
            ilGenerator.Emit(OpCodes.Call,
                typeof(TaskLangValue).GetMethod(nameof(TaskLangValue.GetTaskResultForIl))!);
            return typeof(object);
        }

        // 语言层列表把 Length 视作与 Count 等价的集合长度属性（ListLangValue.Dot 的约定），
        // 但它不是 CLR 集合；直接调用 GetLength()，否则会落到 CLR 字段/属性查找并报
        // 「类型 ListLangValue 没有属性 Length」。
        if (id.IdName == "Length" && typeof(ListLangValue).IsAssignableFrom(leftType))
        {
            ilGenerator.Emit(OpCodes.Callvirt,
                typeof(ListLangValue).GetMethod(nameof(ListLangValue.GetLength))!);
            return typeof(int);
        }

        // 查询绑定变量（join ... into g / select ... into h）的静态类型是 LangValueType，
        // 分组结果在运行期是 ListLangValue；编译期看不到 GetLength，按运行期实际值分派。
        if (id.IdName is "Length" or "Count" && leftType == typeof(LangValueType))
        {
            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(RuntimeLangValueLength))!);
            return typeof(int);
        }

        // 命名字段元组：按字段名在运行期查索引，保持与解释器 ATTRIBUTE_ERROR 同口径。
        if (leftType == typeof(Old8Lang.Execution.NamedTupleValue))
        {
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            ilGenerator.Emit(OpCodes.Call,
                typeof(Old8Lang.Execution.NamedTupleRuntime).GetMethod(nameof(Old8Lang.Execution.NamedTupleRuntime.ReadMember))!);
            return typeof(object);
        }

        // 特殊处理 ValueTuple 的 Length
        if (leftType!.FullName?.StartsWith("System.ValueTuple") == true && id.IdName == "Length")
        {
            // 弹出栈顶的 Tuple 实例 (因为我们不需要它来获取长度，如果是常量长度)
            ilGenerator.Emit(OpCodes.Pop);

            // 计算长度
            int length = GetValueTupleLength(leftType);
            ilGenerator.Emit(OpCodes.Ldc_I4, length);
            return typeof(int);
        }

        // Old8Lang 中 Length 是集合长度的通用属性；原生 List<T>、Dictionary<K,V>
        // 等 CLR ICollection 只提供 Count 属性。保持该语言层别名，避免链式调用
        // 结果在 IL 模式下因静态类型是 List<object?> 而无法访问 Length。
        if (id.IdName == "Length" && typeof(ICollection).IsAssignableFrom(leftType) && !leftType.IsValueType)
        {
            var collectionCount = typeof(ICollection).GetProperty(nameof(ICollection.Count))!.GetGetMethod()!;
            ilGenerator.Emit(OpCodes.Callvirt, collectionCount);
            return typeof(int);
        }

        // 语言层字典的点访问是键访问（DictionaryLangValue.Dot 的约定）：Count/Length 为长度、
        // Keys/Values 为集合，其余成员按字符串键取值，缺失报 KEY_ERROR 而不是 ATTRIBUTE_ERROR。
        // Count/Length 仍走 CLR 属性（字典本身就提供 Count，长度口径一致）。
        if (typeof(IDictionary).IsAssignableFrom(leftType) && !leftType.IsValueType &&
            id.IdName is not ("Count" or "Length"))
        {
            ilGenerator.Emit(OpCodes.Ldstr, id.IdName);
            if (id.IdName is "Keys" or "Values")
            {
                // 返回原生列表静态类型，后续 Length()/Join() 才能按集合继续解析。
                ilGenerator.Emit(OpCodes.Call,
                    typeof(DotOperatorILHelper).GetMethod(nameof(GetDictionaryCollection))!);
                return typeof(List<object>);
            }

            ilGenerator.Emit(OpCodes.Call,
                typeof(DotOperatorILHelper).GetMethod(nameof(GetDictionaryMember))!);
            return typeof(object);
        }

        var syntheticGetter = FindSyntheticPropertyAccessor(leftType, id.IdName, isWrite: false, local, out _);
        if (syntheticGetter is not null)
        {
            EnsureSyntheticAccessorAccessible(syntheticGetter, leftType, local, id.IdName, id.Position);
            ilGenerator.Emit(syntheticGetter.IsStatic ? OpCodes.Call : OpCodes.Callvirt, syntheticGetter);
            return GetSyntheticAccessorReturnType(syntheticGetter, leftType, local);
        }

        var instanceField = leftType.GetField(id.IdName);
        if (instanceField is null)
        {
            var p = leftType.GetProperty(id.IdName);
            if (p is null)
            {
                // 「存在但不可访问」与「不存在」区分开：语言层 private/protected 字段在 IL 里
                // 是 CLR Private/Family，公开查找落空但非公开查找命中时应报 ACCESS_VIOLATION_ERROR，
                // 与解释器/虚拟机同一错误码（IL 在编译期报告）。
                var hiddenField = leftType.GetField(id.IdName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
                if (hiddenField is { IsPrivate: true } or { IsFamily: true })
                {
                    throw new AccessViolationError(id.Position, id.IdName,
                        Old8Lang.Runtime.VMReflectionHelper.DescribeTypeName(leftType),
                        hiddenField.IsPrivate ? "private" : "protected");
                }

                // 与解释器/虚拟机同口径：缺失成员是 ATTRIBUTE_ERROR，类型名按语言口径。
                // IL 在编译期发现，因而由编译包装层报告，但错误码与消息保持一致。
                throw new AttributeError(id.Position, id.IdName,
                    Old8Lang.Runtime.VMReflectionHelper.DescribeTypeName(leftType));
            }

            var getMethod = p.GetGetMethod();
            if (getMethod is null)
            {
                throw new InvalidOperationError(operation, $"属性 {id.IdName} 没有公开的 getter 方法");
            }

            ilGenerator.Emit(OpCodes.Call, getMethod);
            return p.PropertyType;
        }

        ilGenerator.Emit(OpCodes.Ldfld, instanceField);
        return instanceField.FieldType;
    }

} 
