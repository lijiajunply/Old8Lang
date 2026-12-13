using Old8Lang.Bytecode.Closures;

namespace Old8Lang.Bytecode.ModuleSystem;

/// <summary>
/// 模块注册表 - 管理已加载的模块
/// </summary>
public class ModuleRegistry
{
    internal const string ModuleObjectSymbol = "\u0001module-object";
    private readonly Dictionary<string, LoadedModule> _modules = new();
    private readonly HashSet<string> _loadingModules = [];

    /// <summary>
    /// 注册模块
    /// </summary>
    public void RegisterModule(string moduleName, BytecodeFile bytecodeFile, Dictionary<string, object?> globals)
    {
        var loadedModule = new LoadedModule(moduleName, bytecodeFile, globals);
        _modules[moduleName] = loadedModule;
        _loadingModules.Remove(moduleName);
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
    }
}

/// <summary>
/// 已加载的模块信息
/// </summary>
public class LoadedModule(string name, BytecodeFile bytecodeFile, Dictionary<string, object?> globals)
{
    /// <summary>
    /// 模块名称
    /// </summary>
    public string Name { get; } = name;

    /// <summary>
    /// 字节码文件
    /// </summary>
    public BytecodeFile BytecodeFile { get; } = bytecodeFile;

    /// <summary>
    /// 模块的全局变量空间
    /// </summary>
    public Dictionary<string, object?> Globals { get; } = globals;

    /// <summary>
    /// 模块导出函数共享的闭包环境。
    /// </summary>
    /// <remarks>
    /// 模块函数必须与「模块别名读取的变量」指向同一份存储（批次 44）：
    /// 若每个导出函数各自 <c>new ClosureEnvironment(Globals)</c>，函数体里的
    /// <c>count &lt;- count + 1</c> 只写进自己那份共享单元，调用结束后丢弃，
    /// 表现为 VM 写回不持久（<c>get()/inc()/get()</c> 输出 <c>1/2/1</c>）。
    /// 整模块共用一个环境后，写入落在同一组 <c>UpValueCell</c> 上，
    /// 变量符号读取也走这份环境，与解释器/IL 的模块存储口径一致。
    /// </remarks>
    private ClosureEnvironment? _environment;

    private ClosureEnvironment Environment => _environment ??= new ClosureEnvironment(Globals);

    /// <summary>
    /// 导出符号缓存
    /// </summary>
    private Dictionary<string, object?>? _exportCache;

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
                            // 将函数包装成闭包，捕获模块共享的变量环境与常量池：
                            // 同模块所有导出函数与变量读取共用这一份环境，函数内写回持久可见。
                            value = new ClosureValue(funcMetadata, Environment,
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
                        // 从模块共享变量环境取当前值：模块函数写回后这里能看到新值。
                        // 变量已声明但值为 null 时同样算已导出。
                        resolved = Environment.TryGetValue(symbol.Name, out var globalValue) ||
                                   Globals.TryGetValue(symbol.Name, out globalValue);
                        value = globalValue;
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
                }
            }

            return;
        }

        // 如果没有显式导出，则导出所有顶层函数和类
        for (int i = 0; i < BytecodeFile.Functions.Count; i++)
        {
            var func = BytecodeFile.Functions[i];
            // 将函数包装成闭包，捕获模块共享的变量环境与常量池
            _exportCache[func.Name] =
                new ClosureValue(func, Environment, BytecodeFile.ConstantPool);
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
