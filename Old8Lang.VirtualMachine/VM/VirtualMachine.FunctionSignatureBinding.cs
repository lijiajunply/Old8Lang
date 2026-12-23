using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.TypeSystem;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private static bool NeedsSignature(string? actual, string expected) =>
        string.IsNullOrWhiteSpace(actual) || actual is "any" or "object" or "dynamic" ||
        TypeAliasRuntime.MayRequireValidation(expected);

    private bool TryAttachFunctionSignature(VmValue value, string? expectedType, out VmValue updated)
    {
        updated = value;
        if (string.IsNullOrWhiteSpace(expectedType) || value.Kind != VmValueKind.Object)
            return false;
        ClosureValue? closure = value.ObjectRef as ClosureValue;
        FunctionMetadata? function = closure?.Function ?? value.ObjectRef as FunctionMetadata;
        if (function is null)
            return false;
        if (!FunctionTypeCompatibility.TryParseShape(expectedType, out var shape) ||
            shape.IsAsync || function.IsAsync ||
            shape.Parameters.Count != function.Parameters.Count)
            return false;

        var parameterTypes = function.ParameterTypes.Count == shape.Parameters.Count
            ? new List<string>(function.ParameterTypes)
            : [.. Enumerable.Repeat(string.Empty, shape.Parameters.Count)];
        var changed = false;
        for (var index = 0; index < shape.Parameters.Count; index++)
        {
            if (!NeedsSignature(parameterTypes[index], shape.Parameters[index])) continue;
            parameterTypes[index] = shape.Parameters[index];
            changed = true;
        }

        var returnType = function.ReturnType;
        if (NeedsSignature(returnType, shape.ReturnType))
        {
            returnType = shape.ReturnType;
            changed = true;
        }

        if (!changed) return false;
        var annotated = function.WithDeclaredFunctionSignature(parameterTypes, returnType);
        updated = closure is not null
            ? VmValue.FromReference(new ClosureValue(annotated, closure.CapturedVariables, closure.ConstantPool))
            : VmValue.FromReference(annotated);
        return true;
    }

    private object? AttachFunctionSignature(object? value, string? expectedType)
    {
        if (value is ClosureValue or FunctionMetadata)
        {
            var wrapped = VmValue.FromReference(value);
            return TryAttachFunctionSignature(wrapped, expectedType, out var updated)
                ? updated.ToObject()
                : value;
        }

        if (value is VmValue vmValue &&
            TryAttachFunctionSignature(vmValue, expectedType, out var updatedVm))
            return updatedVm.ToObject();
        return value;
    }
}
