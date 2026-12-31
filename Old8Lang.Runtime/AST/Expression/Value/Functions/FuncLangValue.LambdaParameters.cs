using System.Reflection;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Expression.Value;

public partial class FuncLangValue
{
    internal bool IsDiscardLambdaParameterName(string name) =>
        UsesDiscardLambdaParameters && name == "_";

    /// <summary>
    /// 是否为匿名函数（lambda 或无名函数字面量），即需要作为「函数值」传递的函数。
    /// </summary>
    public bool IsLambdaExpression => IsLambda || Id is null;

    // 默认参数值缓存：缓存常量表达式的默认值，避免重复求值
    internal Dictionary<int, LangValueType>? CachedDefaultValues { get; set; }

    /// <summary>
    /// 泛型参数列表
    /// 例如: func map&lt;T, U>(...) 中的 [T, U]
    /// </summary>
    public readonly List<GenericParameter>? GenericParameters;

    /// <summary>
    /// 是否为泛型函数
    /// </summary>
    public bool IsGeneric => GenericParameters is { Count: > 0 };

    /// <summary>
    /// 当前实例的类型参数映射（用于泛型实例化）
    /// 例如: map&lt;int, string> 时为 {"T": int, "U": string}
    /// </summary>
    public Dictionary<string, ITypeInfo>? TypeArgumentMapping { get; set; }

    /// <summary>
    /// 形参/变量绑定写入的运行时函数签名（如 function&lt;int, int&gt;）。
    /// 绑定通过浅克隆闭包写入，避免同一闭包在不同泛型调用间互相污染。
    /// </summary>
    internal string? DeclaredFunctionType { get; init; }

    /// <summary>
    /// 返回带声明函数签名的闭包副本；捕获环境与函数体共享，不修改原闭包。
    /// </summary>
}
