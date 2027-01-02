using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Loading;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.ModuleSystem.Symbols;
using Old8Lang.Runtime.Contracts;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.ModuleObjects;

/// <summary>
/// 统一模块对象（重构版本）- 集成所有模块功能的单一实现
/// 支持懒加载、即时加载、选择性导入等多种模式
/// 性能优化：使用双字典提升符号查找效率，使用新的模块服务架构
/// 现在继承自 ImportInfo，可以被存储到 ImportInfos 列表中
/// </summary>
public class UnifiedModule(
    string moduleName,
    VariateManager initialManager,
    ModuleLoadMode loadMode = ModuleLoadMode.Lazy,
    SourcePosition position = default
) : ImportInfo(position), IModuleValueType
{
    // 符号存储 - 使用双字典优化查找性能
    internal readonly Dictionary<string, LangValueType> _symbols = new();

    internal readonly Dictionary<string, LangValueType> _caseInsensitiveSymbols =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>模块变量所在作用域：读取导出变量时取其当前值，而非导入时的快照（CMD-091）。</summary>
    private VariateManager? _liveScope;

    internal readonly Lock _loadLock = new();
    internal readonly List<string> _selectedSymbols = [];
    internal ModuleLoadingState _loadingState = ModuleLoadingState.NotLoaded;
    internal Exception? _loadException;

    // 服务依赖
    internal static readonly ModuleLoader ModuleLoaderInstance = new();
    internal static readonly SymbolExtractor SymbolExtractorInstance = new();

    /// <summary>
    /// 模块加载模式
    /// </summary>
    public ModuleLoadMode LoadMode { get; } = loadMode;

    /// <summary>
    /// 模块名称
    /// </summary>
    public string ModuleName { get; } = moduleName;

    /// <summary>
    /// 模块是否已加载
    /// </summary>
    public bool IsLoaded => _loadingState == ModuleLoadingState.Loaded;

    /// <summary>
    /// 模块加载状态
    /// </summary>
    public ModuleLoadingState LoadingState => _loadingState;

    /// <summary>
    /// 设置选择性导入的符号列表
    /// </summary>
    /// <param name="symbolNames">要导入的符号名称列表</param>
    public void SetSelectedSymbols(IEnumerable<string> symbolNames)
    {
        _selectedSymbols.AddRange(symbolNames);
    }

    /// <summary>
    /// 获取模块中的符号（优化版本 - O(1) 查找）
    /// </summary>
    /// <param name="symbolName">符号名称</param>
    /// <returns>符号值，如果不存在返回null</returns>
    public LangValueType? GetSymbol(string symbolName)
    {
        EnsureLoaded();

        // O(1) 精确查找
        if (_symbols.TryGetValue(symbolName, out var symbol))
        {
            return symbol;
        }

        // O(1) 大小写不敏感查找
        if (_caseInsensitiveSymbols.TryGetValue(symbolName, out symbol))
        {
            return symbol;
        }

        return null;
    }

    /// <summary>
    /// 检查模块是否包含指定符号
    /// </summary>
    /// <param name="symbolName">符号名称</param>
    /// <returns>是否包含符号</returns>
    public bool HasSymbol(string symbolName)
    {
        return GetSymbol(symbolName) is not null;
    }

    /// <summary>
    /// 获取模块中所有的导出符号名称
    /// </summary>
    /// <returns>符号名称列表</returns>
    public IEnumerable<string> GetExportedSymbols()
    {
        EnsureLoaded();
        return _symbols.Keys;
    }

    /// <summary>
    /// 强制加载模块（包含完整的状态管理）
    /// </summary>
    /// <param name="variateManager">变量管理器</param>
    public void EnsureLoaded(VariateManager? variateManager = null)
    {
        if (_loadingState == ModuleLoadingState.Loaded)
        {
            return;
        }

        // 如果已经失败，抛出之前的异常
        if (_loadingState == ModuleLoadingState.LoadFailed && _loadException is not null)
        {
            throw new ImportError(this, ModuleName, $"模块之前加载失败: {_loadException.Message}");
        }

        lock (_loadLock)
        {
            // 双重检查锁定
            if (_loadingState == ModuleLoadingState.Loaded)
            {
                return;
            }

            if (_loadingState == ModuleLoadingState.Loading)
            {
                // 防止循环加载
                throw new ImportError(this, ModuleName, "检测到循环加载");
            }

            // 设置加载中状态
            _loadingState = ModuleLoadingState.Loading;

            try
            {
                LoadModuleInternal(variateManager);
                _loadingState = ModuleLoadingState.Loaded;
            }
            catch (Exception ex)
            {
                _loadingState = ModuleLoadingState.LoadFailed;
                _loadException = ex;
                throw;
            }
        }
    }

    /// <summary>
    /// 处理模块成员访问（性能优化版本）
    /// </summary>
    /// <param name="dotExpression">点表达式</param>
    /// <param name="currentManager">当前变量管理器</param>
    /// <returns>符号值</returns>
    public override LangValueType Dot(LangExpression dotExpression, VariateManager currentManager)
    {
        EnsureLoaded(currentManager);

        return dotExpression switch
        {
            LangId langId => HandleSymbolAccess(langId),
            Instance instance => HandleFunctionCall(instance, currentManager),
            _ => throw new AttributeError(this, dotExpression.ToString() ?? "", ModuleName)
        };
    }

    /// <summary>
    /// 转换为字符串表示
    /// </summary>
    /// <returns>字符串表示</returns>
    public override string ToString()
    {
        var mode = LoadMode switch
        {
            ModuleLoadMode.Eager => "eager",
            ModuleLoadMode.Lazy => "lazy",
            ModuleLoadMode.Selective => _selectedSymbols.Count > 0
                ? $"selective({_selectedSymbols.Count})"
                : "selective",
            _ => "unknown"
        };

        var status = _loadingState switch
        {
            ModuleLoadingState.Loaded => $"{_symbols.Count} symbols",
            ModuleLoadingState.Loading => "loading...",
            ModuleLoadingState.LoadFailed => "load failed",
            _ => "unloaded"
        };

        return $"<module {ModuleName} ({mode}, {status})>";
    }

    /// <summary>
    /// 创建即时加载模块
    /// </summary>
    public static UnifiedModule CreateEager(string moduleName, VariateManager manager,
        SourcePosition position = default)
    {
        var module = new UnifiedModule(moduleName, manager, ModuleLoadMode.Eager, position);
        // 即时加载
        module.EnsureLoaded(manager);
        return module;
    }

    /// <summary>
    /// 创建懒加载模块
    /// </summary>
    public static UnifiedModule CreateLazy(string moduleName, VariateManager manager, SourcePosition position = default)
    {
        return new UnifiedModule(moduleName, manager, ModuleLoadMode.Lazy, position);
    }

    /// <summary>
    /// 创建选择性导入模块
    /// </summary>
    public static UnifiedModule CreateSelective(
        string moduleName,
        IEnumerable<string> selectedSymbols,
        VariateManager manager,
        SourcePosition position = default)
    {
        var module = new UnifiedModule(moduleName, manager, ModuleLoadMode.Selective, position);
        module.SetSelectedSymbols(selectedSymbols);
        return module;
    }

    /// <summary>
    /// 从现有符号创建模块（用于标准库等）
    /// </summary>
    /// <param name="moduleName">模块名称</param>
    /// <param name="symbols">符号字典</param>
    /// <param name="position">源代码位置</param>
    /// <param name="captureScope">可选的捕获作用域，用于为函数设置闭包环境</param>
    public static UnifiedModule FromSymbols(
        string moduleName,
        Dictionary<string, LangValueType> symbols,
        SourcePosition position = default,
        VariateManager? captureScope = null,
        VariateManager? liveScope = null)
    {
        var module = new UnifiedModule(moduleName,
            new VariateManager
            {
                StandardLibraries = captureScope?.StandardLibraries ?? StandardLibraryCatalog.Empty
            },
            ModuleLoadMode.Eager,
            position)
        {
            _liveScope = liveScope
        };

        // 如果提供了捕获作用域，克隆一份作为所有函数共享的作用域
        // 这样所有函数都能访问和修改同一个模块级变量
        VariateManager? sharedScope = captureScope?.Clone();

        // 填充符号字典
        foreach (var (name, value) in symbols)
        {
            // 如果提供了捕获作用域，并且符号是函数，为其设置共享的捕获作用域
            if (sharedScope is not null && value is FuncLangValue { Method: not null })
            {
                // 原生方法已绑定具体 CLR 方法，不需要也不应重新包装成空的语言函数。
                module._symbols[name] = value;
                module._caseInsensitiveSymbols[name] = value;
            }
            else if (sharedScope is not null && value is FuncLangValue funcValue)
            {
                // 直接设置共享的作用域，而不是为每个函数创建新的克隆
                var funcWithClosure = new FuncLangValue(
                    funcValue.Id,
                    funcValue.Ids ?? [],
                    funcValue.BlockStatement,
                    funcValue.GenericParameters,
                    funcValue.Position,
                    funcValue.Id is null)
                {
                    CapturedScope = sharedScope,
                    Contract = funcValue.Contract,
                    OwnerContract = funcValue.OwnerContract,
                    ContractSyntax = funcValue.ContractSyntax
                };
                module._symbols[name] = funcWithClosure;
                module._caseInsensitiveSymbols[name] = funcWithClosure;
            }
            else
            {
                module._symbols[name] = value;
                module._caseInsensitiveSymbols[name] = value;
            }
        }

        module._loadingState = ModuleLoadingState.Loaded;
        return module;
    }

    #region Private Methods

    /// <summary>
    /// 内部加载逻辑（使用新的服务架构）
    /// </summary>
    internal void LoadModuleInternal(VariateManager? manager)
    {
        // 使用初始的 manager 或传入的 manager
        manager = manager ?? initialManager;

        // 1. 解析模块路径
        var resolver = new ModuleResolver(manager.StandardLibraries);
        var resolutionResult = resolver.ResolveModule(ModuleName, manager.Path, manager);

        if (!resolutionResult.IsSuccess || resolutionResult.ResolvedPath is null)
        {
            throw new ImportError(this, ModuleName, resolutionResult.AttemptedPaths);
        }

        // 2. 加载模块
        var loadResult = ModuleLoaderInstance.LoadModule(resolutionResult.ResolvedPath, manager);

        if (!loadResult.IsSuccess || loadResult.Block is null)
        {
            throw new ImportError(this, ModuleName,
                loadResult.Error?.Message ?? "模块加载失败");
        }

        // 3. 为模块创建隔离的作用域，避免符号污染父作用域
        // 创建一个新的 VariateManager，继承必要的信息，但拥有独立的作用域
        var moduleManager = new VariateManager
        {
            Path = resolutionResult.ResolvedPath, // 使用已解析的模块路径，而不是父文件路径
            LangInfo = manager.LangInfo,
            StandardLibraries = manager.StandardLibraries,
            Interpreter = manager.Interpreter,
            // 模块在独立作用域中执行，但调试钩子必须继承，
            // 否则模块内的断点与单步会被静默跳过。
            DebugHook = manager.DebugHook
        };

        // 4. 在隔离作用域中执行模块代码
        loadResult.Block.Accept(RuntimeVisitors.CreateInterpreter(moduleManager));

        // 5. 提取符号
        var moduleBaseName = Path.GetFileNameWithoutExtension(ModuleName);
        var selectedSymbolList = LoadMode == ModuleLoadMode.Selective && _selectedSymbols.Count > 0
            ? _selectedSymbols
            : null;

        var extractedSymbols = SymbolExtractorInstance.ExtractSymbols(
            moduleManager,
            moduleBaseName,
            selectedSymbolList
        );

        // 6. 填充符号字典（双字典优化）
        // 同时为函数设置捕获作用域，确保它们可以访问模块中的变量
        foreach (var (name, value) in extractedSymbols)
        {
            // 如果符号是函数，为其设置捕获的模块作用域
            if (value is FuncLangValue funcValue)
            {
                // 创建带有捕获作用域的函数副本
                var funcWithClosure = funcValue.CreateWithCapturedScope(moduleManager);
                _symbols[name] = funcWithClosure;
                _caseInsensitiveSymbols[name] = funcWithClosure;
            }
            else
            {
                _symbols[name] = value;
                _caseInsensitiveSymbols[name] = value;
            }
        }
    }

    /// <summary>
    /// 处理符号访问（优化版本 - O(1) 查找，不回退到全局作用域）
    /// </summary>
    internal LangValueType HandleSymbolAccess(LangId langId)
    {
        var symbolName = langId.IdName;
        var symbol = GetSymbol(symbolName);

        if (symbol is null)
        {
            throw new AttributeError(this, symbolName, ModuleName);
        }

        // 模块级变量（非函数/类型）读取当前绑定，避免函数修改后仍返回导入时的快照。
        // 共享绑定（跨模块写回）经 GetSharedBindingValue 解析到提供方模块的存储。
        if (_liveScope is { Scopes.Count: > 0 } &&
            symbol is not (FuncLangValue or AsyncFuncLangValue or TypeTemplate or ImportInfo) &&
            _liveScope.GetSharedBindingValue(symbolName) is { } liveValue)
        {
            return liveValue;
        }

        return symbol;
    }

    /// <summary>
    /// 处理函数调用
    /// </summary>
    internal LangValueType HandleFunctionCall(Instance instance, VariateManager currentManager)
    {
        var functionName = instance.Id.IdName;
        var func = GetSymbol(functionName);

        if (func is FuncLangValue funcValue)
        {
            // 解释器调用必须让 Run 求值 AST 实参；只有 VM/IL 已求值的路径才走 InvokeEvaluated。
            return funcValue.Run(currentManager, instance.Ids, instance.NamedArgs, instance.Position);
        }

        if (func is AsyncFuncLangValue asyncFuncValue)
        {
            return asyncFuncValue.RunAsync(currentManager, instance.Ids);
        }

        if (func is NativeAnyLangValue nativeAnyValue)
        {
            // Handle native class instantiation
            List<LangValueType> args = [];
            args.AddRange(instance.Ids.Select(id => id.Accept(RuntimeVisitors.CreateInterpreter(currentManager))));
            var holder = nativeAnyValue.CreateInstanceHolder();
            holder.New([.. Apis.ListToObjects(args)], instance.Position);
            return holder;
        }

        throw new AttributeError(this, functionName, ModuleName);
    }

    /// <summary>
    /// 面向 VM 等已求值调用方：直接调用模块导出的原生方法，跳过解释器 AST 求值。
    /// </summary>
    internal LangValueType InvokeEvaluated(
        string functionName,
        IReadOnlyList<LangValueType> positionalArgs,
        IReadOnlyList<(string Name, LangValueType Value)>? namedArgs,
        SourcePosition callPosition,
        IRuntimeContext runtimeContext)
    {
        var func = GetSymbol(functionName);
        if (func is FuncLangValue { Method: not null } nativeFunction)
        {
            return nativeFunction.InvokeNativeEvaluated(positionalArgs, namedArgs, callPosition,
                standardLibraries: runtimeContext.StandardLibraries, runtimeContext: runtimeContext);
        }

        var arguments = new List<LangExpression>(positionalArgs.Count);
        foreach (var value in positionalArgs)
        {
            arguments.Add(value);
        }

        var named = new List<NamedArgument>();
        if (namedArgs is not null)
        {
            foreach (var (name, value) in namedArgs)
            {
                named.Add(new NamedArgument(name, value, callPosition));
            }
        }

        return Dot(new Instance(new LangId(functionName), arguments, named, callPosition), runtimeContext);
    }

    public override TResult Accept<TResult>(IVisitor<TResult> visitor)
    {
        throw new NotSupportedException("UnifiedModule 暂不支持 Visitor 模式访问");
    }

    #endregion
}

/// <summary>
/// 模块加载模式枚举
/// </summary>
public enum ModuleLoadMode
{
    /// <summary>
    /// 即时加载 - 创建时立即加载
    /// </summary>
    Eager,

    /// <summary>
    /// 懒加载 - 首次访问时加载
    /// </summary>
    Lazy,

    /// <summary>
    /// 选择性加载 - 只加载指定的符号
    /// </summary>
    Selective
}
