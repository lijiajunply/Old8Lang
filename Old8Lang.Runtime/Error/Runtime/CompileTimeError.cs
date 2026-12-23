using Old8Lang.Error;

namespace Old8Lang.Error;

/// <summary>编译期计算无法静态折叠或超出预算时报告的错误。</summary>
public class CompileTimeError(SourcePosition position, string message)
    : SemanticError(position, ErrorCode, message, "编译期计算只允许无副作用的受限标量表达式与纯表达式体函数")
{
    public new const string ErrorCode = "COMPILE_TIME_ERROR";
}
