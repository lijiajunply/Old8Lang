using Old8Lang.AST.Statement;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.TypeSystem;
// ReSharper disable CheckNamespace

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// FuncLangValue - 共享的返回类型推断与字符串表示
/// </summary>
public partial class FuncLangValue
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
                    var varType = setStatement.Value.Accept(new TypeInferenceVisitor(local));
                    if (varType is not null)
                    {
                        local.LocalVarTypes[setStatement.Id.IdName] = varType;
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

    public override string ToString()
    {
        if (Method is not null)
        {
            return $"{Method}";
        }

        var paramList = Ids is not null ? string.Join(", ", Ids) : string.Empty;
        return $"func {Id}({paramList}) \n {{ {BlockStatement} }}";
    }

}
