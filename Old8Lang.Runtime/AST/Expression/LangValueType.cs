using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.AST.Expression;

/// <summary>
/// 语言值类型抽象基类，所有Old8Lang表达式值都继承自此类
/// </summary>
/// <remarks>
/// 该类是Old8Lang表达式系统的核心，定义了所有值类型必须实现的基本操作
/// 包括算术运算、比较运算、类型转换、点操作等
/// </remarks>
/// <param name="position">源代码位置信息，用于错误报告</param>
public abstract class LangValueType(SourcePosition position = default) : LangExpression(position)
{
    /// <summary>
    /// 将值转换为字符串表示
    /// </summary>
    /// <returns>值的字符串表示</returns>
    public override string ToString() => GetValue()?.ToString() ?? "null";

    #region 算术运算

    /// <summary>
    /// 加法运算
    /// </summary>
    /// <param name="otherLangValueType">另一个操作数</param>
    /// <returns>加法运算结果</returns>
    /// <exception cref="InvalidOperationError">当不支持加法运算时抛出</exception>
    public virtual LangValueType Plus(LangValueType otherLangValueType) => throw new InvalidOperationError(this,
        $"不支持类型 '{GetType().Name}' 和 '{otherLangValueType.GetType().Name}' 的加法操作");

    /// <summary>
    /// 减法运算
    /// </summary>
    /// <param name="otherLangValueType">另一个操作数</param>
    /// <returns>减法运算结果</returns>
    /// <exception cref="InvalidOperationError">当不支持减法运算时抛出</exception>
    public virtual LangValueType Minus(LangValueType otherLangValueType) => throw new InvalidOperationError(this,
        $"不支持类型 '{GetType().Name}' 和 '{otherLangValueType.GetType().Name}' 的减法操作");

    /// <summary>
    /// 乘法运算
    /// </summary>
    /// <param name="otherLangValueType">另一个操作数</param>
    /// <returns>乘法运算结果</returns>
    /// <exception cref="InvalidOperationError">当不支持乘法运算时抛出</exception>
    public virtual LangValueType Times(LangValueType otherLangValueType) => throw new InvalidOperationError(this,
        $"不支持类型 '{GetType().Name}' 和 '{otherLangValueType.GetType().Name}' 的乘法操作");

    /// <summary>
    /// 除法运算
    /// </summary>
    /// <param name="otherLangValueType">另一个操作数</param>
    /// <returns>除法运算结果</returns>
    /// <exception cref="InvalidOperationError">当不支持除法运算时抛出</exception>
    public virtual LangValueType Divide(LangValueType otherLangValueType) => throw new InvalidOperationError(this,
        $"不支持类型 '{GetType().Name}' 和 '{otherLangValueType.GetType().Name}' 的除法操作");

    /// <summary>
    /// 取模运算
    /// </summary>
    /// <param name="otherLangValueType">另一个操作数</param>
    /// <returns>取模运算结果</returns>
    /// <exception cref="InvalidOperationError">当不支持取模运算时抛出</exception>
    public virtual LangValueType Mod(LangValueType otherLangValueType) => throw new InvalidOperationError(this,
        $"不支持类型 '{GetType().Name}' 和 '{otherLangValueType.GetType().Name}' 的取模操作");

    /// <summary>
    /// 幂运算
    /// </summary>
    /// <param name="otherLangValueType">另一个操作数</param>
    /// <returns>幂运算结果</returns>
    /// <exception cref="InvalidOperationError">当不支持幂运算时抛出</exception>
    public virtual LangValueType Power(LangValueType otherLangValueType) => throw new InvalidOperationError(this,
        $"不支持类型 '{GetType().Name}' 和 '{otherLangValueType.GetType().Name}' 的幂运算");

    #endregion

    /// <summary>
    /// 点操作，用于访问对象的属性或方法
    /// </summary>
    /// <param name="dotExpression">点后面的表达式</param>
    /// <param name="manager">变量管理器，用于运行表达式</param>
    /// <returns>点操作结果</returns>
    /// <exception cref="AttributeError">当访问不存在的属性时抛出</exception>
    /// <exception cref="InvalidOperationError">当不支持点操作时抛出</exception>
    public virtual LangValueType Dot(LangExpression dotExpression, IRuntimeContext context) =>
        Dot(dotExpression, context.ToLegacyManager());

    /// <summary>
    /// 以轻量运行上下文执行点操作；默认桥接到仍需解释器作用域的实现。
    /// </summary>
    public virtual LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is LangId id)
        {
            if (id.IdName == "XAUAT")
                return new StringLangValue("西建大还我血汗钱我要回家");
            // 类型名用语言层名称（如 String），与 typeof() 及 IL/VM 的报错一致，
            // 不泄漏 StringLangValue 这类内部运行时类型名；位置取成员访问处。
            throw new AttributeError(id, id.IdName, TypeToString());
        }

        if (dotExpression is Instance instance)
        {
            return instance.FromClassToResult(this, manager);
        }

        throw new InvalidOperationError(this, $"不支持类型 '{GetType().Name}' 的点操作");
    }

    #region 比较运算

    /// <summary>
    /// 相等比较
    /// </summary>
    /// <param name="otherValueType">另一个值</param>
    /// <returns>比较结果，相等返回true，否则返回false</returns>
    public virtual bool Equal(LangValueType? otherValueType) => false;

    /// <summary>
    /// 小于比较
    /// </summary>
    /// <param name="otherValue">另一个值</param>
    /// <returns>比较结果，小于返回true，否则返回false</returns>
    /// <exception cref="InvalidOperationError">当不支持小于比较时抛出</exception>
    public virtual bool Less(LangValueType? otherValue) => throw new InvalidOperationError(this, "不支持Less操作");

    /// <summary>
    /// 大于比较
    /// </summary>
    /// <param name="otherValue">另一个值</param>
    /// <returns>比较结果，大于返回true，否则返回false</returns>
    /// <exception cref="InvalidOperationError">当不支持大于比较时抛出</exception>
    public virtual bool Greater(LangValueType? otherValue) => throw new InvalidOperationError(this, "不支持Greater操作");

    /// <summary>
    /// 小于等于比较
    /// </summary>
    /// <param name="otherValue">另一个值</param>
    /// <returns>比较结果，小于等于返回true，否则返回false</returns>
    /// <exception cref="InvalidOperationError">当不支持小于等于比较时抛出</exception>
    public virtual bool LessEqual(LangValueType? otherValue) => throw new InvalidOperationError(this, "不支持LessEqual操作");

    /// <summary>
    /// 大于等于比较
    /// </summary>
    /// <param name="otherValue">另一个值</param>
    /// <returns>比较结果，大于等于返回true，否则返回false</returns>
    /// <exception cref="InvalidOperationError">当不支持大于等于比较时抛出</exception>
    public virtual bool GreaterEqual(LangValueType? otherValue) =>
        throw new InvalidOperationError(this, "不支持GreaterEqual操作");

    #endregion

    /// <summary>
    /// 类型转换
    /// </summary>
    /// <param name="otherLangValueType">目标类型值</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>转换后的结果</returns>
    /// <exception cref="InvalidOperationError">当不支持类型转换时抛出</exception>
    public virtual LangValueType Converse(LangValueType otherLangValueType, VariateManager manager) =>
        ConverseCore(otherLangValueType, manager);

    /// <summary>
    /// 以轻量运行上下文执行类型转换。
    /// </summary>
    public virtual LangValueType Converse(LangValueType otherLangValueType, IRuntimeContext context) =>
        ConverseCore(otherLangValueType, context);

    /// <summary>
    /// 类型转换的统一实现入口，保证变量管理器与轻量上下文两种重载分派到同一子类实现。
    /// </summary>
    protected virtual LangValueType ConverseCore(LangValueType otherLangValueType, IRuntimeContext context) =>
        throw new InvalidOperationError(this, $"不支持类型 '{GetType().Name}' 转换为 '{otherLangValueType.GetType().Name}'");

    /// <summary>
    /// 将值类型转换为字符串表示
    /// </summary>
    /// <returns>值类型的字符串表示</returns>
    public virtual string TypeToString()
    {
        return this switch
        {
            AnyLangValue a => a.ClassId.IdName,
            ArrayLangValue => "Array",
            BoolLangValue => "Bool",
            CharLangValue => "Char",
            DictionaryLangValue => "Dictionary",
            DoubleLangValue => "Double",
            FuncLangValue func => $"Function {func.Id}({Apis.ListToString(func.Ids)})",
            Instance instance => $"Instance {instance}",
            IntLangValue => "Int",
            NullLangValue => "Null",
            LangListItem item => $"Item {item}",
            ListLangValue => "List",
            StringLangValue => "String",
            TypeLangValue => "Type",
            TupleLangValue => "Tuple",
            _ => "Value"
        };
    }

    /// <summary>
    /// 获取值的实际.NET对象
    /// </summary>
    /// <returns>值对应的.NET对象</returns>
    public virtual object? GetValue() => new();

    /// <summary>
    /// 获取值的实际.NET对象，并转换为指定类型
    /// </summary>
    /// <typeparam name="T">目标类型</typeparam>
    /// <returns>转换后的.NET对象</returns>
    /// <exception cref="InvalidCastException">当无法转换为指定类型时抛出</exception>
    public T? GetValue<T>()
    {
        return (T?)GetValue();
    }

    /// <summary>
    /// 获取值的显示字符串，用于调试和输出
    /// </summary>
    /// <returns>值的显示字符串</returns>
    public virtual string ToDisplayString() => ToString(); // 默认使用ToString()，子类可以重写

    /// <summary>
    /// 将.NET对象转换为Old8Lang值类型
    /// </summary>
    /// <param name="value">要转换的.NET对象</param>
    /// <returns>对应的Old8Lang值类型</returns>
    /// <remarks>
    /// 支持的转换类型包括：
    /// - 基本类型：int, long, short, byte, float, double, decimal, string, char, bool
    /// - 集合类型：List&lt;T&gt;, Array, Dictionary&lt;K,V&gt;, Tuple, ValueTuple
    /// - 特殊类型：Task, DateTime, DateTimeOffset, Guid, Enum
    /// - 自定义类型：通过 NativeAnyLangValue 包装
    ///
    /// 此方法是 <see cref="ObjToValue(object?, SourcePosition)"/> 的简化版本，
    /// 直接调用增强版本并传入默认位置信息。
    /// </remarks>
    public static LangValueType ObjToValue(object? value)
    {
        return ObjToValue(value, default);
    }

    /// <summary>
    /// 将 .NET 对象转换为 Old8Lang 值（增强版本，带位置信息）
    /// </summary>
    /// <param name="value">要转换的 .NET 对象</param>
    /// <param name="position">源代码位置，用于错误报告</param>
    /// <returns>转换后的 Old8Lang 值</returns>
    public static LangValueType ObjToValue(object? value, SourcePosition position)
    {
        if (value is null)
        {
            return NullLangValue.Instance;
        }

        // 宿主方法原样交还的类实例、函数等本身就是语言值，不能再包成宿主对象。
        if (value is LangValueType langValue)
        {
            return langValue;
        }

        var valueType = value.GetType();

        // 处理可空类型
        if (Nullable.GetUnderlyingType(valueType) is not null)
        {
            return value switch
            {
                null => NullLangValue.Instance,
                _ => ObjToValue(Convert.ChangeType(value, Nullable.GetUnderlyingType(valueType)!), position)
            };
        }

        // 处理 Task 和 Task<T> 类型
        // 使用更可靠的方法检测 Task 类型（包括 Task 的内部实现类型）
        if (typeof(Task).IsAssignableFrom(valueType))
        {
            return HandleTaskConversion(value, position);
        }

        // 处理数组
        if (valueType.IsArray)
        {
            return HandleArrayConversion(value);
        }

        // 处理枚举
        if (valueType.IsEnum)
        {
            return StringLangValue.Create(value.ToString()!);
        }

        // 处理字典类型（必须在集合类型之前检查，因为字典也实现了 IEnumerable）
        if (IsDictionaryType(valueType))
        {
            return HandleDictionaryConversionGeneric(value, position);
        }

        // 处理集合类型
        if (IsGenericCollectionType(valueType))
        {
            return HandleCollectionConversion(value);
        }

        // 处理元组
        if (IsTupleType(valueType))
        {
            return HandleTupleConversion(value, position);
        }

        // 处理增强的基本类型
        return value switch
        {
            int a => IntLangValue.Create(a),
            long a => HandleLongConversion(a),
            short a => IntLangValue.Create(a),
            byte a => IntLangValue.Create(a),
            sbyte a => IntLangValue.Create(a),           // 有符号 8 位整数
            ushort a => IntLangValue.Create(a),         // 无符号 16 位整数
            uint a => HandleUIntConversion(a),          // 无符号 32 位整数
            ulong a => HandleULongConversion(a),        // 无符号 64 位整数
            float a => DoubleLangValue.Create(Math.Round(a, 10)),
            double a => DoubleLangValue.Create(a),
            decimal a => DoubleLangValue.Create(Math.Round((double)a, 15)),
            string a => StringLangValue.Create(a),
            char a => CharLangValue.Create(a),
            bool a => BoolLangValue.Create(a),
            DateTime a => StringLangValue.Create(a.ToString("O")),
            DateTimeOffset a => StringLangValue.Create(a.ToString("O")),
            Guid a => StringLangValue.Create(a.ToString()),
            byte[] a => new ListLangValue(a.Cast<object?>().ToList()),
            List<object?> a => new ListLangValue(a),
            List<string> a => new ListLangValue(a.Cast<object?>().ToList()),
            List<int> a => new ListLangValue(a.Cast<object?>().ToList()),
            List<double> a => new ListLangValue(a.Cast<object?>().ToList()),
            object?[] a => new ArrayLangValue(a.ToList()),
            Dictionary<object, object> a => HandleDictionaryConversion(a, position),
            Tuple<object, object> a => new TupleLangValue(ObjToValue(a.Item1, position), ObjToValue(a.Item2, position)),
            ValueTuple<object, object> a => new TupleLangValue(ObjToValue(a.Item1, position),
                ObjToValue(a.Item2, position)),
            _ => TryCustomConversion(value, position)
        };
    }

    /// <summary>
    /// 处理 long 类型转换，避免溢出
    /// </summary>
    internal static LangValueType HandleLongConversion(long value)
    {
        if (value is >= int.MinValue and <= int.MaxValue)
        {
            return IntLangValue.Create((int)value);
        }

        // 如果超出 int 范围，转换为 double
        return DoubleLangValue.Create(value);
    }

    /// <summary>
    /// 处理 uint 类型转换，避免溢出
    /// </summary>
    internal static LangValueType HandleUIntConversion(uint value)
    {
        if (value <= int.MaxValue)
        {
            return IntLangValue.Create((int)value);
        }

        // 如果超出 int 范围，转换为 double
        return DoubleLangValue.Create(value);
    }

    /// <summary>
    /// 处理 ulong 类型转换，避免溢出
    /// </summary>
    internal static LangValueType HandleULongConversion(ulong value)
    {
        if (value <= int.MaxValue)
        {
            return IntLangValue.Create((int)value);
        }

        // 如果超出 int 范围，转换为 double
        return DoubleLangValue.Create(value);
    }

    /// <summary>
    /// 处理 Task 类型转换
    /// </summary>
    internal static LangValueType HandleTaskConversion(object task, SourcePosition position)
    {
        try
        {
            var taskType = task.GetType();
            var resultProperty = taskType.GetProperty("Result");

            if (resultProperty is not null)
            {
                var taskResult = resultProperty.GetValue(task);
                return ObjToValue(taskResult, position);
            }

            return new VoidLangValue();
        }
        catch (Exception ex) when (ex is Old8Exception or System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException or System.Reflection.ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
            // Task 转换失败，返回包含错误信息的字符串
            return StringLangValue.Create($"Task转换失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 处理数组转换
    /// </summary>
    internal static LangValueType HandleArrayConversion(object array)
    {
        try
        {
            var list = new List<object?>();
            foreach (var item in (System.Collections.IEnumerable)array)
            {
                list.Add(item);
            }

            return new ArrayLangValue(list);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return StringLangValue.Create($"数组转换失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 处理集合类型转换
    /// </summary>
    internal static LangValueType HandleCollectionConversion(object collection)
    {
        try
        {
            var list = new List<object?>();
            foreach (var item in (System.Collections.IEnumerable)collection)
            {
                list.Add(item);
            }

            return new ListLangValue(list);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return StringLangValue.Create($"集合转换失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 枚举宿主字典的键值对。标准字典实现非泛型 <see cref="System.Collections.IDictionary"/>，直接枚举；
    /// 只显式实现泛型 <c>IDictionary&lt;,&gt;</c> / <c>IReadOnlyDictionary&lt;,&gt;</c> 的宿主类型
    /// （如 Dapper 的 DapperRow）不实现非泛型接口，改按其 <c>IEnumerable&lt;KeyValuePair&lt;,&gt;&gt;</c>
    /// 枚举，并通过条目的 Key/Value 属性取值。
    /// </summary>
    private static IEnumerable<(object? Key, object? Value)> EnumerateDictionaryEntries(object dictionary)
    {
        if (dictionary is System.Collections.IDictionary nonGenericDictionary)
        {
            foreach (System.Collections.DictionaryEntry entry in nonGenericDictionary)
            {
                yield return (entry.Key, entry.Value);
            }

            yield break;
        }

        if (dictionary is not System.Collections.IEnumerable enumerable)
        {
            throw new InvalidCastException($"无法枚举类型 '{dictionary.GetType().FullName}' 的字典条目");
        }

        foreach (var item in enumerable)
        {
            if (item is null)
            {
                continue;
            }

            var itemType = item.GetType();
            var keyProperty = itemType.GetProperty("Key");
            var valueProperty = itemType.GetProperty("Value");
            if (keyProperty is null || valueProperty is null)
            {
                throw new InvalidCastException($"无法从类型 '{itemType.FullName}' 读取字典键值");
            }

            yield return (keyProperty.GetValue(item), valueProperty.GetValue(item));
        }
    }

    /// <summary>
    /// 处理字典类型转换（泛型版本）
    /// </summary>
    internal static LangValueType HandleDictionaryConversionGeneric(object dictionary,
        SourcePosition position)
    {
        try
        {
            var pairs = new List<KeyValuePair<LangExpression, LangExpression>>();

            foreach (var (rawKey, rawValue) in EnumerateDictionaryEntries(dictionary))
            {
                var key = ObjToValue(rawKey, position);
                var value = ObjToValue(rawValue, position);
                pairs.Add(new KeyValuePair<LangExpression, LangExpression>(key, value));
            }

            // 构造函数已把已求值的 LangValueType 键值对解包进 Value（含反序列化来源）。
            return new DictionaryLangValue(pairs);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return StringLangValue.Create($"字典转换失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 处理字典转换（向后兼容）
    /// </summary>
    internal static LangValueType HandleDictionaryConversion(Dictionary<object, object> dict, SourcePosition position)
    {
        return new DictionaryLangValue(dict.Select(x =>
        {
            var key = ObjToValue(x.Key, position);
            var val = ObjToValue(x.Value, position);
            return new KeyValuePair<LangExpression, LangExpression>(key, val);
        }).ToList());
    }

    /// <summary>
    /// 处理元组类型转换
    /// </summary>
    internal static LangValueType HandleTupleConversion(object tuple, SourcePosition position)
    {
        try
        {
            // 虚拟机元组是右嵌套 Tuple 但有登记的扁平形状；ValueTuple 本身是扁平 ITuple。
            if (Old8Lang.Runtime.VmTupleShape.TryGetElements(tuple, out var tupleElements))
            {
                var elements = new List<LangExpression>(tupleElements.Length);
                var itemValues = new List<LangValueType>(tupleElements.Length);
                foreach (var element in tupleElements)
                {
                    var langValue = ObjToValue(element, position);
                    elements.Add(langValue);
                    itemValues.Add(langValue);
                }

                var tupleValue = new TupleLangValue(elements, position);
                tupleValue.ItemValues.AddRange(itemValues);
                return tupleValue;
            }

            return StringLangValue.Create($"不支持的元组类型: {tuple.GetType().Name}");
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return StringLangValue.Create($"元组转换失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 尝试自定义类型转换
    /// 对于 C# 自定义类和未识别的类型，使用 NativeAnyLangValue 包装
    /// </summary>
    internal static LangValueType TryCustomConversion(object value, SourcePosition position)
    {
        try
        {
            var valueType = value.GetType();

            // 跳过 .NET 基础类型和常见系统类型
            if (valueType.Namespace?.StartsWith("System") == true &&
                !valueType.IsClass || valueType.IsPrimitive)
            {
                // 对于系统类型，尝试转换为字符串
                return StringLangValue.Create(value.ToString() ?? "null");
            }

            // 对于自定义类型，使用 NativeAnyLangValue 包装
            // 这保留了类型信息，允许访问成员和调用方法
            return new NativeAnyLangValue(value, position);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 最后的备选方案：转换为字符串
            return StringLangValue.Create($"[{value.GetType().Name} 转换失败: {ex.Message}]");
        }
    }

    /// <summary>
    /// 检查是否为泛型集合类型（排除 string）
    /// </summary>
    internal static bool IsGenericCollectionType(Type type)
    {
        // 排除 string 类型，虽然它实现了 IEnumerable<char>
        if (type == typeof(string))
        {
            return false;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>))
        {
            return true;
        }

        var enumerableInterface = type.GetInterface("System.Collections.Generic.IEnumerable`1");
        if (enumerableInterface is not null)
        {
            var args = enumerableInterface.GetGenericArguments();
            if (args.Length > 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 检查是否为字典类型
    /// </summary>
    internal static bool IsDictionaryType(Type type)
    {
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            return true;
        }

        var dictionaryInterface = type.GetInterface("System.Collections.Generic.IDictionary`2");
        if (dictionaryInterface is not null)
        {
            var args = dictionaryInterface.GetGenericArguments();
            if (args.Length >= 2)
            {
                return true;
            }
        }

        // 只实现只读泛型字典接口的宿主类型（如自定义只读行对象）同样按字典转换
        var readOnlyDictionaryInterface = type.GetInterface("System.Collections.Generic.IReadOnlyDictionary`2");
        if (readOnlyDictionaryInterface is not null)
        {
            var args = readOnlyDictionaryInterface.GetGenericArguments();
            if (args.Length >= 2)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 检查是否为元组类型
    /// </summary>
    internal static bool IsTupleType(Type type)
    {
        return type.FullName?.StartsWith("System.Tuple") == true ||
               type.FullName?.StartsWith("System.ValueTuple") == true;
    }

    #region ValueToObj - Old8Lang 值到 .NET 对象的统一转换

    /// <summary>
    /// 将 Old8Lang 值类型转换为 .NET 对象（统一转换方法）
    /// </summary>
    /// <param name="value">要转换的 Old8Lang 值</param>
    /// <returns>对应的 .NET 对象</returns>
    /// <remarks>
    /// 这是 ObjToValue 的镜像方法，确保双向转换的对称性。
    /// 支持的转换类型包括：
    /// - IntLangValue → int
    /// - DoubleLangValue → double
    /// - StringLangValue → string
    /// - CharLangValue → char
    /// - BoolLangValue → bool
    /// - NullLangValue → null
    /// - ListLangValue → List&lt;object&gt;
    /// - ArrayLangValue → object[]
    /// - DictionaryLangValue → Dictionary&lt;object, object&gt;
    /// - TupleLangValue → Tuple&lt;object, object&gt;
    /// - VoidLangValue → null
    /// - FuncLangValue → Delegate (保留引用)
    /// - Instance → 保留实例引用
    /// - 其他类型 → 调用 GetValue() 或返回字符串表示
    /// </remarks>
    public static object? ValueToObj(LangValueType? value)
    {
        if (value is null)
        {
            return null;
        }

        return value switch
        {
            // 基本类型
            NullLangValue => null,
            VoidLangValue => null,
            IntLangValue intVal => intVal.Value,
            DoubleLangValue doubleVal => doubleVal.Value,
            StringLangValue strVal => strVal.Value,
            CharLangValue charVal => charVal.Value,
            BoolLangValue boolVal => boolVal.Value,

            // 集合类型
            ListLangValue listVal => ValueToObjList(listVal),
            ArrayLangValue arrayVal => ValueToObjArray(arrayVal),
            DictionaryLangValue dictVal => ValueToObjDictionary(dictVal),
            TupleLangValue tupleVal => tupleVal.GetValue(),
            BytesLangValue bytesVal => bytesVal.GetValue(),

            // 函数和实例类型（保留引用）
            FuncLangValue funcVal => funcVal,
            AsyncFuncLangValue asyncFuncVal => asyncFuncVal,
            Instance instance => instance,

            // 任意类型（自定义类实例）
            AnyLangValue anyVal => anyVal,

            // Native 类型包装
            NativeAnyLangValue nativeAny => nativeAny.GetNativeObject() ?? nativeAny,
            NativeStaticAny nativeStatic => nativeStatic,

            // 类型值
            TypeLangValue typeVal => typeVal,

            // 异步类型
            TaskLangValue taskVal => taskVal,
            ThreadLangValue threadVal => threadVal,
            CancellationTokenLangValue tokenVal => tokenVal,

            // 其他类型，尝试使用 GetValue() 或返回自身
            _ => ValueToObjFallback(value)
        };
    }

    /// <summary>
    /// 将 ListLangValue 转换为 List&lt;object&gt;
    /// </summary>
    internal static List<object?> ValueToObjList(ListLangValue listVal)
    {
        var result = new List<object?>();

        // 优先使用 Values 字段（已运行的结果）
        if (listVal.Values is { Count: > 0 })
        {
            foreach (var item in listVal.Values)
            {
                result.Add(ValueToObj(item));
            }
        }

        return result;
    }

    /// <summary>
    /// 将 ArrayLangValue 转换为 object[]
    /// </summary>
    internal static object?[] ValueToObjArray(ArrayLangValue arrayVal)
    {
        var runResult = arrayVal.RunResult;
        if (runResult.Length == 0)
        {
            return [];
        }

        var result = new object?[runResult.Length];
        for (int i = 0; i < runResult.Length; i++)
        {
            result[i] = ValueToObj(runResult[i]);
        }

        return result;
    }

    /// <summary>
    /// 将 DictionaryLangValue 转换为 Dictionary&lt;object, object&gt;
    /// </summary>
    internal static Dictionary<object, object?> ValueToObjDictionary(DictionaryLangValue dictVal)
    {
        var result = new Dictionary<object, object?>();

        // 使用 Value 字段（已运行的键值对）
        foreach (var (key, value) in dictVal.Value)
        {
            var objKey = ValueToObj(key) ?? new object();
            var objValue = ValueToObj(value);
            result[objKey] = objValue;
        }

        return result;
    }

    /// <summary>
    /// 回退转换方法，用于处理无法直接转换的类型
    /// </summary>
    internal static object? ValueToObjFallback(LangValueType value)
    {
        try
        {
            // 尝试调用 GetValue() 方法
            var result = value.GetValue();

            // 如果返回的是默认的空 object，尝试返回字符串表示
            if (result?.GetType() == typeof(object) && result.Equals(new object()))
            {
                return value.ToDisplayString();
            }

            return result;
        }
        catch (Exception caughtException) when (caughtException is Old8Exception or System.Reflection.TargetInvocationException or System.Reflection.AmbiguousMatchException or System.Reflection.ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
            // 如果失败，返回字符串表示
            return value.ToDisplayString();
        }
    }

    #endregion
}
