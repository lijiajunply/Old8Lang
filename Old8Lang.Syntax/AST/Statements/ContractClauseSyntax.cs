using Old8Lang.AST.Expression;

namespace Old8Lang.AST.Statement;

/// <summary>
/// 函数规约与类型不变量子句的种类。
/// </summary>
public enum ContractClauseKind
{
    /// <summary>前置条件：调用进入函数体前检查。</summary>
    Requires,

    /// <summary>后置条件：函数正常返回前检查。</summary>
    Ensures,

    /// <summary>类型不变量：对象构造完成与实例方法边界检查。</summary>
    Invariant
}

/// <summary>
/// 函数规约 / 类型不变量子句的纯语法模型：保留种类、原始谓词表达式、源码范围与供人阅读的文本。
/// </summary>
/// <param name="Kind">子句种类</param>
/// <param name="Predicate">谓词表达式（受限操作集在绑定阶段校验）</param>
/// <param name="Position">子句关键字位置</param>
/// <param name="EndPosition">子句右花括号结束位置</param>
/// <param name="Text">子句谓词的源码文本（已裁剪首尾空白）</param>
public sealed record ContractClauseSyntax(
    ContractClauseKind Kind,
    LangExpression Predicate,
    SourcePosition Position,
    SourcePosition EndPosition,
    string Text);
