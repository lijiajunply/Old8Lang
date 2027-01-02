using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Visitor;
using Old8Lang.Interpreter;
using Old8Lang.Error;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Expression.AnyValues;

public partial class TypeTemplate
{
    /// <summary>
    /// 解释器模式下调用静态异步方法：隔离静态方法帧、在调用方作用域求值实参并返回任务。
    /// 静态字段在方法体完成时同步回声明模板，保证后续读取看到写入结果。
    /// </summary>
    private LangValueType InvokeStaticAsyncMethod(Instance instance, VariateManager manager,
        AsyncFuncLangValue asyncFunc)
    {
        var tempManager = (DefiningManager ?? manager.Interpreter?.Manager)?.NewManger() ?? manager.NewManger();
        tempManager.IsClass = true;
        tempManager.AddClassAndFunc(this);
        tempManager.AddChildren();

        var injectedStaticFields = new List<(TypeTemplate Owner, string Name, LangValueType Injected)>();

        try
        {
            foreach (var (owner, memberName, memberValue, isField) in EnumerateStaticMembersAlongChain(manager))
            {
                tempManager.SetLocal(new LangId(memberName), memberValue);
                if (isField)
                    injectedStaticFields.Add((owner, memberName, memberValue));
            }

            var effectiveMapping = ResolveStaticAsyncTypeArgumentMapping(instance, manager, tempManager);

            List<LangExpression>? callArgs = null;
            List<NamedArgument>? callNamedArgs = null;
            if (instance.Ids.Count > 0 || instance.NamedArgs.Count > 0)
            {
                callArgs = new List<LangExpression>(instance.Ids.Count);
                for (var i = 0; i < instance.Ids.Count; i++)
                {
                    var syntheticName = $"__o8_static_arg_{i}";
                    tempManager.SetLocal(new LangId(syntheticName),
                        instance.Ids[i].Accept(RuntimeVisitors.CreateInterpreter(manager)));
                    callArgs.Add(new LangId(syntheticName));
                }

                if (instance.NamedArgs.Count > 0)
                {
                    callNamedArgs = new List<NamedArgument>(instance.NamedArgs.Count);
                    for (var i = 0; i < instance.NamedArgs.Count; i++)
                    {
                        var namedArg = instance.NamedArgs[i];
                        var syntheticName = $"__o8_static_named_{i}";
                        tempManager.SetLocal(new LangId(syntheticName),
                            namedArg.Value.Accept(RuntimeVisitors.CreateInterpreter(manager)));
                        callNamedArgs.Add(new NamedArgument(namedArg.Name, new LangId(syntheticName),
                            namedArg.Position));
                    }
                }
            }

            if (callNamedArgs is { Count: > 0 })
            {
                var positional = callArgs ?? [];
                var ordered = asyncFunc.ReorderArgumentsWithNamedParameters(
                    positional, callNamedArgs, instance.Position);
                callArgs = ordered;
            }

            _ = effectiveMapping;
            var injectedSnapshot = injectedStaticFields;
            return asyncFunc.RunAsync(tempManager, callArgs ?? instance.Ids, default,
                completedManager => SyncStaticFieldsAfterAsync(injectedSnapshot, completedManager));
        }
        finally
        {
            tempManager.RemoveChildren();
        }
    }

    private Dictionary<string, ITypeInfo>? ResolveStaticAsyncTypeArgumentMapping(Instance instance,
        VariateManager callerManager, VariateManager tempManager)
    {
        var effectiveMapping = TypeArgumentMapping;
        if (effectiveMapping is null && IsGeneric)
        {
            var objectType = new PrimitiveTypeInfo("object");
            var defaultMapping = new Dictionary<string, ITypeInfo>(GenericParameters!.Count);
            foreach (var parameter in GenericParameters)
                defaultMapping[parameter.Name] = objectType;

            foreach (var parameter in GenericParameters)
            {
                var validationResult = GenericConstraintValidator.Validate(parameter, objectType, defaultMapping,
                    callerManager);
                if (!validationResult.IsValid)
                {
                    throw new TypeError(instance.Position,
                        $"泛型类 '{ClassName}' 的泛型约束不接受默认 object 特化；" +
                        $"请显式写出类型实参，例如 {ClassName}<int>.{instance.Id.IdName}(...)（{validationResult.ErrorMessage}）");
                }
            }

            effectiveMapping = defaultMapping;
        }

        if (effectiveMapping is not null)
            tempManager.CurrentFunctionTypeArgumentMapping = effectiveMapping;

        return effectiveMapping;
    }

    private static void SyncStaticFieldsAfterAsync(
        List<(TypeTemplate Owner, string Name, LangValueType Injected)> injected,
        VariateManager executionManager)
    {
        foreach (var (owner, variableName, injectedValue) in injected)
        {
            var currentValue = executionManager.GetValue(new LangId(variableName));
            if (currentValue is null || ReferenceEquals(currentValue, injectedValue))
                continue;

            var stored = owner._staticVariableValues.GetValueOrDefault(variableName);
            if (stored is null || !ReferenceEquals(currentValue, stored))
                owner.SetStaticMember(variableName, currentValue, executionManager);
        }
    }
}
