using System.Collections;
using System.Globalization;
using System.Reflection.Emit;
using System.Text;
using System.Text.Json;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.ValueFunctions;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// JSON 文本跨平台统一使用 LF 换行，避免 Windows 上字符串长度与文件内容随平台变化。
/// </summary>
internal static class JsonTextFormat
{
    public static string WithLfNewLines(string json) => json.Replace("\r\n", "\n");
}

/// <summary>
/// Json 函数 - 将值序列化为 JSON 字符串
/// </summary>
public sealed class JsonSerializeFunction : BaseGlobalFunction
{
    private static readonly JsonSerializerOptions DefaultOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public override string[] Names => ["JsonSerialize", "jsonSerialize", "json"];
    public override string[] ParameterNames => ["value"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);

        try
        {
            return new StringLangValue(SerializeValueForIl(results[0], manager));
        }
        catch (Exception ex)
        {
            throw new InvalidOperationError(position, $"JSON序列化失败: {ex.Message}");
        }
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        parameters[0].Accept(AST.Visitor.RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argType = parameters[0].Accept(new AST.Visitor.TypeInferenceVisitor(local));
        if (argType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argType);
        }

        var helper = typeof(JsonSerializeFunction).GetMethod(nameof(SerializeValueForIl),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static,
            null, [typeof(object)], null)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    public static string SerializeValueForIl(object? value)
    {
        return SerializeValueForIl(value, null);
    }

    public static string SerializeValueForIl(object? value, VariateManager? manager)
    {
        try
        {
            return JsonTextFormat.WithLfNewLines(
                JsonSerializer.Serialize(ToVmJsonValue(value, depth: 0, manager), DefaultOptions));
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException or Old8Exception)
        {
            var reason = ex is Old8Exception error ? error.OriginalMessage : ex.Message;
            throw new InvalidOperationError(default(SourcePosition), $"JSON序列化失败: {reason}");
        }
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(string);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        try
        {
            return JsonTextFormat.WithLfNewLines(
                JsonSerializer.Serialize(ToVmJsonValue(arguments[0], depth: 0), DefaultOptions));
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException or Old8Exception)
        {
            var reason = ex is Old8Exception error ? error.OriginalMessage : ex.Message;
            throw new InvalidOperationError(default(SourcePosition), $"JSON序列化失败: {reason}");
        }
    }

    private static object? ToVmJsonValue(object? value, int depth, VariateManager? manager = null)
    {
        // 与 System.Text.Json 的默认深度限制一致，也能在投影阶段截断循环引用。
        if (depth > 64)
            throw new JsonException("JSON 对象嵌套过深或包含循环引用");

        if (UnionRuntime.TryGetUnionParts(value, out var unionClass, out var unionTag,
                out var unionTags, out var unionPayload, out var unionIdentity, out var unionTypeArguments))
        {
            var tagDef = unionTags.FirstOrDefault(t => string.Equals(t.Name, unionTag, StringComparison.Ordinal));
            if (tagDef is null)
                throw new InvalidOperationError(default(SourcePosition), $"union '{unionClass}' 含未知标签 '{unionTag}'");
            var payloadObject = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (var i = 0; i < tagDef.Fields.Count; i++)
            {
                var fieldValue = i < unionPayload.Count ? unionPayload[i] : null;
                if (fieldValue is NullLangValue) fieldValue = null;
                payloadObject[tagDef.Fields[i].Name] = ToVmJsonValue(fieldValue, depth + 1, manager);
            }
            return new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["$union"] = unionClass,
                ["$unionId"] = UnionRuntime.GetExternalDeclarationIdentity(unionIdentity),
                ["$typeArgs"] = UnionRuntime.NormalizeExternalTypeArguments(unionTypeArguments).ToList(),
                ["$tag"] = unionTag,
                ["$payload"] = payloadObject
            };
        }

        if (RecordRuntime.TryGetRecordPositionalItems(value, out _, out _) &&
            RecordRuntime.GetRecordFieldDefinitions(value) is { } recordDefs)
        {
            var recordObject = new Dictionary<string, object?>(recordDefs.Count, StringComparer.Ordinal);
            foreach (var (name, _) in recordDefs)
            {
                if (RecordRuntime.TryGetRecordField(value, name, out var fieldValue))
                    recordObject[name] = ToVmJsonValue(fieldValue, depth + 1, manager);
            }
            return recordObject;
        }

        return value switch
        {
            StringLangValue text => text.Value,
            CharLangValue character => character.Value.ToString(),
            NullLangValue or VoidLangValue => null,
            BytecodeObjectInstance instance => ToVmJsonValue(GetBytecodeObjectJsonFields(instance), depth, manager),
            Old8Lang.Runtime.IlSupport.IlClassInstance ilInstance => ToVmJsonObject(
                ilInstance.GetJsonMembers().Select(member => ((object?)member.Key, (object?)member.Value)),
                depth, manager),
            AnyLangValue instance => ToVmJsonValue(GetAnyValueJsonFields(instance, manager), depth, manager),
            IDictionary dictionary => ToVmJsonObject(
                dictionary.Keys.Cast<object>().Select(key => ((object?)key, dictionary[key])), depth, manager),
            DictionaryLangValue dictionary => ToVmJsonObject(
                dictionary.Value.Select(entry => ((object?)entry.Key, (object?)entry.Value)), depth, manager),
            IList list => list.Cast<object?>().Select(item => ToVmJsonValue(item, depth + 1, manager)).ToArray(),
            ILangList list => list.GetItems().Select(item => ToVmJsonValue(item, depth + 1, manager)).ToArray(),
            EnumLangValue enumValue => enumValue.Value,
            LangValueType langValue => ToVmJsonValue(langValue.GetValue(), depth + 1, manager),
            null or string or bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal => value,
            _ => ToClrObjectJsonValue(value, depth, manager)
        };
    }

    private static Dictionary<string, object?> GetAnyValueJsonFields(AnyLangValue instance, VariateManager? manager)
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

    private static Dictionary<string, object?> GetBytecodeObjectJsonFields(BytecodeObjectInstance instance)
    {
        var result = new Dictionary<string, object?>();
        foreach (var (name, value) in instance.Fields)
        {
            if (PropertyRuntime.IsHiddenName(name))
                continue;
            var fieldDef = instance.Metadata?.Fields.FirstOrDefault(field => field.Name == name && !field.IsStatic);
            if (fieldDef is not null && fieldDef.AccessModifier != AccessModifier.Public)
                continue;
            result[name] = value;
        }
        if (instance.Metadata is { } metadata)
        {
            foreach (var method in metadata.Methods)
            {
                if (!method.Name.StartsWith(PropertyRuntime.GetterPrefix, StringComparison.Ordinal) ||
                    method.AccessModifier != AccessModifier.Public)
                    continue;
                var propertyName = method.Name[PropertyRuntime.GetterPrefix.Length..];
                var vm = Bytecode.Core.VMContext.CurrentVM;
                if (vm is not null)
                {
                    result[propertyName] = vm.InvokeInstanceMethod(instance, method.Name, []);
                    continue;
                }
                var backing = PropertyRuntime.BackingFieldName(propertyName);
                if (instance.Fields.TryGetValue(backing, out var value))
                    result[propertyName] = value;
            }
        }
        return result;
    }

    private static object ToClrObjectJsonValue(object value, int depth, VariateManager? manager)
    {
        var type = value.GetType();
        if (type.IsEnum)
        {
            return Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }

        // 支持 IL 编译生成的用户类实例：序列化公共实例字段与公开属性 getter。
        var methods = type.GetMethods(
            System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);
        var propertyGetters = methods.Where(method =>
            method.Name.StartsWith(PropertyRuntime.GetterPrefix, StringComparison.Ordinal) &&
            method.IsPublic).ToList();
        var fields = type.GetFields(
            System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);
        if (fields.Length > 0 || propertyGetters.Count > 0)
        {
            var dict = new Dictionary<string, object?>();
            foreach (var field in fields)
            {
                if (!field.IsPublic || field.Name.StartsWith('<') || PropertyRuntime.IsHiddenName(field.Name))
                    continue;
                dict[field.Name] = ToVmJsonValue(field.GetValue(value), depth + 1, manager);
            }

            foreach (var getter in propertyGetters)
            {
                var propertyName = getter.Name[PropertyRuntime.GetterPrefix.Length..];
                dict[propertyName] = ToVmJsonValue(getter.Invoke(value, null), depth + 1, manager);
            }

            if (dict.Count > 0 || type.IsClass && type != typeof(string))
            {
                return dict;
            }
        }

        return value;
    }

    private static Dictionary<string, object?> ToVmJsonObject(
        IEnumerable<(object? Key, object? Value)> entries, int depth, VariateManager? manager = null)
    {
        var result = new Dictionary<string, object?>();
        foreach (var (key, value) in entries)
        {
            var name = key is LangValueType langKey
                ? langKey.ToDisplayString()
                : Convert.ToString(key, CultureInfo.InvariantCulture) ?? "";
            result[name] = ToVmJsonValue(value, depth + 1, manager);
        }
        return result;
    }
}

/// <summary>
/// JsonDeserialize 函数 - 将 JSON 字符串反序列化为动态对象
/// </summary>
public sealed class JsonDeserializeFunction : BaseGlobalFunction
{
    public override string[] Names => ["JsonDeserialize", "jsonDeserialize"];
    public override string[] ParameterNames => ["json"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);

        if (results[0] is not StringLangValue jsonStr)
        {
            throw new TypeError(parameters[0], "string", results[0].GetType().Name);
        }

        var json = jsonStr.Value;
        if (string.IsNullOrEmpty(json))
        {
            throw new InvalidOperationError(position, "JSON字符串不能为空");
        }

        try
        {
            return jsonStr.ToObj();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationError(position, $"JSON反序列化失败: {ex.Message}");
        }
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        parameters[0].Accept(AST.Visitor.RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argType = parameters[0].Accept(new AST.Visitor.TypeInferenceVisitor(local));
        if (argType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argType);
        }

        var helper = typeof(JsonDeserializeFunction).GetMethod(
            nameof(DeserializeRuntime),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(object);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        return DeserializeRuntime(arguments.Length > 0 ? arguments[0] : null);
    }

    public static object? DeserializeRuntime(object? jsonArg)
    {
        if (jsonArg is not string json)
        {
            throw new InvalidOperationException("JsonDeserialize 参数必须是字符串类型");
        }

        if (string.IsNullOrEmpty(json))
        {
            throw new InvalidOperationException("JSON字符串不能为空");
        }

        using var doc = JsonDocument.Parse(json);
        return ConvertJsonElementToNative(doc.RootElement);
    }

    internal static object? ConvertJsonElementToNative(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.Object => element.EnumerateObject()
                .ToDictionary(
                    p => (object)p.Name,
                    p => ConvertJsonElementToNative(p.Value)!),
            JsonValueKind.Array => element.EnumerateArray()
                .Select(ConvertJsonElementToNative)
                .ToList(),
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetInt32(out var i)
                ? i
                : element.TryGetInt64(out var l)
                    ? l
                    : element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => element.GetRawText()
        };
    }
}

/// <summary>
/// JsonDeserializeRecord 函数 - 按给定 record 模板受检查地恢复 JSON 对象。
/// </summary>
public sealed class JsonDeserializeRecordFunction : BaseGlobalFunction
{
    public override string[] Names => ["JsonDeserializeRecord", "jsonDeserializeRecord"];
    public override string[] ParameterNames => ["json", "template"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);
        if (results[0] is not StringLangValue jsonValue)
            throw new TypeError(parameters[0], "string", results[0].GetType().Name);
        if (UnionRuntime.TryGetUnionParts(results[1], out _, out _, out _, out _))
            return (LangValueType)DeserializeRecord(jsonValue.Value, results[1], position);
        if (!RecordRuntime.IsRecordValue(results[1]))
            throw new TypeError(parameters[1], "record", results[1].GetType().Name);
        return (LangValueType)DeserializeRecord(jsonValue.Value, results[1], position);
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        foreach (var parameter in parameters)
        {
            parameter.Accept(AST.Visitor.RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var type = parameter.Accept(new AST.Visitor.TypeInferenceVisitor(local));
            if (type is { IsValueType: true })
                ilGenerator.Emit(OpCodes.Box, type);
        }
        var helper = typeof(JsonDeserializeRecordFunction).GetMethod(nameof(DeserializeRecordRuntime),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local) => typeof(object);

    protected override object ExecuteInVMInternal(object?[] arguments) =>
        DeserializeRecordRuntime(arguments.Length > 0 ? arguments[0] : null, arguments.Length > 1 ? arguments[1] : null);

    public static object DeserializeRecordRuntime(object? jsonArg, object? template) =>
        DeserializeRecord(jsonArg as string ?? throw new InvalidOperationException("JsonDeserializeRecord 参数必须是字符串类型"),
            template, default);

    private static object DeserializeRecord(string json, object? template, SourcePosition position)
    {
        if (string.IsNullOrEmpty(json))
            throw new InvalidOperationError(position, "JSON字符串不能为空");
        var isUnion = UnionRuntime.TryGetUnionParts(template, out _, out _, out _, out _);
        if (!isUnion && !RecordRuntime.IsRecordValue(template))
            throw new TypeError(position, "record", template?.GetType().Name ?? "null");
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationError(position, isUnion ? "恢复 union 需要 JSON 对象" : "恢复 record 需要 JSON 对象");
        return isUnion ? RestoreUnion(doc.RootElement, template!, position) : RestoreRecord(doc.RootElement, template!, position);
    }

    private static object RestoreUnion(JsonElement element, object template, SourcePosition position)
    {
        if (!UnionRuntime.TryGetUnionParts(template, out var unionClass, out _, out var tags, out _,
                out var templateIdentity, out var templateTypeArguments))
            throw new InvalidOperationError(position, "恢复 union 的模板不是 union 实例");
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "$union", "$unionId", "$typeArgs", "$tag", "$payload"
        };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!allowed.Contains(property.Name))
                throw new InvalidOperationError(position, $"union JSON 含未知字段 '{property.Name}'");
            if (!seen.Add(property.Name))
                throw new InvalidOperationError(position, $"union JSON 字段 '{property.Name}' 重复");
        }
        if (!seen.Contains("$union") || !seen.Contains("$unionId") ||
            !seen.Contains("$typeArgs") || !seen.Contains("$tag"))
        {
            throw new InvalidOperationError(position,
                "union JSON 缺少 '$union'、'$unionId'、'$typeArgs' 或 '$tag'（旧格式不再接受）；" +
                "请用当前版本重新 JsonSerialize，或按迁移规则补齐声明身份与泛型实参");
        }
        var declaration = element.GetProperty("$union").GetString() ?? "";
        if (!string.Equals(declaration, unionClass, StringComparison.Ordinal))
            throw new InvalidOperationError(position,
                $"union JSON 声明 '{declaration}' 与模板声明 '{unionClass}' 不一致");
        var unionIdElement = element.GetProperty("$unionId");
        if (unionIdElement.ValueKind != JsonValueKind.String)
            throw new InvalidOperationError(position, "union JSON 字段 '$unionId' 必须是字符串");
        var serializedIdentity = unionIdElement.GetString() ?? "";
        var expectedIdentity = UnionRuntime.GetExternalDeclarationIdentity(templateIdentity);
        if (!string.Equals(serializedIdentity, expectedIdentity, StringComparison.Ordinal))
            throw new InvalidOperationError(position,
                $"union JSON 声明身份 '{serializedIdentity}' 与模板声明身份 '{expectedIdentity}' 不一致");
        var typeArgsElement = element.GetProperty("$typeArgs");
        if (typeArgsElement.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationError(position, "union JSON 字段 '$typeArgs' 必须是字符串数组");
        var serializedTypeArgs = new List<string>();
        foreach (var item in typeArgsElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                throw new InvalidOperationError(position, "union JSON 字段 '$typeArgs' 必须是字符串数组");
            serializedTypeArgs.Add(item.GetString() ?? "");
        }
        var expectedTypeArgs = UnionRuntime.NormalizeExternalTypeArguments(templateTypeArguments);
        if (serializedTypeArgs.Count != expectedTypeArgs.Count)
            throw new InvalidOperationError(position,
                $"union JSON 泛型实参 [{string.Join(", ", serializedTypeArgs)}] 与模板泛型实参 [{string.Join(", ", expectedTypeArgs)}] 数量不一致");
        for (var i = 0; i < expectedTypeArgs.Count; i++)
        {
            if (!string.Equals(UnionRuntime.NormalizeExternalTypeArgument(serializedTypeArgs[i]),
                    expectedTypeArgs[i], StringComparison.Ordinal))
            {
                throw new InvalidOperationError(position,
                    $"union JSON 泛型实参 [{string.Join(", ", serializedTypeArgs)}] 与模板泛型实参 [{string.Join(", ", expectedTypeArgs)}] 不一致");
            }
        }
        var tagName = element.GetProperty("$tag").GetString() ?? "";
        var tag = tags.FirstOrDefault(t => string.Equals(t.Name, tagName, StringComparison.Ordinal));
        if (tag is null)
            throw new InvalidOperationError(position, $"union '{unionClass}' 不存在标签 '{tagName}'（未知标签）");

        var fieldNames = tag.Fields.Select(f => f.Name).ToList();
        var interpreter = template is AnyLangValue;
        var payload = new object?[tag.Fields.Count];
        if (tag.Fields.Count == 0)
        {
            if (seen.Contains("$payload"))
            {
                var empty = element.GetProperty("$payload");
                if (empty.ValueKind != JsonValueKind.Object || empty.EnumerateObject().Any())
                    throw new InvalidOperationError(position, $"union 标签 '{unionClass}.{tagName}' 不接收负载");
            }
        }
        else
        {
            if (!seen.Contains("$payload"))
                throw new InvalidOperationError(position, $"union 标签 '{unionClass}.{tagName}' 缺少 '$payload'");
            var payloadElement = element.GetProperty("$payload");
            if (payloadElement.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationError(position, $"union 标签 '{unionClass}.{tagName}' 的 '$payload' 必须是对象");
            var declared = fieldNames.ToHashSet(StringComparer.Ordinal);
            var payloadSeen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in payloadElement.EnumerateObject())
            {
                if (!declared.Contains(property.Name))
                    throw new InvalidOperationError(position, $"union 标签 '{unionClass}.{tagName}' 不存在负载字段 '{property.Name}'");
                if (!payloadSeen.Add(property.Name))
                    throw new InvalidOperationError(position, $"union 负载字段 '{property.Name}' 重复");
            }
            for (var i = 0; i < tag.Fields.Count; i++)
            {
                var field = tag.Fields[i];
                if (!payloadSeen.Contains(field.Name))
                    throw new InvalidOperationError(position, $"union 标签 '{unionClass}.{tagName}' 缺少负载字段 '{field.Name}'");
                payload[i] = ConvertField(payloadElement.GetProperty(field.Name), field.Type, null,
                    interpreter, position, $"{tagName}.{field.Name}");
            }
        }
        return UnionRuntime.CreateUnionFromTemplate(template, tagName, payload, position);
    }

    private static object RestoreRecord(JsonElement element, object template, SourcePosition position)
    {
        var defs = RecordRuntime.GetRecordFieldDefinitions(template)
            ?? throw new InvalidOperationError(position, "恢复 record 的模板不是 record 实例");
        var declared = defs.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!declared.Contains(property.Name))
                throw new InvalidOperationError(position, $"record 不存在主字段 '{property.Name}'（JSON 含额外字段）");
            if (!seen.Add(property.Name))
                throw new InvalidOperationError(position, $"JSON 字段 '{property.Name}' 重复");
        }
        foreach (var (name, _) in defs)
        {
            if (!seen.Contains(name))
                throw new InvalidOperationError(position, $"record 缺少主字段 '{name}'");
        }

        var interpreter = template is AnyLangValue;
        var names = new string[defs.Count];
        var values = new object?[defs.Count];
        for (int i = 0; i < defs.Count; i++)
        {
            var (name, typeName) = defs[i];
            RecordRuntime.TryGetRecordField(template, name, out var templateValue);
            if (!element.TryGetProperty(name, out var propertyValue))
                throw new InvalidOperationError(position, $"record 缺少主字段 '{name}'");
            names[i] = name;
            values[i] = ConvertField(propertyValue, typeName, templateValue, interpreter, position, name);
        }

        if (template is AnyLangValue record)
        {
            var clone = RecordRuntime.CloneInterpreterRecord(record, position);
            var updates = new List<(string Name, LangValueType Value, SourcePosition Position)>();
            for (int i = 0; i < names.Length; i++)
                updates.Add((names[i], values[i] as LangValueType ?? NullLangValue.Instance, position));
            return RecordRuntime.ApplyInterpreterRecordUpdates(clone, updates);
        }
        if (template is BytecodeObjectInstance)
        {
            var clone = RecordRuntime.CloneVmRecord(template, position);
            var pairs = new object?[names.Length * 2];
            for (int i = 0; i < names.Length; i++)
            {
                pairs[i * 2] = names[i];
                pairs[i * 2 + 1] = values[i];
            }
            return RecordRuntime.ApplyVmRecordUpdates(clone, pairs, position);
        }
        return RecordRuntime.ApplyIlRecordUpdates(RecordRuntime.CloneIlRecord(template, position), names, values, position);
    }

    private static object? ConvertField(JsonElement element, string typeName, object? templateValue,
        bool interpreter, SourcePosition position, string fieldName)
    {
        if (element.ValueKind == JsonValueKind.Null)
        {
            if (!RecordRuntime.MatchesDeclaredType(typeName, null))
                throw new InvalidOperationError(position, $"record 字段 '{fieldName}' 不能为 null");
            return interpreter ? NullLangValue.Instance : null;
        }

        if (RecordRuntime.IsRecordValue(templateValue))
        {
            if (element.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationError(position, $"record 字段 '{fieldName}' 需要 JSON 对象");
            return RestoreRecord(element, templateValue!, position);
        }

        var normalized = typeName.Trim().TrimEnd('?').ToLowerInvariant();
        object raw;
        if (normalized is "int" or "int32" or "integer" or "short" or "byte")
        {
            if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt32(out var intValue))
                throw new InvalidOperationError(position, $"record 字段 '{fieldName}' 类型不匹配");
            raw = intValue;
        }
        else if (normalized is "long" or "int64")
        {
            if (element.ValueKind != JsonValueKind.Number || !element.TryGetInt64(out var longValue))
                throw new InvalidOperationError(position, $"record 字段 '{fieldName}' 类型不匹配");
            raw = longValue;
        }
        else raw = normalized switch
        {
            "double" or "float" or "number" or "decimal" =>
                element.ValueKind == JsonValueKind.Number
                    ? element.GetDouble()
                    : throw new InvalidOperationError(position, $"record 字段 '{fieldName}' 类型不匹配"),
            "string" or "str" =>
                element.ValueKind == JsonValueKind.String
                    ? element.GetString()!
                    : throw new InvalidOperationError(position, $"record 字段 '{fieldName}' 类型不匹配"),
            "bool" or "boolean" =>
                element.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? element.GetBoolean()
                    : throw new InvalidOperationError(position, $"record 字段 '{fieldName}' 类型不匹配"),
            "char" =>
                element.ValueKind == JsonValueKind.String && element.GetString() is { Length: 1 } ch
                    ? ch[0]
                    : throw new InvalidOperationError(position, $"record 字段 '{fieldName}' 类型不匹配"),
            _ => JsonDeserializeFunction.ConvertJsonElementToNative(element)!
        };

        object converted = interpreter ? WrapInterpreterValue(raw) : raw;
        if (!RecordRuntime.MatchesDeclaredType(typeName, converted))
            throw new InvalidOperationError(position, $"record 字段 '{fieldName}' 类型不匹配");
        return converted;
    }

    private static LangValueType WrapInterpreterValue(object value)
    {
        if (value is LangValueType langValue) return langValue;
        return value switch
        {
            int i => new IntLangValue(i),
            long l => new IntLangValue(checked((int)l)),
            double d => new DoubleLangValue(d),
            float f => new DoubleLangValue(f),
            string s => new StringLangValue(s),
            bool b => new BoolLangValue(b),
            char c => new CharLangValue(c),
            null => NullLangValue.Instance,
            _ => throw new InvalidOperationError(new SourcePosition(), "不支持的 record JSON 字段值")
        };
    }
}

/// <summary>
/// JsonDeserializeFromFile 函数 - 从 JSON 文件中读取并反序列化
/// </summary>
public sealed class JsonDeserializeFromFileFunction : BaseGlobalFunction
{
    public override string[] Names => ["JsonDeserializeFromFile", "jsonDeserializeFromFile"];
    public override string[] ParameterNames => ["filePath"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);

        if (results[0] is not StringLangValue filePathValue)
        {
            throw new TypeError(parameters[0], "string", results[0].GetType().Name);
        }

        var filePath = filePathValue.Value;
        if (!File.Exists(filePath))
        {
            throw new InvalidOperationError(position, $"JSON文件不存在: '{filePath}'");
        }

        try
        {
            string json = File.ReadAllText(filePath, Encoding.UTF8);
            var jsonStr = new StringLangValue(json);
            return jsonStr.ToObj();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationError(position, $"从文件读取JSON并反序列化失败: {ex.Message}");
        }
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        parameters[0].Accept(AST.Visitor.RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argType = parameters[0].Accept(new AST.Visitor.TypeInferenceVisitor(local));
        if (argType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argType);
        }

        var helper = typeof(JsonDeserializeFromFileFunction).GetMethod(
            nameof(DeserializeFromFileRuntime),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(object);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        return DeserializeFromFileRuntime(arguments.Length > 0 ? arguments[0] : null);
    }

    public static object? DeserializeFromFileRuntime(object? filePathArg)
    {
        if (filePathArg is not string filePath)
        {
            throw new InvalidOperationException("JsonDeserializeFromFile 参数必须是字符串类型");
        }

        if (!File.Exists(filePath))
        {
            throw new InvalidOperationException($"JSON文件不存在: '{filePath}'");
        }

        var json = File.ReadAllText(filePath, Encoding.UTF8);
        return JsonDeserializeFunction.DeserializeRuntime(json);
    }
}

/// <summary>
/// JsonSerializeToFile 函数 - 将对象序列化并写入 JSON 文件
/// </summary>
public sealed class JsonSerializeToFileFunction : BaseGlobalFunction
{
    private static readonly JsonSerializerOptions DefaultOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public override string[] Names => ["JsonSerializeToFile", "jsonSerializeToFile"];
    public override string[] ParameterNames => ["obj", "filePath"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);

        var obj = results[0].GetValue();
        if (obj == null)
        {
            throw new InvalidOperationError(position, "序列化对象不能为空");
        }

        if (results[1] is not StringLangValue filePathValue)
        {
            throw new TypeError(parameters[1], "string", results[1].GetType().Name);
        }

        var filePath = filePathValue.Value;

        try
        {
            string json = JsonSerializer.Serialize(obj, DefaultOptions);
            File.WriteAllText(filePath, json, Encoding.UTF8);
            return new VoidLangValue();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationError(position, $"将对象序列化并写入文件失败: {ex.Message}");
        }
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        parameters[0].Accept(AST.Visitor.RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var objType = parameters[0].Accept(new AST.Visitor.TypeInferenceVisitor(local));
        if (objType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, objType);
        }

        parameters[1].Accept(AST.Visitor.RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var pathType = parameters[1].Accept(new AST.Visitor.TypeInferenceVisitor(local));
        if (pathType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, pathType);
        }

        var helper = typeof(JsonSerializeToFileFunction).GetMethod(
            nameof(SerializeToFileRuntime),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(void);
    }

    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        SerializeToFileRuntime(
            arguments.Length > 0 ? arguments[0] : null,
            arguments.Length > 1 ? arguments[1] : null);
        return null;
    }

    public static void SerializeToFileRuntime(object? obj, object? filePathArg)
    {
        if (obj == null)
        {
            throw new InvalidOperationException("序列化对象不能为空");
        }

        if (filePathArg is not string filePath)
        {
            throw new InvalidOperationException("文件路径必须是字符串类型");
        }

        var json = JsonSerializeFunction.SerializeValueForIl(obj);
        File.WriteAllText(filePath, json, Encoding.UTF8);
    }
}

/// <summary>
/// JsonIsValid 函数 - 验证 JSON 字符串是否有效
/// </summary>
public sealed class JsonIsValidFunction : BaseGlobalFunction
{
    public override string[] Names => ["JsonIsValid", "jsonIsValid"];
    public override string[] ParameterNames => ["json"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);

        if (results[0] is not StringLangValue jsonStr)
        {
            return new BoolLangValue();
        }

        return new BoolLangValue(IsValidRuntime(jsonStr.Value));
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        parameters[0].Accept(AST.Visitor.RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argType = parameters[0].Accept(new AST.Visitor.TypeInferenceVisitor(local));
        if (argType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argType);
        }

        var helper = typeof(JsonIsValidFunction).GetMethod(
            nameof(IsValidRuntime),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(bool);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        return IsValidRuntime(arguments.Length > 0 ? arguments[0] : null);
    }

    public static bool IsValidRuntime(object? jsonArg)
    {
        if (jsonArg is not string json || string.IsNullOrEmpty(json))
        {
            return false;
        }

        try
        {
            using var _ = JsonDocument.Parse(json);
            return true;
        }
        catch (Exception caughtException) when (caughtException is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            return false;
        }
    }
}

/// <summary>
/// JsonMinify 函数 - 压缩 JSON 字符串
/// </summary>
public sealed class JsonMinifyFunction : BaseGlobalFunction
{
    public override string[] Names => ["JsonMinify", "jsonMinify"];
    public override string[] ParameterNames => ["json"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);

        if (results[0] is not StringLangValue jsonStr)
        {
            throw new TypeError(parameters[0], "string", results[0].GetType().Name);
        }

        var json = jsonStr.Value;
        if (string.IsNullOrEmpty(json))
        {
            throw new InvalidOperationError(position, "JSON字符串不能为空");
        }

        try
        {
            return new StringLangValue(MinifyRuntime(json));
        }
        catch (Exception ex)
        {
            throw new InvalidOperationError(position, $"压缩JSON字符串失败: {ex.Message}");
        }
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        parameters[0].Accept(AST.Visitor.RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argType = parameters[0].Accept(new AST.Visitor.TypeInferenceVisitor(local));
        if (argType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argType);
        }

        var helper = typeof(JsonMinifyFunction).GetMethod(
            nameof(MinifyRuntime),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(string);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        return MinifyRuntime(arguments.Length > 0 ? arguments[0] : null);
    }

    public static string MinifyRuntime(object? jsonArg)
    {
        if (jsonArg is not string json)
        {
            throw new InvalidOperationException("JsonMinify 参数必须是字符串类型");
        }

        if (string.IsNullOrEmpty(json))
        {
            throw new InvalidOperationException("JSON字符串不能为空");
        }

        using var doc = JsonDocument.Parse(json);
        return JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = false });
    }
}

/// <summary>
/// JsonPrettify 函数 - 美化 JSON 字符串
/// </summary>
public sealed class JsonPrettifyFunction : BaseGlobalFunction
{
    public override string[] Names => ["JsonPrettify", "jsonPrettify"];
    public override string[] ParameterNames => ["json"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);

        if (results[0] is not StringLangValue jsonStr)
        {
            throw new TypeError(parameters[0], "string", results[0].GetType().Name);
        }

        var json = jsonStr.Value;
        if (string.IsNullOrEmpty(json))
        {
            throw new InvalidOperationError(position, "JSON字符串不能为空");
        }

        try
        {
            return new StringLangValue(PrettifyRuntime(json));
        }
        catch (Exception ex)
        {
            throw new InvalidOperationError(position, $"美化JSON字符串失败: {ex.Message}");
        }
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        parameters[0].Accept(AST.Visitor.RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var argType = parameters[0].Accept(new AST.Visitor.TypeInferenceVisitor(local));
        if (argType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, argType);
        }

        var helper = typeof(JsonPrettifyFunction).GetMethod(
            nameof(PrettifyRuntime),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(string);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        return PrettifyRuntime(arguments.Length > 0 ? arguments[0] : null);
    }

    public static string PrettifyRuntime(object? jsonArg)
    {
        if (jsonArg is not string json)
        {
            throw new InvalidOperationException("JsonPrettify 参数必须是字符串类型");
        }

        if (string.IsNullOrEmpty(json))
        {
            throw new InvalidOperationException("JSON字符串不能为空");
        }

        using var doc = JsonDocument.Parse(json);
        return JsonTextFormat.WithLfNewLines(
            JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true }));
    }
}

/// <summary>
/// JsonMerge 函数 - 合并多个 JSON 对象
/// </summary>
public sealed class JsonMergeFunction : BaseGlobalFunction
{
    private static readonly JsonSerializerOptions DefaultOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

    public override string[] Names => ["JsonMerge", "jsonMerge"];
    public override string[] ParameterNames => ["jsonObjects"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => -1; // 可变参数

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);

        if (results.Count == 0)
        {
            throw new InvalidOperationError(position, "JSON对象数组不能为空");
        }

        try
        {
            var rawArgs = new object?[results.Count];
            for (int i = 0; i < results.Count; i++)
            {
                if (results[i] is not StringLangValue jsonStr)
                {
                    throw new InvalidOperationError(position, "所有参数必须是字符串类型");
                }
                rawArgs[i] = jsonStr.Value;
            }

            return new StringLangValue(MergeRuntime(rawArgs));
        }
        catch (InvalidOperationError)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationError(position, $"合并JSON对象失败: {ex.Message}");
        }
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        // 打包可变参数到 object[]
        ilGenerator.Emit(OpCodes.Ldc_I4, parameters.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (int i = 0; i < parameters.Count; i++)
        {
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            parameters[i].Accept(AST.Visitor.RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argType = parameters[i].Accept(new AST.Visitor.TypeInferenceVisitor(local));
            if (argType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, argType);
            }
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        var helper = typeof(JsonMergeFunction).GetMethod(
            nameof(MergeRuntime),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(string);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        return MergeRuntime(arguments);
    }

    public static string MergeRuntime(object?[] arguments)
    {
        if (arguments.Length == 0)
        {
            throw new InvalidOperationException("JSON对象数组不能为空");
        }

        var merged = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        foreach (var arg in arguments)
        {
            if (arg is not string json)
            {
                throw new InvalidOperationException("所有参数必须是字符串类型");
            }

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new InvalidOperationException("只能合并JSON对象");
            }

            foreach (var property in root.EnumerateObject())
            {
                merged[property.Name] = JsonSerializer.Deserialize<object>(property.Value.GetRawText());
            }
        }

        return JsonTextFormat.WithLfNewLines(JsonSerializer.Serialize(merged, DefaultOptions));
    }
}

/// <summary>
/// JsonCompare 函数 - 比较两个 JSON 字符串是否相等
/// </summary>
public sealed class JsonCompareFunction : BaseGlobalFunction
{
    public override string[] Names => ["JsonCompare", "jsonCompare"];
    public override string[] ParameterNames => ["json1", "json2"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);

        if (results[0] is not StringLangValue json1Str || results[1] is not StringLangValue json2Str)
        {
            return new BoolLangValue();
        }

        return new BoolLangValue(CompareRuntime(json1Str.Value, json2Str.Value));
    }

    private static bool CompareJsonElements(JsonElement element1, JsonElement element2)
    {
        if (element1.ValueKind != element2.ValueKind)
        {
            return false;
        }

        switch (element1.ValueKind)
        {
            case JsonValueKind.Object:
                var properties1 = element1.EnumerateObject()
                    .ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);
                var properties2 = element2.EnumerateObject()
                    .ToDictionary(p => p.Name, p => p.Value, StringComparer.OrdinalIgnoreCase);

                if (properties1.Count != properties2.Count)
                {
                    return false;
                }

                foreach (var (name, value1) in properties1)
                {
                    if (!properties2.TryGetValue(name, out var value2) || !CompareJsonElements(value1, value2))
                    {
                        return false;
                    }
                }

                return true;

            case JsonValueKind.Array:
                var array1 = element1.EnumerateArray().ToList();
                var array2 = element2.EnumerateArray().ToList();

                if (array1.Count != array2.Count)
                {
                    return false;
                }

                for (int i = 0; i < array1.Count; i++)
                {
                    if (!CompareJsonElements(array1[i], array2[i]))
                    {
                        return false;
                    }
                }

                return true;

            case JsonValueKind.String:
                return string.Equals(element1.GetString(), element2.GetString(), StringComparison.Ordinal);

            default:
                return element1.GetRawText() == element2.GetRawText();
        }
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        for (int i = 0; i < 2; i++)
        {
            parameters[i].Accept(AST.Visitor.RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argType = parameters[i].Accept(new AST.Visitor.TypeInferenceVisitor(local));
            if (argType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, argType);
            }
        }

        var helper = typeof(JsonCompareFunction).GetMethod(
            nameof(CompareRuntime),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(bool);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        return CompareRuntime(
            arguments.Length > 0 ? arguments[0] : null,
            arguments.Length > 1 ? arguments[1] : null);
    }

    public static bool CompareRuntime(object? json1Arg, object? json2Arg)
    {
        if (json1Arg is not string json1 || json2Arg is not string json2)
        {
            return false;
        }

        if (string.IsNullOrEmpty(json1) || string.IsNullOrEmpty(json2))
        {
            return json1 == json2;
        }

        try
        {
            using var doc1 = JsonDocument.Parse(json1);
            using var doc2 = JsonDocument.Parse(json2);
            return CompareJsonElements(doc1.RootElement, doc2.RootElement);
        }
        catch (Exception caughtException) when (caughtException is JsonException or IOException or NotSupportedException or ArgumentException or InvalidOperationException) {
            return false;
        }
    }
}

/// <summary>
/// JsonGetValue 函数 - 根据路径获取 JSON 值
/// </summary>
public sealed class JsonGetValueFunction : BaseGlobalFunction
{
    public override string[] Names => ["JsonGetValue", "jsonGetValue"];
    public override string[] ParameterNames => ["json", "path"];
    public override int MinParameterCount => 2;
    public override int MaxParameterCount => 2;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var results = EvaluateParameters(parameters, manager);

        if (results[0] is not StringLangValue jsonStr)
        {
            throw new TypeError(parameters[0], "string", results[0].GetType().Name);
        }

        if (results[1] is not StringLangValue pathStr)
        {
            throw new TypeError(parameters[1], "string", results[1].GetType().Name);
        }

        var json = jsonStr.Value;
        var path = pathStr.Value;

        if (string.IsNullOrEmpty(json))
        {
            throw new InvalidOperationError(position, "JSON字符串不能为空");
        }

        if (string.IsNullOrEmpty(path))
        {
            throw new InvalidOperationError(position, "JSON路径不能为空");
        }

        try
        {
            return new StringLangValue(GetValueRuntime(json, path));
        }
        catch (Exception ex)
        {
            throw new InvalidOperationError(position, $"根据路径获取JSON值失败: {ex.Message}");
        }
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        for (int i = 0; i < 2; i++)
        {
            parameters[i].Accept(AST.Visitor.RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var argType = parameters[i].Accept(new AST.Visitor.TypeInferenceVisitor(local));
            if (argType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, argType);
            }
        }

        var helper = typeof(JsonGetValueFunction).GetMethod(
            nameof(GetValueRuntime),
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(string);
    }

    protected override object ExecuteInVMInternal(object?[] arguments)
    {
        return GetValueRuntime(
            arguments.Length > 0 ? arguments[0] : null,
            arguments.Length > 1 ? arguments[1] : null);
    }

    public static string GetValueRuntime(object? jsonArg, object? pathArg)
    {
        if (jsonArg is not string json)
        {
            throw new InvalidOperationException("JSON参数必须是字符串类型");
        }

        if (pathArg is not string path)
        {
            throw new InvalidOperationException("JSON路径必须是字符串类型");
        }

        if (string.IsNullOrEmpty(json))
        {
            throw new InvalidOperationException("JSON字符串不能为空");
        }

        if (string.IsNullOrEmpty(path))
        {
            throw new InvalidOperationException("JSON路径不能为空");
        }

        using var doc = JsonDocument.Parse(json);
        var current = doc.RootElement;
        var pathParts = path.Split('.');

        foreach (var part in pathParts)
        {
            if (part.Contains('[') && part.Contains(']'))
            {
                // 处理数组访问，例如: items[0]
                var arrayPart = part.Split('[', ']');
                var arrayName = arrayPart[0];
                var index = int.Parse(arrayPart[1]);

                current = current.GetProperty(arrayName);
                current = current[index];
            }
            else
            {
                // 处理对象属性访问，例如: user
                current = current.GetProperty(part);
            }
        }

        return current.GetRawText();
    }
}
