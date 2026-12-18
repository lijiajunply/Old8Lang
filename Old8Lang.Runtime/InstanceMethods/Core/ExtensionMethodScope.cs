using Old8Lang.AST;

using Old8Lang.AST.Expression;
using Old8Lang.Compiler.CodeGeneration;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// 会话级扩展方法作用域：脚本/模块通过 <c>extension</c> 声明的扩展方法按解释器会话隔离，
/// 不再写入进程级 <see cref="InstanceMethodRegistry.Instance"/>，避免跨脚本/跨测试污染。
/// </summary>
/// <remarks>
/// 一个 <see cref="Old8Lang.Interpreter.VariateManager"/> 根会话持有同一实例，
/// 克隆作用域与模块执行管理器按引用共享，因此导入模块声明的扩展对入口脚本可见，
/// 而同一进程内未导入该模块的其他脚本看不到。
/// </remarks>
public sealed class ExtensionMethodScope
{
    private readonly Dictionary<Type, Dictionary<string, InstanceMethodOverloadGroup>> _methodsByType = new();
    private readonly Dictionary<string, Dictionary<string, InstanceMethodOverloadGroup>> _methodsByClassName =
        new(StringComparer.Ordinal);
    private readonly HashSet<string> _importedSourceModules = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    /// <summary>标记一个官方源码模块已在本会话导入；首次标记返回 true。</summary>
    public bool TryMarkSourceModuleImported(string moduleName)
    {
        lock (_lock)
        {
            return _importedSourceModules.Add(moduleName);
        }
    }

    public void Register(IInstanceMethod method)
    {
        lock (_lock)
        {
            if (!_methodsByType.TryGetValue(method.TargetType, out var methodDict))
            {
                methodDict = new Dictionary<string, InstanceMethodOverloadGroup>(StringComparer.Ordinal);
                _methodsByType[method.TargetType] = methodDict;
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

    public void RegisterForClass(string className, IInstanceMethod method)
    {
        lock (_lock)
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

    public IInstanceMethod? ResolveMethod(Type instanceType, string methodName,
        List<LangExpression> parameters, LocalManager? local) =>
        ResolveMethod([instanceType], methodName, parameters, local);

    public IInstanceMethod? ResolveMethod(IReadOnlyList<Type> instanceTypes, string methodName,
        List<LangExpression> parameters, LocalManager? local)
    {
        List<InstanceMethodOverloadGroup> groups;
        lock (_lock)
        {
            groups = CollectGroupsUnlocked(instanceTypes, methodName);
        }

        foreach (var group in groups)
        {
            var extension = group.ResolveExtensionOverload(parameters, local);
            if (extension is not null)
                return extension;
        }

        return null;
    }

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

        List<InstanceMethodOverloadGroup> groups;
        lock (_lock)
        {
            groups = CollectGroupsUnlocked(instanceTypes, methodName);
        }

        Exception? firstNamedError = null;
        foreach (var group in groups)
        {
            foreach (var method in group.GetAllOverloads())
            {
                if (!method.IsExtensionMethod) continue;
                if (method.ParameterNames is not { Length: > 0 }) continue;

                List<LangExpression> ordered;
                try
                {
                    ordered = InstanceMethodArgumentBinder.Reorder(method, positional, named, position);
                }
                catch (Old8Lang.Error.Old8Exception ex)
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

        if (firstNamedError is not null) throw firstNamedError;
        orderedParameters = positional;
        return null;
    }

    public IInstanceMethod? ResolveClassMethod(string className, string methodName,
        List<LangExpression> parameters, LocalManager? local)
    {
        InstanceMethodOverloadGroup? group;
        lock (_lock)
        {
            group = _methodsByClassName.TryGetValue(className, out var methodDict) &&
                    methodDict.TryGetValue(methodName, out var found)
                ? found
                : null;
        }

        return group?.ResolveExtensionOverload(parameters, local);
    }

    public bool TryGetDeclaredMaxArgumentCount(IReadOnlyList<Type> instanceTypes, string methodName,
        out int maxArgumentCount)
    {
        maxArgumentCount = -1;
        List<InstanceMethodOverloadGroup> groups;
        lock (_lock)
        {
            groups = CollectGroupsUnlocked(instanceTypes, methodName);
        }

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
                    maxArgumentCount = method.MaxParameterCount;
            }
        }

        return maxArgumentCount >= 0;
    }

    public int UnregisterExtensionMethods(Type targetType)
    {
        lock (_lock)
        {
            if (!_methodsByType.TryGetValue(targetType, out var methodDict))
                return 0;

            var removed = 0;
            foreach (var methodName in methodDict.Keys.ToList())
            {
                var overloadGroup = methodDict[methodName];
                foreach (var extension in overloadGroup.GetAllOverloads().ToList())
                {
                    if (extension.IsExtensionMethod && overloadGroup.RemoveOverload(extension))
                        removed++;
                }

                if (overloadGroup.Count == 0)
                    methodDict.Remove(methodName);
            }

            if (methodDict.Count == 0)
                _methodsByType.Remove(targetType);
            return removed;
        }
    }

    public void UnregisterClass(string className)
    {
        lock (_lock)
        {
            _methodsByClassName.Remove(className);
        }
    }

    public void Clear()
    {
        lock (_lock)
        {
            _methodsByType.Clear();
            _methodsByClassName.Clear();
            _importedSourceModules.Clear();
        }
    }

    private List<InstanceMethodOverloadGroup> CollectGroupsUnlocked(
        IReadOnlyList<Type> instanceTypes, string methodName)
    {
        var groups = new List<InstanceMethodOverloadGroup>();
        var seen = new HashSet<InstanceMethodOverloadGroup>();

        foreach (var instanceType in instanceTypes)
        {
            if (_methodsByType.TryGetValue(instanceType, out var exactDict) &&
                exactDict.TryGetValue(methodName, out var exactGroup) &&
                seen.Add(exactGroup))
            {
                groups.Add(exactGroup);
            }

            foreach (var kvp in _methodsByType)
            {
                if (kvp.Key == instanceType || !kvp.Key.IsAssignableFrom(instanceType))
                    continue;

                if (kvp.Value.TryGetValue(methodName, out var inheritedGroup) && seen.Add(inheritedGroup))
                    groups.Add(inheritedGroup);
            }
        }

        return groups;
    }
}

/// <summary>
/// 内置实例方法 + 会话级扩展方法的统一解析入口：
/// 原生/内置方法始终优先，未命中时回退到当前会话作用域登记的扩展方法。
/// </summary>
public static class ScopedInstanceMethodResolver
{
    public static IInstanceMethod? ResolveMethod(ExtensionMethodScope? scope, Type instanceType,
        string methodName, List<LangExpression> parameters, LocalManager? local)
    {
        var native = InstanceMethodRegistry.Instance.ResolveMethod(instanceType, methodName, parameters, local);
        if (native is not null)
            return native;
        return scope?.ResolveMethod(instanceType, methodName, parameters, local);
    }

    public static IInstanceMethod? ResolveMethod(ExtensionMethodScope? scope, IReadOnlyList<Type> instanceTypes,
        string methodName, List<LangExpression> parameters, LocalManager? local)
    {
        var native = InstanceMethodRegistry.Instance.ResolveMethod(instanceTypes, methodName, parameters, local);
        if (native is not null)
            return native;
        return scope?.ResolveMethod(instanceTypes, methodName, parameters, local);
    }

    public static IInstanceMethod? ResolveMethodWithNamedArguments(ExtensionMethodScope? scope,
        IReadOnlyList<Type> instanceTypes, string methodName, List<LangExpression> positional,
        List<NamedArgument> named, LocalManager? local, SourcePosition position,
        out List<LangExpression> orderedParameters)
    {
        var native = InstanceMethodRegistry.Instance.ResolveMethodWithNamedArguments(instanceTypes, methodName,
            positional, named, local, position, out orderedParameters);
        if (native is not null || scope is null)
            return native;
        return scope.ResolveMethodWithNamedArguments(instanceTypes, methodName, positional, named, local,
            position, out orderedParameters);
    }

    public static bool TryGetDeclaredMaxArgumentCount(ExtensionMethodScope? scope,
        IReadOnlyList<Type> instanceTypes, string methodName, out int maxArgumentCount)
    {
        var hasNative = InstanceMethodRegistry.Instance.TryGetDeclaredMaxArgumentCount(instanceTypes, methodName,
            out maxArgumentCount);
        if (scope is not null && scope.TryGetDeclaredMaxArgumentCount(instanceTypes, methodName, out var extensionMax))
        {
            maxArgumentCount = Math.Max(maxArgumentCount, extensionMax);
            return true;
        }

        return hasNative;
    }
}
