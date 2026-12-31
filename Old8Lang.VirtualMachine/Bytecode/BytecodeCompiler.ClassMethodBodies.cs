using Old8Lang.AST.Expression;
using Old8Lang.AST;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;
namespace Old8Lang.Bytecode;

public partial class BytecodeCompiler
{
    private void CompileClassMethodBody(ClassMetadata classMetadata, MethodMetadata methodMetadata,
        FuncLangValue funcValue)
    {
        var className = classMetadata.Name;
        var methodName = methodMetadata.Name;
        var isStatic = methodMetadata.IsStatic;
        // 仅保留 await using 协议与 Result 传播所需的声明返回类型；
        // 其余类方法维持原有动态返回检查，避免嵌套类/泛型特化的类型名差异误判。
        var declaredReturn = methodMetadata.Function.ReturnType;
        var resolvedReturn = CurrentTypeParameterMapping.Count > 0
            ? Old8Lang.TypeSystem.TypeAliasRuntime.ReplaceTypeParameters(
                declaredReturn, CurrentTypeParameterMapping)
            : declaredReturn;
        // 泛型类方法的返回注解可能以类型参数写成 T，替换后才能识别其实际为 Result<T, E>。
        var needsReturnAnnotation = methodName == "DisposeAsync" ||
            Old8Lang.Execution.ResultPropagationRuntime.IsResultReturnAnnotation(declaredReturn) ||
            Old8Lang.Execution.ResultPropagationRuntime.IsResultReturnAnnotation(resolvedReturn);
        var returnType = needsReturnAnnotation ? resolvedReturn : string.Empty;

        // 提取方法参数
        var paramNames = new List<string>();
        var paramTypes = new List<string>();
        if (funcValue.Ids is not null)
        {
            foreach (var id in funcValue.Ids)
            {
                paramNames.Add(id.IdName);
                paramTypes.Add(id.AssumptionType);
            }
        }

        // 提取默认参数值（函数类型注解不算默认值；实例方法初始化函数共享 this 槽位）
        var (defaultValues, defaultInitializerIndices) = PrepareParameterDefaults(
            $"{className}.{methodName}",
            funcValue.Ids,
            includeReceiverParameter: !isStatic,
            receiverType: className);

        // 实例方法需要在参数列表开头添加 this 参数
        // 因为 CallMethod 指令会将对象作为第一个参数传递
        if (!isStatic)
        {
            paramNames.Insert(0, "this");
            paramTypes.Insert(0, className); // this 的类型是类名
        }

        // 编译方法体
        var classMethodDiscards = ComputeDiscardParameters(funcValue.Ids);
        if (classMethodDiscards is not null && !isStatic)
        {
            classMethodDiscards.Insert(0, false); // 实例方法的 this 参数占首位
        }

        funcValue.EnsureContractsBound();
        methodMetadata.Function = CompileFunction(
            $"{className}.{methodName}",
            paramNames,
            paramTypes,
            defaultValues,
            funcValue.BlockStatement,
            returnType: returnType,
            discardParameters: classMethodDiscards,
            declarationPosition: funcValue.Position,
            contract: funcValue.Contract,
            ownerContract: funcValue.OwnerContract,
            defaultInitializerIndices: defaultInitializerIndices
        );
    }

    /// <summary>
    /// 按类方法调用约定编译一个异步方法（实例方法首位仍是 this），复用异步函数体编译。
    /// </summary>
    private void CompileAsyncClassMethodBody(ClassMetadata classMetadata, MethodMetadata methodMetadata,
        AsyncFuncLangValue funcValue)
    {
        var className = classMetadata.Name;
        var methodName = methodMetadata.Name;
        var isStatic = methodMetadata.IsStatic;

        var paramNames = new List<string>();
        var paramTypes = new List<string>();
        var paramsIndex = -1;
        if (funcValue.Ids is not null)
        {
            for (var i = 0; i < funcValue.Ids.Count; i++)
            {
                paramNames.Add(funcValue.Ids[i].IdName);
                paramTypes.Add(funcValue.Ids[i].AssumptionType);
                if (funcValue.Ids[i].IsParams) paramsIndex = i;
            }
        }

        var (defaultValues, defaultInitializerIndices) = PrepareParameterDefaults(
            $"{className}.{methodName}",
            funcValue.Ids,
            includeReceiverParameter: !isStatic,
            receiverType: className);

        if (!isStatic)
        {
            paramNames.Insert(0, "this");
            paramTypes.Insert(0, className);
            if (paramsIndex >= 0) paramsIndex++;
        }

        var discards = ComputeDiscardParameters(funcValue.Ids);
        if (discards is not null && !isStatic)
        {
            discards.Insert(0, false);
        }

        var declaredReturn = funcValue.Id?.AssumptionType ?? "";
        var resolvedReturn = CurrentTypeParameterMapping.Count > 0
            ? Old8Lang.TypeSystem.TypeAliasRuntime.ReplaceTypeParameters(
                declaredReturn, CurrentTypeParameterMapping)
            : declaredReturn;
        var containsYield = ContainsYieldStatement(funcValue.BlockStatement);
        methodMetadata.Function = containsYield
            ? CompileAsyncGeneratorFunction(
                $"{className}.{methodName}", paramNames, paramTypes, defaultValues,
                funcValue.BlockStatement, paramsIndex, resolvedReturn,
                discards, funcValue.Position, defaultInitializerIndices, null)
            : CompileAsyncFunction(
                $"{className}.{methodName}", paramNames, paramTypes, defaultValues,
                funcValue.BlockStatement, paramsIndex, resolvedReturn, null,
                discards, funcValue.Position, defaultInitializerIndices);
    }
}
