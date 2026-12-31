using Old8Lang.Bytecode.Closures;

namespace Old8Lang.Bytecode.ModuleSystem;

/// <summary>
/// 模块注册表 - 管理已加载的模块
/// </summary>
public class ModuleRegistry
{
    internal const string ModuleObjectSymbol = "\u0001module-object";
    private readonly Dictionary<string, LoadedModule> _modules = new(StringComparer.Ordinal);
    private long _version;

    /// <summary>模块注册表变更版本；供虚拟机缓存已加载模块的类型名索引。</summary>
    public long Version => _version;
    private readonly HashSet<string> _loadingModules = new(StringComparer.Ordinal);

    // 声明文件 + 导入原文 -> 规范模块身份（解析后的绝对路径或标准库名）。
    // 不同目录里的 ./base.old8 各自映射到自己的规范路径，不会共用同一模块。
    private readonly Dictionary<(string SourceFile, string RawName), string> _aliases = new();

    /// <summary>
    /// 注册模块
    /// </summary>
    public void RegisterModule(string moduleName, BytecodeFile bytecodeFile, ModuleGlobals globals,
        string? displayName = null)
    {
        var loadedModule = new LoadedModule(moduleName, bytecodeFile, globals, displayName);
        _modules[moduleName] = loadedModule;
        _version++;
        _loadingModules.Remove(moduleName);
    }

    public void RegisterAlias(string? sourceFile, string rawName, string canonicalIdentity)
    {
        var normalizedSource = NormalizeSourceFile(sourceFile);
        _aliases[(normalizedSource, rawName)] = canonicalIdentity;
    }

    public string ResolveAlias(string? sourceFile, string rawName)
    {
        var normalizedSource = NormalizeSourceFile(sourceFile);
        if (_aliases.TryGetValue((normalizedSource, rawName), out var identity))
            return identity;
        return rawName;
    }

    public IEnumerable<(string SourceFile, string RawName, string CanonicalIdentity)> GetAliases()
    {
        foreach (var (key, value) in _aliases)
            yield return (key.SourceFile, key.RawName, value);
    }

    private static string NormalizeSourceFile(string? sourceFile)
    {
        if (string.IsNullOrWhiteSpace(sourceFile))
            return string.Empty;
        try
        {
            return Path.GetFullPath(sourceFile);
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            return sourceFile;
        }
    }

    /// <summary>
    /// 获取已加载的模块
    /// </summary>
    public LoadedModule? GetModule(string moduleName)
    {
        return _modules.TryGetValue(moduleName, out var module) ? module : null;
    }

    /// <summary>
    /// 检查模块是否已加载
    /// </summary>
    public bool IsModuleLoaded(string moduleName)
    {
        return _modules.ContainsKey(moduleName);
    }

    /// <summary>
    /// 标记模块正在加载（用于循环依赖检测）
    /// </summary>
    public bool MarkModuleLoading(string moduleName)
    {
        if (_loadingModules.Contains(moduleName))
        {
            return false; // 循环依赖
        }
        _loadingModules.Add(moduleName);
        return true;
    }

    /// <summary>
    /// 获取模块的导出符号
    /// </summary>
    public object? GetModuleSymbol(string moduleName, string symbolName)
    {
        if (!_modules.TryGetValue(moduleName, out var module))
        {
            throw new Exception($"模块 '{moduleName}' 未加载");
        }

        return module.GetSymbol(symbolName);
    }

    /// <summary>
    /// 尝试获取模块的导出符号；模块未加载时抛出，符号不存在时返回 <c>false</c>。
    /// </summary>
    public bool TryGetModuleSymbol(string moduleName, string symbolName, out object? value)
    {
        if (!_modules.TryGetValue(moduleName, out var module))
        {
            throw new Exception($"模块 '{moduleName}' 未加载");
        }

        return module.TryGetSymbol(symbolName, out value);
    }

    /// <summary>
    /// 获取所有已加载的模块名称
    /// </summary>
    public IEnumerable<string> GetLoadedModuleNames()
    {
        return _modules.Keys;
    }

    /// <summary>
    /// 获取正在加载中的模块名称（供子模块虚拟机继承循环依赖状态）。
    /// </summary>
    public IEnumerable<string> GetLoadingModuleNames()
    {
        return _loadingModules;
    }

    /// <summary>
    /// 清空所有模块
    /// </summary>
    public void Clear()
    {
        _modules.Clear();
        _loadingModules.Clear();
        _aliases.Clear();
        _version++;
    }
}

/// <summary>
/// 已加载的模块信息
/// </summary>
public class LoadedModule(
    string name,
    BytecodeFile bytecodeFile,
    ModuleGlobals globals,
    string? displayName = null)
{
    /// <summary>
    /// 模块诊断显示名：保留导入原文用于错误消息，缓存与注册仍使用规范身份作为键。
    /// </summary>
    public string Name { get; } = displayName ?? name;

    /// <summary>
    /// 字节码文件
    /// </summary>
    public BytecodeFile BytecodeFile { get; } = bytecodeFile;

    /// <summary>
    /// 模块的全局变量空间（共享单元存储：模块函数写入与外部读取看到同一份）
    /// </summary>
    public ModuleGlobals Globals { get; } = globals;

    /// <summary>
    /// 导出符号缓存（变量不缓存值，每次按模块存储的当前值解析）
    /// </summary>
    private Dictionary<string, object?>? _exportCache;

    /// <summary>
    /// 顶层变量类导出：值必须按模块存储实时解析，否则导入方会读到快照。
    /// </summary>
    private readonly HashSet<string> _variableExports = new(StringComparer.Ordinal);

    /// <summary>
    /// 已成功解析的导出符号名（用于区分「导出值为 null」与「符号不存在」）
    /// </summary>
    private readonly HashSet<string> _resolvedSymbols = new(StringComparer.Ordinal);

    /// <summary>
    /// 获取导出的符号
    /// </summary>
    public object? GetSymbol(string symbolName) =>
        TryGetSymbol(symbolName, out var value) ? value : null;

    /// <summary>
    /// 尝试获取导出的符号：符号存在但值为 null（如模块顶层变量尚未赋值的空值）时
    /// 返回 <c>true</c> 且 <paramref name="value"/> 为 null；未导出时返回 <c>false</c>。
    /// </summary>
    public bool TryGetSymbol(string symbolName, out object? value)
    {
        EnsureExportCacheBuilt();
        // 顶层变量按模块存储的当前值解析：模块函数写回后，导入方与模块对象都要读到新值。
        if (_variableExports.Contains(symbolName))
        {
            Globals.TryGetValue(symbolName, out value);
            return true;
        }

        if (_resolvedSymbols.Contains(symbolName))
        {
            value = _exportCache![symbolName];
            return true;
        }

        // 文件模块没有显式模块对象：用符号视图承接 `import "mod" as m` 的别名绑定，
        // 标准库的模块对象仍按导出表中的 ModuleObjectSymbol 返回。
        if (symbolName == ModuleRegistry.ModuleObjectSymbol)
        {
            value = _moduleObject ??= new VmModuleValue(this);
            return true;
        }

        value = null;
        return false;
    }

    private VmModuleValue? _moduleObject;

    /// <summary>
    /// 构建导出缓存（首次访问时）
    /// </summary>
    private void EnsureExportCacheBuilt()
    {
        if (_exportCache != null)
        {
            return;
        }

        _exportCache = new Dictionary<string, object?>();
        _resolvedSymbols.Clear();
        _variableExports.Clear();

        // 从Exports字段获取导出符号
        if (BytecodeFile.Exports != null)
        {
            foreach (var export in BytecodeFile.Exports)
            {
                var symbol = export.Value;
                object? value = null;
                bool resolved;

                switch (symbol.Type)
                {
                    case ExportedSymbolType.Function:
                        // 查找函数并包装成闭包，捕获模块的全局变量空间和常量池
                        resolved = symbol.MetadataIndex >= 0 &&
                                   symbol.MetadataIndex < BytecodeFile.Functions.Count;
                        if (resolved)
                        {
                            var funcMetadata = BytecodeFile.Functions[symbol.MetadataIndex];
                            // 包装成闭包：环境是模块存储的共享单元视图，写入能回落到模块存储；
                            // 同模块所有导出函数共用一份环境，函数内写回持久可见。
                            value = new ClosureValue(funcMetadata, Globals.CreateFunctionEnvironment(),
                                BytecodeFile.ConstantPool);
                        }

                        break;

                    case ExportedSymbolType.Class:
                        // 查找类
                        resolved = symbol.MetadataIndex >= 0 &&
                                   symbol.MetadataIndex < BytecodeFile.Classes.Count;
                        if (resolved)
                        {
                            value = BytecodeFile.Classes[symbol.MetadataIndex];
                        }

                        break;

                    case ExportedSymbolType.Variable:
                        // 变量值不缓存：读取时按模块存储的当前值解析（见 TryGetSymbol）
                        resolved = Globals.Contains(symbol.Name);
                        break;

                    case ExportedSymbolType.Interface:
                        // 查找接口
                        resolved = symbol.MetadataIndex >= 0 &&
                                   symbol.MetadataIndex < BytecodeFile.Interfaces.Count;
                        if (resolved)
                        {
                            value = BytecodeFile.Interfaces[symbol.MetadataIndex];
                        }

                        break;

                    case ExportedSymbolType.Mixin:
                        // 查找Mixin
                        resolved = symbol.MetadataIndex >= 0 &&
                                   symbol.MetadataIndex < BytecodeFile.Mixins.Count;
                        if (resolved)
                        {
                            value = BytecodeFile.Mixins[symbol.MetadataIndex];
                        }

                        break;
                    default:
                        resolved = false;
                        break;
                }

                _exportCache[symbol.Name] = value;
                if (resolved)
                {
                    _resolvedSymbols.Add(symbol.Name);
                    if (symbol.Type == ExportedSymbolType.Variable)
                    {
                        _variableExports.Add(symbol.Name);
                    }
                }
            }

            return;
        }

        // 如果没有显式导出，则导出所有顶层函数和类
        for (int i = 0; i < BytecodeFile.Functions.Count; i++)
        {
            var func = BytecodeFile.Functions[i];
            // 包装成闭包：与显式导出路径共用同一份模块存储视图
            _exportCache[func.Name] =
                new ClosureValue(func, Globals.CreateFunctionEnvironment(), BytecodeFile.ConstantPool);
            _resolvedSymbols.Add(func.Name);
        }

        for (int i = 0; i < BytecodeFile.Classes.Count; i++)
        {
            var cls = BytecodeFile.Classes[i];
            _exportCache[cls.Name] = cls;
            _resolvedSymbols.Add(cls.Name);
        }
    }

    /// <summary>
    /// 指定名字是否作为「模块顶层变量」导出（函数/类等导出值是拷贝，不参与共享存储绑定）。
    /// </summary>
    public bool IsVariableExport(string symbolName)
    {
        EnsureExportCacheBuilt();
        return _variableExports.Contains(symbolName);
    }

    /// <summary>
    /// 获取所有导出的符号名称
    /// </summary>
    public IEnumerable<string> GetExportedSymbolNames()
    {
        EnsureExportCacheBuilt();
        return _resolvedSymbols.Where(name => name != ModuleRegistry.ModuleObjectSymbol);
    }
}

/// <summary>
/// 文件模块的符号视图：`import "mod" as m` 的别名值，成员读取/调用按导出符号解析。
/// </summary>
public sealed class VmModuleValue(LoadedModule module)
{
    public string Name => module.Name;

    public bool TryGetSymbol(string symbolName, out object? value) =>
        module.TryGetSymbol(symbolName, out value);
}
