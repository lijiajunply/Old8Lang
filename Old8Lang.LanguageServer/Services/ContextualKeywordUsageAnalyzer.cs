using System.Collections;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 基于语法树与声明区间收集真正作为语法词使用的上下文关键字 Token 索引。
/// 普通同名标识符不在集合中，仍交给符号解析分类。
/// </summary>
public static class ContextualKeywordUsageAnalyzer
{
    public static HashSet<int> Analyze(DocumentParseResult document)
    {
        var result = new HashSet<int>();
        if (document.Tokens == null)
        {
            return result;
        }

        if (document.Ast != null)
        {
            var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
            Walk(document.Ast, visited, document, result, insideClass: false);
        }

        var tokens = document.Tokens;
        for (var i = 0; i + 2 < tokens.Count; i++)
        {
            if (ContextualKeywordRegistry.HasIdentity(tokens[i], ContextualKeywordType.Dsl) &&
                tokens[i + 1].Type == LangTokenType.Identifier &&
                tokens[i + 2].Type == LangTokenType.RawDslBlock)
            {
                result.Add(i);
            }
        }

        return result;
    }

    private static void Walk(object value, HashSet<object> visited, DocumentParseResult document,
        HashSet<int> result, bool insideClass)
    {
        if (value is not IOldLangTree node || !visited.Add(node))
        {
            return;
        }

        ProcessNode(node, document, result, insideClass);
        var childInsideClass = insideClass || node is ClassSyntax or ClassInit;

        var type = node.GetType();
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
        {
            if (field.Name is "Parent" or "_parent" || field.IsStatic)
                continue;

            object? fieldValue;
            try
            {
                fieldValue = field.GetValue(node);
            }
            catch (Exception caughtException) when (caughtException is TargetInvocationException or AmbiguousMatchException or ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
                continue;
            }

            WalkValue(fieldValue, visited, document, result, childInsideClass);
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || !property.CanRead ||
                property.Name is "Position" or "Count" or "Item" or "Parent" or "Scope" or "Manager")
                continue;

            object? propertyValue;
            try
            {
                propertyValue = property.GetValue(node);
            }
            catch (Exception caughtException) when (caughtException is TargetInvocationException or AmbiguousMatchException or ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
                continue;
            }

            WalkValue(propertyValue, visited, document, result, childInsideClass);
        }
    }

    private static void WalkValue(object? value, HashSet<object> visited, DocumentParseResult document,
        HashSet<int> result, bool insideClass)
    {
        switch (value)
        {
            case IOldLangTree tree:
                Walk(tree, visited, document, result, insideClass);
                break;
            case string:
                break;
            case IDictionary dictionary:
                foreach (DictionaryEntry entry in dictionary)
                {
                    if (entry.Value is not null)
                        WalkValue(entry.Value, visited, document, result, insideClass);
                }
                break;
            case IEnumerable enumerable:
                foreach (var item in enumerable)
                {
                    if (item is IOldLangTree itemTree)
                        Walk(itemTree, visited, document, result, insideClass);
                }
                break;
        }
    }

    private static void ProcessNode(IOldLangTree node, DocumentParseResult document, HashSet<int> result,
        bool insideClass)
    {
        switch (node)
        {
            case NameOfExpression nameOf:
                MarkAt(document, nameOf.Position, ContextualKeywordType.Nameof, result);
                break;

            case ClassInit classInit when classInit.Syntax.IsUnion:
                MarkAt(document, classInit.Position, ContextualKeywordType.Union, result);
                break;

            case ClassFuncInitStatement method:
                MarkAccessor(method, document, result);
                break;

            case ExternStatement externStatement:
                MarkExternCallingConventions(externStatement, document, result);
                break;

            case FunctionSyntax functionSyntax:
                foreach (var clause in functionSyntax.ContractClauses)
                {
                    if (clause.Kind == ContractClauseKind.Requires)
                    {
                        MarkAt(document, clause.Position, ContextualKeywordType.Requires, result);
                    }
                    else if (clause.Kind == ContractClauseKind.Ensures)
                    {
                        MarkAt(document, clause.Position, ContextualKeywordType.Ensures, result);
                        MarkResultReferences(clause.Predicate, document, result,
                            new HashSet<object>(ReferenceEqualityComparer.Instance));
                        if (insideClass && !functionSyntax.IsAsync)
                        {
                            MarkContextualIdentifiers(clause.Predicate, ContextualKeywordType.Old, document, result,
                                new HashSet<object>(ReferenceEqualityComparer.Instance));
                        }
                    }
                }

                break;

            case ClassSyntax classSyntax:
                foreach (var invariant in classSyntax.Invariants)
                    MarkAt(document, invariant.Position, ContextualKeywordType.Invariant, result);
                break;

            case WhileStatement loop:
                foreach (var invariant in loop.Invariants)
                    MarkAt(document, invariant.Position, ContextualKeywordType.Invariant, result);
                break;

            case TypeAliasDeclaration alias:
                MarkAt(document, alias.Position,
                    alias.IsDistinct ? ContextualKeywordType.Distinct : ContextualKeywordType.Type, result);
                if (alias.Refinement is not null)
                {
                    MarkContextualIdentifiers(alias.Refinement, ContextualKeywordType.Value, document, result,
                        new HashSet<object>(ReferenceEqualityComparer.Instance));
                }
                break;

            case ComptimeExpression comptime:
                MarkAt(document, comptime.Position, ContextualKeywordType.Comptime, result);
                break;

            case AsyncScopeStatement scopeStatement:
                MarkFollowingKeyword(document, scopeStatement.Position, ContextualKeywordType.Scope, result);
                break;

        }
    }

    private static void MarkContextualIdentifiers(object? value, ContextualKeywordType expected,
        DocumentParseResult document, HashSet<int> result, HashSet<object> visited)
    {
        if (value is null || value is string || !visited.Add(value)) return;
        if (value is LangId id && id.ContextualKeyword == expected)
            MarkAt(document, id.Position, expected, result);
        if (value is not (LangExpression or IOldLangTree or IEnumerable)) return;
        var type = value.GetType();
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
        {
            if (field.Name is "Parent" or "_parent" || field.IsStatic) continue;
            object? fieldValue;
            try { fieldValue = field.GetValue(value); }
            catch (Exception caughtException) when (caughtException is TargetInvocationException or AmbiguousMatchException or ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) { continue; }
            MarkContextualIdentifiersValue(fieldValue, expected, document, result, visited);
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || !property.CanRead ||
                property.Name is "Position" or "Count" or "Item" or "Parent" or "Scope" or "Manager")
                continue;
            object? propertyValue;
            try { propertyValue = property.GetValue(value); }
            catch (Exception caughtException) when (caughtException is TargetInvocationException or AmbiguousMatchException or ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) { continue; }
            MarkContextualIdentifiersValue(propertyValue, expected, document, result, visited);
        }
    }

    private static void MarkContextualIdentifiersValue(object? value, ContextualKeywordType expected,
        DocumentParseResult document, HashSet<int> result, HashSet<object> visited)
    {
        switch (value)
        {
            case string:
                break;
            case IOldLangTree or IEnumerable:
                MarkContextualIdentifiers(value, expected, document, result, visited);
                break;
        }
    }

    private static void MarkFollowingKeyword(DocumentParseResult document, SourcePosition position,
        ContextualKeywordType expected, HashSet<int> result)
    {
        var match = FindAt(document, position);
        if (match is null || document.Tokens is not { } tokens) return;
        for (var index = match.Value.Index; index < Math.Min(tokens.Count, match.Value.Index + 3); index++)
        {
            if (tokens[index].ContextualKeyword == expected)
            {
                result.Add(index);
                return;
            }
        }
    }

    private static void MarkResultReferences(
        object? value,
        DocumentParseResult document,
        HashSet<int> result,
        HashSet<object> visited)
    {
        if (value is null || value is string || !visited.Add(value))
        {
            return;
        }

        if (value is LangId id && id.ContextualKeyword == ContextualKeywordType.Result)
        {
            MarkAt(document, id.Position, ContextualKeywordType.Result, result);
        }

        switch (value)
        {
            case LangId:
            case IEnumerable:
                break;
        }

        foreach (var field in value.GetType().GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
        {
            if (field.Name is "Parent" or "_parent" || field.IsStatic)
                continue;

            object? fieldValue;
            try
            {
                fieldValue = field.GetValue(value);
            }
            catch (Exception caughtException) when (caughtException is TargetInvocationException or AmbiguousMatchException or ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
                continue;
            }

            MarkResultReferencesValue(fieldValue, document, result, visited);
        }

        foreach (var property in value.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length > 0 || !property.CanRead ||
                property.Name is "Position" or "Count" or "Item" or "Parent" or "Scope" or "Manager")
                continue;

            object? propertyValue;
            try
            {
                propertyValue = property.GetValue(value);
            }
            catch (Exception caughtException) when (caughtException is TargetInvocationException or AmbiguousMatchException or ReflectionTypeLoadException or MemberAccessException or ArgumentException or NotSupportedException or InvalidOperationException or TypeLoadException) {
                continue;
            }

            MarkResultReferencesValue(propertyValue, document, result, visited);
        }
    }

    private static void MarkResultReferencesValue(
        object? value,
        DocumentParseResult document,
        HashSet<int> result,
        HashSet<object> visited)
    {
        switch (value)
        {
            case null:
            case string:
                return;
            case IOldLangTree tree:
                MarkResultReferences(tree, document, result, visited);
                break;
            case IDictionary dictionary:
                foreach (DictionaryEntry entry in dictionary)
                    MarkResultReferencesValue(entry.Value, document, result, visited);
                break;
            case IEnumerable enumerable:
                foreach (var item in enumerable)
                    MarkResultReferencesValue(item, document, result, visited);
                break;
        }
    }

    private static void MarkAccessor(ClassFuncInitStatement method, DocumentParseResult document, HashSet<int> result)
    {
        var name = method.Id.IdName;
        ContextualKeywordType? expected;
        if (name.StartsWith(PropertyRuntime.GetterPrefix, StringComparison.Ordinal))
            expected = ContextualKeywordType.Get;
        else if (name.StartsWith(PropertyRuntime.InitSetterPrefix, StringComparison.Ordinal))
            expected = ContextualKeywordType.Init;
        else if (name.StartsWith(PropertyRuntime.SetterPrefix, StringComparison.Ordinal))
            expected = ContextualKeywordType.Set;
        else
            return;

        var tokens = document.Tokens!;
        var position = method.Function.Position.Line > 0 ? method.Function.Position : method.Position;
        var match = FindAt(document, position);
        if (match == null)
            return;

        var index = match.Value.Index;
        while (index < tokens.Count &&
               tokens[index].Type is LangTokenType.Public or LangTokenType.Private or LangTokenType.Protected)
        {
            index++;
        }

        if (index + 1 < tokens.Count &&
            tokens[index].ContextualKeyword == expected &&
            tokens[index + 1].Type is LangTokenType.Arrow or LangTokenType.FatArrow or LangTokenType.LeftBrace or LangTokenType.Semicolon)
        {
            result.Add(index);
        }
    }

    private static void MarkExternCallingConventions(
        ExternStatement externStatement, DocumentParseResult document, HashSet<int> result)
    {
        var tokens = document.Tokens!;
        var externMatch = FindAt(document, externStatement.Position);
        if (externMatch != null)
        {
            var index = externMatch.Value.Index;
            for (var i = index + 1; i < tokens.Count && i <= index + 3; i++)
            {
                if (tokens[i].Type != LangTokenType.String)
                    continue;

                if (i + 1 < tokens.Count && ContextualKeywordRegistry.IsCallingConvention(tokens[i + 1]))
                    result.Add(i + 1);
                break;
            }
        }

        foreach (var function in externStatement.Functions)
        {
            if (function.FunctionSignature == null)
                continue;

            var functionMatch = FindAt(document, function.FunctionSignature.Position);
            if (functionMatch != null && functionMatch.Value.Index > 0 &&
                ContextualKeywordRegistry.IsCallingConvention(tokens[functionMatch.Value.Index - 1]))
            {
                result.Add(functionMatch.Value.Index - 1);
            }
        }
    }

    private static void MarkAt(
        DocumentParseResult document, SourcePosition position, ContextualKeywordType expected, HashSet<int> result)
    {
        var match = FindAt(document, position);
        if (match != null && match.Value.Token.ContextualKeyword == expected)
            result.Add(match.Value.Index);
    }

    private static (LangToken Token, int Index)? FindAt(DocumentParseResult document, SourcePosition position)
    {
        if (position.Line <= 0)
            return null;

        return document.TokenIndex.FindTokenAtPosition(position.Line - 1, position.Column);
    }
}
