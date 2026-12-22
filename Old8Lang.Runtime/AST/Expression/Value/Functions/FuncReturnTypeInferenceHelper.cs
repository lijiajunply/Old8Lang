using Old8Lang.AST.Statement;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.TypeSystem;
// ReSharper disable CheckNamespace

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.Value;

/// <summary>FuncLangValue 的返回类型推断与常量表达式判定辅助。</summary>
internal static class FuncReturnTypeInferenceHelper
{
    internal static Type GetItemType(OldStatement statement, LocalManager local)
    {
        var returnTypes = new List<Type?>();
        CollectReturnTypes(statement, local, returnTypes);

        // 合并所有 return 分支：int 与 double → double，int 与 string → object，
        // 无 return → void。只看第一个 return 会把混合返回错误收窄成某个分支的类型。
        return TypeUnifier.FindCommonType(returnTypes);
    }

    private static void CollectReturnTypes(OldStatement statement, LocalManager local, List<Type?> returnTypes)
    {
        for (var i = 0; i < statement.Count; i++)
        {
            var item = statement[i];
            switch (item)
            {
                case null:
                    continue;

                // 嵌套函数/lambda 有自己的返回类型，不计入外层函数
                case FuncInit:
                    continue;

                case SetStatement { Id: not null } setStatement:
                {
                    var name = setStatement.Id.IdName;

                    // 捕获槽、形参和全局槽的物理存储由各自创建点固定（可能是 object 承载可空值）。
                    // 这里只按右值改写局部类型表，会把 object 槽错误收窄成 int，读取端按 int 解引用对象引用。
                    if (local.CapturedLocals.ContainsKey(name) ||
                        local.SharedCapturedLocals.ContainsKey(name) ||
                        local.ArgumentIndices.ContainsKey(name) ||
                        (local.Globals?.IsGlobalScoped(name) ?? false))
                    {
                        break;
                    }

                    var varType = setStatement.Value.Accept(new TypeInferenceVisitor(local));
                    if (varType is not null)
                    {
                        // 可空值类型注解用 object 承载 null 与装箱值，记录物理存储类型。
                        local.LocalVarTypes[name] = IlReturnTypeHelper.ResolveStorage(varType, setStatement.Id.AssumptionType);
                    }

                    break;
                }

                case ReturnStatement returnStatement:
                    returnTypes.Add(returnStatement.Accept(new TypeInferenceVisitor(local)));
                    continue;
            }

            if (item.Count > 0)
            {
                CollectReturnTypes(item, local, returnTypes);
            }
        }
    }

    internal static bool IsConstantExpression(LangExpression? expr)
    {
        if (expr is null) return false;

        return expr switch
        {
            // 字面量都是常量
            IntLangValue => true,
            DoubleLangValue => true,
            StringLangValue => true,
            BoolLangValue => true,
            CharLangValue => true,
            NullLangValue => true,

            // 算术运算：如果操作数都是常量，结果也是常量
            Operation op => IsConstantExpression(op.Left) && IsConstantExpression(op.Right),

            // 其他情况（变量、函数调用等）不是常量
            _ => false
        };
    }

}
