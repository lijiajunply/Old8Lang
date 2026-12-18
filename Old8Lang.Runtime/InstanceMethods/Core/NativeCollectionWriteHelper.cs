using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Runtime;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// IL 发射的原生集合写入入口。解释器对列表写入始终持锁，
/// IL 生成代码无法内联 try/finally 时统一走这里，保证并发 Add 不丢写。
/// </summary>
public static class NativeCollectionWriteHelper
{
    public static void Add(IList list, object? item)
    {
        lock (list)
        {
            CapacityListRuntime.EnsureBeforeAdd(list, 1);
            list.Add(item);
        }
    }

    // ListLangValue 的写入统一与解释器/VM 持 GetSyncRoot()，
    // 覆盖 IL 中静态类型为 ListLangValue（如非流式 LINQ 结果）的 Add。
    public static LangValueType AddLangValue(ListLangValue owner, LangValueType item)
    {
        if (owner.IsImmutable)
            return owner.AppendImmutable(item);

        lock (owner.GetSyncRoot())
        {
            CapacityListRuntime.EnsureBeforeAdd(owner.Values, 1);
            owner.Values.Add(item);
        }

        return item;
    }

    /// <summary>
    /// IL 中静态类型为 object 的列表 Add 入口：同时接受原生 IList 与冻结/语言列表。
    /// </summary>
    public static LangValueType AddDynamic(object? owner, object? item)
    {
        if (owner is ListLangValue langList)
            return AddLangValue(langList, IlValueBridge.Wrap(item));

        if (owner is IList list)
        {
            Add(list, item);
            return IlValueBridge.Wrap(item);
        }

        throw new ArgumentException($"对象不是列表类型: {owner?.GetType().Name ?? "null"}");
    }
}
