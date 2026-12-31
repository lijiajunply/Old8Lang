using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Bytecode.Metadata;

public partial class FunctionMetadata
{
    internal bool HasDeclaredFunctionSignature { get; private init; }

    /// <summary>绑定动态函数注解时复制函数元数据并补齐形参/返回类型签名，不修改原函数声明。</summary>
    public FunctionMetadata WithDeclaredFunctionSignature(IReadOnlyList<string> parameterTypes, string returnType)
    {
        var clone = new FunctionMetadata
        {
            HasDeclaredFunctionSignature = true,
            Name = Name,
            DeclarationPosition = DeclarationPosition,
            Parameters = [.. Parameters],
            ParameterTypes = [.. parameterTypes],
            DefaultValues = [.. DefaultValues],
            DefaultInitializerIndices = [.. DefaultInitializerIndices],
            ReturnType = returnType,
            ParamsParameterIndex = ParamsParameterIndex,
            Instructions = Instructions,
            LocalCount = LocalCount,
            MaxStackSize = MaxStackSize,
            IsAsync = IsAsync,
            IsGenerator = IsGenerator,
            IsExtensionMethod = IsExtensionMethod,
            IsDecorated = IsDecorated,
            IsNameRebound = IsNameRebound,
            IsNestedRebound = IsNestedRebound,
            NeedsClosureEnvironment = NeedsClosureEnvironment,
            FunctionIndex = FunctionIndex,
            CapturedVariables = [.. CapturedVariables],
            ExceptionTable = [.. ExceptionTable],
            GenericTypeMapping = GenericTypeMapping is null
                ? null
                : new Dictionary<string, string>(GenericTypeMapping, StringComparer.Ordinal),
            Contract = Contract,
            OwnerContract = OwnerContract
        };
        foreach (var pair in LocalVariableNames)
            clone.LocalVariableNames[pair.Key] = pair.Value;
        return clone;
    }
}
