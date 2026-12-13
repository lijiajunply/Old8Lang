using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.TypeSystem;

/// <summary>
/// 宿主对象 → 语言字典的转换回归（批次 42 Dapper）。
/// Dapper 的行对象只显式实现泛型 <see cref="IDictionary{TKey,TValue}"/> / <see cref="IReadOnlyDictionary{TKey,TValue}"/>，
/// 不实现非泛型 <see cref="System.Collections.IDictionary"/>，转换必须走泛型枚举而不是强转非泛型接口。
/// </summary>
[Collection("Sequential")]
public class HostDictionaryConversionTests
{
    /// <summary>
    /// 模拟 DapperRow：只显式实现 <see cref="IDictionary{TKey,TValue}"/>，键值全部显式实现。
    /// </summary>
    private sealed class ExplicitGenericRow : IDictionary<string, object>
    {
        private readonly Dictionary<string, object> _inner = new()
        {
            ["Name"] = "alice",
            ["Age"] = 30
        };

        object IDictionary<string, object>.this[string key]
        {
            get => _inner[key];
            set => _inner[key] = value;
        }

        ICollection<string> IDictionary<string, object>.Keys => _inner.Keys;
        ICollection<object> IDictionary<string, object>.Values => _inner.Values;
        int ICollection<KeyValuePair<string, object>>.Count => _inner.Count;
        bool ICollection<KeyValuePair<string, object>>.IsReadOnly => false;
        void IDictionary<string, object>.Add(string key, object value) => _inner.Add(key, value);
        bool IDictionary<string, object>.ContainsKey(string key) => _inner.ContainsKey(key);
        bool IDictionary<string, object>.Remove(string key) => _inner.Remove(key);

        bool IDictionary<string, object>.TryGetValue(string key, out object value) =>
            _inner.TryGetValue(key, out value!);

        void ICollection<KeyValuePair<string, object>>.Add(KeyValuePair<string, object> item) =>
            ((ICollection<KeyValuePair<string, object>>)_inner).Add(item);

        void ICollection<KeyValuePair<string, object>>.Clear() => _inner.Clear();

        bool ICollection<KeyValuePair<string, object>>.Contains(KeyValuePair<string, object> item) =>
            ((ICollection<KeyValuePair<string, object>>)_inner).Contains(item);

        void ICollection<KeyValuePair<string, object>>.CopyTo(KeyValuePair<string, object>[] array, int arrayIndex) =>
            ((ICollection<KeyValuePair<string, object>>)_inner).CopyTo(array, arrayIndex);

        bool ICollection<KeyValuePair<string, object>>.Remove(KeyValuePair<string, object> item) =>
            ((ICollection<KeyValuePair<string, object>>)_inner).Remove(item);

        IEnumerator<KeyValuePair<string, object>> IEnumerable<KeyValuePair<string, object>>.GetEnumerator() =>
            _inner.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _inner.GetEnumerator();
    }

    /// <summary>
    /// 只实现 <see cref="IReadOnlyDictionary{TKey,TValue}"/> 的宿主只读行对象。
    /// </summary>
    private sealed class ReadOnlyRow : IReadOnlyDictionary<string, object>
    {
        private readonly Dictionary<string, object> _inner = new()
        {
            ["Id"] = 7,
            ["Name"] = "bob"
        };

        public object this[string key] => _inner[key];
        public IEnumerable<string> Keys => _inner.Keys;
        public IEnumerable<object> Values => _inner.Values;
        public int Count => _inner.Count;
        public bool ContainsKey(string key) => _inner.ContainsKey(key);
        public bool TryGetValue(string key, out object value) => _inner.TryGetValue(key, out value!);

        public IEnumerator<KeyValuePair<string, object>> GetEnumerator() => _inner.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => _inner.GetEnumerator();
    }

    [Fact]
    public void ObjToValue_ExplicitGenericDictionaryOnly_ReturnsDictionaryLangValue()
    {
        var row = new ExplicitGenericRow();

        var result = LangValueType.ObjToValue(row);

        var dict = Assert.IsType<DictionaryLangValue>(result);
        Assert.Equal(2, dict.Value.Count);
        var name = Assert.Single(dict.Value, pair => pair.Key is StringLangValue { Value: "Name" });
        Assert.IsType<StringLangValue>(name.Value);
        Assert.Equal("alice", ((StringLangValue)name.Value).Value);
        var age = Assert.Single(dict.Value, pair => pair.Key is StringLangValue { Value: "Age" });
        Assert.IsType<IntLangValue>(age.Value);
        Assert.Equal(30, ((IntLangValue)age.Value).Value);
    }

    [Fact]
    public void ObjToValue_ReadOnlyDictionaryOnly_ReturnsDictionaryLangValue()
    {
        var row = new ReadOnlyRow();

        var result = LangValueType.ObjToValue(row);

        var dict = Assert.IsType<DictionaryLangValue>(result);
        Assert.Equal(2, dict.Value.Count);
        Assert.Contains(dict.Value, pair => pair.Key is StringLangValue { Value: "Name" }
                                             && pair.Value is StringLangValue { Value: "bob" });
    }

    [Fact]
    public void ObjToValue_StandardGenericDictionary_BehaviorUnchanged()
    {
        var source = new Dictionary<string, object> { ["Name"] = "carol", ["Age"] = 41 };

        var result = LangValueType.ObjToValue(source);

        var dict = Assert.IsType<DictionaryLangValue>(result);
        Assert.Equal(2, dict.Value.Count);
        Assert.Contains(dict.Value, pair => pair.Key is StringLangValue { Value: "Age" }
                                             && pair.Value is IntLangValue { Value: 41 });
    }
}
