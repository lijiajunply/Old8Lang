using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;

namespace Old8Lang.Interpreter;

public partial class VariateManager
{
    /// <summary>跨模块共享的变量绑定：读取/写入转发到提供方模块的同一存储（CMD-091）。</summary>
    internal sealed record SharedBinding(int ScopeIndex, VariateManager Provider, string ProviderName);

    private Dictionary<string, SharedBinding>? _sharedBindings;

    /// <summary>
    /// 把当前作用域中的名字登记为提供方模块变量的共享别名。
    /// </summary>
    internal void LinkSharedBinding(string localName, VariateManager provider, string providerName)
    {
        lock (_scopeLock)
        {
            var scopeIndex = Scopes.Count - 1;
            _sharedBindings ??= new Dictionary<string, SharedBinding>(StringComparer.Ordinal);
            _sharedBindings[localName] = new SharedBinding(scopeIndex, provider, providerName);
            _lookupCache?.Remove(localName);
            _variableCache?.Remove(localName);
            _globalVariableCache?.Remove(localName);
            _functionCallCache?.Remove(localName);
        }
    }

    private bool TryGetLinkedBinding(string name, out SharedBinding binding) =>
        TryGetLinkedBinding(name, -1, out binding);

    private bool TryGetLinkedBinding(string name, int excludedScopeIndex, out SharedBinding binding)
    {
        binding = null!;
        if (_sharedBindings is null || !_sharedBindings.TryGetValue(name, out var candidate))
        {
            return false;
        }

        if (candidate.ScopeIndex == excludedScopeIndex)
        {
            return false;
        }

        var depth = FindNearestScopeIndex(name, excludedScopeIndex);
        if (depth == candidate.ScopeIndex ||
            (depth < 0 && candidate.ScopeIndex >= 0 && candidate.ScopeIndex < Scopes.Count))
        {
            binding = candidate;
            return true;
        }

        return false;
    }

    private int FindNearestScopeIndex(string name, int excludedScopeIndex = -1)
    {
        for (var i = Scopes.Count - 1; i >= 0; i--)
        {
            if (i == excludedScopeIndex)
            {
                continue;
            }

            if (Scopes[i].ContainsKey(name))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>绕过本管理器缓存，沿共享绑定链读取提供方当前值。</summary>
    internal LangValueType? GetSharedBindingValue(string name)
    {
        SharedBinding? linked = null;
        lock (_scopeLock)
        {
            if (TryGetLinkedBinding(name, out var binding))
            {
                linked = binding;
            }
            else
            {
                for (var i = Scopes.Count - 1; i >= 0; i--)
                {
                    if (!Scopes[i].TryGetValue(name, out var value))
                    {
                        continue;
                    }

                    if (DeletedLangValue.IsDeleted(value))
                    {
                        throw new VariableDeletedError(new LangId(name), name);
                    }

                    return value;
                }
            }
        }

        if (linked is not null)
            return linked.Provider.GetSharedBindingValue(linked.ProviderName);

        return GetAny(new LangId(name));
    }

    /// <summary>
    /// 写入变量；若绑定为跨模块共享变量，则在释放本管理器锁后转发给提供方，
    /// 避免持有双方锁形成 AB-BA 死锁。
    /// </summary>
    private LangValueType SetResolvingShared(LangId id, LangValueType value)
    {
        SharedBinding? linked = null;
        lock (_scopeLock)
        {
            if (TryGetLinkedBinding(id.IdName, out var binding))
                linked = binding;
        }

        if (linked is null)
        {
            lock (_scopeLock)
            {
                return SetCore(id, value);
            }
        }

        var linkedScopeIndex = linked.ScopeIndex;
        if (linkedScopeIndex >= 0 && linkedScopeIndex < Scopes.Count)
        {
            lock (_scopeLock)
            {
                CheckCanModify(id.IdName, linkedScopeIndex, id);
            }
        }

        var converted = WriteSharedBinding(linked, id, value);
        if (linkedScopeIndex >= 0 && linkedScopeIndex < Scopes.Count)
        {
            lock (_scopeLock)
            {
                if (linkedScopeIndex < Scopes.Count)
                {
                    EnsureScopeNotShared(linkedScopeIndex);
                    Scopes[linkedScopeIndex][id.IdName] = converted;
                    _lookupCache ??= new Dictionary<string, (int scopeIndex, LangValueType value)>();
                    _lookupCache[id.IdName] = (linkedScopeIndex, converted);
                    _variableCache?.Set(id.IdName, converted, linkedScopeIndex);
                    if (linkedScopeIndex == 0 && _globalVariableCache != null)
                    {
                        _globalVariableCache[id.IdName] = converted;
                    }
                }
            }
        }

        return converted;
    }

    private LangValueType WriteSharedBinding(SharedBinding binding, LangId id, LangValueType value)
    {
        var targetId = new LangId(binding.ProviderName, id.AssumptionType, position: id.Position);
        return binding.Provider.SetResolvingShared(targetId, value);
    }

    private void CopySharedBindingsTo(VariateManager target, int copiedScopeCount)
    {
        if (_sharedBindings is null || _sharedBindings.Count == 0)
        {
            return;
        }

        target._sharedBindings = new Dictionary<string, SharedBinding>(StringComparer.Ordinal);
        foreach (var (name, binding) in _sharedBindings)
        {
            if (binding.ScopeIndex < copiedScopeCount)
            {
                target._sharedBindings[name] = binding;
            }
        }
    }

    private void DropSharedBindingsAboveScope(int scopeCount)
    {
        if (_sharedBindings is null || _sharedBindings.Count == 0)
        {
            return;
        }

        List<string>? remove = null;
        foreach (var (name, binding) in _sharedBindings)
        {
            if (binding.ScopeIndex >= scopeCount)
            {
                (remove ??= []).Add(name);
            }
        }

        if (remove is null)
        {
            return;
        }

        foreach (var name in remove)
        {
            _sharedBindings.Remove(name);
        }
    }
}
