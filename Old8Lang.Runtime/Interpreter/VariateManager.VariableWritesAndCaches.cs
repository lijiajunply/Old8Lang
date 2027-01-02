using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.TypeSystem;


namespace Old8Lang.Interpreter;

public partial class VariateManager
{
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
        SetResolvingShared(id, langValueType);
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

        if (IsConstTypeAnnotation(annotation))
        {
            var typePart = annotation.Length > "const".Length ? annotation["const".Length..].Trim() : "";
            return string.IsNullOrEmpty(typePart)
                ? annotation
                : "const " + FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(typePart, mapping);
        }

        return FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(annotation, mapping);
    }

    /// <summary>
    /// 记录局部变量的声明类型注解，并对同一调用帧内的无注解赋值做类型校验。
    /// </summary>
    /// <remarks>
    /// 与 VM 的局部类型守卫一致：带注解的赋值由调用方按注解校验后直接更新记录；
    /// 无注解赋值要求实际类型与声明注解兼容，否则抛 TYPE_ERROR。
    /// 全局作用域（索引 0）不做记录——VM 对全局变量同样不检查。
    /// </remarks>
    private LangValueType ApplyDeclaredLocalTypePolicy(int scopeIndex, LangId id, LangValueType langValueType)
    {
        var annotation = ResolveGenericAnnotation(id.AssumptionType);
        var hasAnnotation = !string.IsNullOrWhiteSpace(annotation);

        // 全局绑定（作用域 0）：声明注解持久化，后续无注解写入持续校验。
        // 函数体、闭包与异步体写全局时都经过这里（全局作用域按引用共享）。
        if (scopeIndex == 0)
        {
            if (hasAnnotation)
            {
                if (!IsConstTypeAnnotation(annotation!))
                    _declaredGlobalTypes[id.IdName] = annotation!.Trim();
                return langValueType;
            }

            if (_declaredGlobalTypes.TryGetValue(id.IdName, out var declaredGlobal))
            {
                return TypeChecker.ValidateAssignmentValue(declaredGlobal, langValueType, id.Position,
                    $"变量 '{id.IdName}'", $"变量 '{id.IdName}' 赋值类型不匹配");
            }

            return langValueType;
        }

        // 函数帧外（文件顶层的块作用域）同样按声明注解校验：VM 把这些绑定视为全局，
        // 统一守卫可以避免「顶层块内赋值不校验、函数内赋值校验」的跨模式差异。
        if (!_declaredLocalTypes.TryGetValue(ScopeTokens[scopeIndex], out var declaredTypes))
        {
            if (!hasAnnotation) return langValueType;
            declaredTypes = new Dictionary<string, (string Type, int Depth)>(StringComparer.Ordinal);
            _declaredLocalTypes[ScopeTokens[scopeIndex]] = declaredTypes;
        }

        if (hasAnnotation)
        {
            // const 由只读变量机制处理，不能当作可赋值的类型注解使用。
            if (!IsConstTypeAnnotation(annotation!))
                declaredTypes[id.IdName] = (annotation!.Trim(), RecursionDepth);
            return langValueType;
        }

        if (!declaredTypes.TryGetValue(id.IdName, out var declared)) return langValueType;

        // 闭包写回外层帧同样遵守外层声明注解（G1）：此前按递归深度跳过，
        // 会让捕获变量绕过 null 契约；写回的是同一绑定，校验依据不变。
        return TypeChecker.ValidateAssignmentValue(declared.Type, langValueType, id.Position,
            $"变量 '{id.IdName}'", $"变量 '{id.IdName}' 赋值类型不匹配");
    }

    private LangValueType SetCore(LangId id, LangValueType langValueType)
    {
        _functionCallCache?.Remove(id.IdName);
        var currentScopeIndex = Scopes.Count - 1;

        // 1. 首先检查当前作用域是否已存在此变量
        if (Scopes[currentScopeIndex].ContainsKey(id.IdName))
        {
            // 检查是否可以修改现有变量（只读检查）
            CheckCanModify(id.IdName, currentScopeIndex, id);
            langValueType = ApplyDeclaredLocalTypePolicy(currentScopeIndex, id, langValueType);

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

            return langValueType;
        }

        // 2. 如果当前作用域没有此变量，查找父作用域
        // 统一处理：无论是否在函数内部，都向上查找并修改父作用域变量
        for (var i = Scopes.Count - 2; i >= 0; i--) // 跳过当前作用域，从父作用域开始查找
        {
            if (!Scopes[i].ContainsKey(id.IdName)) continue;

            // 检查是否可以修改现有变量（只读检查）
            CheckCanModify(id.IdName, i, id);
            langValueType = ApplyDeclaredLocalTypePolicy(i, id, langValueType);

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

            return langValueType;
        }

        // 3. 如果都没有找到，在当前作用域创建新变量
        langValueType = ApplyDeclaredLocalTypePolicy(currentScopeIndex, id, langValueType);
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
        if (IsConstTypeAnnotation(ResolveGenericAnnotation(id.AssumptionType) ?? string.Empty))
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

        return langValueType;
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
            langValueType = ApplyDeclaredLocalTypePolicy(currentScopeIndex, id, langValueType);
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
        SharedBinding? linkedSetLocal = null;
        lock (_scopeLock)
        {
            var currentIndex = Scopes.Count - 1;
            if (TryGetLinkedBinding(id.IdName, out var binding) && binding.ScopeIndex == currentIndex)
                linkedSetLocal = binding;
        }

        if (linkedSetLocal is not null)
            langValueType = WriteSharedBinding(linkedSetLocal, id, langValueType);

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
    /// 在当前函数作用域顶部声明一个新的局部绑定（带有类型注解的局部声明不写穿到全局同名变量）。
    /// </summary>
    public void SetLocalDeclaration(LangId id, LangValueType langValueType)
    {
        if (id.IdName == "_") return;
        lock (_scopeLock)
        {
            _functionCallCache?.Remove(id.IdName);
            var currentScopeIndex = Scopes.Count - 1;
            if (_sharedBindings is not null &&
                _sharedBindings.TryGetValue(id.IdName, out var oldShared) &&
                oldShared.ScopeIndex == currentScopeIndex)
            {
                _sharedBindings.Remove(id.IdName);
            }
            if (Scopes[currentScopeIndex].ContainsKey(id.IdName))
                CheckCanModify(id.IdName, currentScopeIndex, id);
            langValueType = ApplyDeclaredLocalTypePolicy(currentScopeIndex, id, langValueType);
            EnsureScopeNotShared(currentScopeIndex);
            Scopes[currentScopeIndex][id.IdName] = langValueType;

            _lookupCache ??= new Dictionary<string, (int scopeIndex, LangValueType value)>();
            _lookupCache[id.IdName] = (currentScopeIndex, langValueType);
            _variableCache?.Set(id.IdName, langValueType, currentScopeIndex);

            if (IsConstTypeAnnotation(ResolveGenericAnnotation(id.AssumptionType) ?? string.Empty))
                MarkAsReadonly(id.IdName, currentScopeIndex);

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
                DropSharedBindingsAboveScope(Scopes.Count);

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
        // 跨模块共享变量必须读取提供方当前值，不能命中本管理器的旧快照缓存。
        if (_sharedBindings is not null && TryGetLinkedBinding(id.IdName, out var linkedBinding))
        {
            return EnsureNotDeleted(linkedBinding.Provider.GetSharedBindingValue(linkedBinding.ProviderName), id);
        }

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
            _variableCache?.Set(id.IdName, globalValue);
            Interpreter?.PerformanceMonitor?.RecordVariableLookup("global_cache", true);
            return EnsureNotDeleted(globalValue, id);
        }

        // 快速路径：检查简单缓存
        // ReSharper disable once InconsistentlySynchronizedField // 热路径读写按既有解释器单线程/volatile 约定处理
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
                // ReSharper disable once InconsistentlySynchronizedField // 热路径读写按既有解释器单线程/volatile 约定处理
                _lookupCache ??= new Dictionary<string, (int scopeIndex, LangValueType value)>();
                // ReSharper disable once InconsistentlySynchronizedField // 热路径读写按既有解释器单线程/volatile 约定处理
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

    /// <summary>按名称读取变量，但跳过指定作用域（用于求值循环外不变量，避免被子体局部绑定遮蔽）。</summary>
    public LangValueType? GetValueExcludingScope(LangId id, int excludedScopeIndex)
    {
        if (id.IdName == "_") return null;
        if (_sharedBindings is not null &&
            TryGetLinkedBinding(id.IdName, excludedScopeIndex, out var linkedBinding))
        {
            return linkedBinding.Provider.GetSharedBindingValue(linkedBinding.ProviderName);
        }

        for (var i = Scopes.Count - 1; i >= 0; i--)
        {
            if (i == excludedScopeIndex) continue;
            if (Scopes[i].TryGetValue(id.IdName, out var value))
                return EnsureNotDeleted(value, id);
        }

        return GetAny(id);
    }

    /// <summary>
    /// 读取路径的统一守卫：删除标记不可作为值返回。
    /// </summary>
}
