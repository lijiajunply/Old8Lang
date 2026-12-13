using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.InstanceMethods.Implementations.Generic;

/// <summary>
/// MinWithSelector/MaxWithSelector 共用的元素比较（解释器与 VM 两种形态）
/// </summary>
internal static class LangListAggregateCompare
{
    /// <summary>比较两个值的大小（解释器模式）</summary>
    internal static int CompareValues(LangValueType a, LangValueType b)
    {
        return (a, b) switch
        {
            (IntLangValue ia, IntLangValue ib) => ia.Value.CompareTo(ib.Value),
            (DoubleLangValue da, DoubleLangValue db) => da.Value.CompareTo(db.Value),
            (IntLangValue ia, DoubleLangValue db) => ((double)ia.Value).CompareTo(db.Value),
            (DoubleLangValue da, IntLangValue ib) => da.Value.CompareTo((double)ib.Value),
            (StringLangValue sa, StringLangValue sb) => string.Compare(sa.Value, sb.Value, StringComparison.Ordinal),
            (BoolLangValue ba, BoolLangValue bb) => ba.Value.CompareTo(bb.Value),
            (CharLangValue ca, CharLangValue cb) => ca.Value.CompareTo(cb.Value),
            _ => string.Compare(a.ToDisplayString(), b.ToDisplayString(), StringComparison.Ordinal)
        };
    }

    /// <summary>比较两个值的大小（VM 模式）</summary>
    internal static int CompareValuesVM(object? a, object? b) => Array.ArraySortVmSupport.Compare(a, b);
}