using System.Collections;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.TypeSystem;

/// <summary>模块级类型声明的运行期登记与共享校验（透明别名、字面量类型、精化类型与强类型前缀）。</summary>
public static partial class TypeAliasRuntime
{
    public sealed record AliasInfo(
        string Name,
        IReadOnlyList<string> TypeParameters,
        string TargetType,
        IReadOnlyList<TypeAliasLiteralConstraint> Literals,
        IReadOnlyList<string> BroadTypes,
        LangExpression? Refinement,
        bool IsDistinct,
        string? BaseType,
        string Identity,
        SourcePosition Position)
    {
        /// <summary>别名表登记键；模块内部别名使用限定键，Name 保留用户可见的别名。</summary>
        public string Key { get; init; } = Name;
    }

    private static readonly AsyncLocal<Dictionary<string, AliasInfo>?> AliasSlot = new();

    private static Dictionary<string, AliasInfo> Aliases =>
        AliasSlot.Value ??= new(StringComparer.Ordinal);

    private static Dictionary<string, AliasInfo> CloneAliases() =>
        new(Aliases, StringComparer.Ordinal);

    private static void PublishAliases(Dictionary<string, AliasInfo> aliases)
    {
        foreach (var key in aliases.Keys.ToList())
        {
            var info = aliases[key];
            if (!string.Equals(info.Key, key, StringComparison.Ordinal))
                aliases[key] = info with { Key = key };
        }
        ValidateDeclarations(aliases);
        ValidateCycles(aliases);
        AliasSlot.Value = aliases;
    }

    /// <summary>保存当前别名表快照（模块加载期间隔离调用方别名）。</summary>
    public static Dictionary<string, AliasInfo> SaveSnapshot() => CloneAliases();

    /// <summary>恢复先前保存的别名表快照；快照内容此前已通过声明与环校验。</summary>
    public static void RestoreSnapshot(IReadOnlyDictionary<string, AliasInfo> snapshot) =>
        AliasSlot.Value = new Dictionary<string, AliasInfo>(snapshot, StringComparer.Ordinal);

    private static Dictionary<string, AliasInfo> CollectDeclarations(BlockStatement ast)
    {
        var aliases = new Dictionary<string, AliasInfo>(StringComparer.Ordinal);
        var moduleTable = ModuleAliasTables.TryGetValue(ast, out var table) ? table : null;
        foreach (var statement in ast.ImportStatements.Concat(ast.OtherStatements))
        {
            if (statement is not TypeAliasDeclaration declaration) continue;
            var key = ResolveDeclarationKey(ast, declaration);
            aliases[key] = moduleTable is not null && key != declaration.Name
                ? CreateInfo(declaration, key, declaration.Name)
                : CreateInfo(declaration);
        }
        return aliases;
    }

    public static void RegisterProgram(BlockStatement ast)
    {
        var aliases = CollectDeclarations(ast);
        var merged = CloneAliases();
        foreach (var (name, info) in aliases)
            merged[name] = info;
        PublishAliases(merged);
    }

    public static void Clear() => AliasSlot.Value = new Dictionary<string, AliasInfo>(StringComparer.Ordinal);

    private static void ValidateDeclarations(Dictionary<string, AliasInfo> aliases)
    {
        foreach (var info in aliases.Values)
        {
            if (info.IsDistinct)
            {
                if (info.TypeParameters.Count > 0)
                {
                    throw new ContractDeclarationError(info.Position,
                        $"强类型别名 '{info.Name}' 首版不支持泛型类型参数");
                }

                var baseTypeText = info.BaseType ?? info.TargetType;
                var normalizedBase = ResolveDistinctBaseType(baseTypeText, aliases, new HashSet<string>(StringComparer.Ordinal), out var rejectedAlias);
                if (normalizedBase is not ("int" or "double" or "float" or "string" or "bool" or "char") || rejectedAlias is not null)
                {
                    var reason = rejectedAlias is not null
                        ? $"底层别名 '{rejectedAlias}' 不是未精化/未限制的标量别名"
                        : "底层类型仅支持不可变标量 int/double/float/string/bool/char";
                    throw new ContractDeclarationError(info.Position,
                        $"强类型别名 '{info.Name}' {reason}，实际为 '{info.BaseType}'");
                }
            }

            if (info.Refinement is not null)
            {
                var resolvedBase = ResolveRefinementBaseType(info, aliases, new HashSet<string>(StringComparer.Ordinal));
                if (resolvedBase is not ("int" or "bool"))
                {
                    throw new ContractDeclarationError(info.Position,
                        $"精化类型 '{info.Name}' 的底层类型仅支持 int 或 bool，实际为 '{info.TargetType}'");
                }

                ValidateRefinementExpression(info.Refinement, info.Position, info.Name);
                if (!IsBooleanRefinementRoot(info.Refinement, resolvedBase))
                {
                    throw new ContractDeclarationError(info.Position,
                        $"精化类型 '{info.Name}' 的谓词必须是返回 bool 的比较/逻辑表达式");
                }
            }
        }
    }

    private static string ResolveDistinctBaseType(string typeText, Dictionary<string, AliasInfo> aliases,
        HashSet<string> visited, out string? rejectedAlias)
    {
        rejectedAlias = null;
        var trimmed = typeText.Trim();
        if (!aliases.TryGetValue(trimmed, out var nested))
        {
            // 处理形如 list<int> 等：仍交给 ExpandText 判定为非标量。
            return ExpandText(trimmed, new Dictionary<string, string>(StringComparer.Ordinal),
                new HashSet<string>(StringComparer.Ordinal)).Trim();
        }

        if (nested.IsDistinct || nested.Refinement is not null || nested.Literals.Count > 0)
        {
            rejectedAlias = nested.Name;
            return trimmed;
        }

        if (!visited.Add(trimmed))
            return trimmed;
        return ResolveDistinctBaseType(nested.TargetType, aliases, visited, out rejectedAlias);
    }

    private static string ResolveRefinementBaseType(AliasInfo info,
        Dictionary<string, AliasInfo> aliases, HashSet<string> visited)
    {
        var target = info.TargetType.Trim();
        if (target.EndsWith('?')) return target;
        if (!visited.Add(info.Name)) return target;
        if (aliases.TryGetValue(target, out var nested))
            return ResolveRefinementBaseType(nested, aliases, visited);
        var expanded = ExpandText(target,
            new Dictionary<string, string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal)).Trim();
        return expanded;
    }

    private static bool IsBooleanRefinementRoot(LangExpression expression, string baseType)
    {
        var normalizedBase = baseType.Trim();
        return expression switch
        {
            ScalarLiteralExpression { Kind: LiteralKind.Bool } => true,
            LangId { IdName: "value" } => normalizedBase.Equals("bool", StringComparison.OrdinalIgnoreCase),
            ChainedComparisonExpression => true,
            Operation { Left: null, Opera: LangTokenType.Exclamation or LangTokenType.Not } => true,
            Operation { Left: null } => false,
            Operation
            {
                Left: not null,
                Opera: LangTokenType.Equals or LangTokenType.NotEquals or
                    LangTokenType.LessThan or LangTokenType.LessThanEquals or
                    LangTokenType.GreaterThan or LangTokenType.GreaterThanEquals or
                    LangTokenType.And or LangTokenType.Or
            } => true,
            _ => false
        };
    }

    private static void ValidateRefinementExpression(LangExpression expression, SourcePosition position,
        string aliasName)
    {
        switch (expression)
        {
            case ScalarLiteralExpression { Kind: LiteralKind.Int or LiteralKind.Bool }:
                return;
            case LangId id when id.IdName == "value":
                return;
            case LangId id:
                throw new ContractDeclarationError(id.Position.Line > 0 ? id.Position : position,
                    $"精化类型 '{aliasName}' 的谓词只能读取隐式绑定 'value'，不能引用 '{id.IdName}'");
            case ChainedComparisonExpression chain:
                foreach (var operand in chain.Operands)
                    ValidateRefinementExpression(operand, position, aliasName);
                return;
            case Operation operation:
                if (operation.Left is null)
                {
                    if (operation.Opera is not (LangTokenType.Minus or LangTokenType.Exclamation or
                        LangTokenType.Not) || operation.Right is null)
                    {
                        throw new ContractDeclarationError(operation.Position,
                            $"精化类型 '{aliasName}' 的谓词不支持一元操作 '{operation.Opera}'");
                    }

                    ValidateRefinementExpression(operation.Right, position, aliasName);
                    return;
                }

                if (operation.Right is null ||
                    operation.Opera is not (LangTokenType.Plus or LangTokenType.Minus or
                        LangTokenType.Star or LangTokenType.Equals or LangTokenType.NotEquals or
                        LangTokenType.LessThan or LangTokenType.LessThanEquals or
                        LangTokenType.GreaterThan or LangTokenType.GreaterThanEquals or
                        LangTokenType.And or LangTokenType.Or))
                {
                    throw new ContractDeclarationError(operation.Position,
                        $"精化类型 '{aliasName}' 的谓词不支持操作符 '{operation.Opera}'；仅允许 14 项标量算术与比较/布尔运算");
                }

                ValidateRefinementExpression(operation.Left, position, aliasName);
                ValidateRefinementExpression(operation.Right, position, aliasName);
                return;
            default:
                throw new ContractDeclarationError(expression.Position.Line > 0 ? expression.Position : position,
                    $"精化类型 '{aliasName}' 的谓词不支持表达式 '{expression.GetType().Name}'；禁止函数调用、外部变量与副作用");
        }
    }

    /// <summary>注解是否指向具有给定声明身份的强类型别名。</summary>
    public static bool MatchesDistinctIdentity(string? annotation, string identity)
    {
        if (string.IsNullOrWhiteSpace(annotation)) return false;
        var trimmed = annotation.Trim();
        if (trimmed.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed[6..].Trim();
        return Aliases.TryGetValue(trimmed, out var info) && info.IsDistinct &&
               string.Equals(info.Identity, identity, StringComparison.Ordinal);
    }

    /// <summary>两个类型名是否指向同一个强类型别名声明（跨模块重命名导入保持身份）。</summary>
    public static bool AreSameDistinctAlias(string left, string right)
    {
        if (string.Equals(left, right, StringComparison.Ordinal)) return false;
        return Aliases.TryGetValue(left, out var leftInfo) && leftInfo.IsDistinct &&
               Aliases.TryGetValue(right, out var rightInfo) && rightInfo.IsDistinct &&
               string.Equals(leftInfo.Identity, rightInfo.Identity, StringComparison.Ordinal);
    }

    public static bool Contains(string name) => Aliases.ContainsKey(name);

    public static AliasInfo? Find(string name) => Aliases.TryGetValue(name, out var info) ? info : null;

    private static void ValidateCycles(Dictionary<string, AliasInfo> aliases)
    {
        var visiting = new List<string>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in aliases.Keys)
            Visit(name, aliases, visiting, visited);
    }

    private static void Visit(string name, Dictionary<string, AliasInfo> aliases, List<string> visiting,
        HashSet<string> visited)
    {
        if (visited.Contains(name)) return;
        var index = visiting.IndexOf(name);
        if (index >= 0)
        {
            var path = string.Join(" -> ", visiting.Skip(index).Append(name));
            var pos = aliases[name].Position;
            throw new ContractDeclarationError(pos, $"类型别名存在循环引用：{path}");
        }

        if (!aliases.TryGetValue(name, out var info)) return;
        visiting.Add(name);
        foreach (var dependency in EnumerateAliasReferences(info.TargetType, aliases))
            Visit(dependency, aliases, visiting, visited);
        visiting.RemoveAt(visiting.Count - 1);
        visited.Add(name);
    }

    private static IEnumerable<string> EnumerateAliasReferences(string text, Dictionary<string, AliasInfo> aliases)
    {
        var index = 0;
        while (index < text.Length)
        {
            if (text[index] == '"')
            {
                index++;
                while (index < text.Length && text[index] != '"') index++;
                index++;
                continue;
            }
            if (char.IsLetter(text[index]) || text[index] == '_')
            {
                var start = index++;
                while (index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] == '_')) index++;
                var identifier = text[start..index];
                if (aliases.ContainsKey(identifier))
                    yield return identifier;
                continue;
            }
            index++;
        }
    }

    /// <summary>展开透明类型别名和字面量类型到基础类型文本；强类型别名保留声明名。</summary>
    public static string ExpandAnnotation(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation))
            return annotation ?? string.Empty;
        // 热路径：没有登记别名且不含字面量/联合语法时无需拆分或重建字符串。
        // 单字面量（如 "1"、"true"、"\"a\""）及其可空形式仍必须规范化为 int/bool/string。
        if (Aliases.Count == 0 && annotation.IndexOf('|') < 0 && !CouldContainInlineLiteral(annotation))
            return annotation;
        var prefix = string.Empty;
        var body = annotation.Trim();
        if (body.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
        {
            prefix = body[..6];
            body = body[6..].Trim();
        }
        var expanded = ExpandText(body, new Dictionary<string, string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        expanded = NormalizeInlineLiteralUnion(expanded);
        return prefix + expanded;
    }

    private static string NormalizeInlineLiteralUnion(string text)
    {
        var parts = SplitTopLevel(text.Trim(), '|');
        if (parts.Count == 0) return text;
        var converted = new List<string>();
        var changed = false;
        foreach (var rawPart in parts)
        {
            var part = rawPart.Trim();
            var nullable = part.EndsWith('?') && part.Length > 1;
            var core = nullable ? part[..^1].Trim() : part;
            string? broad = TryGetLiteralBroadType(core);
            if (broad is not null)
            {
                changed = true;
                converted.Add(nullable ? broad + "?" : broad);
            }
            else
            {
                converted.Add(part);
            }
        }

        return changed
            ? string.Join("|", converted.Distinct(StringComparer.Ordinal))
            : text;
    }

    private static string? TryGetLiteralBroadType(string part)
    {
        if (part.Length >= 2 && part[0] == '"' && part[^1] == '"') return "string";
        if (part is "true" or "false") return "bool";
        if (int.TryParse(part, System.Globalization.NumberStyles.AllowLeadingSign,
                System.Globalization.CultureInfo.InvariantCulture, out _))
            return "int";
        return null;
    }

    private static bool IsQuotedStringLiteralPart(string part) =>
        part.Length >= 2 && part[0] == '"' && part[^1] == '"';

    private static string UnescapeQuotedLiteral(string part) =>
        part.Length >= 2 ? part[1..^1].Replace("\\\"", "\"").Replace("\\\\", "\\") : part;

    private static bool MatchesInlineLiteralPart(string part, LangValueType value, object? raw,
        SourcePosition position)
    {
        var nullable = part.EndsWith('?') && part.Length > 1;
        var core = nullable ? part[..^1].Trim() : part;
        if (value is NullLangValue && nullable) return true;
        if (IsQuotedStringLiteralPart(core))
            return raw is string s && string.Equals(s, UnescapeQuotedLiteral(core), StringComparison.Ordinal);
        if (core is "true" or "false")
            return raw is bool b && b == (core == "true");
        if (int.TryParse(core, System.Globalization.NumberStyles.AllowLeadingSign,
                System.Globalization.CultureInfo.InvariantCulture, out var integer))
            return raw is int i && i == integer;
        if (Aliases.TryGetValue(core, out _))
        {
            try
            {
                ValidateValueAt(core, value, position);
                return true;
            }
            catch (TypeError)
            {
                return false;
            }
        }

        var actualType = TypeChecker.GetLangValueType(value);
        return TypeChecker.IsAssignmentCompatible(ExpandAnnotation(core), actualType);
    }

    private static bool ContainsInlineLiteralPart(string annotation)
    {
        foreach (var part in SplitTopLevel(annotation, '|'))
        {
            var core = part.Trim();
            if (core.EndsWith('?') && core.Length > 1) core = core[..^1].Trim();
            if (IsQuotedStringLiteralPart(core) || core is "true" or "false" ||
                int.TryParse(core, System.Globalization.NumberStyles.AllowLeadingSign,
                    System.Globalization.CultureInfo.InvariantCulture, out _))
            {
                return true;
            }
        }
        return false;
    }

    internal static string ExpandSignature(string text) =>
        ExpandText(text.Trim(), new Dictionary<string, string>(StringComparer.Ordinal),
            new HashSet<string>(StringComparer.Ordinal), preserveConstraints: true);

    private static readonly Dictionary<string, string> NoSubstitution = new(StringComparer.Ordinal);

    private static string ExpandText(string text, IReadOnlyDictionary<string, string> substitution,
        HashSet<string> stack, bool preserveConstraints = false)
    {
        if (substitution.Count > 0)
            text = ReplaceTypeParameters(text, substitution);

        var builder = new StringBuilder();
        var index = 0;
        while (index < text.Length)
        {
            var ch = text[index];
            if (ch == '"')
            {
                var start = index++;
                while (index < text.Length && text[index] != '"') index++;
                if (index < text.Length) index++;
                builder.Append(text, start, index - start);
                continue;
            }

            if (!(char.IsLetter(ch) || ch == '_'))
            {
                builder.Append(ch);
                index++;
                continue;
            }

            var nameStart = index++;
            while (index < text.Length && (char.IsLetterOrDigit(text[index]) || text[index] == '_')) index++;
            var name = text[nameStart..index];
            var genericStart = index;
            string? rawArgs = null;
            if (index < text.Length && text[index] == '<')
            {
                var depth = 0;
                var argStart = index;
                while (index < text.Length)
                {
                    if (text[index] == '<') depth++;
                    else if (text[index] == '>' && text[index - 1] != '-')
                    {
                        depth--;
                        if (depth == 0)
                        {
                            rawArgs = text[(argStart + 1)..index];
                            index++;
                            break;
                        }
                    }
                    index++;
                }
            }

            if (Aliases.TryGetValue(name, out var info) && !info.IsDistinct &&
                (!preserveConstraints || info.Refinement is null && info.Literals.Count == 0))
            {
                // 实参在进入本别名之前展开：L<L<int>> 是嵌套使用，不是声明循环。
                // 替换已在入口完成，这里不再二次替换，避免实参名与形参名相同时被误改。
                var mapping = new Dictionary<string, string>(StringComparer.Ordinal);
                if (rawArgs is not null && info.TypeParameters.Count > 0)
                {
                    var args = SplitTopLevel(rawArgs, ',');
                    for (var i = 0; i < info.TypeParameters.Count && i < args.Count; i++)
                        mapping[info.TypeParameters[i]] = ExpandText(args[i].Trim(), NoSubstitution, stack, preserveConstraints);
                }

                if (!stack.Add(name))
                    throw new ContractDeclarationError(info.Position,
                        $"类型别名存在循环引用：{string.Join(" -> ", stack.Append(name))}");
                try
                {
                    var target = ExpandText(info.TargetType, mapping, stack, preserveConstraints);
                    builder.Append(target);
                }
                finally
                {
                    stack.Remove(name);
                }
            }
            else
            {
                builder.Append(name);
                if (rawArgs is not null)
                {
                    builder.Append('<');
                    builder.Append(ExpandText(rawArgs, NoSubstitution, stack, preserveConstraints));
                    builder.Append('>');
                }
            }
        }

        return builder.ToString();
    }

    /// <summary>把类型文本中的泛型形参按映射替换为实际类型实参（跳过字符串字面量）。</summary>
    public static string ReplaceTypeParameters(string text, IReadOnlyDictionary<string, string> mapping)
    {
        if (string.IsNullOrEmpty(text) || mapping.Count == 0) return text;
        var builder = new StringBuilder(text.Length);
        var index = 0;
        while (index < text.Length)
        {
            var ch = text[index];
            if (ch == '"')
            {
                var start = index++;
                while (index < text.Length && text[index] != '"') index++;
                if (index < text.Length) index++;
                builder.Append(text, start, index - start);
                continue;
            }

            if (!(char.IsLetter(ch) || ch == '_'))
            {
                builder.Append(ch);
                index++;
                continue;
            }

            var tokenStart = index++;
            while (index < text.Length &&
                   (char.IsLetterOrDigit(text[index]) || text[index] == '_')) index++;
            var token = text[tokenStart..index];
            builder.Append(mapping.TryGetValue(token, out var replacement) ? replacement : token);
        }

        return builder.ToString();
    }

    public static List<string> SplitTopLevel(string text, char separator)
    {
        var parts = new List<string>();
        var depth = 0;
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is '<' or '(' or '[') depth++;
            else if (text[i] is ')' or ']' || text[i] == '>' && (i == 0 || text[i - 1] != '-')) depth--;
            else if (text[i] == separator && depth == 0)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }
        parts.Add(text[start..]);
        return parts;
    }
}
