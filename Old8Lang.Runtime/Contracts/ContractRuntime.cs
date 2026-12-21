using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;

namespace Old8Lang.Runtime.Contracts;

/// <summary>
/// 规约运行期辅助：标量严格转换、子句求值与错误构造（解释器 / IL / VM 共用）。
/// </summary>
public static class ContractRuntime
{
    /// <summary>
    /// 严格把运行时对象转换为 int/bool 标量；不进行 truthiness 或隐式数值转换。
    /// </summary>
    public static bool TryToScalar(object? value, ContractScalarKind? expectedKind, out ContractScalar scalar)
    {
        scalar = default;
        switch (value)
        {
            case null:
                return false;
            case VmValue vm:
                return TryFromVmValue(vm, expectedKind, out scalar);
            case IntLangValue intValue:
                if (expectedKind is not null && expectedKind != ContractScalarKind.Int) return false;
                scalar = ContractScalar.FromInt(intValue.Value);
                return true;
            case BoolLangValue boolValue:
                if (expectedKind is not null && expectedKind != ContractScalarKind.Bool) return false;
                scalar = ContractScalar.FromBool(boolValue.Value);
                return true;
            case int i:
                if (expectedKind is not null && expectedKind != ContractScalarKind.Int) return false;
                scalar = ContractScalar.FromInt(i);
                return true;
            case bool b:
                if (expectedKind is not null && expectedKind != ContractScalarKind.Bool) return false;
                scalar = ContractScalar.FromBool(b);
                return true;
            case long l when l is >= int.MinValue and <= int.MaxValue && expectedKind != ContractScalarKind.Bool:
                scalar = ContractScalar.FromInt((int)l);
                return true;
            default:
                return false;
        }
    }

    private static bool TryFromVmValue(VmValue value, ContractScalarKind? expectedKind, out ContractScalar scalar)
    {
        scalar = default;
        switch (value.Kind)
        {
            case VmValueKind.Int:
                if (expectedKind is not null && expectedKind != ContractScalarKind.Int) return false;
                scalar = ContractScalar.FromInt(value.AsInt);
                return true;
            case VmValueKind.Bool:
                if (expectedKind is not null && expectedKind != ContractScalarKind.Bool) return false;
                scalar = ContractScalar.FromBool(value.AsBool);
                return true;
            case VmValueKind.Object:
                return TryToScalar(value.AsObject, expectedKind, out scalar);
            default:
                return false;
        }
    }

    /// <summary>
    /// 严格读取解释器值；类型不符时抛 TypeError。
    /// </summary>
    public static ContractScalar RequireInterpreterScalar(
        LangValueType? value,
        ContractScalarKind expectedKind,
        SourcePosition position,
        string role)
    {
        if (!TryToScalar(value, expectedKind, out var scalar))
        {
            var actual = value?.TypeToString() ?? "Null";
            throw new TypeError(position, ContractScalar.KindName(expectedKind), actual,
                $"{role} 必须是 {ContractScalar.KindName(expectedKind)} 标量");
        }

        return scalar;
    }

    /// <summary>
    /// 校验带规约函数的动态实参在绑定默认值和合法转换后仍为严格标量；否则抛 TypeError。
    /// </summary>
    public static void ValidateInterpreterArguments(
        BoundFunctionContract contract,
        IReadOnlyList<LangValueType> boundArguments,
        SourcePosition? callPosition)
    {
        for (var i = 0; i < contract.Parameters.Count; i++)
        {
            if (i >= boundArguments.Count)
            {
                break;
            }

            var parameter = contract.Parameters[i];
            var position = callPosition is { Line: > 0 } call ? call : default;
            if (!TryToScalar(boundArguments[i], parameter.Kind, out _))
            {
                var actual = boundArguments[i]?.TypeToString() ?? "Null";
                var detail = $"参数 '{parameter.Name}' 必须是 {ContractScalar.KindName(parameter.Kind)} 标量，不能调用用户重载来转换";
                if (position.Line > 0)
                {
                    throw new TypeError(position, ContractScalar.KindName(parameter.Kind), actual, detail);
                }

                throw new TypeError(contract.DeclarationPosition, ContractScalar.KindName(parameter.Kind), actual, detail);
            }
        }
    }

    /// <summary>构建解释器入口参数快照（仅保存规约实际引用的形参）。</summary>
    public static Dictionary<int, ContractScalar> CaptureInterpreterSnapshots(
        BoundFunctionContract contract,
        IReadOnlyList<LangValueType> boundArguments)
    {
        var snapshots = new Dictionary<int, ContractScalar>();
        foreach (var index in contract.UsedParameterIndices)
        {
            if (index < 0 || index >= boundArguments.Count || index >= contract.Parameters.Count)
            {
                continue;
            }

            var parameter = contract.Parameters[index];
            snapshots[index] = RequireInterpreterScalar(boundArguments[index], parameter.Kind,
                contract.DeclarationPosition, $"形参 '{parameter.Name}'");
        }

        return snapshots;
    }

    /// <summary>返回捕获的任何字段类型（按实际值推断；供字段读取回调使用）。</summary>
    public static ContractScalar? TryReadField(object? value)
        => TryToScalar(value, null, out var scalar) ? scalar : null;

    /// <summary>检查 requires 子句；返回首个失败子句或 null。</summary>
    public static BoundContractClause? FindFailedRequires(
        BoundFunctionContract contract,
        IReadOnlyDictionary<int, ContractScalar> snapshots,
        Func<string, ContractScalar?>? fieldLookup)
    {
        foreach (var clause in contract.RequiresClauses)
        {
            if (!EvaluateRuntimeBool(contract, clause, index =>
                    snapshots.TryGetValue(index, out var value) ? value : null,
                    result: null,
                    fieldLookup))
            {
                return clause;
            }
        }

        return null;
    }

    /// <summary>检查 ensures 子句；返回首个失败子句或 null。</summary>
    public static BoundContractClause? FindFailedEnsures(
        BoundFunctionContract contract,
        IReadOnlyDictionary<int, ContractScalar> snapshots,
        ContractScalar? result,
        Func<string, ContractScalar?>? fieldLookup)
    {
        foreach (var clause in contract.EnsuresClauses)
        {
            if (!EvaluateRuntimeBool(contract, clause, index =>
                    snapshots.TryGetValue(index, out var value) ? value : null,
                    result,
                    fieldLookup))
            {
                return clause;
            }
        }

        return null;
    }

    /// <summary>检查类型不变量；返回首个失败子句或 null。</summary>
    public static BoundContractClause? FindFailedInvariant(
        BoundClassContract contract,
        Func<string, ContractScalar?> fieldLookup)
    {
        foreach (var clause in contract.Invariants)
        {
            if (!EvaluateRuntimeBool(null, clause, _ => null, null, fieldLookup))
            {
                return clause;
            }
        }

        return null;
    }

    private static bool EvaluateRuntimeBool(
        BoundFunctionContract? functionContract,
        BoundContractClause clause,
        Func<int, ContractScalar?> parameters,
        ContractScalar? result,
        Func<string, ContractScalar?>? fields)
    {
        var evaluation = ContractEvaluator.Evaluate(
            clause.Predicate,
            parameters,
            result is { } knownResult ? () => knownResult : null,
            fields);
        if (!evaluation.Known || evaluation.Value.Kind != ContractScalarKind.Bool)
        {
            var owner = functionContract?.QualifiedName ?? "类型不变量";
            throw new InvalidOperationError(clause.Position,
                $"规约求值缺少运行时值：{owner} 的第 {clause.OverallIndex} 条 {clause.Kind} 子句无法确定结果");
        }

        return evaluation.Value.BoolValue;
    }

    /// <summary>解释器入口检查（先入口不变量，再 requires）。</summary>
    public static void CheckInterpreterEntry(
        BoundFunctionContract? functionContract,
        BoundClassContract? ownerContract,
        bool isConstructor,
        IReadOnlyDictionary<int, ContractScalar>? snapshots,
        Func<string, ContractScalar?>? fieldLookup,
        SourcePosition? callPosition)
    {
        if (ownerContract is not null && !isConstructor)
        {
            var failedInvariant = FindFailedInvariant(ownerContract, fieldLookup ?? (_ => null));
            if (failedInvariant is not null)
            {
                throw new InvariantError(failedInvariant.Position, ownerContract.ClassName,
                    failedInvariant.OverallIndex, failedInvariant.Text, callPosition);
            }
        }

        if (functionContract is not null)
        {
            var failedRequires = FindFailedRequires(functionContract, snapshots ?? new Dictionary<int, ContractScalar>(),
                fieldLookup);
            if (failedRequires is not null)
            {
                throw new PreconditionError(failedRequires.Position, functionContract.QualifiedName,
                    failedRequires.OverallIndex, failedRequires.Text, callPosition);
            }
        }
    }

    /// <summary>检查类型不变量并抛出首个失败子句；无失败时返回。</summary>
    public static void CheckInterpreterInvariants(
        BoundClassContract ownerContract,
        Func<string, ContractScalar?> fieldLookup,
        SourcePosition? callPosition = null)
    {
        var failed = FindFailedInvariant(ownerContract, fieldLookup);
        if (failed is not null)
        {
            throw new InvariantError(failed.Position, ownerContract.ClassName,
                failed.OverallIndex, failed.Text, callPosition);
        }
    }

    /// <summary>解释器出口检查（先 ensures，再出口不变量）。</summary>
    public static void CheckInterpreterExit(
        BoundFunctionContract? functionContract,
        BoundClassContract? ownerContract,
        IReadOnlyDictionary<int, ContractScalar>? snapshots,
        ContractScalar? result,
        Func<string, ContractScalar?>? fieldLookup,
        SourcePosition? callPosition)
    {
        if (functionContract is not null && functionContract.HasEnsures)
        {
            var failedEnsures = FindFailedEnsures(functionContract,
                snapshots ?? new Dictionary<int, ContractScalar>(),
                result,
                fieldLookup);
            if (failedEnsures is not null)
            {
                throw new PostconditionError(failedEnsures.Position, functionContract.QualifiedName,
                    failedEnsures.OverallIndex, failedEnsures.Text, callPosition);
            }
        }

        if (ownerContract is not null)
        {
            var failedInvariant = FindFailedInvariant(ownerContract, fieldLookup ?? (_ => null));
            if (failedInvariant is not null)
            {
                throw new InvariantError(failedInvariant.Position, ownerContract.ClassName,
                    failedInvariant.OverallIndex, failedInvariant.Text, callPosition);
            }
        }
    }

    /// <summary>IL 发出的前置条件失败调用入口。</summary>
    public static void ThrowPrecondition(
        string qualifiedName,
        int clauseIndex,
        string file,
        int line,
        int column,
        string text)
        => throw new PreconditionError(new SourcePosition(line, column, file), qualifiedName, clauseIndex, text);

    /// <summary>IL 发出的后置条件失败调用入口。</summary>
    public static void ThrowPostcondition(
        string qualifiedName,
        int clauseIndex,
        string file,
        int line,
        int column,
        string text)
        => throw new PostconditionError(new SourcePosition(line, column, file), qualifiedName, clauseIndex, text);

    /// <summary>IL 发出的类型不变量失败调用入口。</summary>
    public static void ThrowInvariant(
        string className,
        int clauseIndex,
        string file,
        int line,
        int column,
        string text)
        => throw new InvariantError(new SourcePosition(line, column, file), className, clauseIndex, text);
}
