using Old8Lang.AST.Expression;
using Old8Lang.Runtime;
using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Visitor;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.Dsl;
using Old8Lang.TypeSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode;

public partial class BytecodeCompiler
{
    /// <summary>
    /// 检查是否是异步函数
    /// </summary>
    public bool IsAsyncFunction(string funcName)
    {
        return _bytecodeFile.Functions.Any(f => f.Name == funcName && f.IsAsync);
    }

    /// <summary>
    /// 检查是否是生成器函数
    /// </summary>
    public bool IsGeneratorFunction(string funcName)
    {
        return _bytecodeFile.Functions.Any(f => f.Name == funcName && f.IsGenerator);
    }

    /// <summary>
    /// 获取函数在字节码文件中的索引
    /// </summary>
    /// <remarks>
    /// 函数体内的同名嵌套函数按所在外层函数区分：先查当前作用域链上登记的声明，
    /// 再回落到函数表按名查找（顶层函数、lambda 等）。
    /// </remarks>
    public int GetFunctionIndex(string funcName)
    {
        if (TryGetNestedFunctionIndex(funcName, out var nestedIndex))
        {
            return nestedIndex;
        }

        for (int i = 0; i < _bytecodeFile.Functions.Count; i++)
        {
            if (_bytecodeFile.Functions[i].Name == funcName)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 取函数元数据在函数表中的索引；未登记时返回 -1。
    /// </summary>
    public int GetFunctionIndex(FunctionMetadata function) => _bytecodeFile.Functions.IndexOf(function);

    /// <summary>
    /// 按键取函数元数据；索引无效时返回 <c>null</c>。
    /// </summary>
    public FunctionMetadata? GetFunctionMetadata(int functionIndex) =>
        functionIndex >= 0 && functionIndex < _bytecodeFile.Functions.Count
            ? _bytecodeFile.Functions[functionIndex]
            : null;

    // ===== 顶层函数重载 =====

    /// <summary>
    /// 同名顶层函数的签名登记：函数名 → 各重载在函数表中的索引（按声明顺序）。
    /// </summary>
    /// <remarks>
    /// 函数表本身允许同名条目，这里额外记录哪些索引属于顶层重载组，
    /// 调用点据此区分「同名不同签名的专用重载」与嵌套函数、泛型特化等其它同名条目。
    /// </remarks>
    private readonly Dictionary<string, List<int>> _topLevelOverloadsByName = new(StringComparer.Ordinal);

    /// <summary>
    /// 同签名的顶层函数是否已经编译过（预处理阶段与主流程各访问一次声明）。
    /// </summary>
    public bool HasTopLevelOverload(string funcName, IReadOnlyList<string> parameterTypes)
    {
        if (!_topLevelOverloadsByName.TryGetValue(funcName, out var indices))
            return false;

        foreach (var index in indices)
        {
            if (HasSameParameterTypes(GetFunctionMetadata(index), parameterTypes))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 登记一个顶层函数重载。
    /// </summary>
    public void RegisterTopLevelOverload(string funcName, IReadOnlyList<string> parameterTypes, int functionIndex)
    {
        if (functionIndex < 0)
            return;

        if (!_topLevelOverloadsByName.TryGetValue(funcName, out var indices))
        {
            indices = [];
            _topLevelOverloadsByName[funcName] = indices;
        }

        if (!indices.Contains(functionIndex))
            indices.Add(functionIndex);
    }

    /// <summary>
    /// 按实参静态类型挑选非泛型专用重载：只有唯一一个重载的全部形参类型都与实参精确相符时返回其索引，
    /// 其余情况（无重载、类型未知、无精确匹配或存在歧义）返回 -1，由调用方回退到泛型或按名解析。
    /// </summary>
    /// <remarks>
    /// 这与解释器的分派口径一致：参数类型精确匹配的非泛型重载优先于泛型兜底。
    /// 类型未知的实参不参与判定，避免把本该交给泛型的调用静态绑定到恰好唯一的非泛型重载上。
    /// </remarks>
    public int ResolveTopLevelOverloadIndex(string funcName, IReadOnlyList<string?> argumentTypeNames)
    {
        if (!_topLevelOverloadsByName.TryGetValue(funcName, out var indices))
            return -1;

        // 词法作用域里的同名嵌套函数仍按原有遮蔽规则处理
        if (TryGetNestedFunctionIndex(funcName, out _))
            return -1;

        var exactMatches = new List<int>();
        foreach (var index in indices)
        {
            var function = GetFunctionMetadata(index);
            if (function is null ||
                function.ParameterTypes.Count != argumentTypeNames.Count ||
                function.ParamsParameterIndex >= 0)
            {
                continue;
            }

            if (AreAllParameterTypesMatched(function.ParameterTypes, argumentTypeNames))
                exactMatches.Add(index);
        }

        return exactMatches.Count == 1 ? exactMatches[0] : -1;
    }

    private static bool HasSameParameterTypes(FunctionMetadata? function, IReadOnlyList<string> parameterTypes)
    {
        if (function is null || function.ParameterTypes.Count != parameterTypes.Count)
            return false;

        for (var i = 0; i < parameterTypes.Count; i++)
        {
            if (!string.Equals(function.ParameterTypes[i].Trim(), parameterTypes[i].Trim(),
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AreAllParameterTypesMatched(List<string> parameterTypes,
        IReadOnlyList<string?> argumentTypeNames)
    {
        for (var i = 0; i < parameterTypes.Count; i++)
        {
            var parameterType = parameterTypes[i].Trim();
            var argumentType = argumentTypeNames[i]?.Trim();

            // 形参无注解或实参类型未知都不算精确匹配
            if (parameterType.Length == 0 || string.IsNullOrEmpty(argumentType))
                return false;

            if (!string.Equals(parameterType, argumentType, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 是否正在编译某个函数体（顶层主函数不计）。
    /// </summary>
    public bool IsCompilingFunctionBody => _nestedFunctionScopes.Count > 0;

    /// <summary>
    /// 当前函数体内是否已声明过同名嵌套函数（只查本层作用域）。
    /// </summary>
    public bool IsNestedFunctionDeclaredHere(string funcName) =>
        _nestedFunctionScopes.Count > 0 && _nestedFunctionScopes.Peek().ContainsKey(funcName);

    /// <summary>
    /// 登记本函数体内声明的嵌套函数，供本函数体（含其中的闭包）解析调用目标。
    /// </summary>
    public void RegisterNestedFunction(string funcName, int funcIndex)
    {
        if (_nestedFunctionScopes.Count > 0)
        {
            _nestedFunctionScopes.Peek()[funcName] = funcIndex;
        }
    }

    private bool TryGetNestedFunctionIndex(string funcName, out int funcIndex)
    {
        foreach (var scope in _nestedFunctionScopes)
        {
            if (scope.TryGetValue(funcName, out funcIndex))
            {
                return true;
            }
        }

        funcIndex = -1;
        return false;
    }

    /// <summary>
    /// 把函数标记为带装饰器
    /// </summary>
    /// <remarks>
    /// 装饰器在运行期会用包装后的函数覆盖同名全局绑定，所以调用这类函数时
    /// 不能再按函数索引直达函数体（详见 <see cref="FunctionMetadata.IsDecorated"/>）。
    /// </remarks>
    public void MarkFunctionDecorated(string funcName)
    {
        int funcIndex = GetFunctionIndex(funcName);
        if (funcIndex >= 0)
        {
            _bytecodeFile.Functions[funcIndex].IsDecorated = true;
        }
    }

    /// <summary>
    /// 把函数标记为「需要闭包环境才能调用」
    /// </summary>
    /// <remarks>
    /// 嵌套具名函数捕获外层局部变量时，声明处发出 MakeClosure，捕获值存在调用点绑定的
    /// ClosureValue 里。调用这类函数时必须走绑定查找才能取到该环境，不能按函数索引直达
    /// 函数体（详见 <see cref="FunctionMetadata.NeedsClosureEnvironment"/>）。
    /// </remarks>
    public void MarkFunctionNeedsClosureEnvironment(string funcName)
    {
        int funcIndex = GetFunctionIndex(funcName);
        if (funcIndex >= 0)
        {
            _bytecodeFile.Functions[funcIndex].NeedsClosureEnvironment = true;
        }
    }

    /// <summary>
    /// 取某个函数编译时记录下来的捕获变量列表
    /// </summary>
    /// <remarks>
    /// 同一个函数声明可能被访问多次（预处理阶段与主流程各一次），而每次的可见作用域
    /// 未必相同。构造 MakeClosure 的操作数必须与编译函数体时用的那份列表一致，
    /// 否则闭包环境的槽位对不上，因此统一回读元数据里记录的那一份。
    /// </remarks>
    public List<string> GetFunctionCapturedVariables(string funcName)
    {
        int funcIndex = GetFunctionIndex(funcName);
        return funcIndex >= 0
            ? new List<string>(_bytecodeFile.Functions[funcIndex].CapturedVariables)
            : [];
    }

    // ===== 作用域管理 =====

    private sealed class TryElseCaptureEntry(TryStatement node, IReadOnlySet<string>? allowed)
    {
        public TryStatement Node { get; } = node;
        public IReadOnlySet<string>? Allowed { get; } = allowed;
        public Dictionary<string, TryElseVmBinding> Bindings { get; } = new(StringComparer.Ordinal);

        /// <summary>try 体已编译完：停止继续收集，但绑定保留到 else 编译结束。</summary>
        public bool Sealed { get; set; }
    }

    private readonly record struct TryElseVmBinding(int Index, string Type, bool IsReadonly, bool IsLocked);

    private readonly List<TryElseCaptureEntry> _tryElseCaptures = [];

    /// <summary>
    /// 开始捕获 try 体内被块作用域弹出的局部绑定：else 只能读取确定赋值分析允许的名字。
    /// </summary>
    public void BeginTryElseCapture(TryStatement node)
    {
        foreach (var existing in _tryElseCaptures)
        {
            if (ReferenceEquals(existing.Node, node))
                return;
        }

        IReadOnlySet<string>? allowed = null;
        if (TryElseDefiniteAssignmentValidator.TryGetElseVisibleNames(node, out var names))
            allowed = names;

        _tryElseCaptures.Add(new TryElseCaptureEntry(node, allowed));
    }

    /// <summary>try 体编译完：catch/finally 里的分支变量不属于成功路径，停止收集。</summary>
    public void EndTryElseCapture(TryStatement node)
    {
        for (var i = _tryElseCaptures.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_tryElseCaptures[i].Node, node))
                continue;
            _tryElseCaptures[i].Sealed = true;
            return;
        }
    }

    public void RemoveTryElseCapture(TryStatement node)
    {
        for (var i = _tryElseCaptures.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_tryElseCaptures[i].Node, node))
                continue;
            _tryElseCaptures.RemoveAt(i);
            return;
        }
    }

    private void CaptureTryElseBindings(Scope scope)
    {
        if (_tryElseCaptures.Count == 0)
            return;

        var entry = _tryElseCaptures[^1];
        if (entry.Sealed)
            return;

        foreach (var (name, index, type, isReadonly, isLocked) in scope.GetOwnBindings())
        {
            if (entry.Allowed is { } allowed && !allowed.Contains(name))
                continue;
            entry.Bindings[name] = new TryElseVmBinding(index, type, isReadonly, isLocked);
        }
    }

    /// <summary>
    /// 为 else 推入新作用域并并回 try 体内被弹出的分支绑定；调用方在 else 结束后
    /// 用 <see cref="LeaveScope"/> 弹出。外层已可见的同名绑定不覆盖（与解释器一致）。
    /// </summary>
    public void BeginTryElseBindings(TryStatement node)
    {
        EnterScope();

        TryElseCaptureEntry? entry = null;
        for (var i = _tryElseCaptures.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_tryElseCaptures[i].Node, node))
                continue;
            entry = _tryElseCaptures[i];
            break;
        }

        if (entry is null)
            return;

        var scope = _scopes.Peek();
        foreach (var (name, binding) in entry.Bindings)
        {
            if (scope.HasLocal(name))
                continue;
            scope.BindExisting(name, binding.Index, binding.Type, binding.IsReadonly, binding.IsLocked);
        }
    }

    public void EnterScope()
    {
        _scopes.Push(new Scope(_scopes.Peek()));
    }

    public void LeaveScope()
    {
        CaptureTryElseBindings(_scopes.Peek());
        _scopes.Pop();
    }

    public int DeclareLocalVariable(string name, string type = "")
    {
        var scope = _scopes.Peek();

        // try...else：try 体内同名局部已在成功路径捕获过槽位时复用同一槽位。
        // if/else 等兄弟块各自声明同名变量时写同一个槽位，else 读到的值与实际执行路径一致。
        if (!scope.HasLocal(name) && TryGetActiveTryElseBinding(name, out var captured))
        {
            scope.BindExisting(name, captured.Index,
                string.IsNullOrEmpty(type) ? captured.Type : type,
                captured.IsReadonly, captured.IsLocked);
            RecordLocalVariableName(captured.Index, name);
            return captured.Index;
        }

        var index = scope.DeclareLocal(name, type);
        RecordLocalVariableName(index, name);
        return index;
    }

    private bool TryGetActiveTryElseBinding(string name, out TryElseVmBinding binding)
    {
        binding = default;
        if (_tryElseCaptures.Count == 0)
            return false;

        var entry = _tryElseCaptures[^1];
        return !entry.Sealed && entry.Bindings.TryGetValue(name, out binding);
    }

    private void RecordLocalVariableName(int index, string name)
    {
        if (_currentFunction != null &&
            !string.IsNullOrEmpty(name) &&
            !name.StartsWith('<') &&
            !name.StartsWith('$'))
        {
            _currentFunction.LocalVariableNames[index] = name;
        }
    }

    /// <summary>
    /// 在当前作用域临时遮蔽同名绑定（用于 catch 捕获变量）：分配独立槽位，
    /// 结束时恢复外层/作用域原有映射，处理体内新声明仍留在当前作用域。
    /// </summary>
    public int BeginCatchBinding(string name)
    {
        var index = _scopes.Peek().BeginBindingShadow(name);
        if (_currentFunction != null &&
            !string.IsNullOrEmpty(name) &&
            !name.StartsWith('<') &&
            !name.StartsWith('$'))
        {
            _currentFunction.LocalVariableNames[index] = name;
        }

        return index;
    }

    public void EndCatchBinding(string name)
    {
        _scopes.Peek().EndBindingShadow(name);
    }

    public bool IsLocalVariable(string name)
    {
        return _scopes.Peek().HasLocal(name);
    }

    /// <summary>全局绑定被 lock() 锁定的名字（T10）：全局槽位跨函数共享，标记随编译单元存活。</summary>
    private readonly HashSet<string> _lockedGlobals = new(StringComparer.Ordinal);

    /// <summary>顶层（全局槽位）声明为 const 的绑定名；函数体写同名全局槽位时据此拒绝。</summary>
    private readonly HashSet<string> _readonlyGlobals = new(StringComparer.Ordinal);

    /// <summary>在当前最近绑定所在作用域登记锁定标记（T10）。</summary>
    public void MarkLockedVariable(string name)
    {
        if (_scopes.Peek().TryGetBindingScope(name, out var bindingScope))
        {
            bindingScope.MarkLockedHere(name);
            return;
        }

        // 非局部绑定（全局变量）：函数体编译使用独立作用域链，标记放在编译单元级
        _lockedGlobals.Add(name);
    }

    /// <summary>最近绑定是否带锁定标记（T10）；局部组合同名遮蔽互不影响。</summary>
    public bool IsLockedVariable(string name)
    {
        return _scopes.Peek().TryGetBindingScope(name, out var bindingScope)
            ? bindingScope.IsLockedHere(name)
            : _lockedGlobals.Contains(name);
    }

    /// <summary>
    /// 在最近绑定所在作用域登记 `const` 只读标记。
    /// </summary>
    /// <remarks>
    /// `const` 跟着绑定走：函数里的声明登记在该函数自己的作用域，随作用域退出一起消失；
    /// 只有写到全局槽位的声明才登记到编译单元级集合，供其它函数拒绝写同名全局绑定。
    /// </remarks>
    public void MarkReadonly(string name)
    {
        if (_scopes.Peek().TryGetBindingScope(name, out var bindingScope))
        {
            bindingScope.MarkReadonlyHere(name);
            return;
        }

        if (IsGlobalVariable(name))
        {
            _readonlyGlobals.Add(name);
        }
    }

    /// <summary>最近绑定是否为 `const` 只读绑定；同名局部遮蔽全局时只看局部标记。</summary>
    public bool IsReadonlyName(string name)
    {
        if (_scopes.Peek().TryGetBindingScope(name, out var bindingScope))
        {
            return bindingScope.IsReadonlyHere(name);
        }

        // 闭包捕获来的外层 const：捕获集合按名快照，写回外层绑定时拒绝。
        if (_currentCapturedReadonlyNames.Contains(name))
        {
            return true;
        }

        // 函数体先于顶层语句编译：顶层 const 的只读标记由预分析（仅函数/类体之外）
        // 提前可见，与顶层 lock 标记的处理一致，避免顺序登记漏掉函数体里的写入。
        return IsGlobalVariable(name) &&
               (_readonlyGlobals.Contains(name) || Deletion.ReadonlyNames.Contains(name));
    }

} 
