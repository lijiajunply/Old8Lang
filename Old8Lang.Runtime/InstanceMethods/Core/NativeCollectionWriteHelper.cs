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
    public static void AddLangValue(ListLangValue owner, LangValueType item)
    {
        lock (owner.GetSyncRoot())
        {
            CapacityListRuntime.EnsureBeforeAdd(owner.Values, 1);
            owner.Values.Add(item);
        }
    }
}
