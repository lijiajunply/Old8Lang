using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;


using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 列表
/// </summary>
public partial class ListLangValue : LangValueType, ILangList
{
    /// <summary>
    /// 列表元素表达式
    /// </summary>
    public List<LangExpression> Value { get; }

    public readonly List<LangValueType> Values = [];
    internal readonly object _syncRoot = new();

    internal bool _hasBeenCleared;

    /// <summary>
    /// 冻结快照标志：不可变列表拒绝所有原地写入，更新类方法返回新快照。
    /// </summary>
    public bool IsImmutable { get; private set; }

    public int Count => Values.Count;
    public int Length => Values.Count;

    /// <summary>
    /// 元素类型（泛型参数），null 表示非泛型或未推断
    /// </summary>
    public string? ElementType { get; set; }


    public ListLangValue(List<LangExpression> value, string? elementType = null, SourcePosition position = default) :
        base(position)
    {
        Value = value;
        ElementType = elementType;
    }

    public ListLangValue(List<object?> value, string? elementType = null, SourcePosition position = default) :
        base(position)
    {
        Values.AddRange(value.Select(ObjToValue));
        Value = [];
        ElementType = elementType;
    }

    public ListLangValue(List<LangValueType> value, string? elementType = null, SourcePosition position = default) :
        base(position)
    {
        Values.AddRange(value);
        Value = [];
        ElementType = elementType;
    }

    public void EnsureMutable(string operation)
    {
        if (IsImmutable)
            throw new InvalidOperationError(this, $"不可变列表不支持原地修改操作: {operation}");
    }

    public ListLangValue ToImmutable()
    {
        var frozen = new ListLangValue(new List<LangValueType>(Values), ElementType, Position)
        {
            IsImmutable = true
        };
        return frozen;
    }

    public ListLangValue ToMutableCopy() =>
        new(new List<LangValueType>(Values), ElementType, Position);

    internal ListLangValue WithValues(IEnumerable<LangValueType> values)
    {
        var copy = new ListLangValue(values.ToList(), ElementType, Position);
        if (IsImmutable) copy.IsImmutable = true;
        return copy;
    }

    public ListLangValue AppendImmutable(LangValueType item)
    {
        var items = new List<LangValueType>(Values) { item };
        return new ListLangValue(items, ElementType, Position) { IsImmutable = true };
    }

    public ListLangValue SetItemImmutable(int rawIndex, LangValueType value)
    {
        var idx = rawIndex < 0 ? Values.Count + rawIndex : rawIndex;
        if (idx < 0 || idx >= Values.Count)
            throw new IndexError(this, rawIndex, Values.Count);
        // 仅整个可空注解启用此规则，不能把非可空类型或联合类型误作 T?。
        var elementAnnotation = ElementType?.Trim();
        var nullableUnderlyingType = IsImmutable && elementAnnotation is not null &&
                                     FunctionTypeCompatibility.IsWholeNullableAnnotation(elementAnnotation) &&
                                     TypeAliasRuntime.SplitTopLevel(elementAnnotation, '|').Count == 1 &&
                                     TypeAliasRuntime.SplitTopLevel(elementAnnotation, '&').Count == 1
            ? elementAnnotation[..^1].Trim()
            : null;
        var converted = ConvertElementForSet(value,
            preserveNull: IsImmutable && (ElementType is null || nullableUnderlyingType is not null),
            nullableUnderlyingType: nullableUnderlyingType);
        var items = new List<LangValueType>(Values) { [idx] = converted };
        return new ListLangValue(items, ElementType, Position) { IsImmutable = true };
    }

    public ListLangValue RemoveImmutable(LangValueType item)
    {
        var idx = Values.FindIndex(v => v.Equal(item));
        if (idx < 0)
            throw new InvalidOperationError(this, "找不到要移除的元素");
        var items = new List<LangValueType>(Values);
        items.RemoveAt(idx);
        return new ListLangValue(items, ElementType, Position) { IsImmutable = true };
    }

    private LangValueType ConvertElementForSet(LangValueType value, bool preserveNull = false,
        string? nullableUnderlyingType = null)
    {
        if (Values.Count == 0 || (preserveNull && value is NullLangValue))
            return value;
        // 冻结快照中的 null 是值，不是后续更新的元素转换类型。
        var exemplar = preserveNull && Values[0] is NullLangValue
            ? Values.FirstOrDefault(item => item is not NullLangValue)
            : Values[0];
        // 只有无注解的全 null 快照可推断新类型；显式 T? 必须沿用声明类型。
        // 明确的内置标量 T? 的转换目标必须来自声明，而不能被非 null exemplar 覆盖。
        // 其他（例如别名、自定义类型）的既有转换路径保持不变。
        var declaredType = nullableUnderlyingType?.ToLowerInvariant();
        var existingType = declaredType is "int" or "double" or "bool" or "char" or "string"
            ? declaredType
            : exemplar?.TypeToString().ToLowerInvariant() ?? declaredType;
        if (existingType is null)
            return value;
        var newValueType = value.TypeToString().ToLowerInvariant();
        if (existingType == newValueType)
            return value;
        try
        {
            return value.Converse(new TypeLangValue(existingType), new VariateManager());
        }
        catch (Exception e)
        {
            throw new TypeError(this, existingType, newValueType,
                $"列表元素类型必须一致，无法将 {newValueType} 转换为 {existingType}: {e.Message}");
        }
    }

    public LangValueType Get(IntLangValue i)
    {
        int idx = i.Value;
        if (idx < 0)
            idx = Values.Count + idx;
        if (idx < 0 || idx >= Values.Count)
            throw new IndexError(this, i.Value, Values.Count);
        return Values[idx];
    }

    public void Set(LangValueType index, LangValueType value)
    {
        EnsureMutable("Set");
        if (index is IntLangValue i)
        {
            int idx = i.Value;
            if (idx < 0)
                idx = Values.Count + idx;
            if (idx < 0 || idx >= Values.Count)
                throw new IndexError(this, i.Value, Values.Count);
            if (!string.IsNullOrWhiteSpace(ElementType))
            {
                var position = value.Position.Line > 0 ? value.Position : Position;
                Values[idx] = TypeChecker.ValidateAssignmentValue(ElementType, value, position,
                    "列表元素", $"列表元素类型不匹配（期望 {ElementType}）");
            }
            else
            {
                Values[idx] = ConvertElementForSet(value);
            }
        }
        else
        {
            throw new TypeError(this, "IntValue", index.GetType().Name);
        }
    }

    public bool In(LangValueType value)
    {
        return Values.Any(v => v.Equal(value));
    }

    /// <summary>
    /// 列表的 <c>+</c>：与另一个列表按顺序拼接（与虚拟机/IL 模式一致）。
    /// </summary>
    public override LangValueType Plus(LangValueType otherLangValueType)
    {
        if (otherLangValueType is ListLangValue other)
        {
            return new ListLangValue([.. Values, .. other.Values], ElementType, Position)
            {
                IsImmutable = IsImmutable
            };
        }

        // 列表只与列表拼接；与数组等其它类型混用时报语言错误，
        // 文案与 IL/虚拟机共用（原生集合在那边同样不支持混合加法）。
        throw new InvalidOperationError(this,
            LangCollectionOperations.AdditionMismatchMessage(this, otherLangValueType));
    }

    public override string ToString() =>
        "[" + string.Join(", ", Values) + "]"; // Old8Lang 风格的列表，使用 [ ] 包裹

    public override LangValueType Dot(LangExpression dotExpression, VariateManager manager)
    {
        // 先检查是否是索引访问
        if (dotExpression is IntLangValue intValue)
        {
            return Get(intValue);
        }

        // 处理属性访问：obj.property
        if (dotExpression is LangId { IdName: "Count" or "Length" })
            // 特殊处理 Count / Length 属性（等价 len(list)）
        {
            // 返回列表的元素数量
            return new IntLangValue(Values.Count);
        }

        // 如果是其他类型的表达式，尝试将其作为索引
        if (dotExpression is not Instance)
        {
            var result = dotExpression.Accept(RuntimeVisitors.CreateInterpreter(manager));

            if (result is IntLangValue idx)
            {
                return Get(idx);
            }
        }

        // 如果是 Instance，则作为方法调用
        if (dotExpression is Instance a)
        {
            // 特殊处理 Count() 方法调用（等同于 Count 属性）
            if (a.Id.IdName == "Count" && a.Ids.Count == 0)
            {
                return new IntLangValue(Values.Count);
            }

            return a.FromClassToResult(this, manager);
        }

        throw new InvalidOperationError(this, "列表类型只支持索引访问或实例方法调用");
    }

    /// <summary>
    /// 覆盖 Equal 方法以支持列表深度比较
    /// 确保列表只与列表比较，不会被误认为元组
    /// </summary>
    /// <param name="otherValueType">要比较的值类型</param>
    /// <returns>只有同为列表且元素相等时才返回true</returns>
    public override bool Equal(LangValueType? otherValueType)
    {
        // 严格的类型检查：只有同为列表才能比较，排除元组
        if (otherValueType is not ListLangValue otherList)
            return false;

        // 比较长度
        if (Values.Count != otherList.Values.Count)
            return false;

        // 逐个比较元素
        for (int i = 0; i < Values.Count; i++)
        {
            if (!Values[i].Equal(otherList.Values[i]))
                return false;
        }

        return true;
    }

    public override object GetValue() => Apis.ListToObjects(Values);
    public IEnumerable<LangValueType> GetItems() => Values;

    public int GetLength() => Values.Count;

    public object GetSyncRoot() => _syncRoot;

    /// <summary>
    /// 内部清空方法，同时清空 Values 并设置清空标志
    /// </summary>
    public void ClearInternal()
    {
        EnsureMutable("Clear");
        Values.Clear();
        _hasBeenCleared = true;
    }

    public LangValueType Slice(int start, int end, int step)
    {
        var result = SliceValueCollector.Collect(Values, start, end, step, this);
        return new ListLangValue(result, ElementType, Position);
    }

    /// <summary>
    /// 切片赋值：替换或删除指定范围的元素
    /// </summary>
    public void SetSlice(int start, int end, IEnumerable<LangValueType> values)
    {
        EnsureMutable("SetSlice");
        var length = Values.Count;

        // 处理负数索引
        if (start < 0) start += length;
        if (end < 0) end += length;

        // 边界检查
        start = Math.Max(0, Math.Min(start, length));
        end = Math.Max(0, Math.Min(end, length));

        // 确保 start <= end
        if (start > end)
        {
            (start, end) = (end, start);
        }

        // 计算要删除的元素数量
        int removeCount = end - start;

        // 删除指定范围的元素
        if (removeCount > 0)
        {
            Values.RemoveRange(start, removeCount);
        }

        // 插入新值
        var valuesList = values.ToList();
        if (valuesList.Count > 0)
        {
            CapacityListRuntime.EnsureBeforeAdd(Values, valuesList.Count);
            Values.InsertRange(start, valuesList);
        }
    }

    protected override LangValueType ConverseCore(LangValueType otherLangValueType, Runtime.Contracts.IRuntimeContext context)
    {
        if (otherLangValueType is not TypeLangValue value)
            throw new TypeError(this, "TypeValue", otherLangValueType.GetType().Name);

        switch (value.Value)
        {
            case "List" or "list":
                // 已经是列表，直接返回
                return this;
            case "Array" or "array":
                // 列表转换为数组
                return new ArrayLangValue(Values, ElementType, Position);
            case "String" or "string":
                // 列表转换为字符串，用逗号分隔
                return new StringLangValue(string.Join(", ", Values.Select(v => v.ToDisplayString())));
            default:
                throw new TypeError(this, $"不支持的类型转换: {GetType().Name} 到 {value.Value}");
        }
    }
}
