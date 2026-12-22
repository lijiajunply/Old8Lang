using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Statement;

/// <summary>
/// 扩展方法声明的运行时适配与类型解析（阶段 2 语法/运行时分界）。
/// </summary>
public static class ExtensionDeclarationRuntimeExtensions
{
    private static readonly ConditionalWeakTable<ExtensionDeclaration, List<FuncLangValue>> Cache = new();

    extension(ExtensionDeclaration node)
    {
        /// <summary>获取扩展方法对应的运行时函数值列表（同一语法节点返回同一列表与实例）。</summary>
        public List<FuncLangValue> GetExtensionMethods() =>
            Cache.GetValue(node, static decl =>
                [.. decl.ExtensionMethods.Select(FunctionSyntaxRuntimeFactory.GetOrCreateFunc)]);
    }

    /// <summary>
    /// 解析目标类型名称到 .NET Type。
    /// </summary>
    public static Type? ResolveTargetType(string typeName)
    {
        // 内置类型映射到 Old8Lang 的包装类型
        return typeName.ToLowerInvariant() switch
        {
            "string" => typeof(StringLangValue),
            "int" => typeof(IntLangValue),
            "double" => typeof(DoubleLangValue),
            "bool" => typeof(BoolLangValue),
            "char" => typeof(CharLangValue),
            "byte" => typeof(byte),
            "short" => typeof(short),
            "decimal" => typeof(decimal),
            "object" => typeof(object),
            "list" => typeof(ListLangValue),
            "array" => typeof(ArrayLangValue),
            "dict" or "dictionary" => typeof(DictionaryLangValue),
            _ => Type.GetType(typeName) // 尝试通过完全限定名解析
        };
    }

    /// <summary>
    /// 判断类型名是否指向已声明的用户类（类 / 接口 / mixin 模板）。
    /// </summary>
    /// <remarks>
    /// 用户类实例在解释器与 IL 预执行阶段都表现为语言层模板，CLR 层没有可直接
    /// 映射的实例类型；此时扩展方法按类名登记，由各后端在实例调用点解析。
    /// </remarks>
    public static bool IsUserClassTarget(string typeName, VariateManager manager) =>
        manager.GetAny(new LangId(typeName)) is TypeTemplate;
}
