using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.AsyncGeneration;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;

namespace Old8Lang.Interpreter;

/// <summary>
/// Old8Lang变量管理器，负责管理变量作用域、返回值、导入信息等
/// </summary>
/// <remarks>
/// 该类是Old8Lang解释器的核心组件之一，主要负责：
/// - 管理变量作用域栈（全局作用域和局部作用域）
/// - 处理函数返回值和返回状态
/// - 管理导入的函数、类和原生类型
/// - 跟踪递归深度，防止栈溢出
/// - 提供变量状态查询功能
/// </remarks>
public class VariateManager
{
    #region Lang

    /// <summary>
    /// 语言信息，包含库信息和导入路径等
    /// </summary>
    public LangInfo? LangInfo { get; set; }

    /// <summary>
    /// 当前线程正在调用原生扩展方法时的宿主变量管理器（供原生回调捕获宿主作用域与标准库目录）。
    /// </summary>
    [ThreadStatic]
    private static VariateManager? _currentNativeCallManager;

    /// <summary>
    /// 获取当前原生方法调用上下文中的变量管理器。
    /// </summary>
    public static VariateManager? CurrentNativeCallManager => _currentNativeCallManager;

    /// <summary>
    /// 在原生方法调用期间设置当前上下文的变量管理器，并在释放时恢复。
    /// 当当前线程尚未建立非解释器的原生调用上下文时，同步桥接解释器上下文。
    /// </summary>
    internal static IDisposable PushNativeCallManager(VariateManager manager)
    {
        var previous = _currentNativeCallManager;
        _currentNativeCallManager = manager;
        IDisposable? contextScope = null;
        if (Old8Lang.Runtime.NativeCallContext.Current is null or Old8Lang.Runtime.InterpreterNativeCallContext)
        {
            contextScope = Old8Lang.Runtime.NativeCallContext.Push(
                new Old8Lang.Runtime.InterpreterNativeCallContext(manager));
        }

        return new NativeCallManagerScope(previous, contextScope);
    }

    private sealed class NativeCallManagerScope(VariateManager? previous, IDisposable? contextScope) : IDisposable
    {
        public void Dispose()
        {
            contextScope?.Dispose();
            _currentNativeCallManager = previous;
        }
    }

    /// <summary>
    /// 当前执行上下文可见的标准库目录。
    /// </summary>
    /// <remarks>
    /// 默认是共享的空目录：没有宿主上下文的管理器不会隐式看到进程默认目录。
    /// 宿主创建解释器、克隆作用域或捕获闭包时必须显式传入目录。
    /// </remarks>
    public StandardLibraryCatalog StandardLibraries { get; set; } = StandardLibraryCatalog.Empty;

    /// <summary>实例级输出流；未显式设置时回退到当前异步执行上下文的 ExecutionOutput。</summary>
    public TextWriter Output
    {
        get => Old8Lang.Runtime.ExecutionOutput.Out;
        set => Old8Lang.Runtime.ExecutionOutput.SetOut(value);
    }

    /// <summary>
    /// 当前会话的扩展方法作用域。克隆作用域与模块执行管理器按引用共享，
    /// 使同一脚本/模块导入链内的 <c>extension</c> 声明只对该会话可见。
    /// </summary>
    public Old8Lang.InstanceMethods.Core.ExtensionMethodScope Extensions { get; set; } = new();

    /// <summary>
    /// 当前执行上下文可见的 DSL 插件目录。
    /// </summary>
    /// <remarks>
    /// 默认是共享的空目录；宿主装配插件后显式传入冻结目录，克隆作用域时随执行状态复制。
    /// </remarks>
    public Old8Lang.Runtime.Dsl.DslPluginDirectory DslPlugins { get; set; } = Old8Lang.Runtime.Dsl.DslPluginDirectory.Empty;

    /// <summary>
    /// 当前源代码文件路径
    /// </summary>
    public string Path { get; set; } = "";

    /// <summary>
    /// 关联的解释器实例
    /// </summary>
    [NotNull]
    public ILangInterpreter? Interpreter { get; set; }

    /// <summary>
    /// 第三方包管理器实例（延迟初始化）
    /// </summary>
    private ProjectManagement.PackageManager? PackageManager;

    /// <summary>
    /// 符号表缓存实例（延迟初始化）
    /// </summary>
    private SymbolTableCache? _symbolTableCache;

    /// <summary>
    /// 获取符号表缓存实例
    /// </summary>
    public SymbolTableCache GetSymbolTableCache()
    {
        _symbolTableCache ??= new SymbolTableCache();
        return _symbolTableCache;
    }

    /// <summary>
    /// 获取包管理器实例
    /// </summary>
    public ProjectManagement.PackageManager GetPackageManager()
    {
        if (PackageManager is null)
        {
            PackageManager = new ProjectManagement.PackageManager();
        }

        return PackageManager;
    }

    /// <summary>
    /// 当前正在执行声明收集的块内前向类声明栈（按 VariateManager 实例隔离，供冒号继承解析前向引用）。
    /// </summary>
    private readonly Stack<Dictionary<string, AST.Statement.ClassSyntax>> _pendingClassSyntaxesStack = new();

    /// <summary>
    /// 将块内所有顶层类声明（以及静态导入的本地模块中的类声明，仅做 AST 扫描无副作用）登记到当前上下文的前向符号表。
    /// </summary>
    public bool PushPendingClassDeclarations(AST.Statement.BlockStatement block)
    {
        Dictionary<string, AST.Statement.ClassSyntax>? pendingClasses = null;
        foreach (var statement in block.ImportStatements.Concat(block.OtherStatements))
        {
            if (statement is AST.Statement.ClassInit classInit)
            {
                pendingClasses ??= new Dictionary<string, AST.Statement.ClassSyntax>(StringComparer.Ordinal);
                pendingClasses.TryAdd(classInit.Syntax.ClassName, classInit.Syntax);
            }
            else if (statement is AST.Statement.ImportStatement { IsDynamicImport: false } importStatement)
            {
                CollectImportedClassSyntaxes(importStatement, ref pendingClasses);
            }
        }

        if (pendingClasses is null)
        {
            return false;
        }

        _pendingClassSyntaxesStack.Push(pendingClasses);
        return true;
    }

    private void CollectImportedClassSyntaxes(
        AST.Statement.ImportStatement importStatement,
        ref Dictionary<string, AST.Statement.ClassSyntax>? pendingClasses)
    {
        try
        {
            var moduleName = importStatement.GetImportString();
            if (string.IsNullOrEmpty(moduleName) || StandardLibraries.IsStandardLibrary(moduleName))
            {
                return;
            }

            if (importStatement.GetModuleAlias() is not null || !RuntimeVisitors.HasInterpreterHost)
            {
                return;
            }

            var resolver = new ModuleSystem.Resolution.ModuleResolver(StandardLibraries);
            var resolution = resolver.ResolveModule(moduleName, Path);
            if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath) || !File.Exists(resolution.ResolvedPath))
            {
                return;
            }

            var host = RuntimeVisitors.CreateInterpreterHost(StandardLibraries);
            var moduleBlock = host.BuildModule(File.ReadAllText(resolution.ResolvedPath), resolution.ResolvedPath);
            var moduleClasses = new Dictionary<string, AST.Statement.ClassSyntax>(StringComparer.Ordinal);
            foreach (var stmt in moduleBlock.ImportStatements.Concat(moduleBlock.OtherStatements))
            {
                if (stmt is AST.Statement.ClassInit importedClass)
                {
                    moduleClasses.TryAdd(importedClass.Syntax.ClassName, importedClass.Syntax);
                }
            }

            if (moduleClasses.Count == 0)
            {
                return;
            }

            pendingClasses ??= new Dictionary<string, AST.Statement.ClassSyntax>(StringComparer.Ordinal);
            var specifiers = importStatement.GetImportSpecifiers();
            if (importStatement.GetFromClause() && specifiers.Count > 0)
            {
                foreach (var specifier in specifiers)
                {
                    if (moduleClasses.TryGetValue(specifier.Name, out var syntax))
                    {
                        pendingClasses.TryAdd(specifier.Alias, syntax);
                    }
                }
            }
            else
            {
                foreach (var (name, syntax) in moduleClasses)
                {
                    pendingClasses.TryAdd(name, syntax);
                }
            }
        }
        catch
        {
            // 探测失败不影响正常执行/编译流程
        }
    }

    /// <summary>
    /// 弹出当前块的前向类声明表。
    /// </summary>
    public void PopPendingClassDeclarations()
    {
        if (_pendingClassSyntaxesStack.Count > 0)
        {
            _pendingClassSyntaxesStack.Pop();
        }
    }

    /// <summary>
    /// 在当前上下文的前向类声明栈中查找类语法。
    /// </summary>
    public bool TryGetPendingClassSyntax(string name, out AST.Statement.ClassSyntax? syntax)
    {
        foreach (var scopeClasses in _pendingClassSyntaxesStack)
        {
            if (scopeClasses.TryGetValue(name, out syntax))
            {
                return true;
            }
        }

        syntax = null;
        return false;
    }

    #endregion

    #region Variate

    /// <summary>
    /// 作用域栈，每个作用域是一个字典
    /// </summary>
    /// <remarks>
    /// Scopes[0] 是全局作用域，Scopes[^1] 是当前作用域
    /// 作用域栈用于实现变量的作用域规则和变量查找
    /// </remarks>
    internal List<Dictionary<string, LangValueType>> Scopes { get; } = [new()];

    /// <summary>保护作用域栈及导出表并发克隆与修改的同步锁。</summary>
    private readonly object _scopeLock = new();

    /// <summary>
    /// 与作用域栈一一对应的作用域令牌（仅用于闭包判断“外层帧是否仍然存活”）。
    /// </summary>
    /// <remarks>
    /// 每次 <see cref="AddChildren"/> 都会压入一个新的对象，<see cref="RemoveChildren"/> 弹出。
    /// 令牌对象不复用，因此闭包可以据此安全判断自己创建时捕获的帧是否已经退出：
    /// 作用域字典在移除后会被清空并放回缓存池复用，不能用字典引用本身做这个判断。
    /// </remarks>
    internal List<object> ScopeTokens { get; } = [new()];

    /// <summary>
    /// 作用域即将出栈时的监听器（惰性推导式等延迟求值捕获使用）。
    /// </summary>
    /// <remarks>
    /// 监听器在作用域字典被清空/放回缓存池之前收到通知，可在此刻冻结仍需要的绑定值；
    /// 未注册监听器时该路径零开销。
    /// </remarks>
    private readonly List<IFramePoppingListener> _framePoppingListeners = [];

    /// <summary>当前帧的共享捕获环境（闭包与惰性推导式共用；最后一层局部作用域出栈时解绑）。</summary>
    private CapturedFrameEnvironment? _capturedFrame;

    /// <summary>
    /// 处于活动状态的 C 风格 for 循环作用域索引（每轮一个迭代单元）。
    /// </summary>
    /// <remarks>
    /// 捕获发生在这些作用域内时，按捕获时刻复制一份独立副本：
    /// 循环后续轮次继续写原字典不会污染已捕获的闭包/惰性推导式，
    /// 同时同一迭代内后创建的捕获能看到先创建捕获之后才声明的变量。
    /// </remarks>
    private readonly List<int> _iterationScopes = [];

    /// <summary>把新压入的作用域标记为循环迭代作用域（须在 <see cref="AddChildren"/> 之后调用）。</summary>
    internal void BeginIterationScope()
    {
        lock (_scopeLock)
        {
            _iterationScopes.Add(Scopes.Count - 1);
        }
    }

    internal void AddFramePoppingListener(IFramePoppingListener listener)
    {
        lock (_scopeLock)
        {
            _framePoppingListeners.Add(listener);
        }
    }

    internal void RemoveFramePoppingListener(IFramePoppingListener listener)
    {
        lock (_scopeLock)
        {
            _framePoppingListeners.Remove(listener);
        }
    }

    /// <summary>
    /// 取得当前帧的共享捕获句柄：同一帧内创建的闭包和惰性推导式共享同一组作用域字典。
    /// </summary>
    internal FrameCaptureHandle CaptureFrame()
    {
        lock (_scopeLock)
        {
            _capturedFrame ??= new CapturedFrameEnvironment(this);
            return _capturedFrame.EnsureScopes(this, _iterationScopes);
        }
    }

    /// <summary>最后一层局部作用域出栈后解绑共享捕获环境。</summary>
    internal void ReleaseCapturedFrame(CapturedFrameEnvironment environment)
    {
        lock (_scopeLock)
        {
            if (ReferenceEquals(_capturedFrame, environment))
            {
                _capturedFrame = null;
            }
        }
    }

    /// <summary>在作用域出栈前通知监听器并返回本次通知的快照（调用方需持有作用域锁）。</summary>
    private IFramePoppingListener[] NotifyFramePopping()
    {
        if (_framePoppingListeners.Count == 0)
        {
            return [];
        }

        var listeners = _framePoppingListeners.ToArray();
        foreach (var listener in listeners)
        {
            listener.OnFramePopping(this);
        }

        return listeners;
    }

    /// <summary>
    /// 与作用域栈一一对应的导入符号名集合。
    /// </summary>
    /// <remarks>
    /// 导入创建的绑定（模块名、别名、选择性导入的符号）随作用域存续，
    /// 不能用 <c>del</c> 删除；作用域弹出时同步移除对应集合。
    /// </remarks>
    private readonly List<HashSet<string>> ScopeImportedNames = [new(StringComparer.Ordinal)];

    /// <summary>把当前作用域中的名字标记为导入绑定。</summary>
    internal void MarkImportedSymbol(string name) => MarkImportedSymbolAtScope(-1, name);

    /// <summary>把指定作用域中的名字标记为导入绑定（负索引从栈顶计数）。</summary>
    internal void MarkImportedSymbolAtScope(int scopeIndex, string name)
    {
        lock (_scopeLock)
        {
            var actualIndex = scopeIndex < 0 ? Scopes.Count + scopeIndex : scopeIndex;
            if (actualIndex < 0 || actualIndex >= ScopeImportedNames.Count)
            {
                return;
            }

            ScopeImportedNames[actualIndex].Add(name);
        }
    }

    private bool IsImportedSymbol(int scopeIndex, string name)
    {
        return scopeIndex >= 0
               && scopeIndex < ScopeImportedNames.Count
               && ScopeImportedNames[scopeIndex].Contains(name);
    }

    /// <summary>
    /// 函数局部变量的声明类型注解（按作用域令牌索引），用于无注解的后续赋值校验。
    /// </summary>
    /// <remarks>
    /// 与 VM 的局部类型守卫对齐：只有声明时带注解的局部变量才记录；
    /// 同时记录声明时的递归深度，闭包写回外层帧（深度不同）按捕获变量语义跳过校验。
    /// </remarks>
    private readonly Dictionary<object, Dictionary<string, (string Type, int Depth)>> _declaredLocalTypes = new();

    /// <summary>
    /// 全局变量的声明类型注解（全局作用域共享），用于无注解的后续写入校验。
    /// </summary>
    /// <remarks>
    /// 全局绑定被函数体、闭包和异步体写入时都必须继续遵守声明注解；
    /// 克隆管理器共享同一份线程安全表：既保证闭包/异步体看到最新声明，
    /// 也避免多线程并发写同一个 Dictionary 的竞态。
    /// </remarks>
    private ConcurrentDictionary<string, string> _declaredGlobalTypes = new(StringComparer.Ordinal);

    /// <summary>
    /// 已在本管理器（或其克隆）中执行过的模块导出表：模块绝对路径 → 导出符号。
    /// </summary>
    /// <remarks>
    /// 模块只应执行一次；再次导入同一模块时从这里取符号，避免重复执行模块体。
    /// 同一路径的模块在不同解释器实例之间互不共享，保证测试隔离。
    /// </remarks>
    internal Dictionary<string, Dictionary<string, LangValueType>> LoadedModuleExports { get; set; } = new();

    /// <summary>
    /// 当前正在执行的类方法/构造函数所属的类名（用于多级继承中 <c>super</c> 沿声明类向上解析父类）。
    /// </summary>
    internal string? CurrentExecutingClassName { get; set; }

    /// <summary>
    /// COW（Copy-On-Write）标记数组，记录每个作用域是否共享
    /// </summary>
    /// <remarks>
    /// - true: 作用域被共享（多个VariateManager引用），写入时需要拷贝
    /// - false: 作用域未共享，可以直接修改
    /// 用于优化闭包捕获，避免不必要的深拷贝
    /// </remarks>
    private readonly List<bool> ScopeSharedFlags = [false];

    /// <summary>
    /// 懒加载通配符模块列表
    /// 用于 lazy import "module" 语法，当符号查找失败时，从这些模块中查找
    /// </summary>
    private readonly List<AST.Expression.ModuleObjects.UnifiedModule> LazyWildcardModules = [];

    /// <summary>
    /// 解释执行的调试探针（DAP 解释模式使用）；为 null 时代码路径完全不变。
    /// </summary>
    public Old8Lang.Debugging.IDebugExecutionHook? DebugHook { get; set; }

    /// <summary>
    /// 获取当前可见的所有变量（当前作用域优先，向上合并，重名以最近作用域为准）。
    /// </summary>
    public Dictionary<string, LangValueType> GetVisibleVariables(int limit = 100)
    {
        var variables = new Dictionary<string, LangValueType>(StringComparer.Ordinal);
        for (var i = Scopes.Count - 1; i >= 0 && variables.Count < limit; i--)
        {
            foreach (var (name, value) in Scopes[i])
            {
                if (variables.Count >= limit)
                {
                    break;
                }

                variables.TryAdd(name, value);
            }
        }

        return variables;
    }

    /// <summary>
    /// 获取全局作用域的变量快照。
    /// </summary>
    public Dictionary<string, LangValueType> GetGlobalVariablesSnapshot()
    {
        return new Dictionary<string, LangValueType>(Scopes[0], StringComparer.Ordinal);
    }

    /// <summary>
    /// 获取当前作用域的所有变量
    /// </summary>
    /// <returns>当前作用域的变量字典</returns>
    public Dictionary<string, LangValueType> GetCurrentScope()
    {
        return Scopes[^1];
    }

    /// <summary>
    /// 获取父作用域的所有变量
    /// </summary>
    /// <returns>父作用域的变量字典，如果没有父作用域则返回null</returns>
    public Dictionary<string, LangValueType>? GetParentScope()
    {
        return Scopes.Count > 1 ? Scopes[^2] : null;
    }

    /// <summary>
    /// 将变量添加到父作用域
    /// </summary>
    /// <param name="name">变量名</param>
    /// <param name="value">变量值</param>
    public void AddToParentScope(string name, LangValueType value)
    {
        _functionCallCache?.Remove(name);
        int targetScopeIndex;
        if (Scopes.Count < 2)
        {
            // 没有父作用域，直接添加到当前作用域
            targetScopeIndex = Scopes.Count - 1;
            EnsureScopeNotShared(targetScopeIndex); // COW: 确保作用域未共享
            Scopes[^1][name] = value;
        }
        else
        {
            // 添加到父作用域
            targetScopeIndex = Scopes.Count - 2;
            EnsureScopeNotShared(targetScopeIndex); // COW: 确保父作用域未共享
            Scopes[^2][name] = value;
        }

        // 更新缓存
        _lookupCache ??= new Dictionary<string, (int scopeIndex, LangValueType value)>();
        _lookupCache[name] = (targetScopeIndex, value);
    }

    /// <summary>在作用域栈中查找最近的真实绑定（不查导入表），用于暂时遮蔽前的保存。</summary>
    internal bool TryGetNearestScopeBinding(string name, out LangValueType value)
    {
        lock (_scopeLock)
        {
            for (var i = Scopes.Count - 1; i >= 0; i--)
            {
                if (Scopes[i].TryGetValue(name, out value!))
                {
                    return true;
                }
            }
        }

        value = null!;
        return false;
    }

    /// <summary>把当前参与作用域的顶层绑定复制到父作用域（候选 catch 作用域退出时保留处理体局部变量）。</summary>
    internal void PromoteCurrentScopeBindings(IReadOnlySet<string>? excluded = null)
    {
        lock (_scopeLock)
        {
            if (Scopes.Count < 2)
            {
                return;
            }

            var currentScope = Scopes[^1];
            if (currentScope.Count == 0)
            {
                return;
            }

            var parentIndex = Scopes.Count - 2;
            EnsureScopeNotShared(parentIndex);
            var parentScope = Scopes[parentIndex];
            foreach (var (name, value) in currentScope)
            {
                if (excluded is not null && excluded.Contains(name))
                {
                    continue;
                }

                parentScope[name] = value;
                _functionCallCache?.Remove(name);
            }

            _lookupCache?.Clear();
            InvalidateFunctionCallCache();
            foreach (var name in currentScope.Keys)
            {
                _variableCache?.Remove(name);
            }
        }
    }

    #region try 成功分支（else）可见性

    private sealed class TryElseCaptureEntry(TryStatement node)
    {
        public TryStatement Node { get; } = node;
        public Dictionary<string, LangValueType> Bindings { get; } = new(StringComparer.Ordinal);
        public bool Sealed { get; set; }
    }

    private readonly List<TryElseCaptureEntry> _tryElseCaptureStack = [];

    /// <summary>
    /// 进入带 else 的 try 语句：登记捕获，进入前已存在的绑定不参与。
    /// </summary>
    internal void BeginTryElseCapture(TryStatement node)
    {
        lock (_scopeLock)
        {
            foreach (var entry in _tryElseCaptureStack)
            {
                if (ReferenceEquals(entry.Node, node))
                    return;
            }

            _tryElseCaptureStack.Add(new TryElseCaptureEntry(node));
        }
    }

    /// <summary>
    /// 控制流分支退出前把分支作用域新建的绑定交给当前 try 的成功分支。
    /// </summary>
    internal void CaptureCurrentScopeForTryElse()
    {
        lock (_scopeLock)
        {
            TryElseCaptureEntry? entry = null;
            for (var i = _tryElseCaptureStack.Count - 1; i >= 0; i--)
            {
                if (!_tryElseCaptureStack[i].Sealed)
                {
                    entry = _tryElseCaptureStack[i];
                    break;
                }
            }

            if (entry is null)
                return;

            foreach (var (name, value) in Scopes[^1])
            {
                entry.Bindings[name] = value;
            }
        }
    }

    /// <summary>try 体已正常完成，之后的分支不再计入本次捕获。</summary>
    internal void SealTryElseCapture(TryStatement node)
    {
        lock (_scopeLock)
        {
            foreach (var entry in _tryElseCaptureStack)
            {
                if (ReferenceEquals(entry.Node, node))
                {
                    entry.Sealed = true;
                    return;
                }
            }
        }
    }

    internal IReadOnlyDictionary<string, LangValueType> GetTryElseBindings(TryStatement node)
    {
        lock (_scopeLock)
        {
            foreach (var entry in _tryElseCaptureStack)
            {
                if (ReferenceEquals(entry.Node, node))
                    return entry.Bindings;
            }
        }

        return new Dictionary<string, LangValueType>(StringComparer.Ordinal);
    }

    /// <summary>离开 try/else 构造，丢弃捕获（else 已在独立作用域中使用完）。</summary>
    internal void EndTryElseCapture(TryStatement node)
    {
        lock (_scopeLock)
        {
            for (var i = _tryElseCaptureStack.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(_tryElseCaptureStack[i].Node, node))
                {
                    _tryElseCaptureStack.RemoveAt(i);
                    return;
                }
            }
        }
    }

    #endregion

    /// <summary>移除当前作用域中的单个绑定（不创建删除标记，让外层同名绑定重新可见）。</summary>
    internal void RemoveCurrentScopeBinding(string name)
    {
        lock (_scopeLock)
        {
            if (Scopes.Count == 0)
            {
                return;
            }

            var currentIndex = Scopes.Count - 1;
            if (!Scopes[currentIndex].Remove(name))
            {
                return;
            }

            ClearDeclaredType(currentIndex, name);
            _functionCallCache?.Remove(name);
            _lookupCache?.Remove(name);
            _variableCache?.Remove(name);
            if (currentIndex == 0)
            {
                _globalVariableCache?.Remove(name);
            }
        }
    }

    /// <summary>
    /// 作用域缓存池，使用ThreadLocal的Stack避免并发同步开销
    /// </summary>
    private static readonly ThreadLocal<Stack<Dictionary<string, LangValueType>>> ScopeCache =
        new(() => new Stack<Dictionary<string, LangValueType>>());

    /// <summary>
    /// 临时VariateManager缓存池，用于点操作等临时场景
    /// </summary>
    private static readonly ThreadLocal<Stack<VariateManager>> TempManagerPool =
        new(() => new Stack<VariateManager>());

    /// <summary>
    /// 缓存池最大大小
    /// </summary>
    private const int MaxScopeCacheSize = 100;

    /// <summary>
    /// 临时管理器池最大大小
    /// </summary>
    private const int MaxTempManagerPoolSize = 10;

    /// <summary>
    /// 变量查找缓存（实例级，避免跨 VariateManager 共享并长期钉住已释放会话的闭包或类实例）
    /// </summary>
    private Dictionary<string, (int scopeIndex, LangValueType value)>? _lookupCache;

    /// <summary>
    /// 增强的变量缓存（LRU策略），用于性能优化
    /// </summary>
    private VariableCache? _variableCache;

    /// <summary>
    /// 全局变量快速查找表
    /// </summary>
    private Dictionary<string, LangValueType>? _globalVariableCache;

    /// <summary>
    /// 函数引用缓存，缓存常用函数引用避免重复查找
    /// 键为函数名，值为 (函数值, 作用域深度) 元组
    /// </summary>
    private Dictionary<string, (LangValueType func, int scopeDepth)>? _functionCallCache;

    /// <summary>
    /// 只读变量集合，使用ThreadStatic避免线程同步开销 (变量名 -> 作用域索引)
    /// </summary>
    private readonly Dictionary<string, int> ReadonlyVariables = new();

    /// <summary>
    /// 与作用域栈一一对应的锁定标记：<c>LockedScopes[i]</c> 记录第 i 层作用域里被 <c>lock()</c>
    /// 锁定的绑定名（T10）。标记按绑定所在作用域保存，随作用域退出一起弹出；
    /// 同名遮蔽只看最近绑定所在层，互不影响。
    /// </summary>
    private readonly List<Dictionary<string, LockedVariableLangValue>> LockedScopes = [new()];

    /// <summary>
    /// 导入信息列表，包含导入的函数、类和原生类型
    /// 使用内部 List 和锁来保证线程安全
    /// </summary>
    private readonly List<ImportInfo> ImportInfosList = [];

    /// <summary>
    /// 保护 ImportInfos 的锁对象
    /// </summary>
    private readonly object ImportInfosLock = new();

    /// <summary>
    /// 公开的 ImportInfos 访问器（线程安全）
    /// </summary>
    public IEnumerable<ImportInfo> ImportInfos
    {
        get
        {
            lock (ImportInfosLock)
            {
                return ImportInfosList.ToList(); // 返回副本以避免外部修改
            }
        }
    }

    #endregion

    #region Return

    /// <summary>
    /// 标记是否是return状态
    /// </summary>
    public bool IsReturn { get; set; }

    /// <summary>
    /// 标记是否是yield状态
    /// </summary>
    public bool IsYield { get; set; }

    /// <summary>
    /// 返回结果值
    /// </summary>
    public LangValueType Result { get; set; } = VoidLangValue.Instance;

    #endregion

    #region Block

    /// <summary>
    /// 当前是否处于函数内部
    /// </summary>
    public bool IsFunc { get; set; }

    /// <summary>
    /// 当前函数的返回类型注解
    /// </summary>
    public string? CurrentFunctionReturnType { get; set; }

    /// <summary>
    /// 当前函数的泛型类型参数映射（用于泛型函数和泛型类方法）
    /// </summary>
    public Dictionary<string, TypeSystem.ITypeInfo>? CurrentFunctionTypeArgumentMapping { get; set; }

    /// <summary>
    /// 当前是否处于类内部
    /// </summary>
    public bool IsClass { get; set; }

    /// <summary>
    /// 方法形参与实例字段同名而被遮蔽的字段名集合：
    /// 方法体内对这些名字的赋值作用于形参而非字段，字段校验与回写都要跳过。
    /// </summary>
    public HashSet<string>? ParameterShadowedFields { get; set; }

    /// <summary>
    /// 方法/init 执行帧注入实例字段克隆时使用的作用域深度；-1 表示当前帧没有字段绑定。
    /// 用于区分「按名直写字段」与「内层 lambda/嵌套函数形参或局部遮蔽字段」：
    /// 只有该名字最近的绑定恰好落在字段帧时才做字段校验。
    /// </summary>
    public int FieldBindingScopeDepth { get; set; } = -1;

    /// <summary>
    /// 导入栈，用于检测循环依赖
    /// </summary>
    public Stack<string> ImportStack { get; set; } = new();

    /// <summary>
    /// 控制流管理器，用于管理break和continue等控制流语句的状态
    /// </summary>
    public ControlFlowManager ControlFlowManager { get; } = new();

    /// <summary>
    /// 生成器执行上下文（仅在生成器执行时存在）
    /// 替代全局的IsYield标志，每个生成器实例都有独立的上下文
    /// </summary>
    /// <remarks>
    /// 当此属性不为null时，表示当前正在执行生成器函数
    /// 生成器的状态信息（如yield点、当前值等）都保存在此上下文中
    /// </remarks>
    public GeneratorExecutionContext? GeneratorContext { get; set; }

    /// <summary>
    /// Defer条目，包含语句、捕获的局部作用域与锁定标记
    /// </summary>
    private record DeferEntry(
        OldStatement Statement,
        List<Dictionary<string, LangValueType>> CapturedScopes,
        List<Dictionary<string, LockedVariableLangValue>> CapturedLockScopes);

    /// <summary>
    /// defer语句栈，用于延迟执行（后进先出LIFO）
    /// </summary>
    /// <remarks>
    /// defer语句在函数返回前执行，多个defer按后进先出顺序执行
    /// 每个函数有独立的defer栈
    /// 每个defer条目包含语句和捕获的作用域快照
    /// </remarks>
    private readonly Stack<DeferEntry> DeferStack = new();

    /// <summary>
    /// 注册一个defer语句
    /// </summary>
    /// <param name="statement">要延迟执行的语句</param>
    public void RegisterDefer(OldStatement statement)
    {
        // 捕获当前的局部作用域（不包括全局作用域）
        // 这样defer可以访问注册时的局部变量（如循环变量）
        var capturedScopes = new List<Dictionary<string, LangValueType>>();
        var capturedLockScopes = new List<Dictionary<string, LockedVariableLangValue>>();
        for (int i = 0; i < Scopes.Count; i++)
        {
            // 深拷贝每个作用域，保存变量的当前值
            capturedScopes.Add(new Dictionary<string, LangValueType>(Scopes[i]));
            capturedLockScopes.Add(i < LockedScopes.Count
                ? new Dictionary<string, LockedVariableLangValue>(LockedScopes[i], StringComparer.Ordinal)
                : new Dictionary<string, LockedVariableLangValue>(StringComparer.Ordinal));
        }

        DeferStack.Push(new DeferEntry(statement, capturedScopes, capturedLockScopes));
    }

    /// <summary>
    /// 执行所有注册的defer语句（按后进先出顺序）
    /// </summary>
    /// <remarks>
    /// 在函数返回前调用此方法
    /// defer中的异常会被捕获，确保所有defer都能执行
    /// defer使用当前VariateManager执行，但临时恢复捕获的作用域
    /// </remarks>
    public void ExecuteDefers()
    {
        while (DeferStack.Count > 0)
        {
            var deferEntry = DeferStack.Pop();
            try
            {
                // 创建一个混合的作用域：
                // 1. 使用捕获的作用域（包含defer注册时的局部变量，如循环变量）
                // 2. 但是用当前作用域的值更新共享变量（如全局变量和函数参数）
                var mergedScopes = new List<Dictionary<string, LangValueType>>();
                for (int i = 0; i < deferEntry.CapturedScopes.Count; i++)
                {
                    // 全局帧不走快照：defer 执行期间别的管理器（如被调函数按定义环境执行）
                    // 可能直接写全局，用注册时的副本替换后再回写会把那些写入回滚掉。
                    if (i == 0)
                    {
                        mergedScopes.Add(Scopes[0]);
                        continue;
                    }

                    var capturedScope = new Dictionary<string, LangValueType>(deferEntry.CapturedScopes[i]);

                    // 如果当前Scopes中也有对应的作用域，用当前值更新捕获的作用域
                    if (i < Scopes.Count)
                    {
                        foreach (var (varName, varValue) in Scopes[i])
                        {
                            // 更新捕获的作用域中的变量值为最新值
                            if (capturedScope.ContainsKey(varName))
                            {
                                capturedScope[varName] = varValue;
                            }
                        }
                    }

                    mergedScopes.Add(capturedScope);
                }

                // 保存当前作用域栈与锁定标记
                var currentScopes = Scopes.ToList();
                var currentLockedScopes = LockedScopes.ToList();

                // 临时替换为混合的作用域
                Scopes.Clear();
                Scopes.AddRange(mergedScopes);
                LockedScopes.Clear();
                for (int i = 0; i < mergedScopes.Count; i++)
                {
                    if (i == 0)
                    {
                        // 全局锁定标记与共享的全局帧一致，保持当前引用
                        LockedScopes.Add(currentLockedScopes.Count > 0
                            ? currentLockedScopes[0]
                            : new Dictionary<string, LockedVariableLangValue>(StringComparer.Ordinal));
                        continue;
                    }

                    LockedScopes.Add(i < deferEntry.CapturedLockScopes.Count
                        ? new Dictionary<string, LockedVariableLangValue>(
                            deferEntry.CapturedLockScopes[i], StringComparer.Ordinal)
                        : new Dictionary<string, LockedVariableLangValue>(StringComparer.Ordinal));
                }

                // 清除缓存，因为作用域已改变
                _lookupCache?.Clear();
                InvalidateFunctionCallCache();

                try
                {
                    // 在混合的作用域上执行defer语句
                    deferEntry.Statement.Accept(RuntimeVisitors.CreateInterpreter(this));
                }
                finally
                {
                    // 同步defer对局部变量的修改回当前作用域；全局帧是同一个引用，无需回写
                    for (int i = 1; i < Scopes.Count && i < currentScopes.Count; i++)
                    {
                        var mergedScope = Scopes[i];
                        var currentScope = currentScopes[i];

                        foreach (var (varName, varValue) in mergedScope)
                        {
                            // 更新当前作用域中的变量
                            if (currentScope.ContainsKey(varName))
                            {
                                currentScope[varName] = varValue;
                            }
                        }
                    }

                    // 恢复当前作用域栈（包含了defer的修改）与锁定标记
                    Scopes.Clear();
                    Scopes.AddRange(currentScopes);
                    LockedScopes.Clear();
                    LockedScopes.AddRange(currentLockedScopes);

                    // 清除缓存
                    _lookupCache?.Clear();
                    InvalidateFunctionCallCache();
                }
            }
            catch (Exception ex)
            {
                // defer中的异常被捕获并打印，但继续执行后续defer
                // 这符合Go语言defer的语义
                Old8Lang.Runtime.ExecutionOutput.ErrorWriteLine($"Defer执行异常: {ex.Message}");
                Old8Lang.Runtime.ExecutionOutput.ErrorWriteLine($"堆栈: {ex.StackTrace}");
            }
        }
    }

    /// <summary>
    /// 最大递归深度限制,防止栈溢出（每层解释器调用会消耗多层 CLR 栈帧，阈值需保守以保证先触发语言级 RecursionError）。
    /// 这是「语言级」上限；实际可达深度还取决于宿主线程的栈大小与构建配置：Debug 不优化，单层托管栈占用
    /// 约为 Release 的数倍，默认 1 MB 线程栈会先被 <see cref="System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack"/>
    /// 的栈保护拦下。需要逼近该上限的宿主应显式使用更大栈的线程执行（见 tests 中 RunWithLargeStack）。
    /// </summary>
    private const int MaxRecursionDepth = 200;

    /// <summary>
    /// 当前递归深度
    /// </summary>
    /// <exception cref="RecursionError">当递归深度超过最大值或托管栈空间不足时抛出</exception>
    public int RecursionDepth
    {
        get;
        set
        {
            if (value > MaxRecursionDepth ||
                (value > field && !System.Runtime.CompilerServices.RuntimeHelpers.TryEnsureSufficientExecutionStack()))
            {
                throw new RecursionError(
                    new SourcePosition(0, 0),
                    MaxRecursionDepth
                );
            }

            field = value;
        }
    }

    #endregion

    #region Copy-On-Write Support

    /// <summary>
    /// 标记作用域为共享状态（用于闭包捕获）
    /// </summary>
    private void MarkScopesAsShared()
    {
        // 确保标记数组大小与作用域数组一致
        while (ScopeSharedFlags.Count < Scopes.Count)
        {
            ScopeSharedFlags.Add(false);
        }

        // 标记所有作用域为共享
        for (int i = 0; i < Scopes.Count; i++)
        {
            ScopeSharedFlags[i] = true;
        }
    }

    /// <summary>
    /// 在写入前确保作用域未共享（COW机制）
    /// </summary>
    /// <param name="scopeIndex">作用域索引</param>
    private void EnsureScopeNotShared(int scopeIndex)
    {
        // 确保标记数组大小足够
        while (ScopeSharedFlags.Count <= scopeIndex)
        {
            ScopeSharedFlags.Add(false);
        }

        // 如果作用域被标记为共享，则复制一份
        if (ScopeSharedFlags[scopeIndex])
        {
            var originalScope = Scopes[scopeIndex];
            var copiedScope = new Dictionary<string, LangValueType>(originalScope);
            Scopes[scopeIndex] = copiedScope;
            ScopeSharedFlags[scopeIndex] = false;

            // 清除查找缓存，因为作用域引用已改变
            _lookupCache?.Clear();
            InvalidateFunctionCallCache();
        }
    }

    #endregion

    #region 只读变量管理

    /// <summary>
    /// 检查变量是否为只读
    /// </summary>
    /// <param name="variableName">变量名</param>
    /// <returns>如果变量是只读的返回true</returns>
    public bool IsReadonly(string variableName)
    {
        return ReadonlyVariables.ContainsKey(variableName);
    }

    /// <summary>
    /// 将变量标记为只读
    /// </summary>
    /// <param name="variableName">变量名</param>
    /// <param name="scopeIndex">作用域索引</param>
    private void MarkAsReadonly(string variableName, int scopeIndex)
    {
        ReadonlyVariables[variableName] = scopeIndex;
    }

    /// <summary>
    /// 清理指定作用域及更深作用域的只读变量
    /// </summary>
    /// <param name="scopeIndex">作用域索引，清理此索引及更大索引的所有只读变量</param>
    private void ClearReadonlyInScope(int scopeIndex)
    {
        var toRemove = new List<string>();
        foreach (var kvp in ReadonlyVariables)
        {
            // 清理指定作用域及所有更深作用域中的只读变量
            if (kvp.Value >= scopeIndex)
            {
                toRemove.Add(kvp.Key);
            }
        }

        foreach (var key in toRemove)
        {
            ReadonlyVariables.Remove(key);
        }
    }

    /// <summary>
    /// 检查是否可以修改指定变量
    /// </summary>
    /// <param name="variableName">变量名</param>
    /// <param name="variableScopeIndex">变量所在的作用域索引</param>
    /// <param name="node">节点</param>
    /// <exception cref="InvalidOperationError">当尝试修改只读变量时抛出</exception>
    private void CheckCanModify(string variableName, int variableScopeIndex, IOldLangTree node)
    {
        if (ReadonlyVariables.TryGetValue(variableName, out var readonlyScopeIndex))
        {
            // 只有当变量被标记为只读的作用域与变量当前所在的作用域相同或更浅时，才不能修改
            // 这意味着变量是在其当前作用域或祖先作用域中被标记为只读的
            if (readonlyScopeIndex <= variableScopeIndex)
            {
                throw new InvalidOperationError(node, $"不能修改只读变量 '{variableName}' (定义在作用域 {readonlyScopeIndex})");
            }
        }
    }

    #endregion

    /// <summary>
    /// 设置变量值
    /// </summary>
    /// <param name="id">变量标识符</param>
    /// <param name="langValueType">变量值</param>
    /// <remarks>
    /// 变量查找规则：
    /// 1. 如果在函数内部，直接在当前作用域创建新变量
    /// 2. 否则，从当前作用域向上查找，找到则更新值
    /// 3. 未找到则在当前作用域创建新变量
    ///
    /// COW优化：写入前确保作用域未共享
    /// </remarks>
    public void Set(LangId id, LangValueType langValueType)
    {
        if (id.IdName == "_") return; // `_` 只是弃元，任何赋值都不建立绑定
        lock (_scopeLock)
        {
            SetCore(id, langValueType);
        }
    }

    private static bool IsConstTypeAnnotation(string annotation) =>
        annotation.Equals("const", StringComparison.OrdinalIgnoreCase) ||
        annotation.StartsWith("const ", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 按当前泛型类型参数映射替换注解里的类型参数（T -> int）。
    /// </summary>
    /// <remarks>
    /// 泛型函数体里的局部变量（含循环变量、解构目标）注解在 AST 上是未替换的 <c>T</c>，
    /// 记录声明类型前必须换成特化后的实际类型，否则后续无注解写入会拿 <c>T</c> 去比较。
    /// </remarks>
    private string? ResolveGenericAnnotation(string? annotation)
    {
        if (string.IsNullOrEmpty(annotation) || CurrentFunctionTypeArgumentMapping is not { Count: > 0 } mapping)
            return annotation;

        if (IsConstTypeAnnotation(annotation!))
        {
            var typePart = annotation.Length > "const".Length ? annotation["const".Length..].Trim() : "";
            return string.IsNullOrEmpty(typePart)
                ? annotation
                : "const " + FuncLangValue.ReplaceGenericTypeParameters(typePart, mapping);
        }

        return FuncLangValue.ReplaceGenericTypeParameters(annotation, mapping);
    }

    /// <summary>
    /// 记录局部变量的声明类型注解，并对同一调用帧内的无注解赋值做类型校验。
    /// </summary>
    /// <remarks>
    /// 与 VM 的局部类型守卫一致：带注解的赋值由调用方按注解校验后直接更新记录；
    /// 无注解赋值要求实际类型与声明注解兼容，否则抛 TYPE_ERROR。
    /// 全局作用域（索引 0）不做记录——VM 对全局变量同样不检查。
    /// </remarks>
    private void ApplyDeclaredLocalTypePolicy(int scopeIndex, LangId id, LangValueType langValueType)
    {
        var annotation = ResolveGenericAnnotation(id.AssumptionType);
        var hasAnnotation = !string.IsNullOrWhiteSpace(annotation);
        var actualType = TypeChecker.GetLangValueType(langValueType);

        // 全局绑定（作用域 0）：声明注解持久化，后续无注解写入持续校验。
        // 函数体、闭包与异步体写全局时都经过这里（全局作用域按引用共享）。
        if (scopeIndex == 0)
        {
            if (hasAnnotation)
            {
                if (!IsConstTypeAnnotation(annotation!))
                    _declaredGlobalTypes[id.IdName] = annotation!.Trim();
                return;
            }

            if (_declaredGlobalTypes.TryGetValue(id.IdName, out var declaredGlobal) &&
                !TypeChecker.IsAssignmentCompatible(declaredGlobal, actualType))
            {
                throw new TypeError(id, declaredGlobal, actualType, $"变量 '{id.IdName}' 赋值类型不匹配");
            }

            return;
        }

        // 函数帧外（文件顶层的块作用域）同样按声明注解校验：VM 把这些绑定视为全局，
        // 统一守卫可以避免「顶层块内赋值不校验、函数内赋值校验」的跨模式差异。
        if (!_declaredLocalTypes.TryGetValue(ScopeTokens[scopeIndex], out var declaredTypes))
        {
            if (!hasAnnotation) return;
            declaredTypes = new Dictionary<string, (string Type, int Depth)>(StringComparer.Ordinal);
            _declaredLocalTypes[ScopeTokens[scopeIndex]] = declaredTypes;
        }

        if (hasAnnotation)
        {
            // const 由只读变量机制处理，不能当作可赋值的类型注解使用。
            if (IsConstTypeAnnotation(annotation!)) return;
            declaredTypes[id.IdName] = (annotation!.Trim(), RecursionDepth);
            return;
        }

        if (!declaredTypes.TryGetValue(id.IdName, out var declared)) return;

        // 闭包写回外层帧同样遵守外层声明注解（G1）：此前按递归深度跳过，
        // 会让捕获变量绕过 null 契约；写回的是同一绑定，校验依据不变。
        if (!TypeChecker.IsAssignmentCompatible(declared.Type, actualType))
        {
            throw new TypeError(id, declared.Type, actualType, $"变量 '{id.IdName}' 赋值类型不匹配");
        }
    }

    private void SetCore(LangId id, LangValueType langValueType)
    {
        _functionCallCache?.Remove(id.IdName);
        var currentScopeIndex = Scopes.Count - 1;

        // 1. 首先检查当前作用域是否已存在此变量
        if (Scopes[currentScopeIndex].ContainsKey(id.IdName))
        {
            // 检查是否可以修改现有变量（只读检查）
            CheckCanModify(id.IdName, currentScopeIndex, id);
            ApplyDeclaredLocalTypePolicy(currentScopeIndex, id, langValueType);

            EnsureScopeNotShared(currentScopeIndex); // COW: 确保作用域未共享
            Scopes[currentScopeIndex][id.IdName] = langValueType;

            // 更新所有缓存
            _lookupCache ??= new Dictionary<string, (int scopeIndex, LangValueType value)>();
            _lookupCache[id.IdName] = (currentScopeIndex, langValueType);
            _variableCache?.Set(id.IdName, langValueType, currentScopeIndex);

            // 如果是全局变量，更新全局缓存
            if (currentScopeIndex == 0 && _globalVariableCache != null)
            {
                _globalVariableCache[id.IdName] = langValueType;
            }

            return;
        }

        // 2. 如果当前作用域没有此变量，查找父作用域
        // 统一处理：无论是否在函数内部，都向上查找并修改父作用域变量
        for (var i = Scopes.Count - 2; i >= 0; i--) // 跳过当前作用域，从父作用域开始查找
        {
            if (!Scopes[i].ContainsKey(id.IdName)) continue;

            // 检查是否可以修改现有变量（只读检查）
            CheckCanModify(id.IdName, i, id);
            ApplyDeclaredLocalTypePolicy(i, id, langValueType);

            EnsureScopeNotShared(i); // COW: 确保作用域未共享
            Scopes[i][id.IdName] = langValueType;

            // 更新所有缓存
            _lookupCache ??= new Dictionary<string, (int scopeIndex, LangValueType value)>();
            _lookupCache[id.IdName] = (i, langValueType);
            _variableCache?.Set(id.IdName, langValueType, i);

            // 如果是全局变量，更新全局缓存
            if (i == 0 && _globalVariableCache != null)
            {
                _globalVariableCache[id.IdName] = langValueType;
            }

            return;
        }

        // 3. 如果都没有找到，在当前作用域创建新变量
        ApplyDeclaredLocalTypePolicy(currentScopeIndex, id, langValueType);
        EnsureScopeNotShared(currentScopeIndex); // COW: 确保作用域未共享
        Scopes[currentScopeIndex][id.IdName] = langValueType;

        // 3. 如果都没有找到，检查只读变量约束
        if (ReadonlyVariables.TryGetValue(id.IdName, out var readonlyScopeIndex))
        {
            // 只有当只读标记的作用域是当前作用域或祖先作用域时才阻止
            if (readonlyScopeIndex <= currentScopeIndex)
            {
                throw new InvalidOperationError(id, $"不能修改只读变量 '{id.IdName}' (定义在作用域 {readonlyScopeIndex})");
            }
        }

        // 4. 在当前作用域创建新变量
        EnsureScopeNotShared(currentScopeIndex); // COW: 确保作用域未共享
        Scopes[currentScopeIndex][id.IdName] = langValueType;

        // 检查是否是const变量，如果是则标记为只读
        if (id.AssumptionType.Equals("const", StringComparison.OrdinalIgnoreCase))
        {
            MarkAsReadonly(id.IdName, currentScopeIndex);
        }

        // 更新所有缓存
        _lookupCache ??= new Dictionary<string, (int scopeIndex, LangValueType value)>();
        _lookupCache[id.IdName] = (currentScopeIndex, langValueType);
        _variableCache?.Set(id.IdName, langValueType, currentScopeIndex);

        // 如果是全局变量，更新全局缓存
        if (currentScopeIndex == 0 && _globalVariableCache != null)
        {
            _globalVariableCache[id.IdName] = langValueType;
        }
    }

    /// <summary>
    /// 设置函数参数，总是在当前作用域中创建新变量（不向上查找）
    /// </summary>
    /// <param name="id">参数标识符</param>
    /// <param name="langValueType">参数值</param>
    public void SetParameter(LangId id, LangValueType langValueType)
    {
        if (id.IdName == "_") return; // `_` 形参是弃元，不建立绑定
        lock (_scopeLock)
        {
            _functionCallCache?.Remove(id.IdName);
            var currentScopeIndex = Scopes.Count - 1;

            // 函数参数总是在当前作用域中创建或更新变量，不向上查找
            // 这确保了递归函数调用中参数的独立性
            EnsureScopeNotShared(currentScopeIndex); // COW: 确保作用域未共享
            Scopes[currentScopeIndex][id.IdName] = langValueType;

            // 更新缓存
            _lookupCache ??= new Dictionary<string, (int scopeIndex, LangValueType value)>();
            _lookupCache[id.IdName] = (currentScopeIndex, langValueType);
        }
    }

    /// <summary>
    /// 设置局部变量，总是在当前作用域中创建新变量（不向上查找）
    /// 用于 for 循环变量初始化，防止循环变量污染外层同名变量
    /// </summary>
    /// <param name="id">变量标识符</param>
    /// <param name="langValueType">变量值</param>
    public void SetLocal(LangId id, LangValueType langValueType)
    {
        if (id.IdName == "_") return; // `_` 是弃元，循环等局部绑定不建立变量
        lock (_scopeLock)
        {
            _functionCallCache?.Remove(id.IdName);
            var currentScopeIndex = Scopes.Count - 1;

            EnsureScopeNotShared(currentScopeIndex);
            Scopes[currentScopeIndex][id.IdName] = langValueType;

            _lookupCache ??= new Dictionary<string, (int scopeIndex, LangValueType value)>();
            _lookupCache[id.IdName] = (currentScopeIndex, langValueType);
            _variableCache?.Set(id.IdName, langValueType, currentScopeIndex);

            if (currentScopeIndex == 0 && _globalVariableCache != null)
            {
                _globalVariableCache[id.IdName] = langValueType;
            }
        }
    }

    /// <summary>
    /// 添加新的子作用域（进入块语句）
    /// </summary>
    public void AddChildren()
    {
        lock (_scopeLock)
        {
            var cache = ScopeCache.Value!;

            // 优化：从缓存池获取作用域字典，减少内存分配
            if (cache.Count > 0)
            {
                var cachedScope = cache.Pop();
                // 确保缓存的作用域是空的
                cachedScope.Clear();
                Scopes.Add(cachedScope);
            }
            else
            {
                // 缓存池为空时创建新的作用域
                Scopes.Add(new Dictionary<string, LangValueType>());
            }

            // COW: 添加对应的共享标记（新作用域默认未共享）
            ScopeSharedFlags.Add(false);

            // 新的作用域令牌，供闭包判断该帧是否仍然存活
            ScopeTokens.Add(new object());

            // 对应的导入符号名集合（新作用域没有导入绑定）
            ScopeImportedNames.Add(new HashSet<string>(StringComparer.Ordinal));

            // 新作用域没有锁定绑定
            LockedScopes.Add(new Dictionary<string, LockedVariableLangValue>(StringComparer.Ordinal));

            // 作用域变化，清理查找缓存
            _lookupCache?.Clear();
            InvalidateFunctionCallCache();
        }
    }

    /// <summary>
    /// 移除当前作用域（退出块语句）
    /// </summary>
    /// <remarks>
    /// 全局作用域（Scopes[0]）不能被移除
    /// </remarks>
    public void RemoveChildren()
    {
        lock (_scopeLock)
        {
            // 移除当前作用域
            if (Scopes.Count > 1)
            {
                // 通知监听器：此刻作用域字典仍完整，延迟求值捕获可在此接管/冻结绑定
                var poppingListeners = NotifyFramePopping();

                // 捕获环境接管的作用域字典不得清空或回池，否则逃逸的闭包/惰性序列会读到复用数据
                var retainScope = false;
                foreach (var listener in poppingListeners)
                {
                    if (listener.RetainsPoppedScope(this))
                    {
                        retainScope = true;
                        break;
                    }
                }

                var scopeToRemove = Scopes[^1];
                Scopes.RemoveAt(Scopes.Count - 1);

                // 移除已出栈作用域对应的迭代标记（本作用域及其上方不可能再有活动循环）
                _iterationScopes.RemoveAll(index => index >= Scopes.Count);

                // COW: 同步移除共享标记
                if (ScopeSharedFlags.Count > 0)
                {
                    ScopeSharedFlags.RemoveAt(ScopeSharedFlags.Count - 1);
                }

                // 同步移除作用域令牌
                if (ScopeTokens.Count > 1)
                {
                    _declaredLocalTypes.Remove(ScopeTokens[^1]);
                    ScopeTokens.RemoveAt(ScopeTokens.Count - 1);
                }

                // 同步移除导入符号名集合
                if (ScopeImportedNames.Count > 1)
                {
                    ScopeImportedNames.RemoveAt(ScopeImportedNames.Count - 1);
                }

                // 锁定标记随作用域退出一起失效
                if (LockedScopes.Count > 1)
                {
                    LockedScopes.RemoveAt(LockedScopes.Count - 1);
                }

                // 优化：未被捕获接管时清空作用域并归还到缓存池，以便复用
                if (!retainScope)
                {
                    scopeToRemove.Clear();
                    var cache = ScopeCache.Value!;
                    if (cache.Count < MaxScopeCacheSize)
                    {
                        cache.Push(scopeToRemove);
                    }
                }

                // 作用域变化，清理查找缓存
                _lookupCache?.Clear();
                InvalidateFunctionCallCache();

                // 清理增强缓存中的当前作用域变量
                _variableCache?.ClearScope(Scopes.Count);

                // 清理被移除的作用域中的只读变量
                // 移除的是当前最后一个作用域（索引为Scopes.Count）
                // 注意：此时作用域已经被移除，所以当前Scopes.Count已经减1
                ClearReadonlyInScope(Scopes.Count);
            }
        }
    }

    /// <summary>
    /// 按名字解析当前可见的类型模板：作用域中的别名/局部绑定优先，其次才是导入表。
    /// </summary>
    public TypeTemplate? ResolveTypeTemplate(string name)
    {
        var id = new LangId(name);
        if (GetValue(id) is TypeTemplate visible)
            return visible;
        return GetAny(id) as TypeTemplate;
    }

    /// <summary>
    /// 获取变量值
    /// </summary>
    /// <param name="id">变量标识符</param>
    /// <returns>变量值，如果未找到则返回null</returns>
    /// <remarks>
    /// 变量查找规则：
    /// 1. 优先检查缓存（快速路径）
    /// 2. 从当前作用域（栈顶）向全局作用域（栈底）查找
    /// 3. 如果未找到，尝试从导入信息中查找
    /// 4. 找到后更新缓存
    /// </remarks>
    public LangValueType? GetValue(LangId id)
    {
        // 性能优化：如果启用了增强缓存，先尝试从增强缓存获取
        if (_variableCache != null)
        {
            if (_variableCache.TryGet(id.IdName, out var cachedValue))
            {
                // 记录性能监控（如果启用）
                Interpreter?.PerformanceMonitor?.RecordVariableLookup("enhanced_cache", true);
                return EnsureNotDeleted(cachedValue as LangValueType, id);
            }
        }

        // 性能优化：全局变量快速查找
        if (_globalVariableCache != null && _globalVariableCache.TryGetValue(id.IdName, out var globalValue))
        {
            // 更新增强缓存
            _variableCache?.Set(id.IdName, globalValue, 0);
            Interpreter?.PerformanceMonitor?.RecordVariableLookup("global_cache", true);
            return EnsureNotDeleted(globalValue, id);
        }

        // 快速路径：检查简单缓存
        if (_lookupCache?.TryGetValue(id.IdName, out var cached) == true
            && cached.scopeIndex < Scopes.Count
            && Scopes[cached.scopeIndex].TryGetValue(id.IdName, out var cachedValue2))
        {
            // 更新增强缓存
            _variableCache?.Set(id.IdName, cachedValue2, cached.scopeIndex);
            Interpreter?.PerformanceMonitor?.RecordVariableLookup("simple_cache", true);
            return EnsureNotDeleted(cachedValue2, id);
        }

        // 慢速路径：完整查找
        for (var i = Scopes.Count - 1; i >= 0; i--)
        {
            if (Scopes[i].TryGetValue(id.IdName, out var value))
            {
                // 更新所有缓存
                _lookupCache ??= new Dictionary<string, (int scopeIndex, LangValueType value)>();
                _lookupCache[id.IdName] = (i, value);
                _variableCache?.Set(id.IdName, value, i);

                // 如果是全局变量，也更新全局缓存
                if (i == 0 && _globalVariableCache != null)
                {
                    _globalVariableCache[id.IdName] = value;
                }

                Interpreter?.PerformanceMonitor?.RecordVariableLookup($"scope_{i}", false);
                return EnsureNotDeleted(value, id);
            }
        }

        // 尝试从懒加载通配符模块中查找
        foreach (var lazyModule in LazyWildcardModules)
        {
            var symbol = lazyModule.GetSymbol(id.IdName);
            if (symbol is not null)
            {
                // 将符号缓存到当前作用域，避免下次再查找
                Scopes[^1][id.IdName] = symbol;
                _variableCache?.Set(id.IdName, symbol, Scopes.Count - 1);
                return symbol;
            }
        }

        // 如果还是没有找到，尝试查找导入的函数或类
        return GetAny(id);
    }

    /// <summary>
    /// 读取路径的统一守卫：删除标记不可作为值返回。
    /// </summary>
    private static LangValueType? EnsureNotDeleted(LangValueType? value, LangId id)
    {
        if (DeletedLangValue.IsDeleted(value))
        {
            throw new VariableDeletedError(id, id.IdName);
        }

        return value;
    }

    /// <summary>
    /// 判断名称是否在任一作用域中已绑定（包括已删除的绑定，但不包括导入/内置符号）。
    /// </summary>
    public bool IsDefined(string name)
    {
        for (var i = Scopes.Count - 1; i >= 0; i--)
        {
            if (Scopes[i].ContainsKey(name))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 把当前最内层作用域标记为实例字段克隆所在帧（方法/init 注入字段后调用）。
    /// </summary>
    public void MarkFieldBindingScope()
    {
        FieldBindingScopeDepth = Scopes.Count - 1;
    }

    /// <summary>
    /// 把字段镜像写回字段克隆帧，不向上查找。
    /// </summary>
    /// <remarks>
    /// 方法体内 <c>this.x &lt;- v</c> 的镜像只能落在注入字段的那一帧：按名向上更新会命中
    /// 同名的形参或调用方局部变量，把字段写入泄漏成对调用方绑定的改写
    /// （构造函数链里内层 <c>init</c> 会改掉外层 <c>init</c> 的同名形参）。
    /// 当前帧没有字段克隆（<see cref="FieldBindingScopeDepth"/> 无效）时退回普通按名赋值。
    /// </remarks>
    public void SetFieldBinding(LangId id, LangValueType langValueType)
    {
        if (id.IdName == "_") return;
        lock (_scopeLock)
        {
            var depth = FieldBindingScopeDepth;
            if (depth <= 0 || depth >= Scopes.Count)
            {
                SetCore(id, langValueType);
                return;
            }

            CheckCanModify(id.IdName, depth, id);
            EnsureScopeNotShared(depth);
            Scopes[depth][id.IdName] = langValueType;

            // 同名形参可能仍遮蔽字段帧，缓存必须按需重新解析最近绑定
            _lookupCache?.Remove(id.IdName);
            _variableCache?.Remove(id.IdName);
        }
    }

    /// <summary>
    /// 最近一层绑定该名称的作用域深度；未绑定时返回 -1。
    /// </summary>
    public int GetBindingScopeDepth(string name)
    {
        for (var i = Scopes.Count - 1; i >= 0; i--)
        {
            if (Scopes[i].ContainsKey(name))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 删除最近的同名变量绑定，保留名称、类型约束与绑定身份。
    /// </summary>
    /// <remarks>
    /// 删除后的绑定在当前作用域结束前保持不可读：读取与重复删除都会报错，
    /// 重新赋值会把原绑定恢复为普通变量，而不是创建新绑定或回退到外层同名变量。
    /// </remarks>
    public void DeleteVariable(LangId id)
    {
        lock (_scopeLock)
        {
            for (var i = Scopes.Count - 1; i >= 0; i--)
            {
                if (!Scopes[i].ContainsKey(id.IdName))
                {
                    continue;
                }

                if (DeletedLangValue.IsDeleted(Scopes[i][id.IdName]))
                {
                    throw new VariableDeletedError(id, id.IdName);
                }

                CheckCanModify(id.IdName, i, id);

                if (i < LockedScopes.Count && LockedScopes[i].ContainsKey(id.IdName))
                {
                    throw new InvalidOperationError(id, $"不能删除被锁定的变量 '{id.IdName}'");
                }

                if (IsImportedSymbol(i, id.IdName))
                {
                    throw new InvalidOperationError(id, $"不能删除导入的符号 '{id.IdName}'");
                }

                EnsureScopeNotShared(i); // COW: 确保作用域未共享
                Scopes[i][id.IdName] = DeletedLangValue.Instance;
                ClearDeclaredType(i, id.IdName);

                _functionCallCache?.Remove(id.IdName);
                _lookupCache?.Remove(id.IdName);
                _variableCache?.Remove(id.IdName);
                _globalVariableCache?.Remove(id.IdName);
                return;
            }

            throw new NameError(id, id.IdName);
        }
    }

    /// <summary>
    /// 删除绑定后清理声明注解：重新赋值恢复的是无注解绑定（G1），
    /// 不能继续按已删除声明的旧类型校验。
    /// </summary>
    private void ClearDeclaredType(int scopeIndex, string name)
    {
        if (scopeIndex == 0)
        {
            _declaredGlobalTypes.TryRemove(name, out _);
            return;
        }

        if (scopeIndex < ScopeTokens.Count &&
            _declaredLocalTypes.TryGetValue(ScopeTokens[scopeIndex], out var declaredTypes))
        {
            declaredTypes.Remove(name);
            if (declaredTypes.Count == 0)
            {
                _declaredLocalTypes.Remove(ScopeTokens[scopeIndex]);
            }
        }
    }

    /// <summary>
    /// 根据函数名和参数数量查找函数（支持同步和异步函数）
    /// </summary>
    /// <param name="id">函数标识符</param>
    /// <param name="paramCount">参数数量</param>
    /// <returns>找到的函数（FuncLangValue或AsyncFuncLangValue）或null</returns>
    public ImportInfo? GetFunc(LangId id, int paramCount)
    {
        // 注意：这个方法只比较函数名和参数数量，不比较参数类型
        // 在解释模式下，参数类型是在运行时确定的，所以无法在调用前选择正确的重载函数
        // 这里返回第一个匹配的函数，具体的重载解析需要在函数调用时进行
        return ImportInfos.FirstOrDefault(x =>
            (x is FuncLangValue func && func.Id!.IdName == id.IdName && func.Ids?.Count == paramCount) ||
            (x is AsyncFuncLangValue asyncFunc && asyncFunc.Id!.IdName == id.IdName &&
             asyncFunc.Ids?.Count == paramCount));
    }

    /// <summary>
    /// 从导入信息中查找任意类型的导入项
    /// </summary>
    /// <param name="id">要查找的标识符</param>
    /// <returns>找到的导入项或null</returns>
    public ImportInfo? GetAny(LangId id)
    {
        return ImportInfos.FirstOrDefault(x =>
        {
            return x switch
            {
                FuncLangValue func => func.Id!.IdName == id.IdName,
                AsyncFuncLangValue asyncFunc => asyncFunc.Id!.IdName == id.IdName,
                NativeDelegateFuncLangValue nativeDelegate => nativeDelegate.Id.IdName == id.IdName,
                TypeTemplate template => template.ClassName == id.IdName,
                EnumTemplate enumTemplate => enumTemplate.EnumName == id.IdName,
                NativeAnyLangValue na => na.RegisterName == id.IdName, // 使用 RegisterName 而不是 ClassName
                NativeStaticAny staticAny => staticAny.ClassName == id.IdName,
                ConstantLangValue constant => constant.Name == id.IdName,
                AST.Expression.ModuleObjects.UnifiedModule module => module.ModuleName == id.IdName,
                _ => false
            };
        });
    }

    /// <summary>
    /// 获取当前类实例（this关键字对应的值）
    /// </summary>
    /// <returns>当前类实例，如果不在类方法中则返回null</returns>
    public AnyLangValue? GetCurrentInstance()
    {
        try
        {
            var thisValue = GetValue(new LangId("this"));
            if (thisValue is AnyLangValue anyValue)
            {
                return anyValue;
            }

            return null;
        }
        catch
        {
            // 没有找到this变量，说明不在类方法中
            return null;
        }
    }

    /// <summary>
    /// 添加类或函数到导入信息列表（线程安全）
    /// </summary>
    /// <param name="langValue">要添加的导入信息</param>
    public void AddClassAndFunc(ImportInfo langValue)
    {
        lock (ImportInfosLock)
        {
            ImportInfosList.Add(langValue);
        }
    }

    /// <summary>
    /// 批量添加导入信息到列表（线程安全）
    /// </summary>
    /// <param name="items">要添加的导入信息集合</param>
    public void AddImportInfoRange(IEnumerable<ImportInfo> items)
    {
        lock (ImportInfosLock)
        {
            ImportInfosList.AddRange(items);
        }
    }

    /// <summary>
    /// 清空导入信息列表（线程安全）
    /// </summary>
    public void ClearImportInfos()
    {
        lock (ImportInfosLock)
        {
            ImportInfosList.Clear();
        }
    }

    /// <summary>
    /// 添加懒加载通配符模块
    /// 用于 lazy import "module" 语法
    /// </summary>
    /// <param name="module">懒加载模块对象</param>
    public void AddLazyWildcardModule(AST.Expression.ModuleObjects.UnifiedModule module)
    {
        LazyWildcardModules.Add(module);
    }

    /// <summary>
    /// 在当前作用域添加变量
    /// </summary>
    /// <param name="name">变量名</param>
    /// <param name="langValueType">变量值</param>
    /// <exception cref="DuplicateNameError">当变量名已存在时抛出</exception>
    private void AddVariate(string name, LangValueType langValueType)
    {
        _functionCallCache?.Remove(name);
        // 检查当前作用域中是否已存在同名变量
        if (Scopes[^1].ContainsKey(name))
        {
            // 创建一个默认的SourcePosition，因为AddVariate方法没有位置信息
            // 在实际使用中，应该从调用处传递位置信息
            throw new DuplicateNameError(langValueType.Position, name, "变量");
        }

        var currentScopeIndex = Scopes.Count - 1;
        Scopes[^1][name] = langValueType;

        // 更新缓存
        _lookupCache ??= new Dictionary<string, (int scopeIndex, LangValueType value)>();
        _lookupCache[name] = (currentScopeIndex, langValueType);
    }

    /// <summary>
    /// 清除返回状态和结果
    /// </summary>
    public void ClearReturn()
    {
        IsReturn = false;
        IsYield = false;
        Result = VoidLangValue.Instance;
    }

    /// <summary>
    /// 初始化变量管理器，添加多个变量
    /// </summary>
    /// <param name="result">要添加的变量字典</param>
    public void Init(Dictionary<string, LangValueType> result)
    {
        // 初始化方法实现
        // 将结果添加到管理器中
        foreach (var item in result)
        {
            // 使用 AddVariate 方法添加变量
            AddVariate(item.Key, item.Value);
        }
    }

    /// <summary>
    /// 克隆变量管理器实例
    /// </summary>
    /// <returns>克隆后的变量管理器实例</returns>
    public VariateManager Clone()
    {
        return CloneInternal(copyIsYield: true);
    }

    /// <summary>
    /// 创建新的变量管理器实例（与Clone方法类似）
    /// </summary>
    /// <returns>新的变量管理器实例</returns>
    public VariateManager NewManger()
    {
        return CloneInternal(copyIsYield: false);
    }

    /// <summary>
    /// 只看得到全局帧的派生管理器（顶层具名函数按词法作用域执行时使用）。
    /// </summary>
    /// <remarks>
    /// 全局帧与导入表按引用/调用时内容共享，保证全局写入可回写、晚声明的全局函数可见；
    /// 本管理器的其余局部帧不会带过去，函数体因此看不到调用者的局部变量。
    /// </remarks>
    internal VariateManager NewGlobalScopeManager()
    {
        return CloneInternal(copyIsYield: false, globalFrameOnly: true);
    }

    /// <summary>
    /// 克隆变量管理器的内部实现
    /// </summary>
    /// <param name="copyIsYield">是否复制 IsYield 字段</param>
    /// <param name="globalFrameOnly">为 true 时只保留全局帧（丢弃全部局部帧）</param>
    /// <returns>克隆后的变量管理器实例</returns>
    private VariateManager CloneInternal(bool copyIsYield, bool globalFrameOnly = false)
    {
        var newManager = new VariateManager
        {
            LangInfo = LangInfo,
            StandardLibraries = StandardLibraries,
            Extensions = Extensions,
            Path = Path,
            Interpreter = Interpreter,
            IsFunc = IsFunc,
            CurrentFunctionReturnType = CurrentFunctionReturnType,
            CurrentFunctionTypeArgumentMapping = CurrentFunctionTypeArgumentMapping,
            IsClass = IsClass,
            IsReturn = IsReturn,
            Result = Result,
            ParameterShadowedFields = ParameterShadowedFields,
            FieldBindingScopeDepth = FieldBindingScopeDepth,
            // 调试钩子必须随管理器克隆传播：闭包捕获作用域、模块函数和生成器
            // 都在克隆出来的管理器上执行，否则其中的断点会被静默跳过。
            DebugHook = DebugHook
        };

        // 仅在需要时复制 IsYield（Clone 需要，NewManger 不需要）
        if (copyIsYield)
        {
            newManager.IsYield = IsYield;
        }

        // 克隆作用域栈：全局作用域（第一个）共享引用，其他作用域深拷贝
        // 加锁保护，避免并发异步任务克隆与宿主线程修改作用域栈发生竞态
        lock (_scopeLock)
        {
            newManager.Scopes.Clear(); // 清除构造函数创建的初始作用域
            newManager.LockedScopes.Clear();
            newManager.ScopeTokens.Clear();
            newManager.ScopeImportedNames.Clear();
            var copiedScopeCount = globalFrameOnly ? Math.Min(1, Scopes.Count) : Scopes.Count;
            for (int i = 0; i < copiedScopeCount; i++)
            {
                var scope = Scopes[i];
                var lockedScope = i < LockedScopes.Count
                    ? LockedScopes[i]
                    : new Dictionary<string, LockedVariableLangValue>(StringComparer.Ordinal);

                if (i == 0)
                {
                    // 全局作用域：直接共享引用，使闭包可以修改全局变量
                    newManager.Scopes.Add(scope);
                    // 全局锁定标记随共享作用域一起共享
                    newManager.LockedScopes.Add(lockedScope);
                }
                else
                {
                    // 其他作用域：深拷贝，保持局部变量独立
                    var newScope = new Dictionary<string, LangValueType>(scope);
                    newManager.Scopes.Add(newScope);
                    // 锁定标记按层复制，不通过值形态反推（T10）
                    newManager.LockedScopes.Add(
                        new Dictionary<string, LockedVariableLangValue>(lockedScope, StringComparer.Ordinal));
                }

                // 克隆出来的作用域是独立帧，令牌也必须是新的，
                // 否则闭包会把自己创建时捕获的旧帧误判为仍然存活
                newManager.ScopeTokens.Add(new object());

                // 导入绑定的保护随作用域一起复制（全局帧共享作用域引用时也要保持一致）
                newManager.ScopeImportedNames.Add(
                    i < ScopeImportedNames.Count
                        ? new HashSet<string>(ScopeImportedNames[i], StringComparer.Ordinal)
                        : new HashSet<string>(StringComparer.Ordinal));
            }

            // 模块导出表随管理器一起可见（模块只需执行一次）
            foreach (var (modulePath, exports) in LoadedModuleExports)
            {
                newManager.LoadedModuleExports[modulePath] = exports;
            }

            // 全局声明注解随共享的全局作用域一起可见，闭包/异步体写全局时继续遵守。
            // 整表按引用共享且线程安全：晚于克隆的声明也能被闭包看到，并发写无竞态。
            newManager._declaredGlobalTypes = _declaredGlobalTypes;
        }

        // 派生帧共享父管理器的命中统计（条目各自独立），
        // 使顶层函数体内的查找也计入父管理器的 GetCacheStats。
        // 全局值缓存不复制：派生帧的清空语义与父帧不同，按需重新预热。
        newManager._variableCache = _variableCache?.CreateChild();

        // 复制导入信息（线程安全）
        lock (ImportInfosLock)
        {
            lock (newManager.ImportInfosLock)
            {
                newManager.ImportInfosList.AddRange(ImportInfosList);
            }
        }

        return newManager;
    }

    /// <summary>
    /// 获取当前作用域和父作用域中的变量信息
    /// </summary>
    /// <param name="limit">限制返回的变量数量</param>
    /// <returns>变量信息字典，键为变量名，值为变量值的字符串表示</returns>
    /// <remarks>
    /// 该方法用于调试和错误报告，从当前作用域向上遍历，收集变量信息
    /// </remarks>
    public Dictionary<string, string> GetVariableStates(int limit = 20)
    {
        var variableStates = new Dictionary<string, string>();

        // 从当前作用域向上遍历，收集变量信息
        for (int i = Scopes.Count - 1; i >= 0 && variableStates.Count < limit; i--)
        {
            var scope = Scopes[i];
            foreach (var (varName, varValue) in scope)
            {
                if (variableStates.Count >= limit) break;
                variableStates[varName] = varValue.ToString();
            }
        }

        return variableStates;
    }

    #region 锁定变量管理

    /// <summary>
    /// 注册一个锁定变量
    /// </summary>
    /// <param name="varName">变量名</param>
    /// <param name="lockedVar">锁定变量实例</param>
    public void RegisterLockedVariable(string varName, LockedVariableLangValue lockedVar)
    {
        lock (_scopeLock)
        {
            // 标记落在最近绑定所在的作用域层：同名遮蔽互不影响
            for (var i = Scopes.Count - 1; i >= 0; i--)
            {
                if (!Scopes[i].ContainsKey(varName))
                {
                    continue;
                }

                while (LockedScopes.Count <= i)
                {
                    LockedScopes.Add(new Dictionary<string, LockedVariableLangValue>(StringComparer.Ordinal));
                }

                LockedScopes[i][varName] = lockedVar;
                return;
            }
        }
    }

    /// <summary>
    /// 检查变量是否为锁定变量
    /// </summary>
    /// <param name="varName">变量名</param>
    /// <returns>如果是锁定变量返回true，否则返回false</returns>
    public bool IsLockedVariable(string varName) => FindLockedBinding(varName) is not null;

    /// <summary>
    /// 获取锁定变量实例
    /// </summary>
    /// <param name="varName">变量名</param>
    /// <returns>锁定变量实例，如果不存在返回null</returns>
    public LockedVariableLangValue? GetLockedVariable(string varName) => FindLockedBinding(varName);

    /// <summary>
    /// 查找最近绑定所在作用域层的锁定标记；内层同名未锁定绑定会遮住外层锁定标记。
    /// </summary>
    private LockedVariableLangValue? FindLockedBinding(string varName)
    {
        lock (_scopeLock)
        {
            for (var i = Scopes.Count - 1; i >= 0; i--)
            {
                if (!Scopes[i].ContainsKey(varName))
                {
                    continue;
                }

                return i < LockedScopes.Count ? LockedScopes[i].GetValueOrDefault(varName) : null;
            }

            return null;
        }
    }

    #endregion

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
            StandardLibraries = StandardLibraries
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
            DebugHook = DebugHook,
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
