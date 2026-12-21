using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using Old8Lang.Bytecode.Core;

namespace Old8Lang.Bytecode.Closures;

/// <summary>
/// 闭包环境（局部捕获变量 + 可选父级环境）
/// </summary>
/// <remarks>
/// 捕获项一律以 <see cref="UpValueCell"/> 共享单元的形式存放，因此闭包对环境变量的
/// 读写与外层作用域双向可见。详见 <see cref="UpValueCell"/>。
/// </remarks>
public sealed class ClosureEnvironment
{
    public static readonly ClosureEnvironment Empty = new([], [], null);
    private const int LinearScanThreshold = 4;
    private const int FrozenLookupThreshold = 6;

    private readonly string[] _capturedNames;
    private readonly UpValueCell[]? _capturedCells;
    private readonly UpValueCell? _singleCell;
    private readonly FrozenDictionary<string, int>? _frozenNameToIndex;
    private Dictionary<string, int>? _nameToIndex;

    /// <summary>
    /// 本环境捕获绑定中被运行期 `del` 清除注解的名字。
    /// 与全局变量的清除状态分离：同名全局与被捕获局部互不影响，各闭包实例之间也互不串扰。
    /// </summary>
    private HashSet<string>? _clearedAnnotations;

    /// <summary>
    /// 父级闭包环境（用于嵌套闭包按需回溯查找）
    /// </summary>
    public ClosureEnvironment? Parent { get; }

    /// <summary>
    /// 创建闭包环境
    /// </summary>
    public ClosureEnvironment(Dictionary<string, object?> capturedVariables, ClosureEnvironment? parent = null)
    {
        ArgumentNullException.ThrowIfNull(capturedVariables);

        if (capturedVariables.Count == 0)
        {
            _capturedNames = [];
            _capturedCells = [];
            _frozenNameToIndex = null;
        }
        else
        {
            _capturedNames = new string[capturedVariables.Count];
            _capturedCells = new UpValueCell[capturedVariables.Count];

            var index = 0;
            foreach (var (name, value) in capturedVariables)
            {
                _capturedNames[index] = name;
                _capturedCells[index] = new UpValueCell(value);
                index++;
            }

            _frozenNameToIndex = BuildFrozenIndex(_capturedNames);
        }

        Parent = parent;
    }

    /// <summary>
    /// 用一批原始值创建闭包环境（每个值各自新建共享单元）
    /// </summary>
    public ClosureEnvironment(string[] capturedNames, object?[] capturedValues, ClosureEnvironment? parent = null)
        : this(capturedNames, WrapIntoNewCells(capturedValues), parent)
    {
    }

    /// <summary>
    /// 用现成的共享单元创建闭包环境（用于把外层帧已经装箱的变量按引用传给闭包）
    /// </summary>
    public ClosureEnvironment(string[] capturedNames, UpValueCell[] capturedCells, ClosureEnvironment? parent = null)
        : this(capturedNames, capturedCells, BuildFrozenIndex(capturedNames), parent)
    {
    }

    internal ClosureEnvironment(
        string[] capturedNames,
        UpValueCell[] capturedCells,
        FrozenDictionary<string, int>? prebuiltFrozenIndex,
        ClosureEnvironment? parent)
    {
        ArgumentNullException.ThrowIfNull(capturedNames);
        ArgumentNullException.ThrowIfNull(capturedCells);
        if (capturedNames.Length != capturedCells.Length)
        {
            throw new ArgumentException("闭包名称和值数量不匹配");
        }

        _capturedNames = capturedNames;
        _capturedCells = capturedCells;
        _singleCell = capturedCells.Length == 1 ? capturedCells[0] : null;
        _frozenNameToIndex = prebuiltFrozenIndex;
        Parent = parent;
    }

    /// <summary>
    /// 单捕获变量专用构造：直接内联单个 <see cref="UpValueCell"/>，避免每次创建闭包分配 <c>new UpValueCell[1]</c>。
    /// </summary>
    internal ClosureEnvironment(
        string[] singleCapturedNameArray,
        UpValueCell singleCell,
        ClosureEnvironment? parent)
    {
        _capturedNames = singleCapturedNameArray;
        _capturedCells = null;
        _singleCell = singleCell;
        _frozenNameToIndex = null;
        Parent = parent;
    }

    internal static FrozenDictionary<string, int>? BuildSharedFrozenIndex(string[] names) => BuildFrozenIndex(names);

    private static UpValueCell[] WrapIntoNewCells(object?[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var cells = new UpValueCell[values.Length];
        for (var i = 0; i < values.Length; i++)
        {
            cells[i] = new UpValueCell(values[i]);
        }

        return cells;
    }

    private static FrozenDictionary<string, int>? BuildFrozenIndex(string[] names)
    {
        return names.Length >= FrozenLookupThreshold
            ? names
                .Select((name, idx) => new KeyValuePair<string, int>(name, idx))
                .ToFrozenDictionary(StringComparer.Ordinal)
            : null;
    }

    /// <summary>
    /// 局部捕获变量数量（不含父级）
    /// </summary>
    public int LocalCount => _capturedNames.Length;

    /// <summary>
    /// 当前环境及全部父级是否均未捕获任何变量（顶层无捕获 lambda 可据此直接走全局槽位缓存）。
    /// </summary>
    public bool IsEmpty
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => _capturedNames.Length == 0 && Parent == null;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetLocalIndex(string variableName, out int index)
    {
        if (_capturedNames.Length <= LinearScanThreshold)
        {
            for (var i = 0; i < _capturedNames.Length; i++)
            {
                if (string.Equals(_capturedNames[i], variableName, StringComparison.Ordinal))
                {
                    index = i;
                    return true;
                }
            }

            index = -1;
            return false;
        }

        if (_frozenNameToIndex != null)
        {
            return _frozenNameToIndex.TryGetValue(variableName, out index);
        }

        var nameToIndex = _nameToIndex;
        if (nameToIndex == null)
        {
            nameToIndex = new Dictionary<string, int>(_capturedNames.Length, StringComparer.Ordinal);
            for (var i = 0; i < _capturedNames.Length; i++)
            {
                if (!nameToIndex.ContainsKey(_capturedNames[i]))
                {
                    nameToIndex[_capturedNames[i]] = i;
                }
            }

            _nameToIndex = nameToIndex;
        }

        return nameToIndex.TryGetValue(variableName, out index);
    }

    /// <summary>
    /// 取本环境的共享单元（不回溯父级）
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public UpValueCell GetLocalCell(int index)
    {
        return _capturedCells is not null ? _capturedCells[index] : _singleCell!;
    }

    /// <summary>
    /// 取本环境的类型化变量值（不回溯父级，热路径零装箱）
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public VmValue GetLocalVmValue(int index)
    {
        return (_capturedCells is not null ? _capturedCells[index] : _singleCell!).Value;
    }

    /// <summary>
    /// 通过指令缓存的槽位提示 O(1) 读取本层捕获变量（命中时零字典查找、零装箱）。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TryGetLocalVmValueByHint(int slotHint, string variableName, out VmValue value)
    {
        var names = _capturedNames;
        if ((uint)slotHint < (uint)names.Length)
        {
            var slotName = names[slotHint];
            if (ReferenceEquals(slotName, variableName) || string.Equals(slotName, variableName, StringComparison.Ordinal))
            {
                value = (_capturedCells is not null ? _capturedCells[slotHint] : _singleCell!).Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    /// <summary>
    /// 通过指令缓存的槽位提示 O(1) 写回本层捕获变量（命中时零字典查找、零装箱）。
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool TrySetLocalVmValueByHint(int slotHint, string variableName, VmValue value)
    {
        var names = _capturedNames;
        if ((uint)slotHint < (uint)names.Length)
        {
            var slotName = names[slotHint];
            if (ReferenceEquals(slotName, variableName) || string.Equals(slotName, variableName, StringComparison.Ordinal))
            {
                (_capturedCells is not null ? _capturedCells[slotHint] : _singleCell!).Value = value;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 取本环境的变量值（不回溯父级，边界视图）
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public object? GetLocalValue(int index)
    {
        return (_capturedCells is not null ? _capturedCells[index] : _singleCell!).ObjectValue;
    }

    /// <summary>
    /// 沿父级链查找变量的共享单元
    /// </summary>
    public bool TryGetCell(string variableName, out UpValueCell? cell)
    {
        for (var current = this; current != null; current = current.Parent)
        {
            if (current.TryGetLocalIndex(variableName, out var index))
            {
                cell = current._capturedCells is not null ? current._capturedCells[index] : current._singleCell!;
                return true;
            }
        }

        cell = null;
        return false;
    }

    /// <summary>
    /// 沿父级链读取被捕获变量的类型化值（热路径零装箱）
    /// </summary>
    public bool TryGetVmValue(string variableName, out VmValue value)
    {
        if (TryGetCell(variableName, out var cell))
        {
            value = cell!.Value;
            return true;
        }

        value = VmValue.Null;
        return false;
    }

    public bool TryGetValue(string variableName, out object? value)
    {
        if (TryGetCell(variableName, out var cell))
        {
            value = cell!.ObjectValue;
            return true;
        }

        value = null;
        return false;
    }

    /// <summary>
    /// 在保留当前环境全部捕获单元（当前层优先）的前提下追加一个兜底父环境。
    /// 共享单元按引用复用，写入仍对原持有者可见。
    /// </summary>
    public ClosureEnvironment WithFallbackParent(ClosureEnvironment fallback)
    {
        ArgumentNullException.ThrowIfNull(fallback);

        var names = new List<string>();
        var cells = new List<UpValueCell>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var current = this; current is not null; current = current.Parent)
        {
            var count = current._capturedNames.Length;
            for (var i = 0; i < count; i++)
            {
                var name = current._capturedNames[i];
                if (!seen.Add(name))
                    continue;
                names.Add(name);
                cells.Add(current._capturedCells is not null ? current._capturedCells[i] : current._singleCell!);
            }
        }

        var nameArray = names.ToArray();
        return new ClosureEnvironment(nameArray, cells.ToArray(), BuildFrozenIndex(nameArray), fallback);
    }

    /// <summary>
    /// 沿父级链写入被捕获的类型化变量（经由共享单元，外层可见，零装箱）
    /// </summary>
    /// <returns>该名字是否是被本环境（或父级）捕获的变量</returns>
    public bool TrySetVmValue(string variableName, VmValue value)
    {
        if (!TryGetCell(variableName, out var cell))
        {
            return false;
        }

        cell!.Value = value;
        return true;
    }

    /// <summary>
    /// 沿父级链写入被捕获的变量（经由共享单元，外层可见）
    /// </summary>
    /// <returns>该名字是否是被本环境（或父级）捕获的变量</returns>
    public bool TrySetValue(string variableName, object? value)
    {
        if (!TryGetCell(variableName, out var cell))
        {
            return false;
        }

        cell!.ObjectValue = value;
        return true;
    }

    /// <summary>
    /// 沿父级链查找名字所属的捕获环境；未捕获该名字时返回 null（此时它是全局绑定）。
    /// </summary>
    private ClosureEnvironment? FindAnnotationOwner(string variableName)
    {
        for (var current = this; current != null; current = current.Parent)
        {
            if (current.TryGetLocalIndex(variableName, out _))
            {
                return current;
            }
        }

        return null;
    }

    /// <summary>本环境（含父级）是否捕获了该名字。</summary>
    public bool HasCapturedBinding(string variableName) => FindAnnotationOwner(variableName) is not null;

    /// <summary>
    /// 被捕获绑定的注解是否已被运行期 `del` 清除（只看该绑定的归属环境）。
    /// </summary>
    /// <remarks>
    /// 清除状态有两个来源：本环境记录的集合（闭包自己执行 <c>del</c>），以及共享单元上的标记
    /// （外层函数 <c>del</c> 已被装箱的局部变量）。后者必须一并识别，否则外层清除后
    /// 闭包写回 null 仍会被按捕获时的注解拒绝。
    /// </remarks>
    public bool IsAnnotationCleared(string variableName)
    {
        var owner = FindAnnotationOwner(variableName);
        if (owner is null)
        {
            return false;
        }

        if (owner._clearedAnnotations?.Contains(variableName) == true)
        {
            return true;
        }

        return owner.TryGetLocalIndex(variableName, out var index) && owner.GetLocalCell(index).AnnotationCleared;
    }

    /// <summary>标记被捕获绑定的注解已被运行期 `del` 清除。</summary>
    public void MarkAnnotationCleared(string variableName)
    {
        var owner = FindAnnotationOwner(variableName);
        if (owner is null)
        {
            return;
        }

        (owner._clearedAnnotations ??= new HashSet<string>(StringComparer.Ordinal)).Add(variableName);
        // 同一份标记落到共享单元上，与外层帧对同一绑定的判断保持一致
        if (owner.TryGetLocalIndex(variableName, out var index))
        {
            owner.GetLocalCell(index).AnnotationCleared = true;
        }
    }

    /// <summary>带注解的重新声明恢复被捕获绑定的注解守卫。</summary>
    public void MarkAnnotationActive(string variableName)
    {
        var owner = FindAnnotationOwner(variableName);
        if (owner is null)
        {
            return;
        }

        owner._clearedAnnotations?.Remove(variableName);
        if (owner.TryGetLocalIndex(variableName, out var index))
        {
            owner.GetLocalCell(index).AnnotationCleared = false;
        }
    }

    /// <summary>
    /// 将当前环境（含父级）快照为平面字典
    /// </summary>
    public Dictionary<string, object?> SnapshotToDictionary()
    {
        var merged = Parent?.SnapshotToDictionary() ?? new Dictionary<string, object?>();
        for (var i = 0; i < _capturedNames.Length; i++)
        {
            merged[_capturedNames[i]] = (_capturedCells is not null ? _capturedCells[i] : _singleCell!).ObjectValue;
        }

        return merged;
    }
}
