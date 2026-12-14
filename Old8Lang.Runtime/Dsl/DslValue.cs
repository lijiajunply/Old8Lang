using Old8Lang.AST.Expression;
using Old8Lang.AST.Visitor;

namespace Old8Lang.Runtime.Dsl;

/// <summary>
/// DSL 求值结果的语言值包装。
/// </summary>
/// <remarks>
/// 包装携带插件身份与宿主所有者标识，领域操作只能通过该插件的导出模块解包。
/// <see cref="GetValue"/> 返回包装自身，使原生方法绑定能拿到 <see cref="DslValue"/>
/// 参数而不是直接泄漏 payload。
/// </remarks>
public sealed class DslValue : LangValueType
{
    /// <summary>创建 DSL 结果包装。</summary>
    /// <param name="pluginId">产生结果的插件标识。</param>
    /// <param name="ownerKey">宿主所有者标识。</param>
    /// <param name="dslId">DSL 标识。</param>
    /// <param name="payload">领域结果。</param>
    public DslValue(string pluginId, string ownerKey, string dslId, object? payload)
    {
        PluginId = pluginId;
        OwnerKey = ownerKey;
        DslId = dslId;
        Payload = payload;
    }

    /// <summary>插件标识。</summary>
    public string PluginId { get; }

    /// <summary>宿主所有者标识。</summary>
    public string OwnerKey { get; }

    /// <summary>DSL 标识。</summary>
    public string DslId { get; }

    /// <summary>领域 payload。</summary>
    public object? Payload { get; }

    /// <summary>判断包装是否属于指定插件与宿主。</summary>
    public bool BelongsTo(string pluginId, string ownerKey) =>
        string.Equals(PluginId, pluginId, StringComparison.Ordinal) &&
        string.Equals(OwnerKey, ownerKey, StringComparison.Ordinal);

    /// <summary>
    /// 由所属插件模块解包 payload；插件或宿主不匹配时拒绝。
    /// </summary>
    /// <exception cref="InvalidOperationException">包装不属于该插件或宿主。</exception>
    public object? Unwrap(string pluginId, string ownerKey)
    {
        if (!BelongsTo(pluginId, ownerKey))
        {
            throw new InvalidOperationException(
                $"DSL 结果属于插件 '{PluginId}'（宿主 '{OwnerKey}'），不能由插件 '{pluginId}'（宿主 '{ownerKey}'）解包。");
        }

        return Payload;
    }

    /// <inheritdoc />
    public override object? GetValue() => this;

    /// <inheritdoc />
    public override string TypeToString() => "object";

    /// <inheritdoc />
    public override string ToString() => Payload?.ToString() ?? "null";

    /// <summary>DSL 结果是已求值包装，不参与 AST 访问。</summary>
    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => (TResult)(object)this;
}
