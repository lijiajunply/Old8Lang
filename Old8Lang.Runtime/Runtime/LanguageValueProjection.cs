using System.Collections;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Runtime;

/// <summary>
/// 语言类实例到普通字段字典的统一取值规则，供 JSON、MessagePack 与数据库写入共用
/// </summary>
/// <remarks>
/// 只取公开的实例字段和属性：私有、受保护、静态成员以及编译器生成的隐藏字段都不会出现。
/// </remarks>
public static class LanguageValueProjection
{
    /// <summary>
    /// 嵌套上限，与 System.Text.Json 的默认深度一致；同时用于截断循环引用
    /// </summary>
    public const int MaxDepth = 64;

    private static readonly Dictionary<string, object?> NoFields = [];

    /// <summary>
    /// 取类、记录或联合类型实例的公开字段；不是语言对象时返回 <c>false</c>
    /// </summary>
    /// <param name="value">任一执行后端的值。</param>
    /// <param name="manager">解释器作用域，用于执行属性 getter；为空时读取自动属性的存储字段。</param>
    /// <param name="fields">按声明顺序排列的字段，值保持后端原样。</param>
    public static bool TryGetObjectFields(
        object? value,
        VariateManager? manager,
        out IReadOnlyDictionary<string, object?> fields)
    {
        var found = GetUnionFields(value) ?? GetRecordFields(value) ?? value switch
        {
            BytecodeObjectInstance instance => GetVmFields(instance),
            IlClassInstance instance => GetIlFields(instance),
            AnyLangValue instance => GetInterpreterFields(instance, manager),
            _ => null
        };
        fields = found ?? NoFields;
        return found is not null;
    }

    /// <summary>
    /// 递归把语言对象换成字段字典，并去掉语言值包装。
    /// 标量、字典键和强类型数组保持原有 CLR 类型，宿主对象原样返回。
    /// </summary>
    public static object? ToPlain(object? value, VariateManager? manager = null) => ToPlain(value, manager, 0);

    private static object? ToPlain(object? value, VariateManager? manager, int depth)
    {
        if (depth > MaxDepth)
        {
            throw new HostArgumentException("值嵌套过深或包含循环引用。");
        }

        if (TryGetObjectFields(value, manager, out var fields))
        {
            return fields.ToDictionary(field => field.Key, field => ToPlain(field.Value, manager, depth + 1));
        }

        return value switch
        {
            null or NullLangValue or VoidLangValue => null,
            DictionaryLangValue dictionary => ToPlainDictionary(
                dictionary.Value.Select(entry => ((object?)entry.Key, (object?)entry.Value)), manager, depth),
            IDictionary dictionary => ToPlainDictionary(
                dictionary.Keys.Cast<object>().Select(key => ((object?)key, dictionary[key])), manager, depth),
            ListLangValue list => ToPlainList(list.Values, manager, depth),
            ArrayLangValue array => ToPlainList(array.RunResult, manager, depth),
            TupleLangValue tuple => ToPlainList(tuple.ItemValues, manager, depth),
            NamedTupleValue tuple => ToPlainList(tuple.Elements, manager, depth),
            Array array when array.GetType().GetElementType() is { } type && (type.IsPrimitive || type == typeof(string)) => array,
            IList list => ToPlainList(list, manager, depth),
            LangValueType langValue when LangValueType.ValueToObj(langValue) is var plain and not LangValueType => plain,
            LangValueType langValue => throw new HostArgumentException($"不支持类型 '{langValue.TypeToString()}'。"),
            Delegate or IlCallable or ClosureValue or FunctionMetadata => throw new HostArgumentException("不支持函数类型。"),
            _ when VmTupleShape.TryGetElements(value, out var elements) => ToPlainList(elements, manager, depth),
            _ => value
        };
    }

    private static List<object?> ToPlainList(IEnumerable items, VariateManager? manager, int depth) =>
        [.. items.Cast<object?>().Select(item => ToPlain(item, manager, depth + 1))];

    private static Dictionary<object, object?> ToPlainDictionary(
        IEnumerable<(object? Key, object? Value)> entries, VariateManager? manager, int depth)
    {
        var result = new Dictionary<object, object?>();
        foreach (var (key, value) in entries)
        {
            var plainKey = ToPlain(key, manager, depth + 1) ?? throw new HostArgumentException("字典的键不能为 null。");
            result[plainKey] = ToPlain(value, manager, depth + 1);
        }

        return result;
    }

    private static Dictionary<string, object?>? GetUnionFields(object? value)
    {
        if (!UnionRuntime.TryGetUnionParts(value, out var name, out var tagName, out var tags, out var payload,
                out var identity, out var typeArguments))
        {
            return null;
        }

        var tag = tags.FirstOrDefault(candidate => string.Equals(candidate.Name, tagName, StringComparison.Ordinal))
                  ?? throw new InvalidOperationError(default(SourcePosition), $"union '{name}' 含未知标签 '{tagName}'");
        var payloadFields = new Dictionary<string, object?>(StringComparer.Ordinal);
        for (var i = 0; i < tag.Fields.Count; i++)
        {
            payloadFields[tag.Fields[i].Name] = i < payload.Count ? payload[i] : null;
        }

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["$union"] = name,
            ["$unionId"] = UnionRuntime.GetExternalDeclarationIdentity(identity),
            ["$typeArgs"] = UnionRuntime.NormalizeExternalTypeArguments(typeArguments).ToList(),
            ["$tag"] = tagName,
            ["$payload"] = payloadFields
        };
    }

    private static Dictionary<string, object?>? GetRecordFields(object? value)
    {
        if (!RecordRuntime.TryGetRecordPositionalItems(value, out _, out _) ||
            RecordRuntime.GetRecordFieldDefinitions(value) is not { } definitions)
        {
            return null;
        }

        var result = new Dictionary<string, object?>(definitions.Count, StringComparer.Ordinal);
        foreach (var (name, _) in definitions)
        {
            if (RecordRuntime.TryGetRecordField(value, name, out var fieldValue))
                result[name] = fieldValue;
        }

        return result;
    }

    private static Dictionary<string, object?> GetIlFields(IlClassInstance instance)
    {
        var result = new Dictionary<string, object?>();
        foreach (var (name, value) in instance.GetJsonMembers())
            result[name] = value;
        return result;
    }

    private static Dictionary<string, object?> GetInterpreterFields(AnyLangValue instance, VariateManager? manager)
    {
        var result = new Dictionary<string, object?>();
        foreach (var (name, value) in instance.InstanceData)
        {
            if (PropertyRuntime.IsHiddenName(name))
                continue;
            var fieldDef = instance.Metadata.FieldTable.LookupField(name);
            if (fieldDef is not null && !fieldDef.IsAccessibleFrom(false))
                continue;
            result[name] = value;
        }
        foreach (var method in instance.Metadata.MethodTable.GetAllMethods())
        {
            if (method.IsStatic || !method.MethodName.StartsWith(PropertyRuntime.GetterPrefix, StringComparison.Ordinal))
                continue;
            if (method.HasModifier(AccessModifierType.Private) || method.HasModifier(AccessModifierType.Protected))
                continue;
            var propertyName = method.MethodName[PropertyRuntime.GetterPrefix.Length..];
            if (manager is not null)
            {
                result[propertyName] = instance.ReflectionInvokeMethod(method.MethodName, [], manager);
                continue;
            }
            var backing = PropertyRuntime.BackingFieldName(propertyName);
            if (instance.InstanceData.TryGetValue(backing, out var value))
                result[propertyName] = value;
        }
        return result;
    }

    private static Dictionary<string, object?> GetVmFields(BytecodeObjectInstance instance)
    {
        var result = new Dictionary<string, object?>();
        if (instance.Layout is not { } layout)
        {
            foreach (var (name, value) in instance.Fields)
            {
                if (!PropertyRuntime.IsHiddenName(name))
                    result[name] = value;
            }

            return result;
        }

        var members = layout.Public;
        foreach (var name in members.FieldNames)
        {
            if (!PropertyRuntime.IsHiddenName(name) && instance.Fields.TryGetValue(name, out var value))
                result[name] = value;
        }

        // 混入等未在类链中声明的字段没有访问限制信息，按公开处理。
        foreach (var (name, value) in instance.Fields)
        {
            if (!PropertyRuntime.IsHiddenName(name) && !members.Declares(name))
                result[name] = value;
        }

        foreach (var name in members.PropertyNames)
        {
            if (VMContext.CurrentVM is { } vm)
                result[name] = vm.InvokeInstanceMethod(instance, PropertyRuntime.GetterPrefix + name, []);
            else if (instance.Fields.TryGetValue(PropertyRuntime.BackingFieldName(name), out var value))
                result[name] = value;
        }

        return result;
    }
}
