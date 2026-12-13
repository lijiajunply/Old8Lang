using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;

namespace Old8Lang.Bytecode.ModuleSystem;

/// <summary>
/// 模块的顶层全局变量存储：名字 -> 共享单元（<see cref="UpValueCell"/>）。
/// </summary>
/// <remarks>
/// 模块加载原先用 <c>SnapshotGlobalValues()</c> 把临时模块虚拟机的全局表复制成普通字典，
/// 再让每个导出函数各自 <c>new ClosureEnvironment(字典)</c>：字典本身、以及每个函数的环境
/// 都是独立副本。于是模块函数对模块变量的写入既回不到模块存储，也回不到提供方模块，
/// 与解释器「写入落在提供方模块的同一份存储」的语义不一致（Todo 2456）。
///
/// 这里把模块存储定义为一组共享单元：
/// <list type="bullet">
/// <item>模块内所有导出函数共用一个 <see cref="CreateFunctionEnvironment"/> 产生的闭包环境，
/// 读写都经由同一批单元，模块内可见；</item>
/// <item>导入方模块的变量名可以 <see cref="BindCell"/> 到提供方模块的单元（别名导入按引用），
/// 于是导入方函数写变量即写提供方存储，提供方函数也读得到。</item>
/// </list>
/// </remarks>
public sealed class ModuleGlobals
{
    private readonly Dictionary<string, UpValueCell> _cells = new(StringComparer.Ordinal);
    private ClosureEnvironment? _functionEnvironment;

    /// <summary>
    /// 模块顶层变量名（声明顺序）。
    /// </summary>
    public IEnumerable<string> Names => _cells.Keys;

    /// <summary>
    /// 声明一个模块顶层变量（已存在的名字不覆盖）。
    /// </summary>
    public void Declare(string name)
    {
        if (!_cells.ContainsKey(name))
        {
            _cells[name] = new UpValueCell(VmValue.Null);
        }
    }

    /// <summary>
    /// 把名字绑定到已有共享单元（导入别名按引用共享提供方存储）。
    /// </summary>
    public void BindCell(string name, UpValueCell cell)
    {
        _cells[name] = cell;
    }

    /// <summary>
    /// 直接写入名字的当前值（不存在时新建单元）。
    /// </summary>
    public void SetValue(string name, object? value)
    {
        if (_cells.TryGetValue(name, out var cell))
        {
            cell.ObjectValue = value;
        }
        else
        {
            _cells[name] = new UpValueCell(VmValue.FromObject(value));
        }
    }

    /// <summary>
    /// 取名字对应的共享单元。
    /// </summary>
    public bool TryGetCell(string name, out UpValueCell? cell)
    {
        return _cells.TryGetValue(name, out cell);
    }

    /// <summary>
    /// 读取名字的当前值。
    /// </summary>
    public bool TryGetValue(string name, out object? value)
    {
        if (_cells.TryGetValue(name, out var cell))
        {
            value = cell.ObjectValue;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>
    /// 名字是否已存在于模块存储。
    /// </summary>
    public bool Contains(string name) => _cells.ContainsKey(name);

    /// <summary>
    /// 模块内所有函数共用的闭包环境：捕获项是模块存储自身的共享单元，
    /// 因此函数内对模块变量的写入会落到模块存储，其它函数立即可见。
    /// </summary>
    public ClosureEnvironment CreateFunctionEnvironment()
    {
        if (_functionEnvironment != null)
        {
            return _functionEnvironment;
        }

        var names = new string[_cells.Count];
        var cells = new UpValueCell[_cells.Count];
        var index = 0;
        foreach (var (name, cell) in _cells)
        {
            names[index] = name;
            cells[index] = cell;
            index++;
        }

        _functionEnvironment = new ClosureEnvironment(names, cells);
        return _functionEnvironment;
    }

    /// <summary>
    /// 当前「名字 -> 值」视图（调试与快照用，独立副本）。
    /// </summary>
    public Dictionary<string, object?> ToValueDictionary()
    {
        var snapshot = new Dictionary<string, object?>(_cells.Count, StringComparer.Ordinal);
        foreach (var (name, cell) in _cells)
        {
            snapshot[name] = cell.ObjectValue;
        }

        return snapshot;
    }

    /// <summary>
    /// 由一批「名字 -> 值」创建模块存储（标准库等无字节码模块用）。
    /// </summary>
    public static ModuleGlobals FromValues(IEnumerable<KeyValuePair<string, object?>> values)
    {
        var globals = new ModuleGlobals();
        foreach (var (name, value) in values)
        {
            globals.SetValue(name, value);
        }

        return globals;
    }
}
