using Old8Lang.TypeSystem;

namespace Old8Lang.Semantic;

/// <summary>
/// Stage-3 static type representation. It is deliberately coarse: unknown/dynamic
/// never participate in definite contract errors, while annotated/generic shapes
/// preserve enough structure for call-context inference and member lookup.
/// </summary>
public sealed class StaticType : IEquatable<StaticType>
{
    public static readonly StaticType Unknown = new("unknown", []);
    public static readonly StaticType Dynamic = new("dynamic", []);
    public static readonly StaticType Null = new("null", [], true);
    public static readonly StaticType Void = new("void", []);
    public static readonly StaticType Int = new("int", []);
    public static readonly StaticType Double = new("double", []);
    public static readonly StaticType String = new("string", []);
    public static readonly StaticType Bool = new("bool", []);
    public static readonly StaticType Char = new("char", []);

    public string Name { get; }
    public IReadOnlyList<StaticType> Arguments { get; }
    public bool IsNullable { get; }
    public IReadOnlyList<string?>? TupleFieldNames { get; }
    public string? AliasTarget { get; init; }
    internal static readonly AsyncLocal<Func<string, string?>?> AliasResolverSlot = new();

    public StaticType(
        string name,
        IReadOnlyList<StaticType>? arguments = null,
        bool isNullable = false,
        IReadOnlyList<string?>? tupleFieldNames = null)
    {
        Name = string.IsNullOrWhiteSpace(name) ? "unknown" : name.Trim();
        Arguments = arguments ?? [];
        IsNullable = isNullable || Name.Equals("null", StringComparison.OrdinalIgnoreCase);
        TupleFieldNames = tupleFieldNames;
    }

    public bool IsUnknown => Name.Equals("unknown", StringComparison.OrdinalIgnoreCase);
    public bool IsDynamic => Name.Equals("dynamic", StringComparison.OrdinalIgnoreCase)
                             || Name.Equals("any", StringComparison.OrdinalIgnoreCase)
                             || Name.Equals("object", StringComparison.OrdinalIgnoreCase)
                             || Name.Equals("obj", StringComparison.OrdinalIgnoreCase);
    public bool IsNull => Name.Equals("null", StringComparison.OrdinalIgnoreCase);
    public bool IsVoid => Name.Equals("void", StringComparison.OrdinalIgnoreCase);
    public bool IsList => Name.Equals("list", StringComparison.OrdinalIgnoreCase);
    public bool IsLazy => Name.Equals("lazy", StringComparison.OrdinalIgnoreCase);
    public bool IsDict => Name.Equals("dict", StringComparison.OrdinalIgnoreCase);
    public bool IsTuple => Name.Equals("tuple", StringComparison.OrdinalIgnoreCase);
    public bool IsTask => Name.Equals("task", StringComparison.OrdinalIgnoreCase);
    public bool IsFunc => Name.Equals("func", StringComparison.OrdinalIgnoreCase);
    public bool IsPrimitive => Name is "int" or "double" or "string" or "bool" or "char";
    public bool IsNumeric => Name is "int" or "double";

    public StaticType ElementType => Arguments.Count > 0 ? Arguments[0] : Unknown;
    public StaticType KeyType => Arguments.Count > 1 ? Arguments[1 - 1] : Unknown;
    public StaticType ValueType => Arguments.Count > 1 ? Arguments[1] : Unknown;
    public IReadOnlyList<StaticType> FunctionParameters =>
        IsFunc && Arguments.Count > 0 ? Arguments.Take(Arguments.Count - 1).ToArray() : [];
    public StaticType FunctionReturn =>
        IsFunc && Arguments.Count > 0 ? Arguments[^1] : Unknown;

    public StaticType NonNullable() => IsNullable || IsNull
        ? new StaticType(IsNull ? "unknown" : Name, Arguments, false, TupleFieldNames)
        : this;

    public StaticType AsNullable()
    {
        if (IsNullable || IsNull) return this;
        return new StaticType(Name, Arguments, true, TupleFieldNames);
    }

    public StaticType WithName(string name, IReadOnlyList<StaticType>? arguments = null) =>
        new(name, arguments ?? Arguments, IsNullable, TupleFieldNames);

    public StaticType? FindTupleField(string fieldName)
    {
        if (!IsTuple || TupleFieldNames is null) return null;
        for (var i = 0; i < TupleFieldNames.Count && i < Arguments.Count; i++)
        {
            if (string.Equals(TupleFieldNames[i], fieldName, StringComparison.Ordinal))
                return Arguments[i];
        }
        return null;
    }

    public StaticType Substitute(IReadOnlyDictionary<string, StaticType> map)
    {
        if (map.TryGetValue(Name, out var replacement))
        {
            return IsNullable ? replacement.AsNullable() : replacement;
        }

        if (Arguments.Count == 0) return this;
        var changed = false;
        var args = new StaticType[Arguments.Count];
        for (var i = 0; i < Arguments.Count; i++)
        {
            args[i] = Arguments[i].Substitute(map);
            changed |= !args[i].Equals(Arguments[i]);
        }

        return changed ? new StaticType(Name, args, IsNullable) : this;
    }

    public string DisplayName
    {
        get
        {
            var baseName = Arguments.Count > 0 && !IsFunc
                ? $"{Name}<{string.Join(", ", Arguments.Select(a => a.DisplayName))}>"
                : IsFunc
                    ? $"({string.Join(", ", FunctionParameters.Select(a => a.DisplayName))}) -> {FunctionReturn.DisplayName}"
                    : Name;
            return IsNullable && !IsNull ? baseName + "?" : baseName;
        }
    }

    public static bool IsConstAnnotation(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return false;
        var text = annotation.Trim();
        return text.Equals("const", StringComparison.OrdinalIgnoreCase) ||
               text.StartsWith("const ", StringComparison.OrdinalIgnoreCase);
    }

    public static StaticType Parse(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return Unknown;
        var text = annotation.Trim();
        if (text.Equals("const", StringComparison.OrdinalIgnoreCase)) return Unknown;
        if (text.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            text = text["const ".Length..].Trim();
        return ParseCore(text);
    }

    private static StaticType ParseCore(string text)
    {
        text = text.Trim();
        if (text.Length == 0) return Unknown;

        // Function annotations: (int, string) -> bool or func(int, string): bool
        var arrow = FindTopLevelOperator(text, "->");
        if (arrow >= 0)
        {
            var left = text[..arrow].Trim();
            var right = text[(arrow + 2)..].Trim();
            if (left.StartsWith('(') && left.EndsWith(')'))
                left = left[1..^1];
            var parameters = SplitTopLevel(left, ',').Where(p => !string.IsNullOrWhiteSpace(p))
                .Select(ParseCore).ToList();
            parameters.Add(ParseCore(right));
            return new StaticType("func", parameters);
        }

        if (text.StartsWith("func", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("function", StringComparison.OrdinalIgnoreCase))
        {
            var funcOpen = text.IndexOf('(');
            var close = text.LastIndexOf(')');
            var colon = FindTopLevelOperator(text, ":");
            if (funcOpen >= 0 && close > funcOpen && colon > close)
            {
                var parameters = SplitTopLevel(text[(funcOpen + 1)..close], ',').Where(p => !string.IsNullOrWhiteSpace(p))
                    .Select(ParseCore).ToList();
                parameters.Add(ParseCore(text[(colon + 1)..]));
                return new StaticType("func", parameters);
            }
        }

        // Inline literal types: "idle" | "done" / 1 | 2 / true | false
        if (HasInlineLiteralParts(text))
        {
            var expanded = Old8Lang.TypeSystem.TypeAliasRuntime.ExpandAnnotation(text);
            return new StaticType(text, [], text.EndsWith('?')) { AliasTarget = expanded };
        }

        // Nullable union syntax: T | null or null | T
        if (HasTopLevelUnion(text, out var unionParts))
        {
            var nonNull = unionParts.Where(p => !p.Equals("null", StringComparison.OrdinalIgnoreCase)).ToList();
            if (nonNull.Count == 1 && nonNull.Count < unionParts.Count)
            {
                return ParseCore(nonNull[0]).AsNullable();
            }

            return Unknown;
        }

        var nullable = false;
        if (text.EndsWith('?'))
        {
            nullable = true;
            text = text[..^1].Trim();
        }

        if (text.Equals("null", StringComparison.OrdinalIgnoreCase))
            return Null;
        if (text.Equals("unknown", StringComparison.OrdinalIgnoreCase) || text.Equals("?", StringComparison.Ordinal))
            return Unknown;
        if (text.Equals("dynamic", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("any", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("object", StringComparison.OrdinalIgnoreCase) ||
            text.Equals("obj", StringComparison.OrdinalIgnoreCase))
            return Dynamic;

        var open = FindTopLevelChar(text, '<');
        if (open > 0 && text.EndsWith('>'))
        {
            var name = NormalizeBaseName(text[..open].Trim());
            if (name == "nullable")
            {
                var inner = ParseCore(text[(open + 1)..^1]);
                return inner.AsNullable();
            }

            if (name == "optional")
            {
                var inner = ParseCore(text[(open + 1)..^1]);
                return inner.AsNullable();
            }

            var args = SplitTopLevel(text[(open + 1)..^1], ',')
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Select(ParseCore).ToList();
            return new StaticType(name, args, nullable);
        }

        var normalized = NormalizeBaseName(text);
        return normalized switch
        {
            "integer" or "int32" or "int64" or "long" or "number" => new StaticType("int", [], nullable),
            "float" or "double" or "decimal" or "number?" => new StaticType("double", [], nullable),
            "bool" or "boolean" => new StaticType("bool", [], nullable),
            "str" or "string" => new StaticType("string", [], nullable),
            "char" or "character" => new StaticType("char", [], nullable),
            "void" or "unit" => Void,
            "unknown" => Unknown,
            "dynamic" or "any" or "object" or "obj" => Dynamic,
            "null" => Null,
            _ => new StaticType(normalized, [], nullable)
            {
                AliasTarget = AliasResolverSlot.Value?.Invoke(normalized)
            }
        };
    }

    private static string NormalizeBaseName(string name)
    {
        var lower = name.ToLowerInvariant();
        return lower switch
        {
            "list" or "array" or "list`1" or "array`1" => "list",
            "lazy" or "sequence" or "stream" or "lazysequence" or "aslazysequence" or "ienumerable" => "lazy",
            "dict" or "dictionary" or "map" => "dict",
            "tuple" => "tuple",
            "task" or "async" => "task",
            "func" or "function" or "lambda" => "func",
            "int" or "integer" or "int32" or "int64" or "long" or "number" => "int",
            "double" or "float" or "decimal" => "double",
            "string" or "str" => "string",
            "bool" or "boolean" => "bool",
            "char" or "character" => "char",
            _ => name
        };
    }

    internal static IReadOnlyList<string> SplitTopLevel(string text, char separator)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '<' or '(' or '[') depth++;
            else if (c is ')' or ']' || Old8Lang.TypeSystem.TypeTextSplitter.IsCloseAngle(text, i)) depth--;
            else if (c == separator && depth == 0)
            {
                parts.Add(text[start..i].Trim());
                start = i + 1;
            }
        }

        parts.Add(text[start..].Trim());
        return parts;
    }

    private static int FindTopLevelOperator(string text, string op)
    {
        var depth = 0;
        for (var i = 0; i + op.Length <= text.Length; i++)
        {
            var c = text[i];
            if (c is '<' or '(' or '[') depth++;
            else if (c is ')' or ']' || Old8Lang.TypeSystem.TypeTextSplitter.IsCloseAngle(text, i)) depth--;
            else if (depth == 0 && string.CompareOrdinal(text, i, op, 0, op.Length) == 0)
            {
                // Avoid matching -> inside a generic; arrows are always top-level here.
                return i;
            }
        }

        return -1;
    }

    private static int FindTopLevelChar(string text, char target)
    {
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == target && depth == 0 && i > 0) return i;
            if (c is '<' or '(' or '[') depth++;
            else if (c is ')' or ']' || Old8Lang.TypeSystem.TypeTextSplitter.IsCloseAngle(text, i)) depth--;
        }

        return -1;
    }

    private static string AppendNullable(string aliasTarget, bool nullable)
    {
        var trimmed = aliasTarget.Trim();
        if (!nullable || trimmed.EndsWith('?')) return trimmed;
        return trimmed + "?";
    }

    private static bool HasInlineLiteralParts(string text)
    {
        foreach (var rawPart in SplitTopLevel(text, '|'))
        {
            var part = rawPart.Trim();
            if (part.Length > 1 && part.EndsWith('?')) part = part[..^1].Trim();
            if (part.Length >= 2 && part[0] == '"' && part[^1] == '"') return true;
            if (part is "true" or "false") return true;
            if (int.TryParse(part, System.Globalization.NumberStyles.AllowLeadingSign,
                    System.Globalization.CultureInfo.InvariantCulture, out _)) return true;
        }

        return false;
    }

    private static bool HasTopLevelUnion(string text, out List<string> parts)
    {
        parts = [];
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c is '<' or '(' or '[') depth++;
            else if (c is ')' or ']' || Old8Lang.TypeSystem.TypeTextSplitter.IsCloseAngle(text, i)) depth--;
            else if (c == '|' && depth == 0)
            {
                parts.Add(text[start..i].Trim());
                start = i + 1;
            }
        }

        if (parts.Count == 0) return false;
        parts.Add(text[start..].Trim());
        return true;
    }

    /// <summary>
    /// Returns true when a value of <paramref name="source"/> can satisfy <paramref name="target"/>.
    /// Unknown/dynamic on either side is treated as compatible and never produces a hard conflict.
    /// </summary>
    public static bool IsAssignableTo(StaticType source, StaticType target, out string reason)
    {
        reason = string.Empty;
        if (source.IsUnknown || target.IsUnknown || source.IsDynamic || target.IsDynamic)
            return true;

        if (source.IsNull)
        {
            if (target.IsNullable || target.IsDynamic || target.IsUnknown || target.Name.Equals("object", StringComparison.OrdinalIgnoreCase))
                return true;
            reason = "null 值不能赋给非可空类型";
            return false;
        }

        if (!target.IsNullable && source.IsNullable)
        {
            reason = $"可空类型 {source.DisplayName} 可能为 null，不能赋给非可空类型 {target.DisplayName}";
            return false;
        }

        if (source.Name.Equals(target.Name, StringComparison.OrdinalIgnoreCase))
        {
            if (target.IsFunc)
            {
                if (source.Arguments.Count != target.Arguments.Count)
                {
                    reason = $"函数签名参数数量不一致：{source.DisplayName} 无法赋给 {target.DisplayName}";
                    return false;
                }

                for (var i = 0; i < target.Arguments.Count; i++)
                {
                    var s = source.Arguments[i];
                    var t = target.Arguments[i];
                    // Function parameters are contravariant only in strict typing systems;
                    // for our dynamic-friendly model require compatibility both ways.
                    if (!IsAssignableTo(s, t, out reason) && !IsAssignableTo(t, s, out _))
                        return false;
                }

                return true;
            }

            if (target.Arguments.Count == 0 && source.Arguments.Count == 0)
                return true;

            if (target.Arguments.Count != source.Arguments.Count)
            {
                reason = $"泛型参数数量不一致：{source.DisplayName} 无法赋给 {target.DisplayName}";
                return false;
            }

            for (var i = 0; i < target.Arguments.Count; i++)
            {
                if (!IsAssignableTo(source.Arguments[i], target.Arguments[i], out reason) &&
                    !IsAssignableTo(target.Arguments[i], source.Arguments[i], out _))
                    return false;
            }

            return true;
        }

        if (!string.IsNullOrWhiteSpace(target.AliasTarget))
        {
            var targetAlias = Parse(AppendNullable(target.AliasTarget, target.IsNullable));
            if (!targetAlias.Equals(target) && IsAssignableTo(source, targetAlias, out _))
                return true;
        }

        if (!string.IsNullOrWhiteSpace(source.AliasTarget))
        {
            var sourceAlias = Parse(AppendNullable(source.AliasTarget, source.IsNullable));
            if (!sourceAlias.Equals(source) && IsAssignableTo(sourceAlias, target, out _))
                return true;
        }

        if (source.IsNumeric && target.IsNumeric && source.Name == "int" && target.Name == "double")
            return true;

        if (source.IsList && target.IsLazy)
        {
            if (source.Arguments.Count == 0 || target.Arguments.Count == 0) return true;
            if (IsAssignableTo(source.ElementType, target.ElementType, out _) ||
                IsAssignableTo(target.ElementType, source.ElementType, out _))
                return true;
        }

        if (source.IsTuple && target.IsList && source.Arguments.Count > 0)
        {
            var all = true;
            foreach (var arg in source.Arguments)
            {
                if (!IsAssignableTo(arg, target.ElementType, out _) &&
                    !IsAssignableTo(target.ElementType, arg, out _))
                {
                    all = false;
                    break;
                }
            }

            if (all) return true;
        }

        reason = $"类型不匹配：{source.DisplayName} 无法赋给 {target.DisplayName}";
        return false;
    }

    /// <summary>
    /// 桥接到既有 <see cref="ITypeInfo"/> 类型族，供 TypeUnifier / GenericTypeInference 复用。
    /// </summary>
    public ITypeInfo ToTypeInfo()
    {
        if (IsNull) return NullTypeInfo.Instance;
        if (IsVoid) return VoidTypeInfo.Instance;
        if (IsDynamic || IsUnknown) return AnyTypeInfo.Instance;

        ITypeInfo info;
        if (Arguments.Count > 0)
        {
            var names = Enumerable.Range(0, Arguments.Count).Select(i => $"T{i}").ToList();
            var definition = new GenericTypeInfo(Name, names);
            info = definition.Instantiate(names
                .Select((name, index) => (name, argument: Arguments[index].ToTypeInfo()))
                .ToDictionary(pair => pair.name, pair => pair.argument, StringComparer.Ordinal));
        }
        else if (IsPrimitive || Name is "int" or "double" or "string" or "bool" or "char")
        {
            info = new PrimitiveTypeInfo(Name);
        }
        else
        {
            info = new ClassTypeInfo(Name);
        }

        return IsNullable ? new NullableTypeInfo(info) : info;
    }

    /// <summary>
    /// 将既有类型系统的合并/约束结果映射回静态语义表示。
    /// </summary>
    public static StaticType FromTypeInfo(ITypeInfo typeInfo)
    {
        return typeInfo switch
        {
            NullTypeInfo => Null,
            VoidTypeInfo => Void,
            AnyTypeInfo => Dynamic,
            NullableTypeInfo nullable => FromTypeInfo(nullable.UnderlyingType).AsNullable(),
            GenericTypeInfo { IsGenericInstance: true, TypeArguments: not null } generic => new StaticType(
                generic.Name,
                [.. generic.TypeParameters
                    .Select(name => generic.TypeArguments.TryGetValue(name, out var argument)
                        ? FromTypeInfo(argument)
                        : Unknown)]),
            PrimitiveTypeInfo primitive => Parse(primitive.Name),
            UnionTypeInfo union => new StaticType(union.Name),
            _ => new StaticType(typeInfo.Name)
        };
    }

    public Type ToClrType()
    {
        if (IsNullable || IsNull || IsUnknown || IsDynamic) return typeof(object);
        return Name switch
        {
            "int" => typeof(int),
            "double" => typeof(double),
            "string" => typeof(string),
            "bool" => typeof(bool),
            "char" => typeof(char),
            "void" => typeof(void),
            _ => typeof(object)
        };
    }

    public static StaticType FromClrType(Type type)
    {
        if (type == typeof(int)) return Int;
        if (type == typeof(double)) return Double;
        if (type == typeof(string)) return String;
        if (type == typeof(bool)) return Bool;
        if (type == typeof(char)) return Char;
        if (type == typeof(void)) return Void;
        if (type == typeof(object)) return Dynamic;
        return Unknown;
    }

    /// <summary>
    /// 泛型模式匹配使用的文本形式，与现有类型注解语法保持一致。
    /// </summary>
    public string ToAnnotationText()
    {
        if (Arguments.Count == 0) return IsNullable && !IsNull ? Name + "?" : Name;
        if (IsFunc)
        {
            return $"({string.Join(", ", FunctionParameters.Select(p => p.ToAnnotationText()))}) -> {FunctionReturn.ToAnnotationText()}";
        }

        var text = $"{Name}<{string.Join(", ", Arguments.Select(a => a.ToAnnotationText()))}>";
        return IsNullable ? text + "?" : text;
    }

    public override bool Equals(object? obj) => obj is StaticType other && Equals(other);

    public bool Equals(StaticType? other)
    {
        if (other is null) return false;
        if (ReferenceEquals(this, other)) return true;
        if (!Name.Equals(other.Name, StringComparison.OrdinalIgnoreCase)) return false;
        if (IsNullable != other.IsNullable) return false;
        if (Arguments.Count != other.Arguments.Count) return false;
        for (var i = 0; i < Arguments.Count; i++)
        {
            if (!Arguments[i].Equals(other.Arguments[i])) return false;
        }

        return true;
    }

    public override int GetHashCode()
    {
        var hash = HashCode.Combine(Name.ToLowerInvariant(), IsNullable);
        foreach (var arg in Arguments)
            hash = HashCode.Combine(hash, arg.GetHashCode());
        return hash;
    }

    public override string ToString() => DisplayName;
}
