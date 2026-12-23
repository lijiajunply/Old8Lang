using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Bytecode.Metadata;

namespace Old8Lang.Runtime;

public static partial class RecordRuntime
{
    public static void ValidateInterpreterRecordInvariants(AnyLangValue record, SourcePosition position)
    {
        if (record.Metadata.Contract is not { HasInvariants: true } contract)
            return;
        ContractRuntime.CheckInterpreterInvariants(
            contract,
            fieldName => record.InstanceData.TryGetValue(fieldName, out var value)
                ? ContractRuntime.TryReadField(value)
                : null,
            position);
    }

    private static void ValidateVmRecordInvariants(BytecodeObjectInstance record, SourcePosition position)
    {
        if (record.Metadata?.Contract is not { HasInvariants: true } contract)
            return;
        ContractRuntime.CheckInterpreterInvariants(
            contract,
            fieldName => record.TryGetFieldVmValue(fieldName, out var value) &&
                         ContractRuntime.TryToScalar(value, expectedKind: null, out var scalar)
                ? scalar
                : null,
            position);
    }
}
