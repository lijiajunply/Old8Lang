using System.Text.Json;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.AST.Expression.ValueFunctions;

/// <summary>
/// AnyLangValue类型的扩展方法类，提供JSON序列化和反序列化功能
/// </summary>
public static class AnyValueFuncStatic
{
    /// <summary>
    /// 将JsonElement转换为Old8Lang值类型
    /// </summary>
    /// <param name="element">要转换的JsonElement</param>
    /// <param name="node">用于错误报告的节点</param>
    /// <returns>转换后的Old8Lang值类型</returns>
    internal static LangValueType GetJsonElement(JsonElement element, IOldLangTree node)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => new StringLangValue(element.GetString() ?? ""),
            JsonValueKind.Number => element.TryGetInt32(out var integer)
                ? new IntLangValue(integer)
                : LangValueType.ObjToValue(element.TryGetInt64(out var longInteger)
                    ? (object)longInteger
                    : element.GetDouble()),
            JsonValueKind.True => new BoolLangValue(true),
            JsonValueKind.False => new BoolLangValue(),
            JsonValueKind.Null => new NullLangValue(),
            // JSON 数组与 IL/VM 的原生 List 对齐：语言层按列表识别（`is list`），不是 `array`。
            JsonValueKind.Array => new ListLangValue(
                element.EnumerateArray().Select(x => GetJsonElement(x, node)).ToList()),
            JsonValueKind.Undefined => new VoidLangValue(),
            JsonValueKind.Object => ToJsonObject(element, node),
            _ => throw new InvalidOperationError(node, "不支持的JSON值类型")
        };
    }

    /// <summary>把 JSON 对象转换为合成类实例；字段值按 <see cref="GetJsonElement"/> 递归转换。</summary>
    private static JsonObjectLangValue ToJsonObject(JsonElement element, IOldLangTree node)
    {
        // 创建一个临时的ClassMetadata用于JSON对象
        var metadata = new ClassMetadata(
            className: "__JsonObject__",
            parentClassName: null,
            interfaceNames: [],
            mixinNames: [],
            isInterface: false,
            isAbstract: false,
            isMixin: false
        );

        // 用 JsonObjectLangValue：JSON 对象除了按字段访问外，还要像 IL/VM 模式的字典一样
        // 支持 Count() / Length（合成的类元数据里没有方法，基类会抛 ATTRIBUTE_ERROR）。
        var anyValue = new JsonObjectLangValue(
            metadata: metadata,
            position: default
        );

        foreach (var property in element.EnumerateObject())
        {
            anyValue.InstanceData[property.Name] = GetJsonElement(property.Value, node);
        }

        return anyValue;
    }

    /// <summary>
    /// 将AnyLangValue对象转换为JSON字符串
    /// </summary>
    /// <param name="type">要转换的AnyLangValue对象</param>
    /// <returns>包含JSON表示的StringLangValue</returns>
    public static StringLangValue ToJson(this AnyLangValue type)
    {
        return new StringLangValue(
            Old8Lang.GlobalFunctions.Implementations.JsonSerializeFunction.SerializeValueForIl(type));
    }

    /// <summary>
    /// 将JSON字符串转换为语言值
    /// </summary>
    /// <remarks>
    /// 顶层按 JSON 种类分派：对象得到合成的 <see cref="JsonObjectLangValue"/>，
    /// 数组得到 <see cref="ListLangValue"/>，标量得到对应原始值，与 IL/VM 的
    /// <c>JsonDeserialize</c> 原生结果一致（此前只接受对象，数组会报反序列化失败）。
    /// </remarks>
    /// <param name="json">包含JSON数据的StringLangValue</param>
    public static LangValueType ToObj(this StringLangValue json)
    {
        using var document = JsonDocument.Parse(json.Value);
        return GetJsonElement(document.RootElement, json);
    }
}