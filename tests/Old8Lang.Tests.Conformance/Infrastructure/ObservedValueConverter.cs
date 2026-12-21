using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Execution;

namespace Old8Lang.Tests.Conformance.Infrastructure;

/// <summary>
/// 将解释器/IL 的 LangValueType 与 VM 的原生 CLR 对象归一化为类型化 <see cref="ObservedValue"/>。
/// 严格保留 Int 与 Double 等语言类型区别。
/// </summary>
public static class ObservedValueConverter
{
    public static ObservedValue FromLangValue(LangValueType? value)
    {
        if (value is null or NullLangValue)
        {
            return ObservedValue.Null();
        }

        return value switch
        {
            VoidLangValue => ObservedValue.Void(),
            IntLangValue intVal => ObservedValue.Int(intVal.Value),
            DoubleLangValue doubleVal => ObservedValue.Double(doubleVal.Value),
            BoolLangValue boolVal => ObservedValue.Bool(boolVal.Value),
            CharLangValue charVal => ObservedValue.Char(charVal.Value),
            StringLangValue strVal => ObservedValue.String(strVal.Value),
            ArrayLangValue arrVal => ObservedValue.Array(arrVal.GetItems().Select(FromLangValue).ToArray()),
            ListLangValue listVal => ObservedValue.List(listVal.GetItems().Select(FromLangValue).ToArray()),
            TupleLangValue tupleVal => ObservedValue.Tuple(tupleVal.GetItems().Select(FromLangValue).ToArray()),
            DictionaryLangValue dictVal => ObservedValue.Dictionary(
                dictVal.Value.Select(kv => new KeyValuePair<ObservedValue, ObservedValue>(
                    FromLangValue(kv.Key),
                    FromLangValue(kv.Value))).ToArray()),
            _ => ObservedValue.Object(value.TypeToString(), value.ToDisplayString())
        };
    }

    public static ObservedValue FromVmObject(object? value)
    {
        if (value is null)
        {
            return ObservedValue.Null();
        }

        if (value is LangValueType langValue)
        {
            return FromLangValue(langValue);
        }

        return value switch
        {
            int i => ObservedValue.Int(i),
            long l => ObservedValue.Int(l),
            short s => ObservedValue.Int(s),
            byte b => ObservedValue.Int(b),
            double d => ObservedValue.Double(d),
            float f => ObservedValue.Double(f),
            bool flag => ObservedValue.Bool(flag),
            char c => ObservedValue.Char(c),
            string str => ObservedValue.String(str),
            object?[] arr => ObservedValue.Array(arr.Select(FromVmObject).ToArray()),
            List<object?> list => ObservedValue.List(list.Select(FromVmObject).ToArray()),
            IDictionary dict => ConvertDictionary(dict),
            System.Runtime.CompilerServices.ITuple tuple => ConvertTuple(tuple),
            Array clrArray => ObservedValue.Array(clrArray.Cast<object?>().Select(FromVmObject).ToArray()),
            IList clrList => ObservedValue.List(clrList.Cast<object?>().Select(FromVmObject).ToArray()),
            _ => ObservedValue.Object(value.GetType().Name, value.ToString() ?? "")
        };
    }

    private static ObservedValue ConvertDictionary(IDictionary dict)
    {
        List<KeyValuePair<ObservedValue, ObservedValue>> entries = [];
        foreach (DictionaryEntry entry in dict)
        {
            entries.Add(new KeyValuePair<ObservedValue, ObservedValue>(
                FromVmObject(entry.Key),
                FromVmObject(entry.Value)));
        }

        return ObservedValue.Dictionary(entries);
    }

    private static ObservedValue ConvertTuple(System.Runtime.CompilerServices.ITuple tuple)
    {
        // VM 的多元素元组是右嵌套 Tuple；按登记的语言层元素展开，避免读到嵌套结构。
        if (TupleElementStore.TryGetElements(tuple, out var flat))
        {
            return ObservedValue.Tuple(flat.Select(FromVmObject).ToArray());
        }

        var items = new ObservedValue[tuple.Length];
        for (var i = 0; i < tuple.Length; i++)
        {
            items[i] = FromVmObject(tuple[i]);
        }

        return ObservedValue.Tuple(items);
    }
}
