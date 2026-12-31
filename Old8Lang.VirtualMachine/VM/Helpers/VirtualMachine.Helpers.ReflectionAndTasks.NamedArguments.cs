using Old8Lang.Bytecode.Metadata;
using Old8Lang.Execution;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Runtime;
using System.Reflection;
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>判断某个宿主重载能否绑定当前位置参数与命名参数（未提供的形参必须是可选的）。</summary>
    private static bool HostMethodCanBindNamedArguments(MethodInfo method, int positionalCount, string[] names)
    {
        var parameters = method.GetParameters();
        var offset = method.IsStatic ? 1 : 0;
        var slotCount = Math.Max(0, parameters.Length - offset);
        if (positionalCount > slotCount) return false;
        var filled = new bool[slotCount];
        for (var i = 0; i < positionalCount; i++) filled[i] = true;
        for (var i = 0; i < names.Length; i++)
        {
            var paramIndex = -1;
            for (var j = offset; j < parameters.Length; j++)
            {
                if (parameters[j].Name == names[i])
                {
                    paramIndex = j - offset;
                    break;
                }
            }

            if (paramIndex < 0 || filled[paramIndex]) return false;
            filled[paramIndex] = true;
        }

        for (var i = 0; i < slotCount; i++)
        {
            if (filled[i]) continue;
            var parameter = parameters[i + offset];
            if (!parameter.IsOptional && !parameter.HasDefaultValue) return false;
        }

        return true;
    }

    /// <summary>把宿主实例方法的命名参数按 CLR 形参名绑定为完整位置参数列表。</summary>
    private static object?[] BindHostNamedArguments(MethodInfo method, object?[] positional, string[] names,
        object?[] values, SourcePosition callPosition)
    {
        var parameters = method.GetParameters();
        var offset = method.IsStatic ? 1 : 0;
        var slotCount = Math.Max(0, parameters.Length - offset);
        if (positional.Length > slotCount)
        {
            throw new ArgumentError(callPosition,
                $"方法 '{method.Name}' 期望最多 {slotCount} 个参数，实际提供了 {positional.Length + names.Length} 个");
        }

        var slots = new object?[slotCount];
        var filled = new bool[slotCount];
        for (var i = 0; i < positional.Length; i++)
        {
            slots[i] = positional[i];
            filled[i] = true;
        }

        for (var i = 0; i < names.Length; i++)
        {
            var paramIndex = -1;
            for (var j = offset; j < parameters.Length; j++)
            {
                if (parameters[j].Name == names[i])
                {
                    paramIndex = j - offset;
                    break;
                }
            }

            if (paramIndex < 0)
            {
                throw new ArgumentError(callPosition,
                    $"方法 '{method.Name}' 没有名为 '{names[i]}' 的参数");
            }

            if (filled[paramIndex])
            {
                throw new ArgumentError(callPosition,
                    $"参数 '{names[i]}' 已经通过位置参数提供，不能重复指定");
            }

            slots[paramIndex] = values[i];
            filled[paramIndex] = true;
        }

        for (var i = 0; i < slotCount; i++)
        {
            if (filled[i]) continue;
            var parameter = parameters[i + offset];
            if (parameter.IsOptional || parameter.HasDefaultValue)
            {
                slots[i] = parameter.DefaultValue;
                continue;
            }

            throw new ArgumentError(callPosition,
                $"方法 '{method.Name}' 的必需参数 '{parameter.Name}' (第{i + 1}个参数) 未提供值");
        }

        return slots;
    }
    private static object?[] ReorderVmNamedArguments(
        IInstanceMethod instanceMethod,
        object?[] positionalArgs,
        string[] namedArgNames,
        object?[]? namedArgValues,
        SourcePosition position)
    {
        var parameterNames = instanceMethod.ParameterNames;
        if (parameterNames is null || parameterNames.Length == 0)
            throw new ArgumentError(position, $"方法 '{instanceMethod.Names[0]}' 不支持命名参数");

        if (positionalArgs.Length > parameterNames.Length)
            throw new ArgumentError(position, $"方法 '{instanceMethod.Names[0]}' 的位置参数过多");

        var slots = new object?[parameterNames.Length];
        var filled = new bool[parameterNames.Length];
        for (var i = 0; i < positionalArgs.Length; i++)
        {
            slots[i] = positionalArgs[i];
            filled[i] = true;
        }

        for (var i = 0; i < namedArgNames.Length; i++)
        {
            var parameterIndex = Array.IndexOf(parameterNames, namedArgNames[i]);
            if (parameterIndex == -1)
                throw new ArgumentError(position,
                    $"方法 '{instanceMethod.Names[0]}' 没有名为 '{namedArgNames[i]}' 的参数");
            if (filled[parameterIndex])
                throw new ArgumentError(position,
                    $"参数 '{namedArgNames[i]}' 已经通过位置参数提供");
            slots[parameterIndex] = namedArgValues is not null && i < namedArgValues.Length
                ? namedArgValues[i]
                : null;
            filled[parameterIndex] = true;
        }

        for (var i = 0; i < instanceMethod.MinParameterCount; i++)
        {
            if (!filled[i])
                throw new ArgumentError(position,
                    $"方法 '{instanceMethod.Names[0]}' 的必需参数 '{parameterNames[i]}' 未提供");
        }

        var ordered = new List<object?>(parameterNames.Length);
        for (var i = 0; i < slots.Length; i++)
        {
            if (filled[i]) ordered.Add(slots[i]);
        }

        return [.. ordered];
    }

}
