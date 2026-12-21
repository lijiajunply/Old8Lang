using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.Value;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.LanguageServer.Services;

/// <summary>Partial implementation split from TypeResolver.</summary>
public static partial class TypeResolver
{

    private static string? ResolveCallableReturnOrClassName(
        string name,
        SymbolScope? scope,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex,
        string? preferredUri)
    {
        var sym = ResolveIdentifier(name, scope, localSymbols, workspaceIndex, preferredUri);
        if (sym != null)
        {
            if (sym.Kind is SymbolKind.Class or SymbolKind.Interface or SymbolKind.Enum)
            {
                return sym.Name;
            }

            if (sym.Kind is SymbolKind.Function or SymbolKind.Method)
            {
                return ExtractRawReturnType(sym.Type);
            }
        }

        // 未在符号表中找到且首字母大写时，保留类构造推断约定（如尚未定义的类 User()）
        if (!string.IsNullOrEmpty(name) && char.IsUpper(name[0]))
        {
            return name;
        }

        return null;
    }

    private static SymbolInfo? ResolveIdentifier(
        string name,
        SymbolScope? scope,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex,
        string? preferredUri)
    {
        var fromScope = scope?.Resolve(name);
        if (fromScope != null)
        {
            return fromScope;
        }

        if (localSymbols != null && localSymbols.TryGetValue(name, out var local))
        {
            return local;
        }

        if (workspaceIndex != null &&
            workspaceIndex.TryResolveSymbol(name, preferredUri, out var wsSymbol, out _) &&
            wsSymbol != null)
        {
            return wsSymbol;
        }

        return BuiltInErrorSupport.TryGetTypeSymbol(name);
    }

    private static void CollectMembersRecursive(
        SymbolInfo typeSymbol,
        bool isDirectType,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex,
        string? preferredUri,
        bool staticOnly,
        MemberAccessLevel? maxAccessLevel,
        HashSet<string> seenMembers,
        HashSet<string> visitedTypes,
        List<SymbolInfo> output)
    {
        if (!visitedTypes.Add(typeSymbol.Name))
        {
            return;
        }

        foreach (var member in typeSymbol.Members.Values)
        {
            if (staticOnly && !member.IsStatic && member.Kind != SymbolKind.EnumMember)
            {
                continue;
            }

            if (maxAccessLevel.HasValue &&
                !IsMemberAccessible(member.AccessModifier, maxAccessLevel.Value, isInherited: !isDirectType))
            {
                continue;
            }

            if (seenMembers.Add(member.Name))
            {
                output.Add(member);
            }
        }

        // 1. 优先沿父类继承链向上收集
        if (!string.IsNullOrEmpty(typeSymbol.BaseClassName))
        {
            var baseClass = ResolveTypeSymbol(typeSymbol.BaseClassName, localSymbols, workspaceIndex, preferredUri);
            if (baseClass != null)
            {
                CollectMembersRecursive(
                    baseClass,
                    isDirectType: false,
                    localSymbols,
                    workspaceIndex,
                    preferredUri,
                    staticOnly,
                    maxAccessLevel,
                    seenMembers,
                    visitedTypes,
                    output);
            }
        }

        // 2. 收集 Mixin 成员
        foreach (var mixinName in typeSymbol.MixinNames)
        {
            var mixin = ResolveTypeSymbol(mixinName, localSymbols, workspaceIndex, preferredUri);
            if (mixin != null)
            {
                CollectMembersRecursive(
                    mixin,
                    isDirectType: false,
                    localSymbols,
                    workspaceIndex,
                    preferredUri,
                    staticOnly,
                    maxAccessLevel,
                    seenMembers,
                    visitedTypes,
                    output);
            }
        }

        // 3. 收集接口成员（含接口默认方法）
        foreach (var ifaceName in typeSymbol.InterfaceNames)
        {
            var iface = ResolveTypeSymbol(ifaceName, localSymbols, workspaceIndex, preferredUri);
            if (iface != null)
            {
                CollectMembersRecursive(
                    iface,
                    isDirectType: false,
                    localSymbols,
                    workspaceIndex,
                    preferredUri,
                    staticOnly,
                    maxAccessLevel,
                    seenMembers,
                    visitedTypes,
                    output);
            }
        }
    }

    private static (SymbolInfo Member, SymbolInfo DeclaringClass)? FindMemberRecursive(
        SymbolInfo typeSymbol,
        string memberName,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex,
        string? preferredUri,
        HashSet<string> visitedTypes)
    {
        if (!visitedTypes.Add(typeSymbol.Name))
        {
            return null;
        }

        if (typeSymbol.Members.TryGetValue(memberName, out var member))
        {
            return (member, typeSymbol);
        }

        if (!string.IsNullOrEmpty(typeSymbol.BaseClassName))
        {
            var baseClass = ResolveTypeSymbol(typeSymbol.BaseClassName, localSymbols, workspaceIndex, preferredUri);
            if (baseClass != null)
            {
                var found = FindMemberRecursive(baseClass, memberName, localSymbols, workspaceIndex, preferredUri, visitedTypes);
                if (found != null) return found;
            }
        }

        foreach (var mixinName in typeSymbol.MixinNames)
        {
            var mixin = ResolveTypeSymbol(mixinName, localSymbols, workspaceIndex, preferredUri);
            if (mixin != null)
            {
                var found = FindMemberRecursive(mixin, memberName, localSymbols, workspaceIndex, preferredUri, visitedTypes);
                if (found != null) return found;
            }
        }

        foreach (var ifaceName in typeSymbol.InterfaceNames)
        {
            var iface = ResolveTypeSymbol(ifaceName, localSymbols, workspaceIndex, preferredUri);
            if (iface != null)
            {
                var found = FindMemberRecursive(iface, memberName, localSymbols, workspaceIndex, preferredUri, visitedTypes);
                if (found != null) return found;
            }
        }

        return null;
    }

    private static bool IsDerivedFromRecursive(
        SymbolInfo current,
        string targetName,
        Dictionary<string, SymbolInfo>? localSymbols,
        WorkspaceIndex? workspaceIndex,
        string? preferredUri,
        HashSet<string> visited)
    {
        if (!visited.Add(current.Name))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(current.BaseClassName))
        {
            if (string.Equals(current.BaseClassName, targetName, StringComparison.Ordinal))
            {
                return true;
            }

            var baseSym = ResolveTypeSymbol(current.BaseClassName, localSymbols, workspaceIndex, preferredUri);
            if (baseSym != null && IsDerivedFromRecursive(baseSym, targetName, localSymbols, workspaceIndex, preferredUri, visited))
            {
                return true;
            }
        }

        foreach (var iface in current.InterfaceNames)
        {
            if (string.Equals(iface, targetName, StringComparison.Ordinal))
            {
                return true;
            }

            var ifaceSym = ResolveTypeSymbol(iface, localSymbols, workspaceIndex, preferredUri);
            if (ifaceSym != null && IsDerivedFromRecursive(ifaceSym, targetName, localSymbols, workspaceIndex, preferredUri, visited))
            {
                return true;
            }
        }

        foreach (var mixin in current.MixinNames)
        {
            if (string.Equals(mixin, targetName, StringComparison.Ordinal))
            {
                return true;
            }

            var mixinSym = ResolveTypeSymbol(mixin, localSymbols, workspaceIndex, preferredUri);
            if (mixinSym != null && IsDerivedFromRecursive(mixinSym, targetName, localSymbols, workspaceIndex, preferredUri, visited))
            {
                return true;
            }
        }

        return false;
    }
}
