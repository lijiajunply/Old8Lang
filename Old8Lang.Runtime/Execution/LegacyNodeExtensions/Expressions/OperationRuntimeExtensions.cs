using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.AST.Expression;

/// <summary>
/// Operation 的执行/编译辅助实现（原位于 AST 目录，阶段 1 迁出）。
/// </summary>
internal static class OperationRuntimeExtensions
{
    /// <summary>
    /// 检查值是否是指定类型的实例
    /// </summary>
    /// <param name="value">要检查的值</param>
    /// <param name="typeName">类型名称</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>如果值是指定类型的实例则返回true,否则返回false</returns>
    internal static bool CheckIsInstance(LangValueType value, string typeName, VariateManager manager)
    {
        if (TypeSystem.TypeAliasRuntime.MatchInstance(typeName, value,
                baseType => CheckIsInstance(value, baseType, manager)) is { } aliasMatch)
            return aliasMatch;

        // 处理基本类型
        switch (typeName.ToLowerInvariant())
        {
            case "int":
                return value is IntLangValue;
            case "double":
                return value is DoubleLangValue;
            case "string":
                return value is StringLangValue;
            case "bool":
                return value is BoolLangValue;
            case "char":
                return value is CharLangValue;
            case "list":
                return value is ListLangValue;
            case "array":
                return value is ArrayLangValue;
            case "dictionary":
                return value is DictionaryLangValue;
            case "null":
                return value is NullLangValue;
        }

        // 处理类和接口类型
        if (value is AnyLangValue anyValue)
        {
            // 检查是否是该类的实例(类名匹配)
            if (anyValue.ClassId.IdName == typeName)
            {
                return true;
            }

            // 检查是否实现了指定的接口或继承了指定的类
            // 通过元数据的 IsAssignableTo 方法进行检查
            try
            {
                var targetTypeTemplate = manager.ResolveTypeTemplate(typeName);
                if (targetTypeTemplate is not null)
                {
                    var targetMetadata = targetTypeTemplate.BuildMetadata(manager);
                    return anyValue.Metadata.IsAssignableTo(targetMetadata, manager);
                }
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // 类型不存在,返回false
                return false;
            }
        }

        return false;
    }
}
