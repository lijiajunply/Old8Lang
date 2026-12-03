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
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

namespace Old8Lang.GlobalFunctions.Implementations;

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
            // 支持多种类型的 JSON 序列化
            switch (results[0])
            {
                case AnyLangValue jsonAnyValue:
                    return jsonAnyValue.ToJson();

                case DictionaryLangValue dictValue:
                {
                    // 将字典转换为 JSON 字符串
                    var dict = new Dictionary<string, object>();
                    foreach (var (key, value) in dictValue.Value)
                    {
                        var keyStr = key.ToDisplayString();
                        dict[keyStr] = value.GetValue()!;
                    }

                    var jsonStr = JsonSerializer.Serialize(dict, DefaultOptions);
                    return new StringLangValue(jsonStr);
                }

                case ArrayLangValue arrayValue:
                {
                    // 将数组转换为 JSON 字符串
                    var list = arrayValue.GetItems().Select(item => item.GetValue()).ToList();
                    var jsonStr = JsonSerializer.Serialize(list, DefaultOptions);
                    return new StringLangValue(jsonStr);
                }

                case ListLangValue listValue:
                {
                    // 将列表转换为 JSON 字符串
                    var list = listValue.GetItems().Select(item => item.GetValue()).ToList();
                    var jsonStr = JsonSerializer.Serialize(list, DefaultOptions);
                    return new StringLangValue(jsonStr);
                }

                default:
                {
                    var obj = results[0].GetValue();
                    if (obj == null)
                    {
                        throw new InvalidOperationError(position, "序列化对象不能为空");
                    }
                    var jsonStr = JsonSerializer.Serialize(obj, DefaultOptions);
                    return new StringLangValue(jsonStr);
                }
            }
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
            System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!;
        ilGenerator.Emit(OpCodes.Call, helper);
    }

    public static string SerializeValueForIl(object? value)
    {
        try
        {
            return JsonSerializer.Serialize(ToVmJsonValue(value, depth: 0), DefaultOptions);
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
            return JsonSerializer.Serialize(ToVmJsonValue(arguments[0], depth: 0), DefaultOptions);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException or Old8Exception)
        {
            var reason = ex is Old8Exception error ? error.OriginalMessage : ex.Message;
            throw new InvalidOperationError(default(SourcePosition), $"JSON序列化失败: {reason}");
        }
    }

    private static object? ToVmJsonValue(object? value, int depth)
    {
        // 与 System.Text.Json 的默认深度限制一致，也能在投影阶段截断循环引用。
        if (depth > 64)
            throw new JsonException("JSON 对象嵌套过深或包含循环引用");

        return value switch
        {
            BytecodeObjectInstance instance => ToVmJsonValue(instance.Fields, depth),
            AnyLangValue instance => ToVmJsonValue(instance.InstanceData, depth),
            IDictionary dictionary => ToVmJsonObject(
                dictionary.Keys.Cast<object>().Select(key => ((object?)key, dictionary[key])), depth),
            DictionaryLangValue dictionary => ToVmJsonObject(
                dictionary.Value.Select(entry => ((object?)entry.Key, (object?)entry.Value)), depth),
            IList list => list.Cast<object?>().Select(item => ToVmJsonValue(item, depth + 1)).ToArray(),
            ILangList list => list.GetItems().Select(item => ToVmJsonValue(item, depth + 1)).ToArray(),
            EnumLangValue enumValue => enumValue.Value,
            LangValueType langValue => ToVmJsonValue(langValue.GetValue(), depth + 1),
            null or string or bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal => value,
            _ => ToClrObjectJsonValue(value, depth)
        };
    }

    private static object? ToClrObjectJsonValue(object value, int depth)
    {
        var type = value.GetType();
        if (type.IsEnum)
        {
            return Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }

        // 支持 IL 编译生成的用户类实例：序列化其公开及实例字段
        var fields = type.GetFields(
            System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance);
        if (fields.Length > 0)
        {
            var dict = new Dictionary<string, object?>();
            foreach (var field in fields)
            {
                if (field.Name.StartsWith('<')) continue;
                dict[field.Name] = ToVmJsonValue(field.GetValue(value), depth + 1);
            }

            if (dict.Count > 0)
            {
                return dict;
            }
        }

        return value;
    }

    private static Dictionary<string, object?> ToVmJsonObject(
        IEnumerable<(object? Key, object? Value)> entries, int depth)
    {
        var result = new Dictionary<string, object?>();
        foreach (var (key, value) in entries)
        {
            var name = key is LangValueType langKey
                ? langKey.ToDisplayString()
                : Convert.ToString(key, CultureInfo.InvariantCulture) ?? "";
            result[name] = ToVmJsonValue(value, depth + 1);
        }
        return result;
    }
}

/// <summary>
/// JsonDeserialize 函数 - 将 JSON 字符串反序列化为动态对象
/// </summary>
public sealed class JsonDeserializeFunction : BaseGlobalFunction
{
    private static readonly JsonSerializerOptions DefaultOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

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
/// JsonDeserializeFromFile 函数 - 从 JSON 文件中读取并反序列化
/// </summary>
public sealed class JsonDeserializeFromFileFunction : BaseGlobalFunction
{
    private static readonly JsonSerializerOptions DefaultOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true
    };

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
        catch
        {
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
        return JsonSerializer.Serialize(doc, new JsonSerializerOptions { WriteIndented = true });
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

        return JsonSerializer.Serialize(merged, DefaultOptions);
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
        catch
        {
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