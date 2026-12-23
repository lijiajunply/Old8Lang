using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 虚拟机函数入口 / 正常出口的契约检查（requires、ensures 与类型不变量）。
/// </summary>
public partial class VirtualMachine
{
    private void RunFunctionEntryContracts(CallFrame frame)
    {
        var function = frame.Function;
        var contract = function.Contract;
        var ownerContract = function.OwnerContract;
        if (contract is null && ownerContract is null)
        {
            return;
        }

        Dictionary<int, ContractScalar>? snapshots = null;
        if (contract is not null)
        {
            snapshots = new Dictionary<int, ContractScalar>(contract.Parameters.Count);
            var offset = contract.HasImplicitThis ? 1 : 0;
            for (var parameterIndex = 0; parameterIndex < contract.Parameters.Count; parameterIndex++)
            {
                var parameter = contract.Parameters[parameterIndex];
                var localIndex = offset + parameterIndex;
                var value = localIndex >= 0 && localIndex < frame.LocalCount && localIndex < frame.Locals.Length
                    ? frame.Locals[localIndex]
                    : VmValue.Null;
                if (!ContractRuntime.TryToScalar(value, parameter.Kind, out var scalar))
                {
                    throw new TypeError(function.DeclarationPosition, ContractScalar.KindName(parameter.Kind),
                        GetValueTypeName(value),
                        $"规约函数 '{contract.QualifiedName}' 的参数 '{parameter.Name}' 必须是严格标量");
                }

                snapshots[parameterIndex] = scalar;
            }
        }

        frame.ContractParameterSnapshots = snapshots;
        var needsFieldLookup = ownerContract is not null || contract is { HasImplicitThis: true };
        var isConstructor = ownerContract is not null &&
                            string.Equals(function.Name, $"{ownerContract.ClassName}.init", StringComparison.Ordinal);
        ContractRuntime.CheckInterpreterEntry(
            contract,
            ownerContract,
            isConstructor,
            snapshots,
            needsFieldLookup ? fieldName => ReadFrameFieldScalar(frame, fieldName) : null,
            callPosition: null);

        if (contract is { OldFieldKinds.Count: > 0 })
        {
            frame.OldFieldSnapshots = ContractRuntime.CaptureOldFieldSnapshots(
                contract,
                fieldName => ReadFrameFieldScalar(frame, fieldName),
                contract.DeclarationPosition);
        }
    }

    private void RunFunctionExitContracts(CallFrame frame, VmStack stack)
    {
        var function = frame.Function;
        var contract = function.Contract;
        var ownerContract = function.OwnerContract;
        if (contract is null && ownerContract is null)
        {
            return;
        }

        ContractScalar? resultScalar = null;
        if (contract is { HasResultValue: true })
        {
            var resultValue = frame.LeftReturnValue && stack.Count > 0 ? stack.Peek() : VmValue.Null;
            if (!frame.LeftReturnValue ||
                !ContractRuntime.TryToScalar(resultValue, contract.ReturnKind, out var scalar))
            {
                throw new TypeError(function.DeclarationPosition, ContractScalar.KindName(contract.ReturnKind),
                    GetValueTypeName(resultValue),
                    $"规约函数 '{contract.QualifiedName}' 必须以 {ContractScalar.KindName(contract.ReturnKind)} 标量正常返回");
            }

            resultScalar = scalar;
        }

        var needsFieldLookup = ownerContract is not null || contract is { HasImplicitThis: true };
        ContractRuntime.CheckInterpreterExit(
            contract,
            ownerContract,
            frame.ContractParameterSnapshots,
            resultScalar,
            needsFieldLookup ? fieldName => ReadFrameFieldScalar(frame, fieldName) : null,
            callPosition: null,
            frame.OldFieldSnapshots);
    }

    private ContractScalar? ReadFrameFieldScalar(CallFrame frame, string fieldName)
    {
        var thisValue = frame.LocalCount > 0 && frame.Locals.Length > 0
            ? frame.Locals[0]
            : (frame.Arguments is { Length: > 0 } args ? VmValue.FromObject(args[0]) : VmValue.Null);
        return ReadObjectFieldScalar(thisValue.ToObject(), fieldName);
    }

    private static ContractScalar? ReadObjectFieldScalar(object? instance, string fieldName)
    {
        if (instance is BytecodeObjectInstance bytecodeObject &&
            bytecodeObject.TryGetFieldVmValue(fieldName, out var fieldValue) &&
            ContractRuntime.TryToScalar(fieldValue, expectedKind: null, out var scalar))
        {
            return scalar;
        }

        return null;
    }

    private void CheckDefaultConstructorInvariants(ClassMetadata classMetadata, BytecodeObjectInstance instance)
    {
        if (classMetadata.HasExplicitInit || classMetadata.Contract is not { HasInvariants: true } contract)
        {
            return;
        }

        ContractRuntime.CheckInterpreterInvariants(
            contract,
            fieldName => ReadObjectFieldScalar(instance, fieldName),
            classMetadata.InitPosition.Line > 0 ? classMetadata.InitPosition : classMetadata.DeclarationPosition);
    }
}
