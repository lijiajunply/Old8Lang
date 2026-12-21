using Old8Lang.AST;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Execution;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.LangParser;

using Old8Lang.Error.Enhanced;
namespace Old8Lang.AST.Visitor;

partial class TypeInferenceVisitor
{
    private Type? TryInferPendingClassMethodReturnType(TypeBuilder buildingType, Instance instance,
        LocalManager local, LangExpression? left)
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
                positionalTypes[i] = instance.Ids[i].Accept(this) ?? typeof(object);
            }
        }

        if (!local.TryResolveBuildingMethod(
                buildingType,
                instance.Id.IdName,
                instance.Ids.Count,
                namedNames,
                positionalTypes,
                out var pendingMethod,
                out var completedBaseMethod))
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
