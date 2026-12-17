using System.Diagnostics.CodeAnalysis;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;

namespace Old8Lang.Runtime;

/// <summary>将集合语法构造成现有运行时值。</summary>
internal static class LiteralCollectionRuntimeFactory
{
    internal static NestedIndexAccess CreateNestedIndex(NestedIndexExpression node) => new(node.Target, node.Index, node.Position, node.IsSafe);
    internal static NestedSliceAccess CreateNestedSlice(NestedSliceExpression node) => new(node.Target, node.Start, node.End, node.Step, node.Position);

    internal static bool TryCreateNestedIndex(LangExpression? expression, [NotNullWhen(true)] out NestedIndexAccess? item)
    {
        if (expression is NestedIndexExpression syntax)
        {
            item = CreateNestedIndex(syntax);
            return true;
        }
        if (expression is NestedIndexAccess legacy)
        {
            item = legacy;
            return true;
        }
        item = null;
        return false;
    }

    internal static LangListItem CreateIndex(IndexExpression node) => new(node.Target, node.Key, node.Position, node.IsSafe);

    internal static bool TryCreateIndex(LangExpression? expression, [NotNullWhen(true)] out LangListItem? item)
    {
        if (expression is IndexExpression syntax)
        {
            item = CreateIndex(syntax);
            return true;
        }
        if (expression is LangListItem legacy)
        {
            item = legacy;
            return true;
        }
        item = null;
        return false;
    }

    internal static SliceLangValue CreateSlice(SliceExpression node) =>
        new(node.Id, node.Start, node.End, node.Step) { Position = node.Position };

    internal static RangeLangValue CreateRange(RangeLiteralExpression node) =>
        new(node.Start, node.End, node.Position, node.IncludeStart, node.IncludeEnd, node.Step);

    internal static TupleLangValue CreateTuple(TupleLiteralExpression node)
    {
        var elements = new List<LangExpression>(node.Elements.Count);
        foreach (var element in node.Elements)
        {
            elements.Add(element);
        }

        List<string?>? fieldNames = null;
        if (node.FieldNames is not null)
        {
            fieldNames = new List<string?>(node.FieldNames.Count);
            foreach (var fieldName in node.FieldNames)
            {
                fieldNames.Add(fieldName);
            }
        }

        return new TupleLangValue(elements, fieldNames, node.Position);
    }

    internal static DictionaryLangValue CreateDictionary(DictionaryLiteralExpression node)
    {
        var entries = new List<TupleLangValue>(node.Entries.Count);
        foreach (var entry in node.Entries)
        {
            entries.Add(new TupleLangValue(entry.Key, entry.Value, node.Position));
        }

        return new DictionaryLangValue(entries, position: node.Position);
    }

    internal static ListLangValue CreateList(ListLiteralExpression node)
    {
        var elements = new List<LangExpression>(node.Elements.Count);
        foreach (var element in node.Elements)
        {
            elements.Add(element);
        }

        return new ListLangValue(elements, position: node.Position);
    }
}
