using Old8Lang.AST.Expression;

namespace Old8Lang.AST.Statement;

/// <summary>
/// catch 子句中的单个异常类型及源码位置。
/// </summary>
public sealed record CatchType(string Name, SourcePosition Position);

/// <summary>
/// catch 变量的绑定方式；省略变量与显式弃元必须区分。
/// </summary>
public enum CatchBindingKind
{
    Omitted,
    Discard,
    Named
}

/// <summary>
/// 结构化的 catch 子句，保存类型列表、绑定方式、过滤器、处理体与源码跨度。
/// </summary>
public sealed class CatchClause
{
    public CatchClause(
        IReadOnlyList<CatchType> types,
        CatchBindingKind bindingKind,
        LangId? variable,
        LangExpression? filter,
        BlockStatement body,
        SourcePosition position,
        SourcePosition endPosition)
    {
        Types = types;
        BindingKind = bindingKind;
        Variable = variable;
        Filter = filter;
        Body = body;
        Position = position;
        EndPosition = endPosition;
    }

    public IReadOnlyList<CatchType> Types { get; }
    public CatchBindingKind BindingKind { get; }
    public LangId? Variable { get; }
    public LangExpression? Filter { get; }
    public BlockStatement Body { get; }
    public SourcePosition Position { get; }
    public SourcePosition EndPosition { get; }

    public bool IsCatchAll => Types.Count == 0;

    public string? BoundName => BindingKind switch
    {
        CatchBindingKind.Omitted => "exception",
        CatchBindingKind.Discard => null,
        CatchBindingKind.Named => Variable?.IdName,
        _ => null
    };
}
