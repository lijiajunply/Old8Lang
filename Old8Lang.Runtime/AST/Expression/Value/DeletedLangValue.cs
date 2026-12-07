using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Syntax;

namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>
/// 已删除变量的绑定标记。
/// </summary>
/// <remarks>
/// 该值只存在于变量绑定槽中，用来区分「已删除」与「值为 null」：
/// 任何读取路径遇到它都必须报错，赋值（恢复）时被真实值替换。
/// </remarks>
public sealed class DeletedLangValue(SourcePosition position = default) : LangValueType(position)
{
    /// <summary>
    /// 单例实例（无状态）。
    /// </summary>
    public static readonly DeletedLangValue Instance = new();

    /// <summary>
    /// 判断某个运行时值是否为删除标记。
    /// </summary>
    public static bool IsDeleted(LangValueType? value) => ReferenceEquals(value, Instance);

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) =>
        throw new InvalidOperationError(this, "已删除变量不能作为表达式求值");

    public override object GetValue() => throw new InvalidOperationError(this, "变量已被删除，不能读取其值");

    public override string ToString() => "<deleted>";
}
