using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from BytecodeVisitor.Generics.</summary>
public partial class BytecodeVisitor
{

    /// <summary>
    /// 按形参注解与实参静态类型推断一套类型实参名；推断不完整时返回 <c>null</c>。
    /// </summary>
    /// <param name="arguments">参数。</param>
    /// <param name="genericParameters">参数。</param>
    /// <param name="parameterIds">参数。</param>
    /// <param name="usesDynamicPlaceholder">
    /// 是否用 <see cref="DynamicTypeArgumentPlaceholder"/> 补了编译期无法确定的类型实参
    /// （变量实参等）。为 true 时调用方应生成动态占位特化并跳过约束校验。
    /// </param>
    private List<string>? TryInferTypeArgumentNames(IReadOnlyList<GenericParameter>? genericParameters,
        IReadOnlyList<LangId>? parameterIds, IReadOnlyList<LangExpression> arguments,
        out bool usesDynamicPlaceholder)
    {
        usesDynamicPlaceholder = false;
        if (genericParameters is not { Count: > 0 } || parameterIds is null)
            return null;

        var sharedResult = TryInferTypeArgumentNamesShared(genericParameters, parameterIds, arguments);
        if (sharedResult is not null)
        {
            return sharedResult;
        }

        var genericParameterNames = genericParameters.Select(parameter => parameter.Name).ToHashSet();
        var mapping = new Dictionary<string, string>();

        // 形参注解就是类型参数本身（`x:T`）、但实参的静态类型编译期未知（变量实参等）：
        // 记下来，稍后用动态占位补，交给运行期的 IsType 按实际值校验。
        var runtimeOnlyParameters = new HashSet<string>();

        var argumentCount = Math.Min(arguments.Count, parameterIds.Count);
        for (var i = 0; i < argumentCount; i++)
        {
            var annotation = parameterIds[i].AssumptionType;
            if (string.IsNullOrEmpty(annotation))
                continue;

            var actualTypeName = TryGetStaticTypeName(arguments[i]);
            if (actualTypeName is null)
            {
                var trimmedAnnotation = annotation.Trim();
                if (genericParameterNames.Contains(trimmedAnnotation))
                    runtimeOnlyParameters.Add(trimmedAnnotation);
                continue;
            }

            // 实参静态类型仍是未映射的泛型参数名时不参与推断
            if (genericParameterNames.Contains(actualTypeName))
                continue;

            if (!TryMatchGenericPattern(annotation, actualTypeName, genericParameterNames, mapping))
                return null;
        }

        var typeArguments = new List<string>(genericParameters.Count);
        foreach (var parameter in genericParameters)
        {
            if (mapping.TryGetValue(parameter.Name, out var typeName) && !string.IsNullOrEmpty(typeName))
            {
                typeArguments.Add(typeName);
                continue;
            }

            // 注解牵涉到该类型参数、只是实参静态类型未知：退回动态占位特化，
            // 与解释器按运行期实参类型实例化泛型函数的行为一致。
            if (runtimeOnlyParameters.Contains(parameter.Name))
            {
                typeArguments.Add(DynamicTypeArgumentPlaceholder);
                usesDynamicPlaceholder = true;
                continue;
            }

            // 回退推断也必须尊重声明默认类型，并把前面已确定的类型替换进默认注解。
            if (!string.IsNullOrWhiteSpace(parameter.DefaultType))
            {
                var defaultText = parameter.DefaultType!;
                for (var previous = 0; previous < typeArguments.Count; previous++)
                {
                    var previousName = genericParameters[previous].Name;
                    defaultText = FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(
                        defaultText,
                        new Dictionary<string, ITypeInfo>
                        {
                            [previousName] = new PrimitiveTypeInfo(typeArguments[previous])
                        });
                }

                typeArguments.Add(defaultText);
                continue;
            }

            return null;
        }

        return typeArguments;
    }

    /// <summary>
    /// 生成省略类型参数的泛型函数调用：<c>second(1, 2.5)</c>。
    /// </summary>
    private void EmitImplicitGenericFunctionCall(Instance node, string funcName)
    {
        var genericFunc = _compiler.GenericFunctions[funcName];
        var typeArguments = TryInferTypeArgumentNames(genericFunc.GenericParameters, genericFunc.Ids, node.Ids,
            out var usesDynamicPlaceholder);
        if (typeArguments is null)
        {
            throw new InvalidOperationError(node,
                $"无法推断泛型函数 '{funcName}' 的类型参数",
                $"请使用显式类型参数调用，例如 {funcName}<int>(...)");
        }

        var specializedFuncName = $"{funcName}${string.Join("_", typeArguments)}";
        EnsureSpecializedFunction(genericFunc, typeArguments, specializedFuncName,
            skipConstraintValidation: usesDynamicPlaceholder);

        if (CallSpreadRuntime.HasSpread(node.Ids) || node.NamedArgs is { Count: > 0 })
        {
            EmitCallSpreadArguments(node.Ids, node.NamedArgs, specializedFuncName,
                _compiler.GetFunctionIndex(specializedFuncName), dynamicKind: false);
            return;
        }

        // 生成调用参数的字节码
        IReadOnlyDictionary<string, ITypeInfo>? inferredTypeInfos = null;
        if (genericFunc.GenericParameters is not null)
        {
            var mapping = new Dictionary<string, ITypeInfo>(StringComparer.Ordinal);
            for (var i = 0; i < genericFunc.GenericParameters.Count && i < typeArguments.Count; i++)
            {
                mapping[genericFunc.GenericParameters[i].Name] = new PrimitiveTypeInfo(typeArguments[i]);
            }

            inferredTypeInfos = mapping;
        }

        for (var i = 0; i < node.Ids.Count; i++)
        {
            var argument = node.Ids[i];
            List<string>? expectedLambdaParamTypes = null;
            if (argument is FuncLangValue or LambdaExpression &&
                genericFunc.Ids is not null && i < genericFunc.Ids.Count)
            {
                expectedLambdaParamTypes = GenericTypeInference.ResolveFunctionParameterTypes(
                    genericFunc.Ids[i].AssumptionType, inferredTypeInfos);
            }

            if (expectedLambdaParamTypes is not null)
            {
                _compiler.ExpectedLambdaParamTypeNames.Push(expectedLambdaParamTypes);
            }

            try
            {
                argument.Accept(this);
            }
            finally
            {
                if (expectedLambdaParamTypes is not null)
                {
                    _compiler.ExpectedLambdaParamTypeNames.Pop();
                }
            }
        }

        // 生成函数调用字节码（与显式类型参数调用一致：按特化函数名发 Call）
        Emit(OpCode.Call, new object[] { node.Ids.Count, specializedFuncName });
    }
}
