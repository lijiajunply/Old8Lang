using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression.AnyValues;

/// <summary>
/// JSON 对象在解释模式下的表示。
/// </summary>
/// <remarks>
/// <see cref="ValueFunctions.AnyValueFuncStatic.ToObj"/> 一直把 JSON 对象包装成
/// 类名为 <c>__JsonObject__</c> 的 <see cref="AnyLangValue"/>：JSON 属性作为实例字段，
/// 因此 <c>obj.name</c> / <c>obj["name"]</c> 都能取到值。但合成的元数据没有方法表，
/// 于是 <c>obj.Count()</c> 和 <c>obj.Length</c> 会抛 ATTRIBUTE_ERROR；
/// 而 IL / VM 模式反序列化得到的是 .NET 字典，两者都能用。
/// 这里只补齐集合形状查询（属性个数），不改变既有的字段/索引访问方式。
/// </remarks>
public sealed class JsonObjectLangValue : AnyLangValue
{
    /// <summary>JSON 对象在解释模式下的合成类名（保持既有诊断信息不变）。</summary>
    public const string JsonClassName = "__JsonObject__";

    public JsonObjectLangValue(ClassMetadata metadata, SourcePosition position = default)
        : base(new LangId(JsonClassName), metadata, position)
    {
    }

    /// <summary>
    /// JSON 对象的属性个数，与 IL / VM 模式字典的 Count / Length 一致；
    /// 与字典相同，属性名 <c>Count</c> / <c>Length</c> 被形状查询遮蔽，需要取值时用下标访问。
    /// </summary>
    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        switch (dotExpression)
        {
            case LangId { IdName: "Count" or "Length" }:
                return new IntLangValue(InstanceData.Count);
            case Instance { Ids.Count: 0 } instance when instance.Id.IdName is "Count" or "Length":
                return new IntLangValue(InstanceData.Count);
        }

        return base.Dot(dotExpression, manager);
    }
}
