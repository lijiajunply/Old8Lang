using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;

namespace Old8Lang.TypeSystem;

/// <summary>
/// 空值合并 `??` 的类型规则。
/// </summary>
/// <remarks>
/// 类型推断与 IL 发射共用这一份规则，避免两处判断漂移。
/// 非可空值类型不可能为 null，右侧不可达；可空值类型在 IL 里先装箱判空，
/// 非空分支留下的是装箱值，因此结果只能用 object 承载。
/// void 没有可承载的值：类型规则把它标成 void，三种执行模式统一在运行期抛
/// <c>TYPE_ERROR</c>（消息见 <see cref="VoidOperandMessage"/>）。
/// </remarks>
public static class NullishCoalescingTypeRules
{
    /// <summary>
    /// 推导操作数在 IL 里的有效类型。
    /// </summary>
    /// <remarks>
    /// 类型推断对 `int?` 注解返回基础值类型（注解被擦除），但 IL 槽位是 object，
    /// null 与装箱值都存在于此。按物理槽位把这类操作数视为 object，
    /// 否则 `??` 会走“非可空值类型右侧不可达”的快捷路径而在 null 上解箱崩溃。
    /// </remarks>
    public static Type? ComputeEffectiveOperandType(LangExpression? operand, LocalManager? local, Type? inferredType)
    {
        if (inferredType is null) return null;
        if (!inferredType.IsValueType || Nullable.GetUnderlyingType(inferredType) is not null)
            return inferredType;

        if (operand is LangId id)
        {
            var slot = local?.GetLocalVar(id.IdName);
            if (slot is not null)
                return slot.LocalType.IsValueType ? inferredType : typeof(object);

            if (!string.IsNullOrWhiteSpace(id.AssumptionType) && id.AssumptionType.Trim().EndsWith('?'))
                return typeof(object);
        }

        return inferredType;
    }

    public static Type? ComputeResultType(Type? leftType, Type? rightType)
    {
        // 无正常出口的右侧只在左值为 null 时求值且必然抛出，不产生结果值
        if (NoNormalExitType.Is(rightType)) return leftType;
        if (NoNormalExitType.Is(leftType)) return NoNormalExitType.Value;

        if (leftType is null) return rightType;

        // void 不参与值合并；右侧 void 只在左值为 null 时才会求值，同样不能作为值承载
        if (leftType == typeof(void) || rightType == typeof(void)) return typeof(void);

        // 非可空值类型不能为 null，右侧不可达
        if (leftType.IsValueType && Nullable.GetUnderlyingType(leftType) is null) return leftType;

        // 可空值类型（Nullable<T>）：左侧已装箱，结果按 object
        if (Nullable.GetUnderlyingType(leftType) is not null) return typeof(object);

        if (rightType is null || rightType == leftType) return leftType;
        if (leftType == typeof(object)) return typeof(object);
        if (leftType.IsAssignableFrom(rightType)) return leftType;
        return typeof(object);
    }
}
