using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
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
public partial class VariateManager
{
    #region Lang

    /// <summary>
    /// 语言信息，包含库信息和导入路径等
    /// </summary>
    public LangInfo? LangInfo { get; set; }

    /// <summary>
    /// 当前线程正在调用原生扩展方法时的宿主变量管理器（供原生回调捕获宿主作用域与标准库目录）。
    /// </summary>
    private static readonly AsyncLocal<VariateManager?> CurrentNativeManager = new();

    /// <summary>
    /// 获取当前原生方法调用上下文中的变量管理器。
    /// </summary>
    public static VariateManager? CurrentNativeCallManager => CurrentNativeManager.Value;

    /// <summary>
    /// 在原生方法调用期间设置当前上下文的变量管理器，并在释放时恢复。
    /// 当当前线程尚未建立非解释器的原生调用上下文时，同步桥接解释器上下文。
    /// </summary>
    internal static IDisposable PushNativeCallManager(VariateManager manager)
    {
        var previous = CurrentNativeManager.Value;
        CurrentNativeManager.Value = manager;
        IDisposable? contextScope = null;
        if (Runtime.NativeCallContext.Current is null or Runtime.InterpreterNativeCallContext)
        {
            contextScope = Runtime.NativeCallContext.Push(
                new Runtime.InterpreterNativeCallContext(manager));
        }

        return new NativeCallManagerScope(previous, contextScope);
    }

    private sealed class NativeCallManagerScope(VariateManager? previous, IDisposable? contextScope) : IDisposable
    {
        public void Dispose()
        {
            contextScope?.Dispose();
            CurrentNativeManager.Value = previous;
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
        get => field ?? ExecutionOutput.Out;
        set => field = value;
    }

    /// <summary>
    /// 当前会话的扩展方法作用域。克隆作用域与模块执行管理器按引用共享，
    /// 使同一脚本/模块导入链内的 <c>extension</c> 声明只对该会话可见。
    /// </summary>
    public InstanceMethods.Core.ExtensionMethodScope Extensions { get; set; } = new();

    /// <summary>
    /// 当前执行上下文可见的 DSL 插件目录。
    /// </summary>
    /// <remarks>
    /// 默认是共享的空目录；宿主装配插件后显式传入冻结目录，克隆作用域时随执行状态复制。
    /// </remarks>
    public Runtime.Dsl.DslPluginDirectory DslPlugins { get; set; } = Runtime.Dsl.DslPluginDirectory.Empty;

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
    private readonly Stack<Dictionary<string, ClassSyntax>> _pendingClassSyntaxesStack = new();

    /// <summary>
    /// 将块内所有顶层类声明（以及静态导入的本地模块中的类声明，仅做 AST 扫描无副作用）登记到当前上下文的前向符号表。
    /// </summary>
    public bool PushPendingClassDeclarations(BlockStatement block)
    {
        Dictionary<string, ClassSyntax>? pendingClasses = null;
        foreach (var statement in block.ImportStatements.Concat(block.OtherStatements))
        {
            if (statement is ClassInit classInit)
            {
                pendingClasses ??= new Dictionary<string, ClassSyntax>(StringComparer.Ordinal);
                pendingClasses.TryAdd(classInit.Syntax.ClassName, classInit.Syntax);
            }
            else if (statement is ImportStatement { IsDynamicImport: false } importStatement)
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
        ImportStatement importStatement,
        ref Dictionary<string, ClassSyntax>? pendingClasses)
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
            var moduleBlock = host.BuildModule(File.ReadAllText(resolution.ResolvedPath), resolution.ResolvedPath,
                new Old8Lang.LangParser.PreprocessorSymbols(Interpreter?.ModulePreprocessorSymbols ?? new HashSet<string>()));
            var moduleClasses = new Dictionary<string, ClassSyntax>(StringComparer.Ordinal);
            foreach (var stmt in moduleBlock.ImportStatements.Concat(moduleBlock.OtherStatements))
            {
                if (stmt is ClassInit importedClass)
                {
                    moduleClasses.TryAdd(importedClass.Syntax.ClassName, importedClass.Syntax);
                }
            }

            if (moduleClasses.Count == 0)
            {
                return;
            }

            pendingClasses ??= new Dictionary<string, ClassSyntax>(StringComparer.Ordinal);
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
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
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
    public bool TryGetPendingClassSyntax(string name, out ClassSyntax? syntax)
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

    /// <summary>已执行模块的提供方作用域管理器：再次导入时用于重建共享变量绑定（CMD-091）。</summary>
    internal Dictionary<string, VariateManager> LoadedModuleProviders { get; set; } = new();

    /// <summary>
    /// 是否为被导入模块的独立执行作用域。
    /// </summary>
    /// <remarks>
    /// 模块之间导入的变量共享提供方存储（写回对提供方可见）；入口脚本导入的变量是入口自己的槽位，
    /// 顶层重赋值只改入口绑定，不回写提供方模块。
    /// </remarks>
    internal bool IsModuleScope { get; set; }

    /// <summary>
    /// 当前正在执行的类方法/构造函数所属的类名（用于多级继承中 <c>super</c> 沿声明类向上解析父类）。
    /// </summary>
    internal string? CurrentExecutingClassName { get; set; }

    /// <summary>异步类方法执行帧私有的 SetField 字段集合；为空时写回实例级 FieldsModifiedBySetField。</summary>
    internal HashSet<string>? FieldsModifiedBySetFieldOverride { get; set; }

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
    public Debugging.IDebugExecutionHook? DebugHook { get; set; }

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
                return [.. ImportInfosList]; // 返回副本以避免外部修改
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

    /// <summary>当前异步函数调用关联的取消令牌（供 await 在作用域取消时停止等待）。</summary>
    public CancellationToken AsyncCallCancellationToken { get; set; }

    /// <summary>
    /// 当前函数的返回类型注解
    /// </summary>
    public string? CurrentFunctionReturnType { get; set; }

    /// <summary>
    /// 当前函数的泛型类型参数映射（用于泛型函数和泛型类方法）
    /// </summary>
    public Dictionary<string, ITypeInfo>? CurrentFunctionTypeArgumentMapping { get; set; }

    /// <summary>当前函数体作用域在 Scopes 中的基准索引；更低的索引属于全局/调用者/外层捕获帧。</summary>
    public int CurrentFunctionScopeBaseDepth { get; set; } = -1;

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
            catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // defer中的异常被捕获并打印，但继续执行后续defer
                // 这符合Go语言defer的语义
                ExecutionOutput.ErrorWriteLine($"Defer执行异常: {ex.Message}");
                ExecutionOutput.ErrorWriteLine($"堆栈: {ex.StackTrace}");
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

}
