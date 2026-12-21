using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// IL 生成代码调用静态 helper 时的参数守卫：helper 统一接收 <see cref="LangValueType"/>，
/// 在方法体入口还原为具体语言值类型，既避免 ECMA-335 校验把基类引用传给子类形参，
/// 也保留语言层的类型错误信息。
/// </summary>
public static class IlHelperGuards
{
    public static StringLangValue String(LangValueType? value) =>
        value as StringLangValue ?? throw new TypeError(new SourcePosition(), $"期望 string，实际得到 {Describe(value)}");

    public static IntLangValue Int(LangValueType? value) =>
        value as IntLangValue ?? throw new TypeError(new SourcePosition(), $"期望 int，实际得到 {Describe(value)}");

    public static TupleLangValue Tuple(LangValueType? value) =>
        value as TupleLangValue ?? throw new TypeError(new SourcePosition(), $"期望 tuple，实际得到 {Describe(value)}");

    public static TypeLangValue Type(LangValueType? value) =>
        value as TypeLangValue ?? throw new TypeError(new SourcePosition(), $"期望 type，实际得到 {Describe(value)}");

    private static string Describe(LangValueType? value) => value?.TypeToString() ?? "null";
}
