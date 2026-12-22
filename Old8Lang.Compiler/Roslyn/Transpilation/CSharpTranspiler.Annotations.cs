using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void EmitUserTypeRegistration(CSharpSourceWriter writer)
    {
        var allNames = _classes.Where(pair => !pair.Value.IsExternal).Select(pair => pair.Key)
            .Concat(_imports.Classes.Keys)
            .Concat(_imports.Classes.Values.Select(symbol => symbol.Name))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(static name => name, StringComparer.Ordinal)
            .ToList();
        if (allNames.Count == 0) return;
        var names = string.Join(", ", allNames.Select(CSharpLiteralEncoder.String));
        writer.WriteLine(
            $"global::Old8Lang.Runtime.IlSupport.IlTypeIntrinsics.RegisterUserTypes(new string[] {{ {names} }});");
        EmitBusinessErrorRegistrations(writer);
    }

    private void EmitBusinessErrorRegistrations(CSharpSourceWriter writer)
    {
        foreach (var decl in _classOrder)
        {
            if (!decl.IsClass || decl.IsExternal || !decl.IsBusinessError) continue;
            var hasExplicitInit = decl.OwnMethods.Any(static method => !method.IsStatic && method.Name == "init");
            var parentIdentity = "null";
            if (decl.ParentName is { } parentName && _classes.TryGetValue(parentName, out var parent) &&
                parent.IsBusinessError)
            {
                parentIdentity = $"typeof({parent.CSharpName})";
            }

            writer.WriteLine(
                $"global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.RegisterBusinessError(" +
                $"{CSharpLiteralEncoder.String(decl.Name)}, typeof({decl.CSharpName}), " +
                $"{(decl.ParentName is null ? "null" : CSharpLiteralEncoder.String(decl.ParentName))}, " +
                $"{parentIdentity}, {(hasExplicitInit ? "true" : "false")}, " +
                $"{PositionExpression(decl.Node.Position)});");
        }
    }

    private static void ValidateCollectionAnnotationLiteral(string? annotation, LangExpression value,
        SourcePosition position)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return;
        var trimmed = annotation.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed["const ".Length..].Trim();
        var genericStart = trimmed.IndexOf('<');
        if (genericStart <= 0 || !trimmed.EndsWith('>')) return;
        var baseName = trimmed[..genericStart].Trim().ToLowerInvariant();
        if (baseName is not ("list" or "array" or "dict" or "dictionary")) return;
        ValidateCollectionValue(trimmed, value, position);
    }

    private static void ValidateCollectionValue(string expectedType, LangExpression value,
        SourcePosition position)
    {
        if (value is ScalarLiteralExpression { Kind: LiteralKind.Null }) return;
        var trimmed = expectedType.Trim();
        if (trimmed.Length == 0) return;
        if (trimmed.EndsWith('?'))
        {
            trimmed = trimmed[..^1].Trim();
            if (value is ScalarLiteralExpression { Kind: LiteralKind.Null }) return;
        }

        var genericStart = trimmed.IndexOf('<');
        if (genericStart <= 0 || !trimmed.EndsWith('>'))
        {
            var actualType = InferLiteralType(value);
            if (actualType is null) return;
            if (!IsLiteralTypeCompatible(trimmed, actualType))
            {
                throw new CompilerException(
                    $"元素类型不匹配: 期望类型 {trimmed}，实际类型 {actualType}", position);
            }

            return;
        }

        var baseName = trimmed[..genericStart].Trim().ToLowerInvariant();
        if (baseName is "dict" or "dictionary")
        {
            if (value is not DictionaryLiteralExpression dictionary) return;
            var parts = SplitTopLevel(trimmed[(genericStart + 1)..^1], ',');
            if (parts.Count != 2) return;
            for (var index = 0; index < dictionary.Entries.Count; index++)
            {
                var entry = dictionary.Entries[index];
                ValidateCollectionEntry(parts[0].Trim(), entry.Key, "字典键类型不匹配", index, position);
                ValidateCollectionEntry(parts[1].Trim(), entry.Value, "字典值类型不匹配", index, position);
            }

            return;
        }

        if (baseName is not ("list" or "array")) return;
        var inner = trimmed[(genericStart + 1)..^1].Trim();
        if (inner.Length == 0 || HasTopLevelComma(inner)) return;
        IReadOnlyList<LangExpression>? elements = value switch
        {
            ListLiteralExpression list => list.Elements,
            ArrayLiteralExpression array => array.Elements,
            _ => null
        };
        if (elements is null)
        {
            var actualType = InferLiteralType(value);
            if (actualType is null) return;
            var label = baseName == "array" ? "数组元素类型不匹配" : "列表元素类型不匹配";
            throw new CompilerException(
                $"{label}: 期望类型 {trimmed}，实际类型 {actualType}", position);
        }

        for (var index = 0; index < elements.Count; index++)
        {
            try
            {
                ValidateCollectionValue(inner, elements[index], position);
            }
            catch (CompilerException exception)
            {
                var label = baseName == "array" ? "数组元素类型不匹配" : "列表元素类型不匹配";
                throw new CompilerException(
                    $"{label}: 第 {index} 个元素: {exception.Message}", position);
            }
        }
    }

    private static void ValidateCollectionEntry(string expected, LangExpression value, string label,
        int index, SourcePosition position)
    {
        if (value is ScalarLiteralExpression { Kind: LiteralKind.Null }) return;
        if (expected.EndsWith('?')) expected = expected[..^1].Trim();
        if (expected.Contains('<') || expected.Contains('>'))
        {
            ValidateCollectionValue(expected, value, position);
            return;
        }

        var actual = InferLiteralType(value);
        if (actual is null) return;
        if (!IsLiteralTypeCompatible(expected, actual))
        {
            throw new CompilerException(
                $"{label}: 第 {index} 个元素期望类型 {expected}，实际类型 {actual}", position);
        }
    }

    private static List<string> SplitTopLevel(string text, char separator)
    {
        var result = new List<string>();
        var depth = 0;
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            var ch = text[index];
            if (ch == '<') depth++;
            else if (ch == '>') depth--;
            else if (ch == separator && depth == 0)
            {
                result.Add(text[start..index]);
                start = index + 1;
            }
        }

        result.Add(text[start..]);
        return result;
    }

    private static bool HasTopLevelComma(string text)
    {
        var depth = 0;
        foreach (var ch in text)
        {
            if (ch == '<') depth++;
            else if (ch == '>') depth--;
            else if (ch == ',' && depth == 0) return true;
        }

        return false;
    }

    private static string? InferLiteralType(LangExpression expression)
    {
        if (expression is ScalarLiteralExpression literal)
        {
            return literal.Kind switch
            {
                LiteralKind.Int => "int",
                LiteralKind.Double => "double",
                LiteralKind.Bool => "bool",
                LiteralKind.String or LiteralKind.RawString => "string",
                LiteralKind.Char => "char",
                LiteralKind.Null => "null",
                _ => null
            };
        }

        if (expression is Operation { Left: null, Opera: LangTokenType.Minus, Right: ScalarLiteralExpression inner })
        {
            return inner.Kind switch
            {
                LiteralKind.Int => "int",
                LiteralKind.Double => "double",
                _ => null
            };
        }

        return expression switch
        {
            ListLiteralExpression => "list",
            ArrayLiteralExpression => "array",
            DictionaryLiteralExpression => "dict",
            _ => null
        };
    }

    private static bool IsLiteralTypeCompatible(string expected, string actual)
    {
        var expectedTrimmed = expected.Trim();
        if (expectedTrimmed.EndsWith('?'))
        {
            if (actual == "null") return true;
            expectedTrimmed = expectedTrimmed[..^1].Trim();
        }

        var lower = expectedTrimmed.ToLowerInvariant();
        if (lower is "any" or "object" or "dynamic") return true;
        if (actual == "null") return false;
        if (lower == actual) return true;
        if (lower == "double" && actual == "int") return true;
        if (expectedTrimmed.Contains('|'))
        {
            return expectedTrimmed.Split('|', StringSplitOptions.TrimEntries)
                .Any(part => IsLiteralTypeCompatible(part, actual));
        }

        if (lower is not ("int" or "double" or "bool" or "string" or "char")) return true;
        return false;
    }
}
