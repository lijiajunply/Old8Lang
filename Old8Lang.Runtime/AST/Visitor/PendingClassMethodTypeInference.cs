using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using System.Reflection.Emit;

namespace Old8Lang.AST.Visitor;

/// <summary>正在构建的类方法返回类型推断辅助：处理构造期同名实例方法的延迟绑定。</summary>
internal static class PendingClassMethodTypeInference
{
    internal static Type? TryInfer(
        TypeInferenceVisitor visitor,
        TypeBuilder buildingType,
        Instance instance,
        LocalManager local,
        LangExpression? left)
    {
        if (local.IsInDynamicMethod || local.AsyncStateMachineGenerator is not null ||
            local.InClassEnv is not TypeBuilder)
        {
            return null;
        }

        string[]? namedNames = null;
        Type[]? positionalTypes = null;
        if (instance.NamedArgs is { Count: > 0 })
        {
            namedNames = new string[instance.NamedArgs.Count];
            for (var i = 0; i < instance.NamedArgs.Count; i++)
            {
                namedNames[i] = instance.NamedArgs[i].Name;
            }
        }
        else
        {
            positionalTypes = new Type[instance.Ids.Count];
            for (var i = 0; i < instance.Ids.Count; i++)
            {
                positionalTypes[i] = instance.Ids[i].Accept(visitor) ?? typeof(object);
            }
        }

        if (!local.TryResolveBuildingMethod(
                buildingType,
                instance.Id.IdName,
                instance.Ids.Count,
                namedNames,
                positionalTypes,
                out var pendingMethod,
                out _))
        {
            return null;
        }

        if (pendingMethod is null)
        {
            return null;
        }

        var canEmitDirect = !pendingMethod.IsStatic || left is ThisExpression or LangId;
        return canEmitDirect ? pendingMethod.ReturnType : null;
    }
}
