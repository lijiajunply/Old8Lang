using Old8Lang.AST;
using Old8Lang.Compiler.CodeGeneration;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// 实例方法重载组 - 管理同名实例方法的多个重载版本
/// </summary>
public class InstanceMethodOverloadGroup
{
    private readonly List<IInstanceMethod> _overloads = new();
    private readonly Lock _lock = new();

    /// <summary>
    /// 方法名称
    /// </summary>
    public string MethodName { get; }

    /// <summary>
    /// 目标类型
    /// </summary>
    public Type TargetType { get; }

    /// <summary>
    /// 重载数量
    /// </summary>
    public int Count
    {
        get
        {
            lock (_lock)
            {
                return _overloads.Count;
            }
        }
    }

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="methodName">方法名称</param>
    /// <param name="targetType">目标类型</param>
    public InstanceMethodOverloadGroup(string methodName, Type targetType)
    {
        MethodName = methodName;
        TargetType = targetType;
    }

    /// <summary>
    /// 添加重载
    /// </summary>
    /// <param name="method">要添加的方法</param>
    public void AddOverload(IInstanceMethod method)
    {
        lock (_lock)
        {
            // 检查是否已经添加过这个方法对象
            if (_overloads.Any(m => ReferenceEquals(m, method)))
            {
                return;
            }

            _overloads.Add(method);
        }
    }

    /// <summary>
    /// 按引用移除一个重载（用于测试用例级回收扩展方法）。
    /// </summary>
    /// <param name="method">要移除的方法</param>
    /// <returns>如果确实移除了返回 true</returns>
    public bool RemoveOverload(IInstanceMethod method)
    {
        lock (_lock)
        {
            var index = _overloads.FindIndex(m => ReferenceEquals(m, method));
            if (index < 0)
            {
                return false;
            }

            _overloads.RemoveAt(index);
            return true;
        }
    }

    /// <summary>
    /// 是否登记了非扩展（类型原生）重载。
    /// </summary>
    public bool HasNativeOverload
    {
        get
        {
            lock (_lock)
            {
                return _overloads.Any(m => !m.IsExtensionMethod);
            }
        }
    }

    /// <summary>
    /// 解析最匹配的重载
    /// </summary>
    /// <param name="parameters">参数表达式列表</param>
    /// <param name="local">局部变量管理器（可选）</param>
    /// <returns>最匹配的方法，如果没有匹配返回 null</returns>
    public IInstanceMethod? ResolveOverload(List<LangExpression> parameters, LocalManager? local)
    {
        lock (_lock)
        {
            // 【修复】优先查找内置方法，然后才是扩展方法
            // 这样可以防止扩展方法覆盖内置方法导致的栈溢出

            // 1. 首先尝试匹配内置方法
            var nativeMatch = ResolveNativeOverloadCore(parameters, local);
            if (nativeMatch != null)
            {
                return nativeMatch;
            }

            // 2. 如果没有匹配的内置方法，再尝试扩展方法
            return ResolveExtensionOverloadCore(parameters, local);
        }
    }

    /// <summary>
    /// 只在非扩展（原生）重载中解析。供注册表跨继承链做「原生优先」分派。
    /// </summary>
    public IInstanceMethod? ResolveNativeOverload(List<LangExpression> parameters, LocalManager? local)
    {
        lock (_lock)
        {
            return ResolveNativeOverloadCore(parameters, local);
        }
    }

    /// <summary>
    /// 只在扩展重载中解析。供注册表做「扩展兜底」分派。
    /// </summary>
    public IInstanceMethod? ResolveExtensionOverload(List<LangExpression> parameters, LocalManager? local)
    {
        lock (_lock)
        {
            return ResolveExtensionOverloadCore(parameters, local);
        }
    }

    /// <summary>
    /// 按实参个数只在非扩展（原生）重载中解析（VM 的实参已求值，没有表达式列表）。
    /// </summary>
    public IInstanceMethod? ResolveNativeOverload(int argumentCount)
    {
        lock (_lock)
        {
            return ResolveByArityCore(argumentCount, extensionsOnly: false);
        }
    }

    /// <summary>
    /// 按实参个数只在扩展重载中解析（VM 的实参已求值，没有表达式列表）。
    /// </summary>
    public IInstanceMethod? ResolveExtensionOverload(int argumentCount)
    {
        lock (_lock)
        {
            return ResolveByArityCore(argumentCount, extensionsOnly: true);
        }
    }

    private IInstanceMethod? ResolveNativeOverloadCore(List<LangExpression> parameters, LocalManager? local)
    {
        var nativeMethods = _overloads.Where(m => !m.IsExtensionMethod).ToList();
        return nativeMethods.Count == 0 ? null : ResolveFromCandidates(nativeMethods, parameters, local);
    }

    private IInstanceMethod? ResolveExtensionOverloadCore(List<LangExpression> parameters, LocalManager? local)
    {
        var extensionMethods = _overloads.Where(m => m.IsExtensionMethod).ToList();
        return extensionMethods.Count == 0 ? null : ResolveFromCandidates(extensionMethods, parameters, local);
    }

    private IInstanceMethod? ResolveByArityCore(int argumentCount, bool extensionsOnly)
    {
        var candidates = _overloads
            .Where(m => m.IsExtensionMethod == extensionsOnly)
            .Where(m => argumentCount >= m.MinParameterCount &&
                        (m.MaxParameterCount == -1 || argumentCount <= m.MaxParameterCount))
            .ToList();

        return candidates.Count == 0 ? null : candidates[0];
    }

    /// <summary>
    /// 从候选方法列表中解析最匹配的方法
    /// </summary>
    private IInstanceMethod? ResolveFromCandidates(
        List<IInstanceMethod> candidates,
        List<LangExpression> parameters,
        LocalManager? local)
    {
        // 如果只有一个候选，直接返回
        if (candidates.Count == 1)
        {
            var singleCandidate = candidates[0];
            return singleCandidate.CanAccept(parameters, local) ? singleCandidate : null;
        }

        // 计算每个候选的匹配分数
        var scoredCandidates = new List<(IInstanceMethod Method, int Score)>();

        foreach (var candidate in candidates)
        {
            var score = candidate.CalculateMatchScore(parameters, local);
            if (score >= 0)
            {
                scoredCandidates.Add((candidate, score));
            }
        }

        // 如果没有匹配的候选
        if (scoredCandidates.Count == 0)
        {
            return null;
        }

        // 选择分数最高的候选
        var bestMatch = scoredCandidates.OrderByDescending(c => c.Score).First();
        return bestMatch.Method;
    }

    /// <summary>
    /// 获取所有重载的签名信息（用于 IDE）
    /// </summary>
    /// <returns>签名信息列表</returns>
    public List<MethodSignatureInfo> GetAllSignatures()
    {
        lock (_lock)
        {
            var signatures = new List<MethodSignatureInfo>();

            foreach (var overload in _overloads)
            {
                var parameters = new List<ParameterSignatureInfo>();

                // 构建参数信息
                if (overload.ParameterNames != null && overload.ParameterTypes != null)
                {
                    for (int i = 0; i < overload.ParameterNames.Length; i++)
                    {
                        var paramName = overload.ParameterNames[i];
                        var paramType = i < overload.ParameterTypes.Length ? overload.ParameterTypes[i] : null;
                        var isOptional = i >= overload.MinParameterCount;

                        parameters.Add(new ParameterSignatureInfo
                        {
                            Name = paramName,
                            TypeName = paramType?.Name ?? "any",
                            IsOptional = isOptional
                        });
                    }
                }
                else
                {
                    // 如果没有参数名称，使用默认名称
                    var paramCount = overload.MaxParameterCount != -1
                        ? overload.MaxParameterCount
                        : overload.MinParameterCount;

                    for (int i = 0; i < paramCount; i++)
                    {
                        var isOptional = i >= overload.MinParameterCount;
                        parameters.Add(new ParameterSignatureInfo
                        {
                            Name = $"arg{i}",
                            TypeName = "any",
                            IsOptional = isOptional
                        });
                    }
                }

                // 构建签名字符串
                var paramSignatures = parameters.Select(p =>
                {
                    var optional = p.IsOptional ? "?" : "";
                    return $"{p.Name}{optional}: {p.TypeName}";
                });

                var returnTypeName = overload.DeclaredReturnType?.Name ?? "any";
                var signature = $"{MethodName}({string.Join(", ", paramSignatures)}) -> {returnTypeName}";

                signatures.Add(new MethodSignatureInfo
                {
                    Name = MethodName,
                    Signature = signature,
                    Documentation = overload.Documentation,
                    Parameters = parameters,
                    ReturnTypeName = returnTypeName
                });
            }

            return signatures;
        }
    }

    /// <summary>
    /// 获取所有重载
    /// </summary>
    /// <returns>重载列表</returns>
    public List<IInstanceMethod> GetAllOverloads()
    {
        lock (_lock)
        {
            return _overloads.ToList();
        }
    }
}

/// <summary>
/// 方法签名信息
/// </summary>
public class MethodSignatureInfo
{
    /// <summary>
    /// 方法名称
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// 完整签名字符串
    /// </summary>
    public required string Signature { get; init; }

    /// <summary>
    /// 方法文档
    /// </summary>
    public string? Documentation { get; init; }

    /// <summary>
    /// 参数列表
    /// </summary>
    public required List<ParameterSignatureInfo> Parameters { get; init; }

    /// <summary>
    /// 返回类型名称
    /// </summary>
    public string? ReturnTypeName { get; init; }
}

/// <summary>
/// 参数签名信息
/// </summary>
public class ParameterSignatureInfo
{
    /// <summary>
    /// 参数名称
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// 参数类型名称
    /// </summary>
    public required string TypeName { get; init; }

    /// <summary>
    /// 是否可选
    /// </summary>
    public bool IsOptional { get; init; }

    /// <summary>
    /// 参数文档
    /// </summary>
    public string? Documentation { get; init; }
}
