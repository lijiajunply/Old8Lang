using System.Text;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Visitor;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 原生哈希集合：按语言值相等/哈希语义去重，支持 O(1) 成员判定、集合运算与迭代。
/// 不提供独立字面量，通过 <c>Set(…)</c> / <c>Set&lt;T&gt;()</c> 构造。
/// </summary>
public partial class SetLangValue : LangValueType, ILangList
{
    private readonly HashSet<LangValueType> _items;

    public string? ElementType { get; set; }

    public int Count => _items.Count;
    public int Length => _items.Count;

    public SetLangValue(SourcePosition position = default) : base(position)
    {
        _items = new HashSet<LangValueType>(LangValueSetComparer.Instance);
    }

    public SetLangValue(IEnumerable<LangValueType> values, string? elementType = null,
        SourcePosition position = default) : base(position)
    {
        ElementType = elementType;
        _items = new HashSet<LangValueType>(LangValueSetComparer.Instance);
        foreach (var value in values)
            AddInternal(value, position, validate: true);
    }

    private LangValueType NormalizeElement(LangValueType value, SourcePosition position, bool validate)
    {
        if (!validate || string.IsNullOrWhiteSpace(ElementType))
            return value;

        var effectivePosition = position.Line > 0 ? position : value.Position;
        return TypeChecker.ValidateAssignmentValue(ElementType, value, effectivePosition,
            "集合元素", $"集合元素类型不匹配（期望 {ElementType}）");
    }

    private void AddInternal(LangValueType value, SourcePosition position, bool validate)
    {
        var normalized = NormalizeElement(value, position, validate);
        _items.Add(normalized);
    }

    public bool Add(LangValueType value, SourcePosition position = default)
    {
        var normalized = NormalizeElement(value, position, validate: true);
        return _items.Add(normalized);
    }

    public bool Remove(LangValueType value) => _items.Remove(value);

    public bool Contains(LangValueType value) => _items.Contains(value);

    public void Clear() => _items.Clear();

    public ListLangValue ToListLangValue(SourcePosition position = default) =>
        new([.. _items], ElementType, position.Line > 0 ? position : Position);

    public IEnumerable<LangValueType> Snapshot() => [.. _items];

    public override TResult Accept<TResult>(IVisitor<TResult> visitor) =>
        typeof(TResult).IsAssignableFrom(typeof(SetLangValue))
            ? (TResult)(object)this
            : throw new NotSupportedException("Set 值只能作为运行期值参与解释执行");

    public override string TypeToString() => "Set";

    public override object GetValue() => this;

    public override string ToString() =>
        "Set{" + string.Join(", ", _items.Select(item => item.ToString())) + "}";

    public override bool Equal(LangValueType? otherValueType)
    {
        if (ReferenceEquals(this, otherValueType)) return true;
        if (otherValueType is not SetLangValue other) return false;
        if (Count != other.Count) return false;
        return _items.All(other._items.Contains);
    }

    public override int GetHashCode() => LangValueSetComparer.UnorderedHash(_items);

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        if (dotExpression is LangId id)
        {
            return id.IdName switch
            {
                "Count" or "Length" => new IntLangValue(Count, id.Position),
                _ => throw new AttributeError(id, id.IdName, TypeToString())
            };
        }

        if (dotExpression is Instance instance)
        {
            var arguments = instance.Ids
                .Select(argument => argument.Accept(RuntimeVisitors.CreateInterpreter(manager)))
                .ToList();
            if (instance.NamedArgs is { Count: > 0 })
            {
                var names = GetParameterNames(instance.Id.IdName);
                if (names is null)
                {
                    throw new ArgumentError(instance.Position,
                        $"Set.{instance.Id.IdName} 不支持命名参数");
                }

                var ordered = new LangValueType?[names.Length];
                for (var i = 0; i < arguments.Count && i < ordered.Length; i++)
                    ordered[i] = arguments[i];
                foreach (var named in instance.NamedArgs)
                {
                    var index = Array.IndexOf(names, named.Name);
                    if (index < 0)
                        throw new ArgumentError(named.Position,
                            $"Set.{instance.Id.IdName} 没有名为 '{named.Name}' 的参数");
                    if (ordered[index] is not null)
                        throw new ArgumentError(named.Position,
                            $"参数 '{named.Name}' 已经通过位置参数提供");
                    ordered[index] = named.Value.Accept(RuntimeVisitors.CreateInterpreter(manager));
                }

                arguments = [.. ordered.Where(value => value is not null).Select(value => value!)];
            }

            try
            {
                return InvokeMethod(instance.Id.IdName, arguments, instance.Position);
            }
            catch (AttributeError)
            {
                return instance.FromClassToResult(this, manager);
            }
        }

        return base.Dot(dotExpression, manager);
    }

    private static string[]? GetParameterNames(string methodName) => methodName.ToLowerInvariant() switch
    {
        "add" or "remove" or "contains" => ["item"],
        "union" or "intersect" or "except" or "symmetricexcept" or "issubsetof" or "issupersetof" => ["other"],
        _ => null
    };

    public LangValueType InvokeMethod(string methodName, IReadOnlyList<LangValueType> arguments,
        SourcePosition position)
    {
        var key = methodName.ToLowerInvariant();
        switch (key)
        {
            case "add":
                ExpectCount(arguments, 1, methodName, position);
                return new BoolLangValue(Add(arguments[0], position), position);
            case "remove":
                ExpectCount(arguments, 1, methodName, position);
                return new BoolLangValue(Remove(arguments[0]), position);
            case "contains":
                ExpectCount(arguments, 1, methodName, position);
                return new BoolLangValue(Contains(arguments[0]), position);
            case "clear":
                ExpectCount(arguments, 0, methodName, position);
                Clear();
                return new VoidLangValue(position);
            case "count":
                ExpectCount(arguments, 0, methodName, position);
                return new IntLangValue(Count, position);
            case "tolist":
                ExpectCount(arguments, 0, methodName, position);
                return ToListLangValue(position);
            case "union":
                return SetOperation(arguments, methodName, position, SetOperationKind.Union);
            case "intersect":
                return SetOperation(arguments, methodName, position, SetOperationKind.Intersect);
            case "except":
                return SetOperation(arguments, methodName, position, SetOperationKind.Except);
            case "symmetricexcept":
                return SetOperation(arguments, methodName, position, SetOperationKind.SymmetricExcept);
            case "issubsetof":
            {
                ExpectCount(arguments, 1, methodName, position);
                var other = CollectOther(arguments[0], methodName, position);
                return new BoolLangValue(_items.All(other.Contains), position);
            }
            case "issupersetof":
            {
                ExpectCount(arguments, 1, methodName, position);
                var other = CollectOther(arguments[0], methodName, position);
                return new BoolLangValue(other.All(_items.Contains), position);
            }
            default:
                throw new AttributeError(position, methodName, TypeToString());
        }
    }

    private enum SetOperationKind { Union, Intersect, Except, SymmetricExcept }

    private LangValueType SetOperation(IReadOnlyList<LangValueType> arguments, string methodName,
        SourcePosition position, SetOperationKind kind)
    {
        ExpectCount(arguments, 1, methodName, position);
        var other = CollectOther(arguments[0], methodName, position);
        var result = new SetLangValue(position) { ElementType = ElementType };
        switch (kind)
        {
            case SetOperationKind.Union:
                foreach (var item in _items) result.AddInternal(item, position, validate: false);
                foreach (var item in other) result.AddInternal(item, position, validate: true);
                break;
            case SetOperationKind.Intersect:
                foreach (var item in _items)
                    if (other.Contains(item)) result.AddInternal(item, position, validate: false);
                break;
            case SetOperationKind.Except:
                foreach (var item in _items)
                    if (!other.Contains(item)) result.AddInternal(item, position, validate: false);
                break;
            case SetOperationKind.SymmetricExcept:
                foreach (var item in _items)
                    if (!other.Contains(item)) result.AddInternal(item, position, validate: false);
                foreach (var item in other)
                    if (!_items.Contains(item)) result.AddInternal(item, position, validate: true);
                break;
        }

        return result;
    }

    private static HashSet<LangValueType> CollectOther(LangValueType value, string methodName,
        SourcePosition position)
    {
        IEnumerable<LangValueType> items = value switch
        {
            SetLangValue set => set._items,
            ILangList list => list.GetItems(),
            _ => throw new TypeError(position, "Set 或集合", value.TypeToString(),
                $"Set.{methodName} 的参数必须是 Set 或集合")
        };
        return new HashSet<LangValueType>(items, LangValueSetComparer.Instance);
    }

    private static void ExpectCount(IReadOnlyList<LangValueType> arguments, int expected, string methodName,
        SourcePosition position)
    {
        if (arguments.Count != expected)
            throw new ArgumentError(position,
                $"Set.{methodName} 期望 {expected} 个参数，但提供了 {arguments.Count} 个");
    }

    // ===== ILangList =====

    public IEnumerable<LangValueType> GetItems() => [.. _items];
    public int GetLength() => _items.Count;

    public LangValueType Slice(int start, int end, int step)
    {
        List<LangValueType> items = [.. _items];
        return new ListLangValue(SliceValueCollector.Collect(items, start, end, step, this), ElementType, Position);
    }

    public void SetSlice(int start, int end, IEnumerable<LangValueType> values) =>
        throw new InvalidOperationError(this, "Set 不支持切片赋值操作");

    public void Set(LangValueType index, LangValueType value) =>
        throw new InvalidOperationError(this, "Set 不支持索引赋值操作");

    public bool In(LangValueType value) => Contains(value);
}

/// <summary>Set 语言值比较器：与语言 Equal 语义对齐，并保证相等值哈希一致。</summary>
internal sealed class LangValueSetComparer : IEqualityComparer<LangValueType>
{
    public static readonly LangValueSetComparer Instance = new();

    public bool Equals(LangValueType? x, LangValueType? y)
    {
        if (ReferenceEquals(x, y)) return true;
        if (x is null || y is null) return false;
        return x.Equal(y);
    }

    public int GetHashCode(LangValueType obj) => HashValue(obj, 0);

    internal static int UnorderedHash(IEnumerable<LangValueType> values)
    {
        var hash = 17;
        var count = 0;
        foreach (var value in values)
        {
            hash ^= HashValue(value, 0);
            count++;
        }

        return unchecked(hash * 31 + count);
    }

    private static int CombineOrdered(IEnumerable<LangValueType> values)
    {
        unchecked
        {
            var hash = 17;
            foreach (var value in values)
                hash = hash * 31 + HashValue(value, 1);
            return hash;
        }
    }

    private static int HashValue(LangValueType value, int depth)
    {
        if (depth > 16) return 0;
        return value switch
        {
            NullLangValue => 0,
            IntLangValue intValue => ((double)intValue.Value).GetHashCode(),
            DoubleLangValue doubleValue => doubleValue.Value.GetHashCode(),
            BoolLangValue boolValue => boolValue.Value ? 1 : 2,
            CharLangValue charValue => charValue.Value.GetHashCode(),
            StringLangValue stringValue => StringComparer.Ordinal.GetHashCode(stringValue.Value),
            TimeSpanLangValue span => span.Value.GetHashCode(),
            DateTimeLangValue dateTime => dateTime.GetHashCode(),
            ListLangValue list => CombineOrdered(list.Values),
            ArrayLangValue array => CombineOrdered(array.GetItems()),
            TupleLangValue tuple => CombineOrdered(
                tuple.ItemValues.Count > 0
                    ? tuple.ItemValues
                    : tuple.Elements.OfType<LangValueType>()),
            DictionaryLangValue dictionary => UnorderedHash(dictionary.Value.Select(pair =>
                (LangValueType)new TupleLangValue(
                    [pair.Key, pair.Value], position: default))),
            SetLangValue set => UnorderedHash(set.GetItems()),
            BytesLangValue bytes => bytes.GetHashCode(),
            AnyLangValue any => any.GetHashCode(),
            _ => value.GetHashCode()
        };
    }
}
