using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.AsyncGeneration;
using Old8Lang.ModuleSystem.StandardLibrary;


namespace Old8Lang.Interpreter;

public partial class VariateManager
{
    /// <summary>
    /// 从池中获取临时VariateManager，用于点操作等临时场景
    /// </summary>
    public static VariateManager GetTemp()
    {
        var pool = TempManagerPool.Value!;
        if (pool.Count > 0)
        {
            var manager = pool.Pop();
            return manager;
        }

        return new VariateManager();
    }

    /// <summary>
    /// 将临时VariateManager归还到池中
    /// </summary>
    public static void ReturnTemp(VariateManager manager)
    {
        // 清空管理器状态
        manager.Clear();

        var pool = TempManagerPool.Value!;
        if (pool.Count < MaxTempManagerPoolSize)
        {
            pool.Push(manager);
        }
    }

    /// <summary>
    /// 清空VariateManager状态，准备复用
    /// </summary>
    private void Clear()
    {
        // 只保留全局作用域，移除所有局部作用域
        while (Scopes.Count > 1)
        {
            RemoveChildren();
        }

        // 清空全局作用域中的变量
        EnsureScopeNotShared(0); // COW: 确保全局作用域未共享
        Scopes[0].Clear();

        // 清空导入信息（线程安全）
        lock (ImportInfosLock)
        {
            ImportInfosList.Clear();
        }

        // 重置标志位
        IsReturn = false;
        IsFunc = false;
        IsClass = false;
        Result = VoidLangValue.Instance;
        RecursionDepth = 0;

        // 清理查找缓存
        _lookupCache?.Clear();
        InvalidateFunctionCallCache();
        _sharedBindings?.Clear();

        // 清理只读变量记录
        ReadonlyVariables.Clear();

        // 清理全局锁定标记（局部层已随 RemoveChildren 弹出）
        if (LockedScopes.Count > 0)
        {
            LockedScopes[0].Clear();
        }

        // 临时管理器归还池中后不得保留上一个宿主的模块目录。
        StandardLibraries = StandardLibraryCatalog.Empty;
    }

    /// <summary>
    /// 为闭包创建作用域快照（浅拷贝优化 + COW）- 已废弃
    /// </summary>
    /// <returns>包含当前作用域快照的新VariateManager</returns>
    /// <remarks>
    /// ⚠️ 已废弃：此方法不适用于需要修改外部变量的闭包
    ///
    /// 使用 COW（Copy-On-Write）策略：
    /// - 初始时直接引用作用域（零拷贝）
    /// - 标记作用域为共享状态
    /// - 首次写入时才进行拷贝
    ///
    /// 局限性：
    /// - COW 在写入时会创建独立副本，导致闭包与原作用域隔离
    /// - 闭包无法修改外部作用域的变量（与 Old8Lang 语义不符）
    /// - 仅适用于完全只读的场景（极少见）
    ///
    /// 替代方案：
    /// - 需要修改外部变量的闭包：使用 Clone() 深拷贝
    /// - 只读闭包：使用 CaptureForReadOnlyClosure()（基于 ScopeLayer）
    /// - 生成器：使用 CloneForGenerator()
    /// </remarks>
    [Obsolete("此方法不适用于需要修改外部变量的闭包，请使用 Clone() 或 CaptureForReadOnlyClosure()")]
    public VariateManager CaptureForClosure()
    {
        var captured = new VariateManager
        {
            LangInfo = LangInfo,
            Path = Path,
            Interpreter = Interpreter,
            StandardLibraries = StandardLibraries,
            DslPlugins = DslPlugins
        };

        // COW优化：直接引用所有作用域（零拷贝），并标记为共享
        captured.Scopes.Clear(); // 清除构造函数创建的初始作用域
        captured.Scopes.AddRange(Scopes); // 直接添加对原始作用域的引用
        captured.LockedScopes.Clear();
        captured.LockedScopes.AddRange(LockedScopes); // 锁定标记随共享作用域共享

        // 标记原管理器的作用域为共享状态
        MarkScopesAsShared();

        // 同时标记新管理器的作用域为共享状态
        captured.ScopeSharedFlags.Clear();
        captured.ScopeSharedFlags.AddRange(ScopeSharedFlags);

        CopySharedBindingsTo(captured, Scopes.Count);

        // 导入绑定的保护与作用域保持一致
        captured.ScopeImportedNames.Clear();
        foreach (var importedNames in ScopeImportedNames)
        {
            captured.ScopeImportedNames.Add(
                new HashSet<string>(importedNames, StringComparer.Ordinal));
        }

        // 复制导入信息（线程安全）
        lock (ImportInfosLock)
        {
            lock (captured.ImportInfosLock)
            {
                captured.ImportInfosList.AddRange(ImportInfosList);
            }
        }

        return captured;
    }

    /// <summary>
    /// 为生成器创建独立的变量管理器（深拷贝）
    /// </summary>
    /// <returns>包含独立作用域副本和生成器上下文的新VariateManager</returns>
    /// <remarks>
    /// 与闭包的浅拷贝不同，生成器需要独立的变量副本以避免多个生成器实例互相干扰
    /// 每个生成器实例都有自己的：
    /// - 独立的作用域栈副本（深拷贝）
    /// - 独立的GeneratorExecutionContext
    /// - 共享的导入信息（函数、类定义等）
    /// </remarks>
    public VariateManager CloneForGenerator()
    {
        var generatorManager = new VariateManager
        {
            LangInfo = LangInfo,
            Path = Path,
            Interpreter = Interpreter,
            StandardLibraries = StandardLibraries,
            DslPlugins = DslPlugins,
            DebugHook = DebugHook,
            Extensions = Extensions,
            ImportStack = ImportStack,
            // 创建生成器专用的执行上下文
            GeneratorContext = new GeneratorExecutionContext()
        };

        // 全局帧按引用共享（与 Clone 一致），使生成器对全局变量的写入可回写；
        // 其余帧仍深拷贝隔离。末尾追加生成器专用帧承接形参与局部变量，避免污染外层作用域。
        generatorManager.Scopes.Clear(); // 清除构造函数创建的初始作用域
        generatorManager.LockedScopes.Clear();
        for (var i = 0; i < Scopes.Count; i++)
        {
            generatorManager.Scopes.Add(i == 0
                ? Scopes[i]
                : new Dictionary<string, LangValueType>(Scopes[i]));
            // 锁定标记按层深拷贝
            generatorManager.LockedScopes.Add(i < LockedScopes.Count
                ? new Dictionary<string, LockedVariableLangValue>(LockedScopes[i], StringComparer.Ordinal)
                : new Dictionary<string, LockedVariableLangValue>(StringComparer.Ordinal));
        }
        generatorManager.Scopes.Add(new Dictionary<string, LangValueType>());
        generatorManager.LockedScopes.Add(new Dictionary<string, LockedVariableLangValue>(StringComparer.Ordinal));

        // 作用域令牌与作用域一一对应（闭包据此判断外层帧是否存活）
        generatorManager.ScopeTokens.Clear();
        foreach (var _ in generatorManager.Scopes)
        {
            generatorManager.ScopeTokens.Add(new object());
        }

        CopySharedBindingsTo(generatorManager, Scopes.Count);

        // 导入绑定的保护随生成器帧复制
        generatorManager.ScopeImportedNames.Clear();
        for (var i = 0; i < generatorManager.Scopes.Count; i++)
        {
            generatorManager.ScopeImportedNames.Add(
                i < ScopeImportedNames.Count
                    ? new HashSet<string>(ScopeImportedNames[i], StringComparer.Ordinal)
                    : new HashSet<string>(StringComparer.Ordinal));
        }

        // 复制导入信息（线程安全）
        lock (ImportInfosLock)
        {
            lock (generatorManager.ImportInfosLock)
            {
                generatorManager.ImportInfosList.AddRange(ImportInfosList);
            }
        }

        return generatorManager;
    }

    #region Performance Optimization

    /// <summary>
    /// 启用增强的变量缓存（用于性能优化）
    /// </summary>
    /// <param name="cacheSize">缓存大小，默认1000</param>
    public void EnableEnhancedCache(int cacheSize = 1000)
    {
        _variableCache = new VariableCache(cacheSize);
        _globalVariableCache = new Dictionary<string, LangValueType>();

        // 预填充全局变量缓存
        if (Scopes.Count > 0)
        {
            foreach (var kvp in Scopes[0])
            {
                _globalVariableCache[kvp.Key] = kvp.Value;
            }
        }
    }

    /// <summary>
    /// 禁用增强的变量缓存
    /// </summary>
    public void DisableEnhancedCache()
    {
        _variableCache = null;
        _globalVariableCache = null;
    }

    /// <summary>
    /// 获取缓存统计信息
    /// </summary>
    public (int hitCount, int missCount, double hitRate) GetCacheStats()
    {
        if (_variableCache == null)
        {
            return (0, 0, 0);
        }

        return (_variableCache.HitCount, _variableCache.MissCount, _variableCache.HitRate);
    }

    /// <summary>
    /// 从函数引用缓存中获取函数值
    /// </summary>
    public bool TryGetCachedFunction(string name, [NotNullWhen(true)] out LangValueType? func)
    {
        if (_functionCallCache != null &&
            _functionCallCache.TryGetValue(name, out var cached) &&
            cached.scopeDepth == Scopes.Count)
        {
            func = cached.func;
            return true;
        }
        func = null;
        return false;
    }

    /// <summary>
    /// 将函数值存入函数引用缓存
    /// </summary>
    public void CacheFunctionReference(string name, LangValueType func)
    {
        ArgumentNullException.ThrowIfNull(func);
        _functionCallCache ??= new Dictionary<string, (LangValueType, int)>(32);
        _functionCallCache[name] = (func, Scopes.Count);
    }

    /// <summary>
    /// 清除函数引用缓存（作用域变化时调用）
    /// </summary>
    private void InvalidateFunctionCallCache()
    {
        _functionCallCache?.Clear();
    }

    #endregion

    #region Extension Method Recursion Detection

    /// <summary>
    /// 扩展方法调用栈（用于检测递归调用）
    /// </summary>
    private readonly Stack<string> _extensionMethodCallStack = new();

    /// <summary>
    /// 最大扩展方法递归深度
    /// </summary>
    private const int MaxExtensionMethodDepth = 100;

    /// <summary>
    /// 进入扩展方法调用
    /// </summary>
    /// <param name="methodSignature">方法签名（类型名.方法名）</param>
    public void EnterExtensionMethod(string methodSignature)
    {
        // 检查递归深度
        if (_extensionMethodCallStack.Count >= MaxExtensionMethodDepth)
        {
            var callStack = string.Join(" -> ", _extensionMethodCallStack);
            throw new InvalidOperationError(
                (SourcePosition)default,
                $"扩展方法递归深度超过限制 ({MaxExtensionMethodDepth})。\n" +
                $"调用栈: {callStack} -> {methodSignature}");
        }

        // 检查是否已经在调用栈中（直接递归）
        if (_extensionMethodCallStack.Contains(methodSignature))
        {
            var callStack = string.Join(" -> ", _extensionMethodCallStack);
            throw new InvalidOperationError(
                (SourcePosition)default,
                $"检测到扩展方法递归调用: {methodSignature}\n" +
                $"调用栈: {callStack} -> {methodSignature}\n" +
                $"提示: 扩展方法内部不应该调用同名的扩展方法。如果需要调用内置方法，请使用不同的方法名。");
        }

        _extensionMethodCallStack.Push(methodSignature);
    }

    /// <summary>
    /// 退出扩展方法调用
    /// </summary>
    public void ExitExtensionMethod()
    {
        if (_extensionMethodCallStack.Count > 0)
        {
            _extensionMethodCallStack.Pop();
        }
    }

    /// <summary>
    /// 检查是否在扩展方法调用中
    /// </summary>
    /// <param name="methodSignature">方法签名</param>
    /// <returns>如果在调用栈中返回 true</returns>
    public bool IsInExtensionMethod(string methodSignature)
    {
        return _extensionMethodCallStack.Contains(methodSignature);
    }

    /// <summary>
    /// 获取当前扩展方法调用深度
    /// </summary>
    public int ExtensionMethodCallDepth => _extensionMethodCallStack.Count;

    #endregion
} 
