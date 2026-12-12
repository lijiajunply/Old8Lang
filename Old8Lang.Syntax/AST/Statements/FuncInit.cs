using System.Text;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;

namespace Old8Lang.AST.Statement;

/// <summary>
/// 函数声明语句：承载函数的纯语法模型，运行时值由 <c>FuncInitRuntimeExtensions</c> 按需创建。
/// </summary>
/// <param name="syntax">函数语法模型</param>
/// <param name="position">源代码位置信息，用于错误报告</param>
public partial class FuncInit(FunctionSyntax syntax, SourcePosition position = default) : OldStatement(position), IBlockDeclaration
{
    /// <summary>函数语法模型（函数名、参数、函数体、泛型、装饰器与文档注释）。</summary>
    public readonly FunctionSyntax Syntax = syntax;

    /// <summary>函数名与返回类型注解。</summary>
    public LangId? Id => Syntax.Id;

    /// <summary>参数列表。</summary>
    public List<LangId> Parameters => Syntax.Parameters;

    /// <summary>函数体。</summary>
    public BlockStatement Body => Syntax.Body;

    /// <summary>检查函数是否为 Lambda 表达式（通过检查 Id 是否为 null）。</summary>
    public bool IsLambda => Syntax.Id is null;

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) => visitor.VisitFuncInit(this);

    /// <summary>获取指定索引处的语句（实现OldStatement接口）。</summary>
    public override OldStatement this[int index] => this;

    /// <summary>获取语句数量（实现OldStatement接口）。</summary>
    public override int Count => 0;

    /// <summary>将函数初始化转换为字符串表示。</summary>
    public override string ToString()
    {
        var sb = new StringBuilder();
        var paramList = string.Join(", ", Syntax.Parameters);
        sb.AppendLine($"func {Syntax.Id}({paramList})");
        sb.AppendLine($"{{ {Syntax.Body} }}");
        return sb.ToString();
    }

    /// <summary>
    /// 验证形参列表的合法性（重复形参名与 params 参数规则）
    /// </summary>
    /// <remarks>
    /// 规则在解析期已经统一校验；这里保留给按程序化方式构造 AST 的调用方做兜底。
    /// </remarks>
    /// <exception cref="SyntaxError">当形参列表不合法时抛出</exception>
    public void ValidateParamsParameter()
    {
        ParameterListValidator.Validate(Syntax.Id?.IdName, Syntax.Parameters);
    }
}
