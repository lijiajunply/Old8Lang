namespace Old8Lang.AST.Expression.StaticValues;

/// <summary>
/// TestRunner 静态方法的包装器
/// </summary>
public partial class TestRunnerStaticMethodWrapper(
    string methodName,
    Func<List<LangValueType>, SourcePosition, LangValueType> method)
    : LangValueType
{
    public override string TypeToString() => "TestRunnerStaticMethod";

    public override string ToDisplayString() => $"TestRunner.{methodName}";

    /// <summary>
    /// 执行静态方法
    /// </summary>
    public LangValueType Invoke(List<LangValueType> args, SourcePosition position)
    {
        return method(args, position);
    }

}
