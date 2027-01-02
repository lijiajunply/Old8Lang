namespace Old8Lang.AST.Expression.Intermediates;

/// <summary>
/// Match 表达式的 case 分支
/// 支持多种模式：
/// 1. 值匹配: case 0 -> "zero"
/// 2. 变量绑定: case x -> "value is {x}"
/// 3. 通配符: case _ -> "default"
/// 4. 元组解构: case (x, 0) -> "on X-axis"
/// 5. 类型匹配: case x:int -> "int value"
/// 6. 范围匹配: case [0~12] -> "child"
/// 7. 守卫条件: case x:int if x > 0 -> "positive"
/// </summary>
public class MatchCase
{
    /// <summary>
    /// 模式类型
    /// </summary>
    public PatternType Type { get; }

    /// <summary>
    /// case 的模式表达式（用于值匹配）
    /// 如果是其他模式类型，此值为 null
    /// </summary>
    public LangExpression? Pattern { get; }

    /// <summary>
    /// 变量绑定名称（用于变量绑定、类型匹配模式）
    /// 如果不使用变量绑定，此值为 null
    /// </summary>
    public string? BindingVariable { get; }

    /// <summary>
    /// 类型注解（用于类型匹配模式）
    /// 例如：case x:int -> ...
    /// </summary>
    public string? TypeAnnotation { get; internal set; }

    /// <summary>
    /// 守卫条件表达式（可选）
    /// 例如：case x:int if x > 0 -> ...
    /// </summary>
    public LangExpression? GuardCondition { get; }

    /// <summary>
    /// 元组解构模式（用于元组匹配）
    /// </summary>
    public TuplePattern? TuplePattern { get; }

    /// <summary>
    /// 范围模式（用于范围匹配）
    /// </summary>
    public RangePattern? RangePattern { get; }

    /// <summary>
    /// 对象结构模式（用于对象匹配）
    /// </summary>
    public StructuralObjectPattern? ObjectPattern { get; }

    /// <summary>
    /// 列表结构模式（用于列表匹配）
    /// </summary>
    public StructuralListPattern? ListPattern { get; }

    /// <summary>
    /// 联合标签结构模式（用于 union 匹配）
    /// </summary>
    public StructuralUnionPattern? UnionPattern { get; set; }

    /// <summary>
    /// or 模式（多选一结构模式）
    /// </summary>
    public StructuralOrPattern? OrPattern { get; }

    /// <summary>
    /// case 匹配后执行的表达式
    /// </summary>
    public LangExpression ResultExpression { get; }

    /// <summary>
    /// 是否是通配符模式
    /// </summary>
    public bool IsWildcard => Type == PatternType.Wildcard;

    /// <summary>
    /// 是否是变量绑定模式
    /// </summary>
    public bool IsVariableBinding => Type == PatternType.VariableBinding;

    /// <summary>
    /// 构造函数 - 值匹配模式
    /// </summary>
    public MatchCase(LangExpression pattern, LangExpression resultExpression, LangExpression? guardCondition = null)
    {
        Type = PatternType.Value;
        Pattern = pattern;
        GuardCondition = guardCondition;
        ResultExpression = resultExpression;
    }

    /// <summary>
    /// 构造函数 - 变量绑定或通配符模式
    /// </summary>
    public MatchCase(string bindingVariable, LangExpression resultExpression, bool isWildcard = false,
        LangExpression? guardCondition = null)
    {
        Type = isWildcard ? PatternType.Wildcard : PatternType.VariableBinding;
        BindingVariable = bindingVariable;
        GuardCondition = guardCondition;
        ResultExpression = resultExpression;
    }

    /// <summary>
    /// 构造函数 - 元组解构模式
    /// </summary>
    public MatchCase(TuplePattern tuplePattern, LangExpression resultExpression)
    {
        Type = PatternType.Tuple;
        TuplePattern = tuplePattern;
        ResultExpression = resultExpression;
    }

    /// <summary>
    /// 构造函数 - 类型匹配模式（带可选守卫条件）
    /// </summary>
    public MatchCase(
        string bindingVariable,
        string typeAnnotation,
        LangExpression resultExpression,
        LangExpression? guardCondition = null)
    {
        Type = PatternType.TypeMatch;
        BindingVariable = bindingVariable;
        TypeAnnotation = typeAnnotation;
        GuardCondition = guardCondition;
        ResultExpression = resultExpression;
    }

    /// <summary>
    /// 构造函数 - 范围匹配模式
    /// </summary>
    public MatchCase(RangePattern rangePattern, LangExpression resultExpression)
    {
        Type = PatternType.Range;
        RangePattern = rangePattern;
        ResultExpression = resultExpression;
    }

    /// <summary>
    /// 构造函数 - 对象结构模式（带可选守卫条件）
    /// </summary>
    public MatchCase(
        StructuralObjectPattern objectPattern,
        LangExpression resultExpression,
        LangExpression? guardCondition = null)
    {
        Type = PatternType.Object;
        ObjectPattern = objectPattern;
        GuardCondition = guardCondition;
        ResultExpression = resultExpression;
    }

    /// <summary>
    /// 构造函数 - 列表结构模式（带可选守卫条件）
    /// </summary>
    public MatchCase(
        StructuralListPattern listPattern,
        LangExpression resultExpression,
        LangExpression? guardCondition = null)
    {
        Type = PatternType.List;
        ListPattern = listPattern;
        GuardCondition = guardCondition;
        ResultExpression = resultExpression;
    }

    /// <summary>
    /// 构造函数 - 联合标签结构模式（带可选守卫条件）
    /// </summary>
    public MatchCase(
        StructuralUnionPattern unionPattern,
        LangExpression resultExpression,
        LangExpression? guardCondition = null)
    {
        Type = PatternType.Union;
        UnionPattern = unionPattern;
        GuardCondition = guardCondition;
        ResultExpression = resultExpression;
    }

    /// <summary>
    /// 构造函数 - or 模式（带可选守卫条件）
    /// </summary>
    public MatchCase(
        StructuralOrPattern orPattern,
        LangExpression resultExpression,
        LangExpression? guardCondition = null)
    {
        Type = PatternType.Or;
        OrPattern = orPattern;
        GuardCondition = guardCondition;
        ResultExpression = resultExpression;
    }
}
