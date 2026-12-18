namespace Old8Lang.Compiler;

/// <summary>
/// IL 模式下顶层变量的全局槽位信息。
/// </summary>
/// <remarks>
/// 不是所有顶层变量都需要全局槽位：只有那些会被函数体（具名函数、lambda、类方法）访问的
/// 变量才需要，因为它们的值是跨 <see cref="System.Reflection.Emit.DynamicMethod"/> 访问的。
/// 其余顶层变量继续使用普通的局部变量，以保留 IL 模式的性能。
/// </remarks>
public sealed class GlobalVariableScope
{
    /// <summary>顶层变量名 → 静态类型。</summary>
    public Dictionary<string, Type> Types { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 顶层变量名 → 声明注解（如 <c>g:int</c> 的 <c>int</c>）。
    /// 后续无注解写入（含函数体写全局）按该注解做运行期空值校验（G1）。
    /// </summary>
    public Dictionary<string, string> Annotations { get; } = new(StringComparer.Ordinal);

    /// <summary>需要提升为全局槽位的变量名。</summary>
    public HashSet<string> SlotNames { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 被 <c>lock()</c> 锁定的全局绑定名（T10）。全局槽位由顶层代码和所有函数共享，
    /// 锁定标记也随本实例存活，函数体里的 <c>del</c> 据此拒绝删除被锁定的全局绑定。
    /// </summary>
    public HashSet<string> LockedNames { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 当前正在内联的模块的顶层变量映射：模块内原始变量名 → 模块专属槽位名。
    /// </summary>
    /// <remarks>
    /// 被导入模块的顶层变量按「模块 + 变量名」隔离槽位（批次 44）：模块 A 的
    /// <c>payload</c> 落在自己带模块前缀的槽位上，不再与模块 B 的同名变量共用裸名槽。
    /// 编译模块体与其函数期间在此登记映射，所有全局槽位查询经
    /// <see cref="ResolveSlotName"/> 换名；模块体编译完立即恢复外层映射，
    /// 入口代码仍按裸名解析。嵌套导入按栈式保存/恢复。
    /// </remarks>
    public IReadOnlyDictionary<string, string>? ActiveModuleVariables { get; set; }

    /// <summary>
    /// 当前模块通过 <c>import</c> 提升进来的模块顶层变量：原始名 → 提供它的模块的隔离槽位名。
    /// </summary>
    /// <remarks>
    /// 嵌套导入（A 导入 B、A 的导出函数又读 B 的模块变量）时，B 的内联在 A 体内完成：
    /// B 的变量只落在 B 自己的隔离槽位上，A 的函数体在独立 <c>DynamicMethod</c> 里
    /// 拿不到内联时建立的裸名局部槽。这里把「A 作用域里可读的模块变量」记下来，
    /// 让 A 的函数体在引用处绑定到提供方模块的同一份槽位存储。
    /// 与 <see cref="ActiveModuleVariables"/> 一样按嵌套栈式保存/恢复。
    /// </remarks>
    public Dictionary<string, string>? ActiveModuleImports { get; set; }

    /// <summary>把标识符名换成当前模块的隔离槽位名；不在映射内时原样返回。</summary>
    public string ResolveSlotName(string name)
    {
        if (ActiveModuleVariables is { } ownMap && ownMap.TryGetValue(name, out var ownSlot))
        {
            return ownSlot;
        }

        // 入口程序没有模块映射（ActiveModuleVariables 为 null）：入口自己的顶层变量
        // 若已提升为裸名槽位，优先使用该槽位。导入提升在运行期把模块值复制到这个槽位，
        // 先后顺序由执行顺序保证；函数体读它才能看到入口自己的重新赋值（批次 50）。
        if (ActiveModuleVariables is null && SlotNames.Contains(name))
        {
            return name;
        }

        // 本模块 import 进来的模块变量：提供方模块的槽位才是真实存储，
        // 函数体只能按这条槽位读写（否则嵌套导入的内层变量会被判成「变量未声明」）。
        if (ActiveModuleImports is { } importedMap && importedMap.TryGetValue(name, out var importedSlot))
        {
            return importedSlot;
        }

        return name;
    }

    public bool IsGlobal(string name) => Types.ContainsKey(name);

    /// <summary>
    /// 当前是否正处于某个模块的内联编译中，且该名字被映射到本模块自己的隔离槽位。
    /// </summary>
    /// <remarks>
    /// 模块体内联进导入方方法后，导入方的同名裸名局部变量会先于槽位被查到。
    /// 模块自己的顶层变量必须读写自己的隔离槽位，不能被这些裸名遮蔽（批次 51）。
    /// </remarks>
    public bool IsOwnModuleSlotScoped(string name) =>
        ActiveModuleVariables is { } ownMap && ownMap.TryGetValue(name, out var ownSlot) &&
        !string.Equals(ownSlot, name, StringComparison.Ordinal) && SlotNames.Contains(ownSlot);

    /// <summary>
    /// 当前模块编译/函数体能不能把该名字解析到当前作用域可用的槽位：
    /// 入口程序（未内联模块）全部可见；模块内只认本模块顶层变量与自己导入的模块变量，
    /// 入口程序的同名顶层槽位不能透过模块边界泄漏。
    /// </summary>
    private bool IsVisibleInCurrentScope(string name)
    {
        if (ActiveModuleVariables is not { } ownMap)
            return true;
        if (ownMap.ContainsKey(name))
            return true;
        return ActiveModuleImports is { } imports && imports.ContainsKey(name);
    }

    /// <summary>按当前模块映射解析后的全局绑定判断。</summary>
    public bool IsGlobalScoped(string name) =>
        IsVisibleInCurrentScope(name) && IsGlobal(ResolveSlotName(name));

    public bool IsSlot(string name) => SlotNames.Contains(name);

    /// <summary>按当前模块映射解析后的全局槽位判断。</summary>
    public bool IsSlotScoped(string name) =>
        IsVisibleInCurrentScope(name) && IsSlot(ResolveSlotName(name));

    public Type GetType(string name) => Types.TryGetValue(name, out var type) ? type : typeof(object);

    /// <summary>按当前模块映射解析后的槽位类型。</summary>
    public Type GetScopedType(string name) => GetType(ResolveSlotName(name));

    /// <summary>查询顶层变量的声明注解；没有注解时返回空串。</summary>
    public string GetAnnotation(string name) =>
        Annotations.TryGetValue(name, out var annotation) ? annotation : "";

    /// <summary>按当前模块映射解析后的声明注解。</summary>
    public string GetScopedAnnotation(string name) => GetAnnotation(ResolveSlotName(name));

    /// <summary>把一个顶层变量提升为全局槽位，返回是否是本次新提升。</summary>
    public bool Promote(string name) => SlotNames.Add(name);

    /// <summary>仅供运行时初始化使用的槽位类型表。</summary>
    public Dictionary<string, Type> GetSlotTypes()
    {
        var result = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var name in SlotNames)
        {
            result[name] = GetType(name);
        }

        return result;
    }
}
