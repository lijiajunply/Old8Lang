using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Interop;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private bool TryInvokeNamedGlobalFunction(
        string name,
        object?[] positionalArgs,
        string[] namedArgNames,
        object?[] namedArgValues,
        Instruction instruction,
        out object? result)
    {
        result = null;
        var group = GlobalFunctionRegistry.Instance.GetOverloadGroup(name);
        if (group is null)
        {
            return false;
        }

        foreach (var overload in group.Overloads)
        {
            var parameterNames = overload.ParameterNames;
            if (parameterNames is null || parameterNames.Length == 0 || positionalArgs.Length > parameterNames.Length)
            {
                continue;
            }

            var ordered = new List<object?>(parameterNames.Length);
            var used = new bool[parameterNames.Length];
            for (var i = 0; i < positionalArgs.Length; i++)
            {
                ordered.Add(positionalArgs[i]);
                used[i] = true;
            }

            var matched = true;
            for (var i = 0; i < namedArgNames.Length; i++)
            {
                var index = Array.FindIndex(parameterNames,
                    parameter => string.Equals(parameter, namedArgNames[i], StringComparison.Ordinal));
                if (index < 0 || used[index])
                {
                    matched = false;
                    break;
                }

                while (ordered.Count <= index)
                {
                    ordered.Add(null);
                }

                ordered[index] = namedArgValues[i];
                used[index] = true;
            }

            if (!matched)
            {
                continue;
            }

            if (ordered.Count < overload.MinParameterCount ||
                (overload.MaxParameterCount != -1 && ordered.Count > overload.MaxParameterCount))
            {
                continue;
            }

            result = InvokeGlobalFunction(overload, name, [.. ordered], instruction);
            return true;
        }

        return false;
    }
}
