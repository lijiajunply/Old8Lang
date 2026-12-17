using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// 实例方法注册器 - 单例模式，管理所有实例方法的注册和查找
/// </summary>
public sealed class InstanceMethodRegistry
{
    private static readonly Lazy<InstanceMethodRegistry> _instance =
        new(() => new InstanceMethodRegistry());

    /// <summary>
    /// 获取单例实例
    /// </summary>
    public static InstanceMethodRegistry Instance => _instance.Value;

    /// <summary>
    /// 按类型组织的方法映射：Type -> (MethodName -> InstanceMethodOverloadGroup)
    /// 方法名称区分大小写（Ordinal）
    /// </summary>
    private readonly Dictionary<Type, Dictionary<string, InstanceMethodOverloadGroup>> _methodsByType = new();

    /// <summary>
    /// 用户类扩展方法：类名 -> (方法名 -> 重载组)。
    /// </summary>
    /// <remarks>
    /// 解释器（AnyLangValue）、IL（LangObject 子类）与虚拟机（BytecodeObjectInstance）的
    /// 用户类实例没有共同的 CLR 基类型可供注册，因此按语言类名登记，由各后端在
    /// 「类自身没有同名方法」时回退到这里查找。
    /// </remarks>
    private readonly Dictionary<string, Dictionary<string, InstanceMethodOverloadGroup>> _methodsByClassName =
        new(StringComparer.Ordinal);

    /// <summary>
    /// 注册锁，确保线程安全
    /// </summary>
    private readonly Lock _registerLock = new();

    /// <summary>
    /// 私有构造函数，防止外部实例化
    /// </summary>
    private InstanceMethodRegistry()
    {
        // 延迟注册，在首次使用时自动注册所有内置方法
    }

    /// <summary>
    /// 注册一个实例方法
    /// </summary>
    /// <param name="method">要注册的方法</param>
    public void Register(IInstanceMethod method)
    {
        lock (_registerLock)
        {
            // 获取或创建该类型的方法字典
            if (!_methodsByType.TryGetValue(method.TargetType, out var methodDict))
            {
                // 【修复】使用大小写敏感的字符串比较器，避免 toStr 和 ToStr 冲突
                methodDict = new Dictionary<string, InstanceMethodOverloadGroup>(StringComparer.Ordinal);
                _methodsByType[method.TargetType] = methodDict;
            }

            // 为每个别名注册方法
            foreach (var name in method.Names)
            {
                // 获取或创建重载组
                if (!methodDict.TryGetValue(name, out var overloadGroup))
                {
                    overloadGroup = new InstanceMethodOverloadGroup(name, method.TargetType);
                    methodDict[name] = overloadGroup;
                }

                // 添加到重载组
                overloadGroup.AddOverload(method);
            }
        }
    }

    /// <summary>
    /// 注册一个用户类扩展方法（按语言类名登记，不进入按 CLR 类型索引的表）。
    /// </summary>
    /// <param name="className">扩展目标用户类名</param>
    /// <param name="method">要注册的方法</param>
    public void RegisterForClass(string className, IInstanceMethod method)
    {
        lock (_registerLock)
        {
            if (!_methodsByClassName.TryGetValue(className, out var methodDict))
            {
                methodDict = new Dictionary<string, InstanceMethodOverloadGroup>(StringComparer.Ordinal);
                _methodsByClassName[className] = methodDict;
            }

            foreach (var name in method.Names)
            {
                if (!methodDict.TryGetValue(name, out var overloadGroup))
                {
                    overloadGroup = new InstanceMethodOverloadGroup(name, method.TargetType);
                    methodDict[name] = overloadGroup;
                }

                overloadGroup.AddOverload(method);
            }
        }
    }

    /// <summary>
    /// 按用户类名查找扩展方法重载组。
    /// </summary>
    /// <param name="className">用户类名</param>
    /// <param name="methodName">方法名称</param>
    /// <returns>找到的重载组，如果不存在返回 null</returns>
    public InstanceMethodOverloadGroup? GetClassOverloadGroup(string className, string methodName)
    {
        lock (_registerLock)
        {
            return _methodsByClassName.TryGetValue(className, out var methodDict) &&
                   methodDict.TryGetValue(methodName, out var overloadGroup)
                ? overloadGroup
                : null;
        }
    }

    /// <summary>
    /// 按用户类名解析扩展方法重载。
    /// </summary>
    /// <param name="className">用户类名</param>
    /// <param name="methodName">方法名称</param>
    /// <param name="parameters">参数表达式列表</param>
    /// <param name="local">局部变量管理器（可选）</param>
    /// <returns>最匹配的方法，如果没有匹配返回 null</returns>
    public IInstanceMethod? ResolveClassMethod(string className, string methodName,
        List<LangExpression> parameters, LocalManager? local)
    {
        return GetClassOverloadGroup(className, methodName)?.ResolveOverload(parameters, local);
    }

    /// <summary>
    /// 注销指定用户类的全部扩展方法（主要用于测试隔离）。
    /// </summary>
    /// <param name="className">用户类名</param>
    public void UnregisterClass(string className)
    {
        lock (_registerLock)
        {
            _methodsByClassName.Remove(className);
        }
    }

    /// <summary>
    /// 批量注册多个实例方法
    /// </summary>
    /// <param name="methods">要注册的方法列表</param>
    public void RegisterRange(params IInstanceMethod[] methods)
    {
        foreach (var method in methods)
        {
            Register(method);
        }
    }

    /// <summary>
    /// 查找实例方法（支持继承查找）- 向后兼容方法，返回第一个重载
    /// </summary>
    /// <param name="instanceType">实例类型</param>
    /// <param name="methodName">方法名称</param>
    /// <returns>找到的方法，如果不存在返回 null</returns>
    public IInstanceMethod? TryGetMethod(Type instanceType, string methodName)
    {
        var overloadGroup = GetOverloadGroup(instanceType, methodName);
        return overloadGroup?.GetAllOverloads().FirstOrDefault();
    }

    /// <summary>
    /// 获取重载组（支持继承查找）
    /// </summary>
    /// <param name="instanceType">实例类型</param>
    /// <param name="methodName">方法名称</param>
    /// <returns>找到的重载组，如果不存在返回 null</returns>
    public InstanceMethodOverloadGroup? GetOverloadGroup(Type instanceType, string methodName)
    {
        lock (_registerLock)
        {
            // 1. 首先尝试精确匹配
            if (_methodsByType.TryGetValue(instanceType, out var methodDict))
            {
                if (methodDict.TryGetValue(methodName, out var overloadGroup))
                {
                    return overloadGroup;
                }
            }

            // 2. 尝试查找基类和接口的方法
            foreach (var kvp in _methodsByType)
            {
                var registeredType = kvp.Key;

                // 检查 instanceType 是否是 registeredType 的子类或实现
                if (registeredType.IsAssignableFrom(instanceType))
                {
                    if (kvp.Value.TryGetValue(methodName, out var overloadGroup))
                    {
                        return overloadGroup;
                    }
                }
            }

            return null;
        }
    }

    /// <summary>
    /// 解析最匹配的重载
    /// </summary>
    /// <param name="instanceType">实例类型</param>
    /// <param name="methodName">方法名称</param>
    /// <param name="parameters">参数表达式列表</param>
    /// <param name="local">局部变量管理器（可选）</param>
    /// <returns>最匹配的方法，如果没有匹配返回 null</returns>
    /// <remarks>
    /// 按 Grammar §5.6 的优先级：类型本身定义的方法（含继承来的内置原生方法）优先，
    /// 未命中时再回退到扩展方法。扩展方法可能登记在更具体的子类型上，
    /// 因此不能只取「精确类型」那一个重载组。
    /// </remarks>
    public IInstanceMethod? ResolveMethod(Type instanceType, string methodName,
        List<LangExpression> parameters, LocalManager? local)
    {
        return ResolveMethod([instanceType], methodName, parameters, local);
    }

    /// <summary>
    /// 在多个候选接收者类型上按「原生优先、扩展兜底」解析实例方法。
    /// </summary>
    /// <remarks>
    /// 虚拟机需要在原生 CLR 类型（如 <c>string</c>）与其语言等价类型（如
    /// <see cref="StringLangValue"/>）之间查找：原生方法可能只登记在等价类型上，
    /// 扩展方法则可能登记在任一类型上，二者必须放在同一次优先级比较里。
    /// </remarks>
    public IInstanceMethod? ResolveMethod(IReadOnlyList<Type> instanceTypes, string methodName,
        List<LangExpression> parameters, LocalManager? local)
    {
        lock (_registerLock)
        {
            var groups = CollectOverloadGroupsUnlocked(instanceTypes, methodName);

            // 1. 原生方法（类型本身定义的方法）优先
            foreach (var group in groups)
            {
                var native = group.ResolveNativeOverload(parameters, local);
                if (native is not null)
                {
                    return native;
                }
            }

            // 2. 未命中再回退扩展方法
            foreach (var group in groups)
            {
                var extension = group.ResolveExtensionOverload(parameters, local);
                if (extension is not null)
                {
                    return extension;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// 解析带命名参数的实例方法调用，并返回按声明形参顺序重排后的实参列表。
    /// 只对声明了 <see cref="IInstanceMethod.ParameterNames"/> 的方法开放；
    /// 未知名称、重复提供或缺少必需参数按参数错误上报。
    /// </summary>
    public IInstanceMethod? ResolveMethodWithNamedArguments(
        IReadOnlyList<Type> instanceTypes,
        string methodName,
        List<LangExpression> positional,
        List<NamedArgument> named,
        LocalManager? local,
        SourcePosition position,
        out List<LangExpression> orderedParameters)
    {
        if (named.Count == 0)
        {
            orderedParameters = positional;
            return ResolveMethod(instanceTypes, methodName, positional, local);
        }

        lock (_registerLock)
        {
            var groups = CollectOverloadGroupsUnlocked(instanceTypes, methodName);
            Exception? firstNamedError = null;

            for (var pass = 0; pass < 2; pass++)
            {
                var extensions = pass == 1;
                foreach (var group in groups)
                {
                    foreach (var method in group.GetAllOverloads())
                    {
                        if (method.IsExtensionMethod != extensions) continue;
                        if (method.ParameterNames is not { Length: > 0 }) continue;

                        List<LangExpression> ordered;
                        try
                        {
                            ordered = InstanceMethodArgumentBinder.Reorder(method, positional, named, position);
                        }
                        catch (Old8Exception ex)
                        {
                            firstNamedError ??= ex;
                            continue;
                        }

                        if (method.CanAccept(ordered, local))
                        {
                            orderedParameters = ordered;
                            return method;
                        }
                    }
                }
            }

            if (firstNamedError is not null) throw firstNamedError;
            orderedParameters = positional;
            return null;
        }
    }

    /// <summary>
    /// 按实参个数解析实例方法（实参已求值、没有表达式列表的场景，如虚拟机）。
    /// </summary>
    /// <param name="instanceTypes">候选接收者类型，按优先级排列</param>
    /// <param name="methodName">方法名称</param>
    /// <param name="argumentCount">实参个数</param>
    /// <param name="includeExtensions">
    /// 是否允许扩展方法兜底；虚拟机只使用自己字节码文件登记的扩展，
    /// 传 <c>false</c> 可避免同进程其他运行残留的全局扩展包装器被误用。
    /// </param>
    public IInstanceMethod? ResolveMethodByArity(IReadOnlyList<Type> instanceTypes, string methodName,
        int argumentCount, bool includeExtensions)
    {
        lock (_registerLock)
        {
            var groups = CollectOverloadGroupsUnlocked(instanceTypes, methodName);

            foreach (var group in groups)
            {
                var native = group.ResolveNativeOverload(argumentCount);
                if (native is not null)
                {
                    return native;
                }
            }

            if (!includeExtensions)
            {
                return null;
            }

            foreach (var group in groups)
            {
                var extension = group.ResolveExtensionOverload(argumentCount);
                if (extension is not null)
                {
                    return extension;
                }
            }

            return null;
        }
    }

    /// <summary>
    /// 查询同名实例方法（内置 + 扩展）声明的实参个数上限。
    /// </summary>
    /// <remarks>
    /// IL/VM 在实例方法注册表解析不到重载时，会回落到 CLR 反射按名调用；
    /// CLR 可能恰好存在同名但语言层未声明的重载（如 <c>int.ToString(string)</c>），
    /// 直接调用会让多余实参被接受。后端应在回落前用本方法按语言声明的形参拒绝。
    /// </remarks>
    /// <param name="instanceTypes">候选接收者类型，按优先级排列</param>
    /// <param name="methodName">方法名称</param>
    /// <param name="maxArgumentCount">
    /// 语言层声明的最大实参个数；存在不定长重载时为 <see cref="int.MaxValue"/>。
    /// </param>
    /// <returns>注册表里存在同名实例方法时返回 true。</returns>
    public bool TryGetDeclaredMaxArgumentCount(IReadOnlyList<Type> instanceTypes, string methodName,
        out int maxArgumentCount)
    {
        maxArgumentCount = -1;

        lock (_registerLock)
        {
            var groups = CollectOverloadGroupsUnlocked(instanceTypes, methodName);

            foreach (var group in groups)
            {
                foreach (var method in group.GetAllOverloads())
                {
                    if (method.MaxParameterCount == -1)
                    {
                        maxArgumentCount = int.MaxValue;
                        return true;
                    }

                    if (method.MaxParameterCount > maxArgumentCount)
                    {
                        maxArgumentCount = method.MaxParameterCount;
                    }
                }
            }

            return maxArgumentCount >= 0;
        }
    }

    /// <summary>
    /// 收集所有适用于给定接收者类型的重载组：精确类型优先，然后是可用于该类型的已注册基类/接口。
    /// 调用方必须持有 <see cref="_registerLock"/>。
    /// </summary>
    private List<InstanceMethodOverloadGroup> CollectOverloadGroupsUnlocked(
        IReadOnlyList<Type> instanceTypes, string methodName)
    {
        var groups = new List<InstanceMethodOverloadGroup>();
        var seen = new HashSet<InstanceMethodOverloadGroup>();

        foreach (var instanceType in instanceTypes)
        {
            // 1. 精确匹配优先（例如扩展方法登记在 StringLangValue 上）
            if (_methodsByType.TryGetValue(instanceType, out var exactDict) &&
                exactDict.TryGetValue(methodName, out var exactGroup) &&
                seen.Add(exactGroup))
            {
                groups.Add(exactGroup);
            }

            // 2. 再沿继承/接口链查找（内置原生方法多登记在 LangValueType 等基类上）
            foreach (var kvp in _methodsByType)
            {
                if (kvp.Key == instanceType || !kvp.Key.IsAssignableFrom(instanceType))
                {
                    continue;
                }

                if (kvp.Value.TryGetValue(methodName, out var inheritedGroup) && seen.Add(inheritedGroup))
                {
                    groups.Add(inheritedGroup);
                }
            }
        }

        return groups;
    }

    /// <summary>
    /// 检查是否存在指定类型和名称的实例方法
    /// </summary>
    /// <param name="instanceType">实例类型</param>
    /// <param name="methodName">方法名称</param>
    /// <returns>如果存在返回 true，否则返回 false</returns>
    public bool HasMethod(Type instanceType, string methodName)
    {
        return TryGetMethod(instanceType, methodName) != null;
    }

    /// <summary>
    /// 获取指定类型的所有方法名称
    /// </summary>
    /// <param name="instanceType">实例类型</param>
    /// <returns>方法名称列表</returns>
    public IEnumerable<string> GetMethodNames(Type instanceType)
    {
        lock (_registerLock)
        {
            // 【修复】使用大小写敏感的字符串比较器
            var methodNames = new HashSet<string>(StringComparer.Ordinal);

            // 收集所有适用于该类型的方法名称
            foreach (var kvp in _methodsByType)
            {
                var registeredType = kvp.Key;

                if (registeredType.IsAssignableFrom(instanceType))
                {
                    foreach (var methodName in kvp.Value.Keys)
                    {
                        methodNames.Add(methodName);
                    }
                }
            }

            return methodNames;
        }
    }

    /// <summary>
    /// 获取所有已注册的类型
    /// </summary>
    /// <returns>类型列表</returns>
    public IEnumerable<Type> GetRegisteredTypes()
    {
        lock (_registerLock)
        {
            return _methodsByType.Keys.ToList();
        }
    }

    /// <summary>
    /// 清空所有注册的方法（主要用于测试）
    /// </summary>
    public void Clear()
    {
        lock (_registerLock)
        {
            _methodsByType.Clear();
            _methodsByClassName.Clear();
        }
    }

    /// <summary>
    /// 注销指定类型和名称的方法
    /// </summary>
    /// <param name="instanceType">实例类型</param>
    /// <param name="methodName">方法名称</param>
    /// <returns>如果成功注销返回 true，否则返回 false</returns>
    public bool Unregister(Type instanceType, string methodName)
    {
        lock (_registerLock)
        {
            if (!_methodsByType.TryGetValue(instanceType, out var methodDict))
            {
                return false;
            }

            if (!methodDict.ContainsKey(methodName))
            {
                return false;
            }

            // 移除重载组
            methodDict.Remove(methodName);

            // 如果该类型没有方法了，移除类型条目
            if (methodDict.Count == 0)
            {
                _methodsByType.Remove(instanceType);
            }

            return true;
        }
    }

    /// <summary>
    /// 注销指定目标类型下由扩展声明注册的方法，返回移除的重载数量。
    /// </summary>
    /// <remarks>
    /// 扩展声明是进程级全局状态（<c>extension string { ... }</c> 会写进本单例），
    /// 同一进程里先后执行的多段脚本会互相影响。测试用例用本方法在收尾时只回收
    /// 扩展方法，保留内置原生方法，避免使用 <see cref="Clear"/> 把整个内置表清空。
    /// </remarks>
    /// <param name="targetType">扩展的目标类型（如 <see cref="StringLangValue"/>）</param>
    /// <returns>实际移除的扩展方法重载数量</returns>
    public int UnregisterExtensionMethods(Type targetType)
    {
        lock (_registerLock)
        {
            if (!_methodsByType.TryGetValue(targetType, out var methodDict))
            {
                return 0;
            }

            var removed = 0;
            foreach (var methodName in methodDict.Keys.ToList())
            {
                var overloadGroup = methodDict[methodName];
                var extensions = overloadGroup.GetAllOverloads()
                    .Where(method => method.IsExtensionMethod)
                    .ToList();

                foreach (var extension in extensions)
                {
                    if (overloadGroup.RemoveOverload(extension))
                    {
                        removed++;
                    }
                }

                if (overloadGroup.Count == 0)
                {
                    methodDict.Remove(methodName);
                }
            }

            if (methodDict.Count == 0)
            {
                _methodsByType.Remove(targetType);
            }

            return removed;
        }
    }

    /// <summary>
    /// 注销指定目标类型和名称的扩展方法，返回是否移除了至少一个重载。
    /// </summary>
    /// <param name="targetType">扩展的目标类型</param>
    /// <param name="methodName">扩展方法名</param>
    public bool UnregisterExtensionMethod(Type targetType, string methodName)
    {
        lock (_registerLock)
        {
            if (!_methodsByType.TryGetValue(targetType, out var methodDict) ||
                !methodDict.TryGetValue(methodName, out var overloadGroup))
            {
                return false;
            }

            var removed = false;
            foreach (var extension in overloadGroup.GetAllOverloads().Where(m => m.IsExtensionMethod).ToList())
            {
                removed |= overloadGroup.RemoveOverload(extension);
            }

            if (overloadGroup.Count == 0)
            {
                methodDict.Remove(methodName);
            }

            if (methodDict.Count == 0)
            {
                _methodsByType.Remove(targetType);
            }

            return removed;
        }
    }

    /// <summary>
    /// 获取注册的方法总数（去重后）
    /// </summary>
    /// <returns>方法总数</returns>
    public int GetMethodCount()
    {
        lock (_registerLock)
        {
            var uniqueMethods = new HashSet<IInstanceMethod>();
            foreach (var methodDict in _methodsByType.Values)
            {
                foreach (var overloadGroup in methodDict.Values)
                {
                    foreach (var method in overloadGroup.GetAllOverloads())
                    {
                        uniqueMethods.Add(method);
                    }
                }
            }
            return uniqueMethods.Count;
        }
    }
}
