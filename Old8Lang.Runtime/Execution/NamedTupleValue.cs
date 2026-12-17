using System.Runtime.CompilerServices;

namespace Old8Lang.Execution;

/// <summary>携带字段名的 IL 元组值；按位解构与比较保持元组语义。</summary>
public sealed class NamedTupleValue(object?[] elements, string?[] names) : ITuple
{
    public object?[] Elements { get; } = elements;
    public string?[] Names { get; } = names;
    public int Length => Elements.Length;
    public object? this[int index] => Elements[index];

    public bool TryGetNameIndex(string name, out int index)
    {
        index = -1;
        for (var i = Names.Length - 1; i >= 0; i--)
        {
            if (Names[i] == name)
            {
                index = i;
                return true;
            }
        }
        return false;
    }

    public override bool Equals(object? obj)
    {
        var other = obj switch
        {
            NamedTupleValue n => n.Elements,
            ITuple t when t.GetType().IsGenericType &&
                          t.GetType().GetGenericTypeDefinition().Name.StartsWith("ValueTuple", StringComparison.Ordinal)
                => Enumerable.Range(0, t.Length).Select(i => t[i]).ToArray(),
            _ => null
        };
        if (other is null || other.Length != Elements.Length) return false;
        for (var i = 0; i < Elements.Length; i++)
        {
            if (!Equals(Elements[i], other[i])) return false;
        }
        return true;
    }

    public override int GetHashCode()
    {
        var hash = new HashCode();
        foreach (var element in Elements) hash.Add(element);
        return hash.ToHashCode();
    }

    public override string ToString()
    {
        var parts = new List<string>();
        for (var i = 0; i < Elements.Length; i++)
        {
            parts.Add(!string.IsNullOrEmpty(Names[i]) ? $"{Names[i]}: {Elements[i]}" : $"{Elements[i]}");
        }
        return $"({string.Join(", ", parts)})";
    }
}

public static class NamedTupleRuntime
{
    public static NamedTupleValue WithNames(object? tuple, string encodedNames)
    {
        var names = encodedNames.Split(',');
        object?[] elements;
        if (tuple is ITuple it)
        {
            elements = new object?[it.Length];
            for (var i = 0; i < elements.Length; i++) elements[i] = it[i];
        }
        else
        {
            elements = [];
        }
        var normalized = new string?[elements.Length];
        for (var i = 0; i < normalized.Length && i < names.Length; i++)
        {
            normalized[i] = string.IsNullOrEmpty(names[i]) ? null : names[i];
        }
        return new NamedTupleValue(elements, normalized);
    }

    public static object? ReadMember(object? receiver, string name)
    {
        if (receiver is NamedTupleValue named && named.TryGetNameIndex(name, out var idx))
            return named.Elements[idx];
        if (TupleElementStore.TryGetNameIndex(receiver, name, out var storedIdx) &&
            Old8Lang.Runtime.VmTupleShape.TryGetElements(receiver, out var elements) && storedIdx < elements.Length)
            return elements[storedIdx];
        if (receiver is ITuple tuple && name.StartsWith("Item", StringComparison.Ordinal) &&
            int.TryParse(name.AsSpan(4), out var item) && item >= 1 && item <= tuple.Length)
            return tuple[item - 1];
        if (name is "Length" or "Count" && receiver is ITuple lengthTuple)
            return lengthTuple.Length;
        return null;
    }

    public static object? GetDynamicProperty(object? receiver, string name)
    {
        if (receiver is NamedTupleValue named)
        {
            if (named.TryGetNameIndex(name, out var idx)) return named.Elements[idx];
            if (name.StartsWith("Item", StringComparison.Ordinal) &&
                int.TryParse(name.AsSpan(4), out var item) && item >= 1 && item <= named.Length)
                return named.Elements[item - 1];
            if (name is "Length" or "Count") return named.Length;
            throw new Old8Lang.Error.AttributeError(new SourcePosition(), name, "Tuple");
        }
        return ReadMember(receiver, name);
    }
}
