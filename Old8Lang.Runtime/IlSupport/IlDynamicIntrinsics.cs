using System.Collections;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.Execution;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译代码使用的动态语义原语：不依赖 AST 解释执行，按 Old8Lang 运行时值规则完成运算与访问。
/// </summary>
public static partial class IlDynamicIntrinsics
{
    public static bool RequireConditionBool(object? value) => IlValueBridge.RequireConditionBoolean(value);

    public static bool RequireConditionBool(object? value, SourcePosition position) =>
        IlValueBridge.RequireConditionBoolean(value, position);

    public static bool IsNull(object? value) => value is null or NullLangValue;

    public static object? NullishCoalesce(object? left, Func<object?> rightFactory) =>
        IsNull(left) ? rightFactory() : left;


    public static object? GetIndexSafe(object? collection, object? key) =>
        IsNull(collection) ? null : GetIndex(collection, key);

    public static object? GetIndexSafe(object? collection, Func<object?> keyFactory) =>
        IsNull(collection) ? null : GetIndex(collection, keyFactory());

    public static object? Condition(bool condition, Func<object?> whenTrue, Func<object?> whenFalse) =>
        condition ? whenTrue() : whenFalse();

    public static object?[] SnapshotSpread(object? value)
    {
        if (value is null)
        {
            throw new TypeError(new SourcePosition(), "集合类型", "null", "展开语法右侧不能是 null");
        }
        if (value is string or DictionaryLangValue or System.Collections.IDictionary)
        {
            throw new TypeError(new SourcePosition(), "数组或列表", value.GetType().Name,
                "展开语法右侧必须是数组或列表");
        }
        if (value is object?[] array) return [.. array];
        if (value is System.Collections.IList list)
        {
            var copy = new object?[list.Count];
            for (var i = 0; i < copy.Length; i++) copy[i] = list[i];
            return copy;
        }
        if (value is ILangList langList)
        {
            return [.. langList.GetItems().Select(UnwrapResult)];
        }
        if (value is System.Collections.IEnumerable enumerable)
        {
            var items = new List<object?>();
            foreach (var item in enumerable) items.Add(item);
            return [.. items];
        }
        throw new TypeError(new SourcePosition(), "数组或列表", value.GetType().Name,
            "展开语法右侧必须是数组或列表");
    }

    public static object? BuildCollection(object?[] items, bool[] isSpread, bool asArray)
    {
        var values = new List<object?>();
        for (var i = 0; i < items.Length; i++)
        {
            if (i < isSpread.Length && isSpread[i])
            {
                foreach (var item in SnapshotSpread(items[i]))
                {
                    values.Add(item);
                }
            }
            else
            {
                values.Add(items[i]);
            }
        }

        return asArray ? values.ToArray() : values;
    }

    public static object? BuildCollectionLazy(Func<object?>[] factories, bool[] isSpread, bool asArray)
    {
        var values = new List<object?>();
        for (var i = 0; i < factories.Length; i++)
        {
            var item = factories[i]();
            if (i < isSpread.Length && isSpread[i])
            {
                foreach (var spreadItem in SnapshotSpread(item))
                {
                    values.Add(spreadItem);
                }
            }
            else
            {
                values.Add(item);
            }
        }

        return asArray ? values.ToArray() : values;
    }

    public static object? PostIncrement(ref object? slot, bool isIncrement, SourcePosition position) =>
        PostIncrement(ref slot, isIncrement, position, annotation: null);

    public static int PostIncrementInt(ref int slot, bool isIncrement, SourcePosition position, string? annotation)
    {
        var old = slot;
        var next = isIncrement ? (int)Add(old, 1)! : (int)Sub(old, 1)!;
        if (!string.IsNullOrWhiteSpace(annotation))
        {
            var validated = ValidateType(next, annotation, "变量", position);
            var raw = validated is LangValueType langValue ? IlValueBridge.Unwrap(langValue) : validated;
            next = validated is int value
                ? value
                : System.Convert.ToInt32(raw, System.Globalization.CultureInfo.InvariantCulture);
        }
        slot = next;
        return old;
    }

    public static object? PostIncrement(ref object? slot, bool isIncrement, SourcePosition position,
        string? annotation)
    {
        var old = slot;
        if (old is not (int or double))
            throw new InvalidOperationError(position,
                TypeSystem.PostfixUpdateRules.BuildNonNumericMessage(TypeSystem.PostfixUpdateRules.DescribeBoxed(old)));
        // 只有即将溢出时才登记位置，正常自增不付出额外开销。
        if (old is int value && value == (isIncrement ? int.MaxValue : int.MinValue))
            IlExecutionLocationTracker.Mark(position.FileName, position.Line, position.Column);
        var next = isIncrement ? Add(old, 1) : Sub(old, 1);
        if (!string.IsNullOrWhiteSpace(annotation))
        {
            var wrapped = Old8Lang.AST.Expression.LangValueType.ObjToValue(next, position);
            var validated = TypeSystem.TypeChecker.ValidateAssignmentValue(annotation, wrapped, position,
                "变量", $"变量赋值类型不匹配（期望 {annotation}）");
            next = UnwrapResult(validated);
        }

        slot = next;
        return old;
    }

    public static T RejectPostfixUpdate<T>(T value, SourcePosition position) =>
        throw new InvalidOperationError(position,
            TypeSystem.PostfixUpdateRules.BuildNonNumericMessage(TypeSystem.PostfixUpdateRules.DescribeBoxed(value)));

    public static object? GetIndex(object? collection, object? key)
    {
        if (collection is IlClassInstance classInstance &&
            classInstance.TryInvokeMethodValue("_getitem", new IlCallArguments([key], []), out var itemResult))
        {
            return itemResult;
        }

        if (collection is string text && key is int charIndex)
        {
            return IlIndexHelper.GetStringChar(text, charIndex);
        }

        if (collection is DictionaryLangValue)
        {
            return IlIndexHelper.GetDynamicObjectItem(collection, key);
        }

        if (collection is Array array)
        {
            return IlIndexHelper.GetArrayItem(array, IlIndexHelper.ToIntIndexKey(key));
        }

        if (collection is IList rawList)
        {
            return IlIndexHelper.GetListItem(rawList, IlIndexHelper.ToIntIndexKey(key));
        }

        if (collection is ILangList list)
        {
            var items = list.GetItems().ToList();
            var index = IlIndexHelper.Normalize(IlIndexHelper.ToIntIndexKey(key), items.Count);
            if (index < 0 || index >= items.Count)
            {
                throw new IndexError(new SourcePosition(), index, items.Count);
            }

            return UnwrapResult(items[index]);
        }

        return IlIndexHelper.GetDynamicObjectItem(collection, key);
    }

    public static object? SetIndex(object? collection, object? key, object? value)
    {
        if (collection is Old8Lang.AST.Expression.Value.TupleLangValue)
        {
            throw new TypeError(new SourcePosition(), "无法对类型 Tuple 执行索引赋值");
        }

        if (collection is IlClassInstance classInstance &&
            classInstance.TryInvokeMethodValue("_setitem", new IlCallArguments([key, value], []), out _))
        {
            return collection;
        }

        if (collection is DictionaryLangValue)
        {
            return IlIndexHelper.SetObjectItem(collection, key, value);
        }

        if (collection is ILangList list)
        {
            list.Set(IlValueBridge.Wrap(key), IlValueBridge.Wrap(value));
            return collection;
        }

        if (collection is IList && Old8Lang.Execution.NativeListElementAnnotationStore
                .GetElementAnnotation(collection) is { } elementAnnotation)
        {
            value = ValidateType(value, elementAnnotation, "列表元素",
                IlExecutionLocationTracker.CurrentPosition ?? new SourcePosition());
        }

        return IlIndexHelper.SetObjectItem(collection, key, value);
    }

    public static object? Slice(object? collection, object? start, object? end, object? step)
    {
        var stepValue = step is null ? 1 : ToInt(step);
        if (stepValue == 0)
        {
            throw new InvalidOperationError(new SourcePosition(), "切片步长不能为0");
        }

        if (collection is object?[] objectArray)
        {
            var indices = SliceIndices(objectArray.Length, start, end, stepValue);
            var result = new object?[indices.Length];
            for (var i = 0; i < indices.Length; i++) result[i] = objectArray[indices[i]];
            return result;
        }

        if (collection is List<object?> objectList)
        {
            var indices = SliceIndices(objectList.Count, start, end, stepValue);
            var result = new List<object?>(indices.Length);
            foreach (var index in indices) result.Add(objectList[index]);
            return result;
        }

        if (collection is string text)
        {
            var indices = SliceIndices(text.Length, start, end, stepValue);
            var chars = new char[indices.Length];
            for (var i = 0; i < indices.Length; i++) chars[i] = text[indices[i]];
            return new string(chars);
        }

        var wrapped = IlValueBridge.Wrap(collection);
        if (wrapped is not ILangList list)
        {
            throw new InvalidOperationError(new SourcePosition(),
                $"类型 '{collection?.GetType().Name ?? "null"}' 不支持切片操作");
        }

        var length = list.GetLength();
        var startValue = start is null
            ? (stepValue > 0 ? 0 : length - 1)
            : ToInt(start);
        var endValue = end is null
            ? (stepValue > 0 ? length : -1)
            : ToInt(end);
        return UnwrapResult(list.Slice(startValue, endValue, stepValue));
    }

    private static int[] SliceIndices(int length, object? start, object? end, int step)
    {
        var result = new List<int>();
        if (step > 0)
        {
            var startValue = start is null ? 0 : ToInt(start);
            var endValue = end is null ? length : ToInt(end);
            if (startValue < 0) startValue += length;
            if (endValue < 0) endValue += length;
            startValue = Math.Max(0, Math.Min(startValue, length));
            endValue = Math.Max(0, Math.Min(endValue, length));
            for (var i = startValue; i < endValue; i += step) result.Add(i);
        }
        else
        {
            var startValue = start is null ? length - 1 : ToInt(start);
            var endValue = end is null ? -1 : ToInt(end);
            if (startValue < -1) startValue += length;
            if (endValue < -1) endValue += length;
            if (startValue >= length) startValue = length - 1;
            if (startValue < -1) startValue = -1;
            if (endValue >= length) endValue = length - 1;
            for (var i = startValue; i > endValue; i += step) result.Add(i);
        }
        return [.. result];
    }

    public static object? CreateRange(object? start, object? end, object? step, bool includeStart, bool includeEnd)
    {
        var startValue = start is ILiteralSyntax literalStart ? literalStart.LiteralValue : UnwrapNative(start);
        var endValue = end is ILiteralSyntax literalEnd ? literalEnd.LiteralValue : UnwrapNative(end);
        var stepValue = step is null ? 1 : RequireRangeStep(UnwrapNative(step));
        var range = RangeLangValue.CreateRange(startValue, endValue, stepValue, includeStart, includeEnd, new SourcePosition());
        return range switch
        {
            char[] characters => characters,
            int[] integers => integers,
            _ => range
        };
    }

    private static int RequireRangeStep(object? step) => step switch
    {
        int value => value,
        IntLangValue langValue => langValue.Value,
        _ => throw new TypeError(new SourcePosition(), "范围步长必须是整数")
    };

    public static object? NewList(object?[] items) => new List<object?>(items);

    public static object? NewArray(object?[] items) => items;

    public static object? NewDictionary(KeyValuePair<object?, object?>[] entries)
    {
        var dictionary = new Dictionary<object, object?>();
        foreach (var entry in entries)
        {
            if (entry.Key is null)
            {
                throw new InvalidOperationError(new SourcePosition(), "字典的键不能为 null");
            }

            dictionary[entry.Key] = entry.Value;
        }

        return dictionary;
    }

    public static object? NewTuple(object?[] items, string?[]? fieldNames = null)
    {
        var values = new List<LangValueType>(items.Length);
        foreach (var item in items) values.Add(IlValueBridge.Wrap(item));
        return TupleLangValue.FromValues(values, fieldNames);
    }

    public static object?[] BuildPositionalArguments(object?[] items, bool[] isSpread)
    {
        var values = new List<object?>();
        for (var i = 0; i < items.Length; i++)
        {
            if (i < isSpread.Length && isSpread[i])
            {
                if (items[i] is null)
                {
                    throw new TypeError(new SourcePosition(), "集合类型", "null", "实参展开右侧不能是 null");
                }

                foreach (var item in Enumerate(items[i])) values.Add(item);
            }
            else
            {
                values.Add(items[i]);
            }
        }

        return [.. values];
    }

    public static object?[] DestructureArrayFixed(object? value, int count) =>
        RestDestructuringRuntime.StageArrayFixed(value, count, null, true);

    public static object?[] DestructureTupleFixed(object? value, int count)
    {
        var staged = RestDestructuringRuntime.StageTupleFixed(value, count, null, true);
        for (var i = 0; i < staged.Length; i++) staged[i] = NormalizeStaged(staged[i]);
        return staged;
    }

    public static object?[] DestructureArrayRest(object? value, int fixedCount, bool captureTail)
    {
        var staged = RestDestructuringRuntime.Stage(value, fixedCount, captureTail);
        for (var i = 0; i < staged.Length; i++) staged[i] = NormalizeStaged(staged[i]);
        return staged;
    }

    public static object? GetProperty(object? receiver, string propertyName, SourcePosition position, IRuntimeContext? manager = null)
    {
        if (receiver is IlClassInstance instance)
        {
            if (instance.TryGetField(propertyName, out var fieldValue)) return fieldValue;
            throw new NameError(position, propertyName);
        }

        return IlBuiltInBridge.GetMember(receiver, propertyName, position, manager);
    }

    public static void SetProperty(object? receiver, string propertyName, object? value, SourcePosition position)
    {
        if (receiver is null)
        {
            throw new NullReferenceError(position, $"无法写入 null 的成员 '{propertyName}'");
        }

        if (receiver is Old8Lang.AST.Expression.Value.DistinctValueLangValue distinctValue)
        {
            throw new InvalidOperationError(distinctValue, $"强类型别名 '{distinctValue.TypeName}' 的 'Value' 为只读成员，不能写入");
        }

        if (receiver is ThreadLangValue threadValue)
        {
            switch (propertyName)
            {
                case "Name":
                    threadValue.Name = value as string ?? value?.ToString();
                    return;
                case "IsBackground":
                    threadValue.IsBackground = ToBool(value);
                    return;
                case "Priority":
                    threadValue.Priority = ToInt(value);
                    return;
                default:
                    throw new AttributeError(position, propertyName, "ThreadLangValue");
            }
        }

        if (receiver is IlClassInstance instance)
        {
            if (instance.GetConstrainedFieldAnnotation(propertyName) is { } constraint)
                value = ValidateType(value, constraint, propertyName, position);
            if (instance.TrySetField(propertyName, value))
            {
                instance.MarkRequiredAssigned(propertyName);
                return;
            }

            var call = new IlCallArguments([value], []);
            if (instance.TryInvokeMethodValue(Old8Lang.AST.PropertyRuntime.SetterName(propertyName), call, out _))
            {
                instance.MarkRequiredAssigned(propertyName);
                return;
            }

            var initSetterName = Old8Lang.AST.PropertyRuntime.InitSetterName(propertyName);
            if (instance.HasMethodNamed(initSetterName))
            {
                PropertyInitGuard.EnsureInitializing(instance, propertyName);
                if (instance.TryInvokeMethodValue(initSetterName, call, out _))
                {
                    instance.MarkRequiredAssigned(propertyName);
                    return;
                }
            }

            throw new AttributeError(position, propertyName, instance.ClassName);
        }

        throw new AttributeError(position, propertyName, receiver.GetType().Name);
    }

    public static object? SafeGetMember(object? receiver, string memberName,
        SourcePosition position, IRuntimeContext? manager = null) =>
        IsNull(receiver) ? null : IlBuiltInBridge.GetMember(receiver, memberName, position, manager);

    public static object? SafeInvokeInstance(object? receiver, string methodName,
        Func<object?[]> argumentsFactory, SourcePosition position, IRuntimeContext? manager = null,
        KeyValuePair<string, object?>[]? namedArguments = null, string? callerClassName = null,
        string[]? callerClassChain = null)
    {
        if (IsNull(receiver))
            return null;
        return IlStructuredConcurrency.RegisterTaskResult(
            IlBuiltInBridge.InvokeInstance(receiver, methodName, argumentsFactory(), position, manager,
                namedArguments, callerClassName, callerClassChain));
    }

    private static object? NormalizeStaged(object? value) =>
        value is LangValueType langValue ? UnwrapResult(langValue) : value;

    public static IEnumerable<object?> Enumerate(object? collection) => Enumerate(collection, default);

    public static IEnumerable<object?> Enumerate(object? collection, SourcePosition position)
    {
        switch (collection)
        {
            case null:
                throw new TypeError(position, "集合类型", "null", "无法遍历 null");
            case string text:
                foreach (var ch in text) yield return ch;
                yield break;
            case Array array:
                foreach (var item in array) yield return item;
                yield break;
            case IDictionary dictionary:
                foreach (DictionaryEntry entry in dictionary)
                    yield return NewTuple([entry.Key, entry.Value]);
                yield break;
            case IEnumerable enumerable:
                foreach (var item in enumerable) yield return item;
                yield break;
            case IAsyncEnumerable<object?> asyncEnumerable:
                foreach (var item in IlAsyncIntrinsics.EnumerateBlocking(asyncEnumerable)) yield return item;
                yield break;
            case ILangList list:
                foreach (var item in list.GetItems()) yield return UnwrapResult(item);
                yield break;
            case LangValueType langValue:
                if (langValue is ILangList langList)
                {
                    foreach (var item in langList.GetItems()) yield return UnwrapResult(item);
                    yield break;
                }

                throw new TypeError(position, "集合类型", langValue.TypeToString(), "无法遍历该值");
            default:
                throw new TypeError(position, "集合类型", collection.GetType().Name, "无法遍历该值");
        }
    }

    public static object?[] Destructure(object? value, int count)
    {
        var items = Enumerate(value).ToArray();
        if (items.Length < count)
        {
            throw new InvalidOperationError(new SourcePosition(),
                $"数组解构赋值元素不足：需要至少 {count} 个，实际 {items.Length} 个");
        }

        return items;
    }

    public static string ToDisplayString(object? value) => IlValueBridge.Wrap(value).ToDisplayString();

    public static string FormatTemplate(object? value, string? format, int? alignment, SourcePosition position) =>
        CommonTextRuntime.FormatObject(IlValueBridge.Wrap(value), format, alignment, position);

    public static int ToInt(object? value) => value switch
    {
        int intValue => intValue,
        long longValue => checked((int)longValue),
        short shortValue => shortValue,
        byte byteValue => byteValue,
        sbyte sbyteValue => sbyteValue,
        uint uintValue => checked((int)uintValue),
        double doubleValue => checked((int)doubleValue),
        float floatValue => checked((int)floatValue),
        char charValue => charValue,
        // 枚举解包后仍是自身，不能递归转换。
        EnumLangValue enumValue => enumValue.Value,
        LangValueType langValue => ToInt(IlValueBridge.Unwrap(langValue)),
        _ => throw new TypeError(new SourcePosition(), "int", value?.GetType().Name ?? "null")
    };

    public static double ToDouble(object? value) => value switch
    {
        double doubleValue => doubleValue,
        int intValue => intValue,
        long longValue => longValue,
        float floatValue => floatValue,
        char charValue => charValue,
        LangValueType langValue => ToDouble(IlValueBridge.Unwrap(langValue)),
        _ => throw new TypeError(new SourcePosition(), "double", value?.GetType().Name ?? "null")
    };

    public static bool ToBool(object? value) => value switch
    {
        bool boolValue => boolValue,
        BoolLangValue langBool => langBool.Value,
        LangValueType langValue => IlValueBridge.RequireConditionBoolean(langValue),
        _ => throw new TypeError(new SourcePosition(), "bool", value?.GetType().Name ?? "null")
    };

    public static string ToStringValue(object? value) => ToDisplayString(value);

    public static char ToChar(object? value) => value switch
    {
        char charValue => charValue,
        LangValueType langValue => ToChar(IlValueBridge.Unwrap(langValue)),
        _ => throw new TypeError(new SourcePosition(), "char", value?.GetType().Name ?? "null")
    };
}
