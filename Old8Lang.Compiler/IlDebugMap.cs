using System.Reflection;

namespace Old8Lang.Compiler;

/// <summary>
/// IL 语句位置映射：记录方法 IL 偏移与对应源码位置，供反汇编穿插源码与诊断定位使用。
/// </summary>
public sealed class IlDebugMap
{
    private const int MaxLocations = 200_000;

    [ThreadStatic]
    private static IlDebugMap? _current;

    private readonly List<IlDebugLocation> _locations = [];
    private readonly List<MethodBase> _compiledMethods = [];
    private readonly Dictionary<MethodBase, List<IlDebugLocation>> _byMethod = new();

    /// <summary>被编译的方法；编译完成后由编译器写入。</summary>
    public MethodBase? Method { get; internal set; }

    /// <summary>本次编译生成的全部方法（含用户函数与入口方法），供 --disasm-all / --disasm-filter 使用。</summary>
    public IReadOnlyList<MethodBase> CompiledMethods => _compiledMethods;

    /// <summary>登记一个已编译的方法。</summary>
    internal void RegisterMethod(MethodBase method)
    {
        if (!_compiledMethods.Contains(method))
        {
            _compiledMethods.Add(method);
        }
    }

    /// <summary>入口源码文件路径。</summary>
    public string? EntryFilePath { get; internal set; }

    /// <summary>位置标记列表，按发射顺序排列。</summary>
    public IReadOnlyList<IlDebugLocation> Locations => _locations;

    /// <summary>当前线程正在使用的映射；未启用时为 <c>null</c>。</summary>
    public static IlDebugMap? Current => _current;

    /// <summary>把映射设为当前线程的活动映射，返回之前的映射以便恢复。</summary>
    internal static IlDebugMap? SetCurrent(IlDebugMap? map)
    {
        var previous = _current;
        _current = map;
        return previous;
    }

    /// <summary>取某个已加载方法（如 Roslyn 编译产物）记录的位置标记。</summary>
    internal IReadOnlyList<IlDebugLocation> GetLocations(MethodBase method)
    {
        return _byMethod.TryGetValue(method, out var locations) ? locations : [];
    }

    /// <summary>记录一条 Roslyn 产物方法的位置标记（偏移来自 Portable PDB 序列点）。</summary>
    internal void AddMethodLocation(MethodBase method, int offset, SourcePosition position)
    {
        if (position.Line <= 0 || _locations.Count >= MaxLocations)
        {
            return;
        }

        var location = new IlDebugLocation(offset, position.Line, position.Column, position.FileName);
        _locations.Add(location);
        if (!_byMethod.TryGetValue(method, out var locations))
        {
            locations = [];
            _byMethod[method] = locations;
        }

        locations.Add(location);
    }
}

/// <summary>一条 IL 语句位置标记。</summary>
/// <param name="Offset">位置标记调用指令的 IL 偏移。</param>
/// <param name="Line">源码行号（从 1 开始）。</param>
/// <param name="Column">源码列号（从 0 开始）。</param>
/// <param name="FilePath">源码文件路径。</param>
public sealed record IlDebugLocation(int Offset, int Line, int Column, string? FilePath);
