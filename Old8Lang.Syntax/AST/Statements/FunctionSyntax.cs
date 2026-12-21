using Old8Lang.AST.Expression;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>
/// 函数/异步函数声明的纯语法模型（返回类型注解沿用 <see cref="LangId.AssumptionType"/> 的历史表示）。
/// </summary>
/// <remarks>
/// 运行时可调用值由 Runtime 的工厂按需创建，并通过弱引用表保持同一语法节点的对象身份。
/// </remarks>
public sealed class FunctionSyntax(
    LangId? id,
    List<LangId> parameters,
    BlockStatement body,
    List<GenericParameter>? genericParameters,
    List<FunctionDecorator>? decorators,
    DocCommentInfo? docComment,
    bool isAsync,
    SourcePosition position = default,
    bool isDeclarationOnly = false,
    bool isExpressionBody = false,
    SourcePosition? arrowPosition = null,
    SourcePosition? expressionBodyPosition = null,
    SourcePosition? expressionBodyEndPosition = null,
    IReadOnlyList<ContractClauseSyntax>? contractClauses = null) : IOldLangTree
{
    /// <summary>函数名与返回类型注解。</summary>
    public LangId? Id { get; } = id;

    /// <summary>参数列表。</summary>
    public List<LangId> Parameters { get; } = parameters;

    /// <summary>函数体。</summary>
    public BlockStatement Body { get; } = body;

    /// <summary>泛型参数与约束。</summary>
    public List<GenericParameter>? GenericParameters { get; } = genericParameters;

    /// <summary>装饰器列表（源码顺序）。</summary>
    public List<FunctionDecorator>? Decorators { get; } = decorators;

    /// <summary>结构化文档注释。</summary>
    public DocCommentInfo? DocComment { get; } = docComment;

    /// <summary>是否为 async 函数。</summary>
    public bool IsAsync { get; } = isAsync;

    /// <summary>
    /// 是否为接口中只有签名、没有实现体的方法声明（解析时用空函数体占位）。
    /// </summary>
    public bool IsDeclarationOnly { get; } = isDeclarationOnly;

    /// <summary>函数体是否为 <c>-> 表达式</c> 形式（AST 中已降为单 return 块）。</summary>
    public bool IsExpressionBody { get; } = isExpressionBody;

    /// <summary>表达式体箭头位置，供断点与格式化映射。</summary>
    public SourcePosition? ArrowPosition { get; } = arrowPosition;

    /// <summary>表达式体起始位置（表达式首个记号）。</summary>
    public SourcePosition? ExpressionBodyPosition { get; } = expressionBodyPosition;

    /// <summary>表达式体结束位置（表达式最后一个记号）。</summary>
    public SourcePosition? ExpressionBodyEndPosition { get; } = expressionBodyEndPosition;

    /// <summary>按源码顺序保存的函数规约子句（requires / ensures）。</summary>
    public IReadOnlyList<ContractClauseSyntax> ContractClauses { get; } = contractClauses ?? [];

    public SourcePosition Position { get; } = position;

    public TResult Accept<TResult>(IVisitor<TResult> visitor) =>
        throw new NotSupportedException("FunctionSyntax 是函数声明的内部语法模型，不支持 Visitor 访问");

    public override string ToString()
    {
        var prefix = IsAsync ? "async func " : "func ";
        return $"{prefix}{Id}({string.Join(", ", Parameters)})";
    }
}
