using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Runtime;
using Old8Lang.Error;

namespace Old8Lang.AST.Visitor;

// 字节码/VM 后端专属的语法节点适配：标量/集合字面量、简单调用与 lambda 表达式。
public partial class BytecodeVisitor
{
    /// <summary>访问嵌套索引表达式。</summary>
    public Instruction? VisitNestedIndexExpression(NestedIndexExpression node) =>
        VisitNestedIndexAccess(LiteralCollectionRuntimeFactory.CreateNestedIndex(node));

    /// <summary>访问嵌套切片表达式。</summary>
    public Instruction? VisitNestedSliceExpression(NestedSliceExpression node) =>
        VisitNestedSliceAccess(LiteralCollectionRuntimeFactory.CreateNestedSlice(node));

    /// <summary>生成索引表达式的字节码。</summary>
    public Instruction? VisitIndexExpression(IndexExpression node) =>
        VisitLangListItem(LiteralCollectionRuntimeFactory.CreateIndex(node));

    /// <summary>生成切片表达式的字节码。</summary>
    public Instruction? VisitSliceExpression(SliceExpression node) =>
        VisitSliceLangValue(LiteralCollectionRuntimeFactory.CreateSlice(node));

    /// <summary>生成范围字面量的字节码。</summary>
    public Instruction? VisitRangeLiteralExpression(RangeLiteralExpression node) =>
        VisitRangeLangValue(LiteralCollectionRuntimeFactory.CreateRange(node));

    /// <summary>生成元组字面量的字节码。</summary>
    public Instruction? VisitTupleLiteralExpression(TupleLiteralExpression node) =>
        VisitTupleLangValue(LiteralCollectionRuntimeFactory.CreateTuple(node));

    /// <summary>生成字典字面量的字节码。</summary>
    public Instruction? VisitDictionaryLiteralExpression(DictionaryLiteralExpression node) =>
        VisitDictionaryLangValue(LiteralCollectionRuntimeFactory.CreateDictionary(node));

    /// <summary>生成列表字面量的字节码。</summary>
    public Instruction? VisitListLiteralExpression(ListLiteralExpression node) =>
        VisitListLangValue(LiteralCollectionRuntimeFactory.CreateList(node));

    /// <summary>生成数组字面量的字节码。</summary>
    public Instruction? VisitArrayLiteralExpression(ArrayLiteralExpression node) =>
        VisitArrayLangValue(new ArrayLangValue(node.Elements, position: node.Position));

    /// <summary>生成标量字面量的字节码。</summary>
    public Instruction? VisitScalarLiteralExpression(ScalarLiteralExpression node) =>
        ScalarLiteralRuntimeValueFactory.Create(node).Accept(this);

    /// <summary>访问简单函数调用。</summary>
    public Instruction? VisitCallExpression(CallExpression node) => node.ToInstance().Accept(this);

    /// <summary>访问 lambda 表达式。</summary>
    public Instruction? VisitLambdaExpression(LambdaExpression node) =>
        LambdaExpressionRuntimeFactory.Create(node).Accept(this);

    /// <summary>nameof 在编译期只解析名字与声明成员，并生成常量字符串。</summary>
    public Instruction? VisitNameOfExpression(NameOfExpression node)
    {
        var segments = node.Segments;
        var first = segments[0].IdName;
        if (!_compiler.HasVisibleBinding(first))
            throw new NameError(node, first);

        if (segments.Count > 1)
        {
            var dotted = first;
            var ownerTypeName = _compiler.ResolveVisibleTypeName(first);
            foreach (var segment in segments.Skip(1))
            {
                dotted += "." + segment.IdName;
                if (ownerTypeName is null ||
                    !_compiler.TryGetDeclaredMemberType(ownerTypeName, segment.IdName, out var memberType))
                    throw new NameError(node, dotted);
                ownerTypeName = memberType;
            }
        }

        Emit(OpCode.LoadConst, _compiler.AddConstant(node.LastName));
        return null;
    }

    private string? ResolveNameOfAssignedType(LangExpression value)
    {
        return value switch
        {
            CallExpression call when _compiler.IsKnownClassTypeName(call.Id.IdName) => call.Id.IdName,
            Instance instance when _compiler.IsKnownClassTypeName(instance.Id.IdName) => instance.Id.IdName,
            _ => null
        };
    }
}
