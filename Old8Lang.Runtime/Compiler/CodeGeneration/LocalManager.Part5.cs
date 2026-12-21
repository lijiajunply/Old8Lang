using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.AsyncGeneration;
using Old8Lang.Interpreter;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;

namespace Old8Lang.Compiler.CodeGeneration;

public partial class LocalManager
{
    private static PendingClassMethod? SelectBestPendingCandidate(
        List<PendingClassMethod> candidates,
        IReadOnlyList<string>? namedArgNames,
        bool hasNamed,
        IReadOnlyList<Type>? positionalArgTypes)
    {
        if (hasNamed)
        {
            foreach (var candidate in candidates)
            {
                var allMatch = true;
                foreach (var name in namedArgNames!)
                {
                    if (Array.IndexOf(candidate.ParameterNames, name) < 0)
                    {
                        allMatch = false;
                        break;
                    }
                }

                if (allMatch)
                {
                    return candidate;
                }
            }

            return candidates[0];
        }

        if (positionalArgTypes is { Count: > 0 })
        {
            var exact = FindPendingCandidate(candidates,
                candidate => TypesMatchExactly(candidate.ParameterTypes, positionalArgTypes));
            if (exact is not null) return exact;

            var compatible = FindPendingCandidate(candidates,
                candidate => TypesMatchCompatibly(candidate.ParameterTypes, positionalArgTypes));
            if (compatible is not null) return compatible;
        }

        return candidates[0];
    }

    private static PendingClassMethod? FindPendingCandidate(
        List<PendingClassMethod> candidates,
        Func<PendingClassMethod, bool> predicate)
    {
        foreach (var candidate in candidates)
        {
            if (predicate(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    private static MethodInfo? SelectBestCompletedCandidate(
        List<MethodInfo> candidates,
        IReadOnlyList<string>? namedArgNames,
        bool hasNamed,
        IReadOnlyList<Type>? positionalArgTypes)
    {
        if (hasNamed)
        {
            foreach (var candidate in candidates)
            {
                var parameters = candidate.GetParameters();
                var allMatch = true;
                foreach (var name in namedArgNames!)
                {
                    var found = false;
                    foreach (var parameter in parameters)
                    {
                        if (parameter.Name == name)
                        {
                            found = true;
                            break;
                        }
                    }

                    if (!found)
                    {
                        allMatch = false;
                        break;
                    }
                }

                if (allMatch)
                {
                    return candidate;
                }
            }

            return candidates[0];
        }

        if (positionalArgTypes is { Count: > 0 })
        {
            foreach (var candidate in candidates)
            {
                var parameterTypes = candidate.GetParameters();
                var types = new Type[parameterTypes.Length];
                for (var i = 0; i < parameterTypes.Length; i++)
                {
                    types[i] = parameterTypes[i].ParameterType;
                }

                if (TypesMatchExactly(types, positionalArgTypes))
                {
                    return candidate;
                }
            }

            foreach (var candidate in candidates)
            {
                var parameterTypes = candidate.GetParameters();
                var types = new Type[parameterTypes.Length];
                for (var i = 0; i < parameterTypes.Length; i++)
                {
                    types[i] = parameterTypes[i].ParameterType;
                }

                if (TypesMatchCompatibly(types, positionalArgTypes))
                {
                    return candidate;
                }
            }
        }

        return candidates[0];
    }

    private static bool TypesMatchExactly(Type[] paramTypes, IReadOnlyList<Type> argTypes)
    {
        if (paramTypes.Length != argTypes.Count) return false;
        for (var i = 0; i < paramTypes.Length; i++)
        {
            if (paramTypes[i] != argTypes[i]) return false;
        }
        return true;
    }

    private static bool TypesMatchCompatibly(Type[] paramTypes, IReadOnlyList<Type> argTypes)
    {
        if (paramTypes.Length != argTypes.Count) return false;
        for (var i = 0; i < paramTypes.Length; i++)
        {
            var paramType = paramTypes[i];
            var argType = argTypes[i];
            if (paramType == argType || paramType == typeof(object) || argType == typeof(object))
            {
                continue;
            }

            if (paramType == typeof(double) && argType == typeof(int))
            {
                continue;
            }

            if (paramType is not TypeBuilder && argType is not TypeBuilder && paramType.IsAssignableFrom(argType))
            {
                continue;
            }

            return false;
        }
        return true;
    }
} 
