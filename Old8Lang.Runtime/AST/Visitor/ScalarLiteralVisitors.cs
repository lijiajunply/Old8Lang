using Old8Lang.AST.Expression;
using Old8Lang.Runtime;
using Old8Lang.Syntax;

namespace Old8Lang.AST.Visitor;

public partial class TypeInferenceVisitor
{
    /// <summary>访问嵌套索引表达式。</summary>
    public Type? VisitNestedIndexExpression(NestedIndexExpression node) => VisitNestedIndexAccess(LiteralCollectionRuntimeFactory.CreateNestedIndex(node));
    /// <summary>访问嵌套切片表达式。</summary>
    public Type? VisitNestedSliceExpression(NestedSliceExpression node) => VisitNestedSliceAccess(LiteralCollectionRuntimeFactory.CreateNestedSlice(node));

    /// <summary>推断索引表达式的静态类型。</summary>
    public Type? VisitIndexExpression(IndexExpression node) => VisitLangListItem(LiteralCollectionRuntimeFactory.CreateIndex(node));

    /// <summary>推断切片表达式的静态类型。</summary>
    public Type? VisitSliceExpression(SliceExpression node) =>
        VisitSliceLangValue(LiteralCollectionRuntimeFactory.CreateSlice(node));

    /// <summary>推断范围字面量的静态类型。</summary>
    public Type? VisitRangeLiteralExpression(RangeLiteralExpression node) =>
        VisitRangeLangValue(LiteralCollectionRuntimeFactory.CreateRange(node));

    /// <summary>推断元组字面量的静态类型。</summary>
    public Type? VisitTupleLiteralExpression(TupleLiteralExpression node) =>
        VisitTupleLangValue(LiteralCollectionRuntimeFactory.CreateTuple(node));

    /// <summary>record with 保持左值的静态类型。</summary>
    public Type? VisitWithExpression(WithExpression node) => node.Target.Accept(this);

    /// <summary>推断字典字面量的静态类型。</summary>
    public Type? VisitDictionaryLiteralExpression(DictionaryLiteralExpression node) => typeof(Dictionary<object, object>);

    /// <summary>推断列表字面量的静态类型。</summary>
    public Type? VisitListLiteralExpression(ListLiteralExpression node) => typeof(List<object>);

    /// <summary>推断数组字面量的静态类型。</summary>
    public Type? VisitArrayLiteralExpression(ArrayLiteralExpression node) => typeof(object[]);

    /// <summary>展开元素本身不产生独立值，返回内部表达式的类型。</summary>
    public Type? VisitSpreadElementExpression(SpreadElementExpression node) => node.Expression.Accept(this);

    /// <summary>推断标量字面量的类型。</summary>
    public Type? VisitScalarLiteralExpression(ScalarLiteralExpression node) => node.Kind switch
    {
        LiteralKind.Int => typeof(int),
        LiteralKind.Double => typeof(double),
        LiteralKind.String => typeof(string),
        LiteralKind.RawString => typeof(string),
        LiteralKind.Bool => typeof(bool),
        LiteralKind.Char => typeof(char),
        LiteralKind.Null => typeof(object),
        LiteralKind.Void => typeof(void),
        _ => throw new ArgumentOutOfRangeException(nameof(node))
    };

    /// <summary>nameof 总是产生字符串。</summary>
    public Type? VisitNameOfExpression(NameOfExpression node) => typeof(string);
}
