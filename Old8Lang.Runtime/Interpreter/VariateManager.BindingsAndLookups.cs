using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;


namespace Old8Lang.Interpreter;

public partial class VariateManager
{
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
        var fallback = false;
        lock (_scopeLock)
        {
            var depth = FieldBindingScopeDepth;
            if (depth <= 0 || depth >= Scopes.Count)
            {
                fallback = true;
            }
            else
            {
                CheckCanModify(id.IdName, depth, id);
                EnsureScopeNotShared(depth);
                Scopes[depth][id.IdName] = langValueType;

                // 同名形参可能仍遮蔽字段帧，缓存必须按需重新解析最近绑定
                _lookupCache?.Remove(id.IdName);
                _variableCache?.Remove(id.IdName);
            }
        }

        if (fallback)
        {
            Set(id, langValueType);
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
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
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
            DslPlugins = DslPlugins,
            Extensions = Extensions,
            Path = Path,
            Interpreter = Interpreter,
            IsFunc = IsFunc,
            IsModuleScope = IsModuleScope,
            AsyncCallCancellationToken = AsyncCallCancellationToken,
            CurrentFunctionReturnType = CurrentFunctionReturnType,
            CurrentFunctionTypeArgumentMapping = CurrentFunctionTypeArgumentMapping,
            IsClass = IsClass,
            IsReturn = IsReturn,
            Result = Result,
            ParameterShadowedFields = ParameterShadowedFields,
            FieldBindingScopeDepth = FieldBindingScopeDepth,
            CurrentExecutingClassName = CurrentExecutingClassName,
            FieldsModifiedBySetFieldOverride = FieldsModifiedBySetFieldOverride,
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

            foreach (var (modulePath, provider) in LoadedModuleProviders)
            {
                newManager.LoadedModuleProviders[modulePath] = provider;
            }

            CopySharedBindingsTo(newManager, copiedScopeCount);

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

} 
