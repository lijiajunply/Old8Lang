using System.Runtime.CompilerServices;

namespace Old8Lang.Runtime.Contracts;

/// <summary>
/// IL 编译期类型（TypeBuilder/已创建类型）到类型不变量契约的映射，供字段写入边界检查使用。
/// </summary>
public static class ContractTypeRegistry
{
    private static readonly ConditionalWeakTable<Type, BoundClassContract> Contracts = new();

    /// <summary>登记类型与其不变量契约。</summary>
    public static void Register(Type type, BoundClassContract contract) => Contracts.AddOrUpdate(type, contract);

    /// <summary>尝试获取类型的不变量契约。</summary>
    public static bool TryGet(Type? type, out BoundClassContract? contract)
    {
        if (type is not null && Contracts.TryGetValue(type, out var found))
        {
            contract = found;
            return true;
        }

        contract = null;
        return false;
    }
}
