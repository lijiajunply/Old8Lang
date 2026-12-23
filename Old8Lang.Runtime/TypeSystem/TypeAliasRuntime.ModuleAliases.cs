using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.TypeSystem;

public static partial class TypeAliasRuntime
{
    private sealed class ModuleAliasTable
    {
        public Dictionary<TypeAliasDeclaration, string> Keys { get; } =
            new(ReferenceEqualityComparer.Instance);

        public Dictionary<string, string> ExportToKey { get; } = new(StringComparer.Ordinal);

        public HashSet<string> DistinctNames { get; } = new(StringComparer.Ordinal);
    }

    private static readonly ConditionalWeakTable<BlockStatement, ModuleAliasTable> ModuleAliasTables = new();

    /// <summary>
    /// 模块 AST 的别名改写：把模块内声明和引用的别名改为按模块路径/声明位置生成的内部唯一键，
    /// 避免不同模块同名透明别名或强类型别名互相覆盖；对外导出仍使用原声明名。
    /// </summary>
    public static void PrepareModuleProgram(BlockStatement ast, string fileName)
    {
        if (ModuleAliasTables.TryGetValue(ast, out _)) return;
        var declarations = CollectRawDeclarations(ast);
        if (declarations.Count == 0)
        {
            ModuleAliasTables.Add(ast, new ModuleAliasTable());
            return;
        }

        var table = new ModuleAliasTable();
        var renameMap = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var declaration in declarations)
        {
            var key = BuildQualifiedAliasKey(declaration, fileName);
            table.Keys[declaration] = key;
            table.ExportToKey[declaration.Name] = key;
            renameMap[declaration.Name] = key;
            if (declaration.IsDistinct)
                table.DistinctNames.Add(declaration.Name);
        }

        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        RewriteNode(ast, renameMap, table.DistinctNames, visited);
        ModuleAliasTables.Add(ast, table);
    }

    private static string BuildQualifiedAliasKey(TypeAliasDeclaration declaration, string fileName)
    {
        const ulong offset = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        var hash = offset;
        var text = $"{fileName}|{declaration.Name}|{declaration.Position.Line}:{declaration.Position.Column}";
        foreach (var ch in text)
        {
            hash ^= ch;
            hash *= prime;
        }

        var name = declaration.Name;
        var sanitized = new StringBuilder(name.Length);
        foreach (var ch in name)
            sanitized.Append(char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_');
        return $"__o8_alias_{hash:x16}_{sanitized}";
    }

    private static List<TypeAliasDeclaration> CollectRawDeclarations(BlockStatement ast)
    {
        var declarations = new List<TypeAliasDeclaration>();
        foreach (var statement in ast.ImportStatements.Concat(ast.OtherStatements))
        {
            if (statement is TypeAliasDeclaration declaration)
                declarations.Add(declaration);
        }

        return declarations;
    }

    private static void RewriteNode(object? node, IReadOnlyDictionary<string, string> renameMap,
        HashSet<string> distinctNames, HashSet<object> visited)
    {
        if (node is null || node is string || node.GetType().IsPrimitive || node.GetType().IsEnum)
            return;
        if (node is SourcePosition or Type or MemberInfo or Delegate)
            return;
        if (!visited.Add(node))
            return;

        switch (node)
        {
            case LangId id:
                if (!string.IsNullOrWhiteSpace(id.AssumptionType))
                    id.AssumptionType = ReplaceTypeParameters(id.AssumptionType, renameMap);
                return;

            case TypeAliasDeclaration declaration:
                declaration.TargetType = ReplaceTypeParameters(declaration.TargetType, renameMap);
                if (!string.IsNullOrWhiteSpace(declaration.BaseType))
                {
                    var rewrittenBase = ReplaceTypeParameters(declaration.BaseType!, renameMap);
                    declaration.BaseType = rewrittenBase;
                    if (declaration.BroadTypes.Count > 0)
                    {
                        // 记录字段为构造时浅拷贝，声明位置强弱类型需替换基准类型记录。
                        declaration.RewriteBroadTypes(rewrittenBase);
                    }
                }
                break;

            case CallExpression call:
                if (distinctNames.Contains(call.Id.IdName) &&
                    renameMap.TryGetValue(call.Id.IdName, out var distinctKey))
                {
                    call.Id.IdName = distinctKey;
                }
                break;

            case FunctionCallExpression functionCall when
                functionCall.FunctionExpression is LangId callee &&
                distinctNames.Contains(callee.IdName) &&
                renameMap.TryGetValue(callee.IdName, out var functionKey):
                callee.IdName = functionKey;
                break;

            case GenericInstanceExpression generic:
                // 强类型别名不支持泛型参数；原样保留其余语义。
                if (generic.BaseExpression is LangId genericId &&
                    distinctNames.Contains(genericId.IdName) &&
                    renameMap.TryGetValue(genericId.IdName, out var genericKey))
                    genericId.IdName = genericKey;
                for (var index = 0; index < generic.TypeArguments.Count; index++)
                    generic.TypeArguments[index] = ReplaceTypeParameters(generic.TypeArguments[index], renameMap);
                break;

            case Operation { Opera: LangTokenType.Is or LangTokenType.IsNot or LangTokenType.As, Right: LangId target }:
                if (renameMap.TryGetValue(target.IdName, out var targetKey))
                    target.IdName = targetKey;
                break;

            case MatchCase { TypeAnnotation: { } caseType } matchCase:
                matchCase.TypeAnnotation = ReplaceTypeParameters(caseType, renameMap);
                break;

            case StructuralTypePattern typePattern:
                typePattern.TypeName = ReplaceTypeParameters(typePattern.TypeName, renameMap);
                break;

            case PatternConditionExpression { TypeName: { } conditionType } condition:
                condition.TypeName = ReplaceTypeParameters(conditionType, renameMap);
                break;

            case RecordFieldSyntax recordField:
                recordField.Type = ReplaceTypeParameters(recordField.Type, renameMap);
                break;

            case UnionTagFieldSyntax tagField:
                tagField.Type = ReplaceTypeParameters(tagField.Type, renameMap);
                break;

            case GenericParameter { DefaultType: { } defaultType } parameter:
                parameter.DefaultType = ReplaceTypeParameters(defaultType, renameMap);
                break;
        }

        if (node is IEnumerable enumerable and not string)
        {
            foreach (var item in enumerable)
                RewriteNode(item, renameMap, distinctNames, visited);
            return;
        }

        var type = node.GetType();
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length != 0) continue;
            object? value;
            try
            {
                value = property.GetValue(node);
            }
            catch (Exception exception) when (exception is TargetInvocationException or MemberAccessException
                                                  or NotSupportedException or ArgumentException)
            {
                continue;
            }

            RewriteNode(value, renameMap, distinctNames, visited);
        }

        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            object? value;
            try
            {
                value = field.GetValue(node);
            }
            catch (Exception exception) when (exception is TargetInvocationException or FieldAccessException
                                                  or NotSupportedException or ArgumentException)
            {
                continue;
            }

            RewriteNode(value, renameMap, distinctNames, visited);
        }
    }

    private static AliasInfo CreateInfo(TypeAliasDeclaration declaration, string? aliasName = null,
        string? displayName = null) =>
        new(displayName ?? aliasName ?? declaration.Name, declaration.TypeParameters, declaration.TargetType,
            declaration.Literals, declaration.BroadTypes, declaration.Refinement,
            declaration.IsDistinct, declaration.BaseType, declaration.Identity, declaration.Position)
        {
            Key = aliasName ?? declaration.Name
        };

    private static string ResolveDeclarationKey(BlockStatement ast, TypeAliasDeclaration declaration)
    {
        if (ModuleAliasTables.TryGetValue(ast, out var table) &&
            table.Keys.TryGetValue(declaration, out var key) &&
            !string.IsNullOrEmpty(key))
        {
            return key;
        }

        return declaration.Name;
    }


    private static Dictionary<string, AliasInfo> CollectExportedAliases(BlockStatement ast)
    {
        var exports = new Dictionary<string, AliasInfo>(StringComparer.Ordinal);
        var moduleTable = ModuleAliasTables.TryGetValue(ast, out var table) ? table : null;
        foreach (var statement in ast.ImportStatements.Concat(ast.OtherStatements))
        {
            if (statement is not TypeAliasDeclaration declaration) continue;
            var key = ResolveDeclarationKey(ast, declaration);
            exports[declaration.Name] = moduleTable is not null && key != declaration.Name
                ? CreateInfo(declaration, key, declaration.Name)
                : CreateInfo(declaration);
        }
        return exports;
    }


    /// <summary>
    /// 从模块块导出类型别名并按符号别名登记；返回本次按别名导入的类型名集合，供符号提取跳过。
    /// </summary>
    public static HashSet<string> ImportModuleAliases(BlockStatement moduleBlock,
        IReadOnlyList<string> requestedNames, IReadOnlyDictionary<string, string>? symbolAliases)
    {
        var aliases = CloneAliases();
        var declared = CollectExportedAliases(moduleBlock);
        var importedAliases = new HashSet<string>(StringComparer.Ordinal);
        foreach (var requested in requestedNames)
        {
            if (!declared.TryGetValue(requested, out var info))
                continue;
            var alias = symbolAliases is not null && symbolAliases.TryGetValue(requested, out var mapped)
                ? mapped
                : requested;
            var imported = CreateInfoFromInfo(info, alias);
            AddAliasWithConflictCheck(aliases, alias, imported);
            importedAliases.Add(requested);
        }

        PublishAliases(aliases);
        return importedAliases;
    }

    private static AliasInfo CreateInfoFromInfo(AliasInfo info, string aliasName) =>
        new(aliasName, info.TypeParameters, info.TargetType, info.Literals, info.BroadTypes,
            info.Refinement, info.IsDistinct, info.BaseType, info.Identity, info.Position)
        {
            Key = aliasName
        };

    /// <summary>
    /// 把模块声明的别名合并进当前别名表。模块体执行时允许临时遮蔽同名别名（调用方用快照恢复）；
    /// 导出到调用方时用 <paramref name="allowShadow"/> = false 检测跨模块同名冲突。
    /// </summary>
    public static void ImportAllModuleAliases(BlockStatement moduleBlock, bool allowShadow = true)
    {
        var aliases = CloneAliases();
        foreach (var (name, info) in CollectExportedAliases(moduleBlock))
        {
            var exported = CreateInfoFromInfo(info, name);
            if (allowShadow)
                aliases[name] = exported;
            else
                AddAliasWithConflictCheck(aliases, name, exported);
        }
        PublishAliases(aliases);
    }

    private static void AddAliasWithConflictCheck(Dictionary<string, AliasInfo> aliases, string name, AliasInfo info)
    {
        if (aliases.TryGetValue(name, out var existing) &&
            !string.Equals(existing.Identity, info.Identity, StringComparison.Ordinal))
        {
            throw new ContractDeclarationError(info.Position,
                $"类型别名 '{name}' 与已声明或已导入的同名别名冲突（原声明位于 {existing.Position.FileName ?? "当前程序"}:{existing.Position.Line}）");
        }

        aliases[name] = info;
    }


}
