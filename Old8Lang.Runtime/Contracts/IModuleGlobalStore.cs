using Old8Lang.AST.Expression;

namespace Old8Lang.Runtime.Contracts;

/// <summary>
/// 编译产物顶层变量的读写目标契约。
/// <c>VariateManager</c> 实现之；IL 模块的 <c>ExportGlobals</c> 只依赖本接口。
/// </summary>
public interface IModuleGlobalStore
{
    /// <summary>读取全局变量。</summary>
    bool TryGetGlobal(string name, out LangValueType? value);

    /// <summary>写入全局变量。</summary>
    void SetGlobal(string name, LangValueType value);

    /// <summary>枚举当前全局变量快照；默认空集合，供只支持按键读写的存储保持兼容。</summary>
    IEnumerable<KeyValuePair<string, LangValueType>> GetAllGlobals() => [];
}
