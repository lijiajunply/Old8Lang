using Old8Lang.AST.Expression;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>
/// del 语句：删除单个变量绑定。
/// </summary>
public partial class DelStatement(LangId id, SourcePosition position = default) : OldStatement(position)
{
    public LangId Id { get; } = id;

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitDelStatement(this);

    public override OldStatement this[int index] => throw new NotSupportedException("DelStatement 不支持索引访问");

    public override int Count => 0;

    public override string ToString() => $"del {Id.IdName}";
}
