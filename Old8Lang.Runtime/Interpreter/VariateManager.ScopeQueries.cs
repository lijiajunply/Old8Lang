using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.TypeSystem;
namespace Old8Lang.Interpreter;

public partial class VariateManager
{
    private static LangValueType? EnsureNotDeleted(LangValueType? value, LangId id)
    {
        if (DeletedLangValue.IsDeleted(value))
        {
            throw new VariableDeletedError(id, id.IdName);
        }

        return value;
    }

    /// <summary>
    /// 判断名称是否在任一作用域中已绑定（包括已删除的绑定，但不包括导入/内置符号）。
    /// </summary>
    public bool IsDefined(string name)
    {
        for (var i = Scopes.Count - 1; i >= 0; i--)
        {
            if (Scopes[i].ContainsKey(name))
            {
                return true;
            }
        }

        return false;
    }
}
