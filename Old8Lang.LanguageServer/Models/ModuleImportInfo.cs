using Old8Lang.AST.Statement;
using Old8Lang.LangParser;

namespace Old8Lang.LanguageServer.Models;

/// <summary>
/// import 语句中的一个导入项及其源码位置（0-based LSP 位置）。
/// </summary>
public sealed class ImportSpecifierInfo
{
    /// <summary>模块导出的名称</summary>
    public required string Name { get; init; }

    /// <summary>导入后在本文件使用的本地名称（无别名时与 <see cref="Name"/> 相同）</summary>
    public required string Alias { get; init; }

    /// <summary>导出名称 token 的位置</summary>
    public required SourceLocation NameLocation { get; init; }

    /// <summary>别名 token 的位置；没有显式别名时与 <see cref="NameLocation"/> 相同</summary>
    public required SourceLocation AliasLocation { get; init; }

    /// <summary>是否存在显式别名（<c>a as b</c>）</summary>
    public bool HasExplicitAlias => !string.Equals(Name, Alias, StringComparison.Ordinal);

    /// <summary>在本文件可见的本地名称</summary>
    public string LocalName => Alias;
}

/// <summary>
/// 一条 import 语句的静态索引信息。
/// </summary>
public sealed class ModuleImportInfo
{
    /// <summary>模块名或路径（AST 中的 ImportString）</summary>
    public required string ModuleName { get; init; }

    /// <summary>模块别名（<c>import "mod" as m</c>）</summary>
    public string? ModuleAlias { get; init; }

    /// <summary>是否选择性导入（<c>import { a } from "mod"</c>）</summary>
    public bool IsSelective { get; init; }

    /// <summary>是否动态导入（模块名在运行时计算）</summary>
    public bool IsDynamic { get; init; }

    /// <summary>是否懒导入</summary>
    public bool IsLazy { get; init; }

    /// <summary>整个 import 语句在源码中的范围（0-based）</summary>
    public required SourceLocation StatementLocation { get; init; }

    /// <summary>import 语句结束位置（0-based，含末尾 token）</summary>
    public required SourceLocation EndLocation { get; init; }

    /// <summary>模块名 token 的位置（0-based）</summary>
    public required SourceLocation ModuleNameLocation { get; init; }

    /// <summary>模块别名 token 的位置（0-based）；没有别名时为默认位置</summary>
    public required SourceLocation ModuleAliasLocation { get; init; }

    /// <summary>选择性导入项</summary>
    public List<ImportSpecifierInfo> Specifiers { get; init; } = [];

    /// <summary>是否为不带别名、不带选择项的普通导入</summary>
    public bool IsPlainImport => !IsSelective && string.IsNullOrEmpty(ModuleAlias);

    /// <summary>判断 0-based 位置是否落在本 import 语句范围内</summary>
    public bool ContainsPosition(int line, int column)
    {
        if (line < StatementLocation.Line || line > EndLocation.Line)
        {
            return false;
        }

        if (line == StatementLocation.Line && column < StatementLocation.Column)
        {
            return false;
        }

        if (line == EndLocation.Line && column > EndLocation.Column)
        {
            return false;
        }

        return true;
    }
}

/// <summary>
/// 从 AST 与 token 流提取 import 语句及其源码位置。
/// </summary>
public static class ModuleImportExtractor
{
    public static List<ModuleImportInfo> Extract(BlockStatement? ast, List<LangToken> tokens, string uri)
    {
        if (ast == null)
        {
            return [];
        }

        var statements = ast.ImportStatements
            .Concat(ast.OtherStatements)
            .OfType<ImportStatement>()
            .OrderBy(statement => statement.Position.Line)
            .ThenBy(statement => statement.Position.Column)
            .ToList();

        var result = new List<ModuleImportInfo>(statements.Count);
        foreach (var statement in statements)
        {
            result.Add(Build(statement, tokens, uri));
        }

        return result;
    }

    private static ModuleImportInfo Build(ImportStatement statement, List<LangToken> tokens, string uri)
    {
        var moduleName = statement.ImportString ?? string.Empty;
        var startIndex = FindStartToken(tokens, statement.Position);
        var moduleNameTokenIndex = FindTokenAtPosition(
            tokens,
            statement.ModuleNamePosition,
            moduleName,
            startIndex);

        var startToken = startIndex >= 0 && startIndex < tokens.Count ? tokens[startIndex] : default;
        var moduleNameToken = moduleNameTokenIndex >= 0 && moduleNameTokenIndex < tokens.Count
            ? tokens[moduleNameTokenIndex]
            : startToken;

        var statementLocation = ToLocation(
            uri,
            startToken.Line > 0 ? startToken.Line : Math.Max(1, statement.Position.Line),
            startToken.Line > 0 ? startToken.Column : Math.Max(0, statement.Position.Column),
            startToken.Value?.Length ?? 0);

        var moduleNameLocation = moduleNameTokenIndex >= 0
            ? ToLocation(uri, moduleNameToken.Line, moduleNameToken.Column, moduleNameToken.Value?.Length ?? moduleName.Length)
            : statementLocation;

        var aliasTokenIndex = ImportTokenHelper.FindIdentifierAt(tokens, statement.ModuleAliasPosition, statement.ModuleAlias);
        if (aliasTokenIndex < 0 && !string.IsNullOrEmpty(statement.ModuleAlias))
        {
            aliasTokenIndex = FindAliasTokenAfterModuleName(tokens, moduleNameTokenIndex, statement.ModuleAlias);
        }

        var moduleAliasLocation = aliasTokenIndex >= 0
            ? ToLocation(uri, tokens[aliasTokenIndex].Line, tokens[aliasTokenIndex].Column, tokens[aliasTokenIndex].Value?.Length ?? statement.ModuleAlias?.Length ?? 0)
            : statementLocation;

        var specifiers = BuildSpecifiers(statement, tokens, uri, startIndex, moduleNameTokenIndex, out var lastSpecifierTokenIndex);

        var endIndex = Math.Max(startIndex, Math.Max(moduleNameTokenIndex, Math.Max(lastSpecifierTokenIndex, aliasTokenIndex)));
        if (endIndex < 0 || endIndex >= tokens.Count)
        {
            endIndex = startIndex;
        }

        var endToken = endIndex >= 0 && endIndex < tokens.Count ? tokens[endIndex] : startToken;
        var endLocation = ToLocation(
            uri,
            endToken.Line > 0 ? endToken.Line : statementLocation.Line + 1,
            endToken.Column,
            endToken.Value?.Length ?? 0);

        return new ModuleImportInfo
        {
            ModuleName = moduleName,
            ModuleAlias = statement.ModuleAlias,
            IsSelective = statement.IsSelective,
            IsDynamic = statement.IsDynamicImport,
            IsLazy = statement.IsLazy,
            StatementLocation = statementLocation,
            EndLocation = endLocation,
            ModuleNameLocation = moduleNameLocation,
            ModuleAliasLocation = moduleAliasLocation,
            Specifiers = specifiers
        };
    }

    private static List<ImportSpecifierInfo> BuildSpecifiers(
        ImportStatement statement,
        List<LangToken> tokens,
        string uri,
        int startIndex,
        int moduleNameTokenIndex,
        out int lastTokenIndex)
    {
        lastTokenIndex = -1;
        if (statement.Specifiers.Count == 0 || tokens.Count == 0)
        {
            return [];
        }

        var limit = moduleNameTokenIndex >= 0 ? moduleNameTokenIndex : tokens.Count;
        var result = new List<ImportSpecifierInfo>(statement.Specifiers.Count);
        var cursor = Math.Max(0, startIndex);

        foreach (var specifier in statement.Specifiers)
        {
            var nameIndex = -1;
            for (var i = cursor; i < limit; i++)
            {
                if (tokens[i].Type == LangTokenType.Identifier &&
                    string.Equals(tokens[i].Value, specifier.Name, StringComparison.Ordinal))
                {
                    nameIndex = i;
                    break;
                }
            }

            if (nameIndex < 0)
            {
                continue;
            }

            var nameLocation = ToLocation(uri, tokens[nameIndex].Line, tokens[nameIndex].Column, tokens[nameIndex].Value.Length);
            var aliasIndex = -1;
            var aliasLocation = nameLocation;

            if (nameIndex + 2 < limit &&
                tokens[nameIndex + 1].Type == LangTokenType.As &&
                tokens[nameIndex + 2].Type == LangTokenType.Identifier)
            {
                aliasIndex = nameIndex + 2;
                aliasLocation = ToLocation(
                    uri,
                    tokens[aliasIndex].Line,
                    tokens[aliasIndex].Column,
                    tokens[aliasIndex].Value.Length);
            }

            lastTokenIndex = Math.Max(lastTokenIndex, aliasIndex >= 0 ? aliasIndex : nameIndex);
            cursor = (aliasIndex >= 0 ? aliasIndex : nameIndex) + 1;

            result.Add(new ImportSpecifierInfo
            {
                Name = specifier.Name,
                Alias = specifier.Alias,
                NameLocation = nameLocation,
                AliasLocation = aliasLocation
            });
        }

        return result;
    }

    private static int FindStartToken(List<LangToken> tokens, SourcePosition position)
    {
        var line = Math.Max(1, position.Line);
        var column = Math.Max(0, position.Column);
        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type == LangTokenType.Import &&
                tokens[i].Line == line &&
                tokens[i].Column == column)
            {
                return i;
            }
        }

        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type == LangTokenType.Import && tokens[i].Line == line)
            {
                return i;
            }
        }

        return tokens.Count > 0 ? 0 : -1;
    }

    private static int FindTokenAtPosition(
        List<LangToken> tokens,
        SourcePosition position,
        string value,
        int startIndex)
    {
        if (tokens.Count == 0)
        {
            return -1;
        }

        if (position.Line > 0)
        {
            for (var i = Math.Max(0, startIndex); i < tokens.Count; i++)
            {
                if (tokens[i].Line == position.Line && tokens[i].Column == position.Column)
                {
                    return i;
                }
            }
        }

        var from = Math.Max(0, startIndex);
        for (var i = from; i < tokens.Count; i++)
        {
            if (tokens[i].Line != tokens[Math.Min(from, tokens.Count - 1)].Line &&
                i > from)
            {
                break;
            }

            if (string.Equals(tokens[i].Value, value, StringComparison.Ordinal) ||
                string.Equals(tokens[i].Value, $"\"{value}\"", StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindAliasTokenAfterModuleName(
        List<LangToken> tokens,
        int moduleNameTokenIndex,
        string? alias)
    {
        if (moduleNameTokenIndex < 0 || string.IsNullOrEmpty(alias))
        {
            return -1;
        }

        for (var i = moduleNameTokenIndex + 1; i < tokens.Count; i++)
        {
            if (tokens[i].Type == LangTokenType.As &&
                i + 1 < tokens.Count &&
                tokens[i + 1].Type == LangTokenType.Identifier &&
                string.Equals(tokens[i + 1].Value, alias, StringComparison.Ordinal))
            {
                return i + 1;
            }
        }

        return -1;
    }

    private static SourceLocation ToLocation(string uri, int line, int column, int length)
    {
        return new SourceLocation
        {
            Uri = uri,
            Line = Math.Max(0, line - 1),
            Column = Math.Max(0, column),
            EndLine = Math.Max(0, line - 1),
            EndColumn = Math.Max(0, column) + Math.Max(0, length)
        };
    }
}

/// <summary>
/// import 相关 token 查找辅助。
/// </summary>
internal static class ImportTokenHelper
{
    public static int FindIdentifierAt(List<LangToken> tokens, SourcePosition position, string? name)
    {
        if (tokens.Count == 0 || position.Line <= 0 || string.IsNullOrEmpty(name))
        {
            return -1;
        }

        for (var i = 0; i < tokens.Count; i++)
        {
            if (tokens[i].Type == LangTokenType.Identifier &&
                tokens[i].Line == position.Line &&
                tokens[i].Column == position.Column &&
                string.Equals(tokens[i].Value, name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }
}
