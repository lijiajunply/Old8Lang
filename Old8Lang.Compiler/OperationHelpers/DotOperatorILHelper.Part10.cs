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
    /// 静态类型为 <see cref="LangValueType"/> 的接收者读取 <c>Length</c>。
    /// </summary>
    /// <remarks>
    /// 查询的绑定局部变量统一声明为语言值基类（见 <c>BindLinqVariable</c>），
    /// 但 group join 的分组值运行期是 <see cref="ListLangValue"/>。基类上没有
    /// <c>GetLength</c>，编译期直接查成员会报「类型 LangValueType 没有属性 Length」。
    /// 这里在运行期按实际值判断：语言层集合取长度，其它值保持解释器同类的「没有属性」错误。
    /// </remarks>
    public static int RuntimeLangValueLength(LangValueType receiver)
    {
        if (receiver is ILangList list)
        {
            return list.GetLength();
        }

        throw new AttributeError(new SourcePosition(), "Length", receiver.GetType().Name);
    }

    /// <summary>
    /// 静态类型为原生字典的接收者按语言层 Dot 语义读取键值。
    /// </summary>
    /// <remarks>
    /// 解释器对字典的 <c>d.x</c> 先取内建成员（Count/Length/Keys/Values），
    /// 其余按字符串键取值，缺失抛 <see cref="KeyError"/>；IL 的原生字典若直接走
    /// CLR 属性查找会把缺失键报成 ATTRIBUTE_ERROR，与另外两种模式不一致。
    /// </remarks>
    public static object? GetDictionaryMember(IDictionary dict, string name)
    {
        if (dict.Contains(name))
        {
            return dict[name];
        }

        throw new KeyError(
            Old8Lang.Runtime.IlSupport.IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition(),
            name);
    }

    /// <summary>字典的 <c>Keys</c> / <c>Values</c> 按语言层集合返回原生列表。</summary>
    public static List<object?> GetDictionaryCollection(IDictionary dict, string name) =>
        name == "Keys"
            ? [.. dict.Keys.Cast<object?>()]
            : [.. dict.Values.Cast<object?>()];

    /// <summary>
    /// 静态类型为 <see cref="LangValueType"/> 的接收者调用 <c>Count()</c>。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="RuntimeLangValueLength"/> 同一形态：实例方法注册表按基类查不到
    /// <c>Count</c>，运行期确认实际值是语言层集合后再取计数；非集合值抛与解释器
    /// 相同的 <see cref="AttributeError"/>。
    /// </remarks>
    public static int RuntimeLangValueCount(LangValueType receiver)
    {
        if (receiver is ILangList list)
        {
            return list.GetLength();
        }

        throw new AttributeError(new SourcePosition(), "Count", receiver.GetType().Name);
    }

    /// <summary>
    /// 获取静态类型为 <see cref="object"/> 的接收者成员。
    /// 语言层把集合 <c>Length</c> 视为通用长度属性，CLR 集合则通常只公开 <c>Count</c>。
    /// </summary>
    public static object? GetDynamicObjectProperty(object? receiver, string propertyName)
    {
        if (receiver is null or NullLangValue)
        {
            // 语言层空引用错误（NULL_REFERENCE_ERROR），不再泄漏宿主 NullReferenceException
            throw new NullReferenceError(new SourcePosition(), propertyName);
        }

        // lock() 包装器的 .Value 是语言层的内层值；反射看不到同名公共成员，必须解包，
        // 否则把包装器当普通对象反射会报 Member '.Value' not found（G1/T10）。
        if (receiver is LockedVariableLangValue locked && propertyName == "Value")
        {
            return locked.GetIlValue();
        }

        if (LangErrorBridge.GetErrorCapture(receiver) is not null)
        {
            var position = IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
            if (BusinessErrorRuntime.GetState(receiver) is not null)
            {
                if (LangErrorBridge.TryReadMember(receiver, propertyName, position, out var businessResult))
                    return businessResult;
            }
            else
            {
                return LangErrorBridge.ReadMember(receiver, propertyName, position);
            }
        }

        if (receiver is DictionaryLangValue languageDictionary)
        {
            switch (propertyName)
            {
                case "Count":
                case "Length":
                    return languageDictionary.Value.Count;
                case "Keys":
                    return languageDictionary.Value.Select(pair => IlValueBridge.Unwrap(pair.Key)).ToList();
                case "Values":
                    return languageDictionary.Value.Select(pair => IlValueBridge.Unwrap(pair.Value)).ToList();
                default:
                    return IlValueBridge.Unwrap(
                        languageDictionary.Get(new StringLangValue(propertyName)));
            }
        }

        if (receiver is LangValueType languageValue && propertyName is "Count" or "Length" &&
            languageValue is ILangList languageList)
        {
            return languageList.GetLength();
        }

        if (receiver is IDictionary dictionary && dictionary.Contains(propertyName))
        {
            return dictionary[propertyName];
        }

        // IL 的 catch 变量是 ExceptionWrapper，不继承 Old8Exception；语言层仍按异常对象
        // 访问 e.ErrorCode / e.Message 等成员，与解释器 ErrorLangValue、VM 的口径一致。
        if (receiver is ExceptionWrapper { Exception: Old8Exception old8Exception })
        {
            switch (propertyName)
            {
                case "ErrorCode":
                    return old8Exception.ErrorCode;
                case "Message":
                    return old8Exception.FriendlyMessage;
                case "FriendlyMessage":
                    return old8Exception.FriendlyMessage;
                case "Type":
                    return old8Exception.GetType().Name;
                case "Suggestion":
                    return old8Exception.Suggestion;
            }
        }

        if (propertyName == "Length" && receiver is ICollection collection)
        {
            return collection.Count;
        }

        if (receiver is Old8Lang.Execution.NamedTupleValue)
        {
            return Old8Lang.Execution.NamedTupleRuntime.GetDynamicProperty(receiver, propertyName);
        }

        if (receiver is TupleLangValue tupleLanguageValue)
        {
            if (tupleLanguageValue.TryGetFieldValue(propertyName, out var tupleFieldValue))
                return IlValueBridge.Unwrap(tupleFieldValue);
            throw new AttributeError(new SourcePosition(), propertyName, "Tuple");
        }

        // 静态类型为 object 的元组（切片结果、字典键值对）是原生 ValueTuple，
        // 其 Length 只以 ITuple 显式实现存在，反射查不到公共属性。
        if (propertyName is "Length" or "Count" &&
            receiver is System.Runtime.CompilerServices.ITuple dynamicTuple)
        {
            return dynamicTuple.Length;
        }

        // Task.Result 走语言层的 Await 语义：失败/取消按语言错误抛出，
        // 而不是把 AggregateException 或 TargetInvocationException 交给 catch。
        if (receiver is Task rawTask && propertyName == "Result")
        {
            return TaskLangValue.GetTaskResultForIl(rawTask);
        }

        var receiverType = receiver.GetType();
        var syntheticGetter = receiverType.GetMethod(
            Old8Lang.AST.PropertyRuntime.GetterName(propertyName),
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (syntheticGetter is not null)
        {
            try
            {
                return syntheticGetter.Invoke(receiver, null);
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        var property = receiverType.GetProperty(propertyName,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (property?.CanRead == true)
        {
            try
            {
                return property.GetValue(receiver);
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        var field = receiverType.GetField(propertyName,
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (field is not null)
        {
            return field.GetValue(receiver);
        }

        // 与解释器/虚拟机一致：成员不存在按语言 ATTRIBUTE_ERROR 报错。
        // 例如 throw "boom" 后访问 e.Message，得到「类型 'String' 没有属性 'Message'」。
        throw new AttributeError(
            new SourcePosition(),
            propertyName,
            Old8Lang.Runtime.VMReflectionHelper.DescribeValueType(receiver));
    }

    /// <summary>
    /// 锁定变量的成员读取（解释器 <c>LockedVariableLangValue.Dot</c> 语义的薄适配）：
    /// <c>.Value</c> 直接取内部值，其余成员转发给内部值；未知成员报 ATTRIBUTE_ERROR
    /// （与解释器/虚拟机一致），而不是 IL 编译期的 INVALID_OPERATION_ERROR。
    /// </summary>
    public static object? GetLockedVariableProperty(object? receiver, string propertyName,
        int positionLine = 0, int positionColumn = 0, string? positionFileName = null)
    {
        // 优先使用成员访问处的源码位置；缺省时回落到语句级位置标记，避免 0:0。
        var position = positionLine > 0
            ? new SourcePosition(positionLine, positionColumn,
                string.IsNullOrEmpty(positionFileName) ? null : positionFileName)
            : IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();

        if (receiver is not LockedVariableLangValue locked)
        {
            throw new AttributeError(position, propertyName,
                receiver is null ? "null" : VMReflectionHelper.DescribeValueType(receiver));
        }

        if (propertyName == "Value")
        {
            return locked.GetIlValue();
        }

        try
        {
            return GetDynamicObjectProperty(locked.GetIlValue(), propertyName);
        }
        catch (AttributeError)
        {
            // 转发到内部值后仍找不到成员：类型名按内部值的语言类型（如 String），
            // 不暴露 LockedVariable 包装器，位置用成员访问处。
            throw new AttributeError(position, propertyName,
                VMReflectionHelper.DescribeValueType(locked.GetIlValue()));
        }
    }

    /// <summary>
    /// 为捕获类实例的动态 lambda 写入字段或属性（外部写入路径，受约束字段禁止改写）。
    /// </summary>
    public static void SetDynamicObjectProperty(object? receiver, string propertyName, object? value)
        => SetDynamicObjectPropertyCore(receiver, propertyName, value, allowInvariantFieldWrite: false);

    /// <summary>
    /// 当前类内部（含方法体中的 lambda/defer 闭包）写入自身字段；允许写本类受约束字段。
    /// </summary>
    public static void SetDynamicObjectPropertyInCurrentClass(object? receiver, string propertyName, object? value)
        => SetDynamicObjectPropertyCore(receiver, propertyName, value, allowInvariantFieldWrite: true);

    private static void SetDynamicObjectPropertyCore(object? receiver, string propertyName, object? value,
        bool allowInvariantFieldWrite)
    {
        if (receiver is null)
        {
            throw new NullReferenceException($"无法在 null 上设置成员 '{propertyName}'");
        }

        if (LangErrorBridge.GetErrorCapture(receiver) is not null)
        {
            var isBusiness = BusinessErrorRuntime.GetState(receiver) is not null;
            if (!isBusiness || BusinessErrorRuntime.IsReservedMember(propertyName))
            {
                var position = IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
                throw new AttributeError(position, propertyName, LangErrorBridge.DescribeReceiverType(receiver));
            }
        }

        if (receiver is IDictionary dictionary)
        {
            dictionary[propertyName] = value;
            return;
        }

        var type = receiver.GetType();
        if (!allowInvariantFieldWrite &&
            Old8Lang.Runtime.Contracts.ContractTypeRegistry.TryGet(type, out var invariantContract) &&
            invariantContract is not null &&
            invariantContract.FieldKinds.ContainsKey(propertyName))
        {
            var guardPosition = IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
            throw new AccessViolationError(guardPosition, propertyName, invariantContract.ClassName, "private");
        }

        var field = type.GetField(propertyName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (field is not null)
        {
            GuardNonNullableFieldWrite(type, propertyName, field.FieldType, value);
            field.SetValue(receiver, value);
            return;
        }

        var property = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (property?.CanWrite == true)
        {
            GuardNonNullableFieldWrite(type, propertyName, property.PropertyType, value);
            property.SetValue(receiver, value);
            return;
        }

        var setter = type.GetMethod(
            Old8Lang.AST.PropertyRuntime.SetterName(propertyName),
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (setter is not null)
        {
            try
            {
                var converted = value is Old8Lang.AST.Expression.LangValueType languageValue
                    ? IlValueBridge.Unwrap(languageValue)
                    : value;
                setter.Invoke(receiver, [converted]);
            }
            catch (System.Reflection.TargetInvocationException ex) when (ex.InnerException is not null)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
            return;
        }

        var initSetter = type.GetMethod(
            Old8Lang.AST.PropertyRuntime.InitSetterName(propertyName),
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        if (initSetter is not null)
        {
            throw new InvalidOperationError(new SourcePosition(), $"属性 '{propertyName}' 只能在构造阶段写入");
        }

        var errorPosition = IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition();
        throw new FieldNotDeclaredError(
            new Old8Lang.AST.Expression.Value.NullLangValue(errorPosition),
            propertyName,
            type.Name);
    }

    /// <summary>
    /// 动态成员写入的 null 守卫：非可空值类型字段拒绝 null（G1），
    /// 避免 FieldInfo.SetValue 在拆箱 null 时退化为 NRE。
    /// </summary>
    private static void GuardNonNullableFieldWrite(Type declaringType, string memberName, Type memberType, object? value)
    {
        if (value is not (null or NullLangValue))
        {
            return;
        }

        if (!memberType.IsValueType || Nullable.GetUnderlyingType(memberType) is not null)
        {
            return;
        }

        throw new TypeError(new SourcePosition(), memberType.Name, "null",
            $"字段 '{declaringType.Name}.{memberName}' 类型不匹配");
    }

    /// <summary>
    /// 生成索引访问的IL代码
    /// </summary>
    internal static Type GenerateIndexAccess(
        LangExpression? left,
        LangExpression? right,
        ILGenerator ilGenerator,
        LocalManager local,
        Type? leftType,
        Type rightType,
        Operation operation)
    {
        left!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        right!.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 处理不同类型的索引访问
        if (leftType == typeof(object[]))
        {
            // 数组索引访问（负索引 -1 表示最后一个元素）
            EmitIntIndexConversion(ilGenerator, rightType);
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetArrayItem))!);
            return typeof(object);
        }

        if (leftType != null && typeof(IList).IsAssignableFrom(leftType) &&
            !leftType.IsArray && leftType != typeof(string))
        {
            // 列表索引访问：走非泛型 IList 接口。
            // 列表字面量可能是 List<int> / List<string> 等具体泛型，
            // 而 list 参数在 IL 里静态类型是 List<object>；直接 callvirt List<object>.get_Item
            // 会在运行期把 List<int> 当 List<object> 使用，导致内存访问越界。
            // 负索引由 IlIndexHelper 归一化。
            EmitIntIndexConversion(ilGenerator, rightType);
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetListItem))!);
            return typeof(object);
        }

        if (leftType == typeof(Dictionary<object, object>))
        {
            // Dictionary<TKey, TValue>索引访问，调用索引器的getter方法
            var indexer = typeof(Dictionary<object, object>).GetProperty("Item")!;
            ilGenerator.Emit(OpCodes.Callvirt, indexer.GetGetMethod()!);
            return typeof(object);
        }

        if (leftType == typeof(string))
        {
            // 字符串索引访问（负索引 -1 表示最后一个字符）
            EmitIntIndexConversion(ilGenerator, rightType);
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetStringChar))!);
            return typeof(char);
        }

        if (leftType?.FullName?.StartsWith("System.ValueTuple") == true)
        {
            // ValueTuple 索引访问
            if (right is IntLangValue { Value: >= 0 } intVal)
            {
                // 如果是非负常量索引，优化为字段访问
                return GenerateValueTupleItemAccess(ilGenerator, leftType, intVal.Value);
            }

            // 变量索引或负常量索引：装箱为 ITuple 并经 IlIndexHelper 归一化下标
            ilGenerator.Emit(OpCodes.Box, leftType);
            EmitIntIndexConversion(ilGenerator, rightType);
            ilGenerator.Emit(OpCodes.Call, typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetTupleItem))!);
            return typeof(object);
        }

        if (leftType == typeof(object))
        {
            // Object类型，可能是字典、列表或数组
            // 策略：先存储到局部变量，然后依次尝试类型转换
            return GenerateDynamicIndexAccess(ilGenerator, rightType);
        }

        // 默认情况，尝试装箱并调用索引器
        if (rightType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, rightType);
        }

        var defaultIndexer = leftType!.GetProperty("Item");
        if (defaultIndexer is null)
            throw new InvalidOperationError(operation, $"类型 '{leftType.Name}' 不支持索引访问");
        ilGenerator.Emit(OpCodes.Callvirt, defaultIndexer.GetGetMethod()!);
        return typeof(object);
    }

    /// <summary>
    /// 保证栈上的索引值是 <see cref="int"/>（IlIndexHelper 的参数类型）。
    /// </summary>
    internal static void EmitIntIndexConversion(ILGenerator ilGenerator, Type rightType)
    {
        if (rightType == typeof(object))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
        }
        else if (rightType == typeof(long))
        {
            ilGenerator.Emit(OpCodes.Conv_I4);
        }
        else if (rightType != typeof(int))
        {
            ilGenerator.Emit(OpCodes.Pop);
            ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(rightType));
            ilGenerator.Emit(OpCodes.Call, typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowIndexTypeMismatch))!);
        }
    }

    /// <summary>
    /// 生成动态索引访问的IL代码（用于 object 类型）
    /// </summary>
    public static Type GenerateDynamicIndexAccess(ILGenerator ilGenerator, Type rightType)
    {
        // 栈上已经有: leftValue, rightValue。字典键不必是 int，因此统一把两个
        // 值装箱后交给运行期辅助器分派。
        if (rightType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, rightType);
        }
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlIndexHelper).GetMethod(nameof(IlIndexHelper.GetDynamicObjectItem))!);
        return typeof(object);
    }

} 
