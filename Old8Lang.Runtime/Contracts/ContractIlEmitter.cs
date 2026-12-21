using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST.Statement;
using Old8Lang.Error;

namespace Old8Lang.Runtime.Contracts;

/// <summary>
/// IL 后端规约发射器：在函数入口生成入口不变量/requires 检查，在正常出口生成 ensures/出口不变量检查。
/// </summary>
public static class ContractIlEmitter
{
    /// <summary>为规约实际引用的形参创建入口快照局部变量。</summary>
    public static Dictionary<int, LocalBuilder> EmitParameterSnapshots(
        ILGenerator il,
        BoundFunctionContract contract,
        Func<int, Action<ILGenerator>> emitLoadParameter)
    {
        var snapshots = new Dictionary<int, LocalBuilder>();
        foreach (var parameterIndex in contract.UsedParameterIndices)
        {
            if (parameterIndex < 0 || parameterIndex >= contract.Parameters.Count)
            {
                continue;
            }

            var parameter = contract.Parameters[parameterIndex];
            var snapshot = il.DeclareLocal(parameter.Kind == ContractScalarKind.Int ? typeof(int) : typeof(bool));
            emitLoadParameter(parameterIndex)(il);
            il.Emit(OpCodes.Stloc, snapshot);
            snapshots[parameterIndex] = snapshot;
        }

        return snapshots;
    }

    /// <summary>发射入口检查：入口不变量（构造期跳过）→ requires。</summary>
    public static void EmitEntryChecks(
        ILGenerator il,
        BoundFunctionContract? contract,
        BoundClassContract? ownerContract,
        IReadOnlyDictionary<int, LocalBuilder>? snapshots,
        Action<ILGenerator>? emitLoadThis,
        Func<string, FieldInfo?>? resolveField,
        bool isConstructor)
    {
        if (ownerContract is { HasInvariants: true } && !isConstructor)
        {
            foreach (var clause in ownerContract.Invariants)
            {
                EmitClauseCheck(il, ownerContract.ClassName, clause, snapshots, resultLoader: null,
                    emitLoadThis, resolveField);
            }
        }

        if (contract is not null)
        {
            foreach (var clause in contract.RequiresClauses)
            {
                EmitClauseCheck(il, contract.QualifiedName, clause, snapshots, resultLoader: null,
                    emitLoadThis, resolveField);
            }
        }
    }

    /// <summary>发射出口检查：ensures → 出口不变量。</summary>
    public static void EmitExitChecks(
        ILGenerator il,
        BoundFunctionContract? contract,
        BoundClassContract? ownerContract,
        IReadOnlyDictionary<int, LocalBuilder>? snapshots,
        Action<ILGenerator>? emitLoadResult,
        Action<ILGenerator>? emitLoadThis,
        Func<string, FieldInfo?>? resolveField)
    {
        if (contract is not null)
        {
            foreach (var clause in contract.EnsuresClauses)
            {
                EmitClauseCheck(il, contract.QualifiedName, clause, snapshots,
                    resultLoader: emitLoadResult, emitLoadThis, resolveField);
            }
        }

        if (ownerContract is { HasInvariants: true })
        {
            foreach (var clause in ownerContract.Invariants)
            {
                EmitClauseCheck(il, ownerContract.ClassName, clause, snapshots, resultLoader: null,
                    emitLoadThis, resolveField);
            }
        }
    }

    private static void EmitClauseCheck(
        ILGenerator il,
        string ownerName,
        BoundContractClause clause,
        IReadOnlyDictionary<int, LocalBuilder>? snapshots,
        Action<ILGenerator>? resultLoader,
        Action<ILGenerator>? emitLoadThis,
        Func<string, FieldInfo?>? resolveField)
    {
        EmitPredicate(il, clause.Predicate, snapshots, resultLoader, emitLoadThis, resolveField);
        var ok = il.DefineLabel();
        il.Emit(OpCodes.Brtrue, ok);

        il.Emit(OpCodes.Ldstr, ownerName);
        il.Emit(OpCodes.Ldc_I4, clause.OverallIndex);
        il.Emit(OpCodes.Ldstr, clause.Position.FileName ?? string.Empty);
        il.Emit(OpCodes.Ldc_I4, clause.Position.Line);
        il.Emit(OpCodes.Ldc_I4, clause.Position.Column);
        il.Emit(OpCodes.Ldstr, clause.Text);
        var helper = clause.Kind switch
        {
            ContractClauseKind.Requires => nameof(ContractRuntime.ThrowPrecondition),
            ContractClauseKind.Ensures => nameof(ContractRuntime.ThrowPostcondition),
            _ => nameof(ContractRuntime.ThrowInvariant)
        };
        il.Emit(OpCodes.Call, typeof(ContractRuntime).GetMethod(helper)!);
        il.MarkLabel(ok);
    }

    private static void EmitPredicate(
        ILGenerator il,
        ContractPredicate predicate,
        IReadOnlyDictionary<int, LocalBuilder>? snapshots,
        Action<ILGenerator>? resultLoader,
        Action<ILGenerator>? emitLoadThis,
        Func<string, FieldInfo?>? resolveField)
    {
        switch (predicate)
        {
            case ContractLiteralPredicate literal:
                if (literal.Value.Kind == ContractScalarKind.Int)
                {
                    il.Emit(OpCodes.Ldc_I4, literal.Value.IntValue);
                }
                else
                {
                    il.Emit(literal.Value.BoolValue ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                }

                break;

            case ContractParameterPredicate parameter:
                if (snapshots is null || !snapshots.TryGetValue(parameter.ParameterIndex, out var snapshot))
                {
                    throw new InvalidOperationException(
                        $"IL 规约发射缺少参数快照: {parameter.ParameterName}");
                }

                il.Emit(OpCodes.Ldloc, snapshot);
                break;

            case ContractResultPredicate:
                if (resultLoader is null)
                {
                    throw new InvalidOperationException("IL 规约发射缺少 result 值加载器");
                }

                resultLoader(il);
                break;

            case ContractFieldPredicate field:
            {
                var fieldInfo = resolveField?.Invoke(field.FieldName)
                    ?? throw new InvalidOperationException($"IL 规约发射找不到字段: {field.FieldName}");
                if (emitLoadThis is null)
                {
                    throw new InvalidOperationException("IL 规约发射缺少 this 加载器");
                }

                emitLoadThis(il);
                il.Emit(OpCodes.Ldfld, fieldInfo);
                if (fieldInfo.FieldType == typeof(object))
                {
                    il.Emit(OpCodes.Unbox_Any,
                        field.ScalarKind == ContractScalarKind.Int ? typeof(int) : typeof(bool));
                }

                break;
            }

            case ContractNotPredicate not:
                EmitPredicate(il, not.Operand, snapshots, resultLoader, emitLoadThis, resolveField);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ceq);
                break;

            case ContractAndPredicate and:
            {
                var falseLabel = il.DefineLabel();
                var endLabel = il.DefineLabel();
                EmitPredicate(il, and.Left, snapshots, resultLoader, emitLoadThis, resolveField);
                il.Emit(OpCodes.Brfalse, falseLabel);
                EmitPredicate(il, and.Right, snapshots, resultLoader, emitLoadThis, resolveField);
                il.Emit(OpCodes.Br, endLabel);
                il.MarkLabel(falseLabel);
                il.Emit(OpCodes.Ldc_I4_0);
                il.MarkLabel(endLabel);
                break;
            }

            case ContractOrPredicate or:
            {
                var trueLabel = il.DefineLabel();
                var endLabel = il.DefineLabel();
                EmitPredicate(il, or.Left, snapshots, resultLoader, emitLoadThis, resolveField);
                il.Emit(OpCodes.Brtrue, trueLabel);
                EmitPredicate(il, or.Right, snapshots, resultLoader, emitLoadThis, resolveField);
                il.Emit(OpCodes.Br, endLabel);
                il.MarkLabel(trueLabel);
                il.Emit(OpCodes.Ldc_I4_1);
                il.MarkLabel(endLabel);
                break;
            }

            case ContractComparisonPredicate comparison:
                EmitPredicate(il, comparison.Left, snapshots, resultLoader, emitLoadThis, resolveField);
                EmitPredicate(il, comparison.Right, snapshots, resultLoader, emitLoadThis, resolveField);
                switch (comparison.Operator)
                {
                    case ContractComparisonOperator.Equal:
                        il.Emit(OpCodes.Ceq);
                        break;
                    case ContractComparisonOperator.NotEqual:
                        il.Emit(OpCodes.Ceq);
                        il.Emit(OpCodes.Ldc_I4_0);
                        il.Emit(OpCodes.Ceq);
                        break;
                    case ContractComparisonOperator.Greater:
                        il.Emit(OpCodes.Cgt);
                        break;
                    case ContractComparisonOperator.Less:
                        il.Emit(OpCodes.Clt);
                        break;
                    case ContractComparisonOperator.GreaterEqual:
                        il.Emit(OpCodes.Clt);
                        il.Emit(OpCodes.Ldc_I4_0);
                        il.Emit(OpCodes.Ceq);
                        break;
                    case ContractComparisonOperator.LessEqual:
                        il.Emit(OpCodes.Cgt);
                        il.Emit(OpCodes.Ldc_I4_0);
                        il.Emit(OpCodes.Ceq);
                        break;
                }

                break;

            default:
                throw new InvalidOperationException($"IL 规约发射不支持谓词类型: {predicate.GetType().Name}");
        }
    }

    /// <summary>加载结果局部变量并转为标量类型；对象槽使用 unbox.any。</summary>
    public static void EmitLoadLocalScalar(ILGenerator il, LocalBuilder local, ContractScalarKind kind)
    {
        il.Emit(OpCodes.Ldloc, local);
        if (local.LocalType == typeof(object))
        {
            il.Emit(OpCodes.Unbox_Any, kind == ContractScalarKind.Int ? typeof(int) : typeof(bool));
        }
    }
}
