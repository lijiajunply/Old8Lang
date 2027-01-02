using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Execution;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 把可能为负的下标换算成实际下标并做越界检查
    /// （与解释器一致：<c>-1</c> 表示最后一个元素）。
    /// </summary>
    private object? ValidateNativeListElementForAdd(List<object?> list, VmValue value, Instruction instruction)
    {
        var item = value.ToObject();
        if (NativeListElementAnnotationStore.GetElementAnnotation(list) is { } elementAnnotation)
        {
            if (!CheckTypeMatch(elementAnnotation, item))
            {
                throw new TypeError(GetPosition(instruction), elementAnnotation,
                    GetValueTypeName(value), $"列表元素类型不匹配（期望 {elementAnnotation}）");
            }

            item = CoerceDoubleObjectValue(elementAnnotation, item);
        }

        return item;
    }

    private static int NormalizeIndex(int index, int count, SourcePosition position)
    {
        var normalized = index < 0 ? index + count : index;
        if (normalized < 0 || normalized >= count)
        {
            throw new IndexError(position, index, count);
        }

        return normalized;
    }

    /// <summary>
    /// 校验下标值必须是整数（<c>int</c> 或落在 int 范围内的 <c>long</c>）。
    /// 非整数下标抛语言层 <see cref="TypeError"/>，消息与解释器列表索引访问/赋值
    /// （<c>ListLangValue.Get/Set</c>）完全一致，避免裸 <see cref="FormatException"/> /
    /// <see cref="InvalidCastException"/> 泄漏到使用者。
    /// </summary>
    private static int ToIntIndex(VmValue indexVal, SourcePosition position)
    {
        var raw = indexVal.ToObject();
        return raw switch
        {
            int index => index,
            long index when index is >= int.MinValue and <= int.MaxValue => (int)index,
            _ => throw new TypeError(position, "IntValue", GetLanguageTypeName(raw))
        };
    }

    /// <summary>
    /// 把运行期值映射成解释器的类型名（如 <c>StringLangValue</c>），用于错误消息对齐。
    /// </summary>
    private static string GetLanguageTypeName(object? value)
    {
        return value switch
        {
            null => nameof(NullLangValue),
            LangValueType langValue => langValue.GetType().Name,
            int or short or byte or sbyte or ushort => nameof(IntLangValue),
            long or uint or ulong => nameof(IntLangValue),
            double or float or decimal => nameof(DoubleLangValue),
            bool => nameof(BoolLangValue),
            string => nameof(StringLangValue),
            char => nameof(CharLangValue),
            Array => nameof(ArrayLangValue),
            IList => nameof(ListLangValue),
            IDictionary => nameof(DictionaryLangValue),
            _ => value.GetType().Name
        };
    }

    /// <summary>
    /// 归一化并检查整数下标，越界时抛 <see cref="IndexError"/>。
    /// </summary>
    private static int NormalizeIndex(VmValue indexVal, int count, SourcePosition position)
    {
        return NormalizeIndex(ToIntIndex(indexVal, position), count, position);
    }

    /// <summary>
    /// 执行容器操作指令
    /// </summary>
    private void ExecuteContainerOperation(Instruction instruction)
    {
        switch (instruction.OpCode)
        {
            case OpCode.NewArray:
            {
                int count = instruction.IntOperand;
                var elements = new object?[count];
                for (int i = count - 1; i >= 0; i--)
                {
                    elements[i] = Stack.PopObject();
                }

                Stack.PushRef(elements);
            }
                break;

            case OpCode.NewList:
            {
                int count = instruction.IntOperand;
                var list = new List<object?>(count);
                var elements = new object?[count];
                for (int i = count - 1; i >= 0; i--)
                {
                    elements[i] = Stack.PopObject();
                }

                list.AddRange(elements);
                Stack.PushRef(list);
            }
                break;

            case OpCode.NewTuple:
            {
                int count = instruction.IntOperand;
                var elements = new object?[count];
                for (int i = count - 1; i >= 0; i--)
                {
                    elements[i] = Stack.PopObject();
                }

                // 元组的直接元素登记在 VmTupleShape 里：右嵌套编码无法区分
                // 「(1, (2, 3))」与「(1, 2, 3)」，深层索引、长度、显示都要按登记的形状解。
                Stack.PushRef(Runtime.VmTupleShape.FromElements(elements));
            }
                break;

            case OpCode.NewDict:
            {
                int pairCount = instruction.IntOperand;
                var dict = new Dictionary<object, object?>();
                // 每个键值对作为一个元组在栈上，栈顶是最后一个键值对。
                // 先按倒序收回数组再正序写入，否则 Dictionary 的插入顺序（也就是遍历顺序）
                // 会是源码顺序的逆序，与解释器/IL 模式不一致。
                var pairs = new Tuple<object?, object?>[pairCount];
                for (int i = pairCount - 1; i >= 0; i--)
                {
                    if (Stack.PopObject() is Tuple<object?, object?> { Item1: not null } tuple)
                    {
                        pairs[i] = tuple;
                    }
                }

                foreach (var pair in pairs)
                {
                    if (pair is not null)
                    {
                        dict[pair.Item1!] = pair.Item2;
                    }
                }

                Stack.PushRef(dict);
            }
                break;

            case OpCode.ArrayLength:
            {
                var collection = Stack.PopObject();
                int length;

                if (collection is Array array)
                {
                    length = array.Length;
                }
                else if (collection is ILangList langList)
                {
                    length = langList.GetLength();
                }
                else if (collection is ICollection<object?> list)
                {
                    length = list.Count;
                }
                else if (collection is ICollection col)
                {
                    length = col.Count;
                }
                else if (collection is string str)
                {
                    length = str.Length;
                }
                else if (collection is Tuple<object?, object?> tuple)
                {
                    // 元组长度是直接元素个数，不是右嵌套脊的层数（Length 见 VmTupleShape）
                    length = Runtime.VmTupleShape.Count(tuple);
                }
                else
                {
                    throw new TypeError(GetPosition(instruction), $"无法获取类型 {DescribeValueType(collection)} 的长度");
                }

                Stack.PushInt(length);
            }
                break;

            case OpCode.GetIndex:
            {
                // 栈顶: index, collection
                var indexVal = Stack.Pop();
                var collection = Stack.PopObject();

                if (collection is Array array)
                {
                    Stack.PushObject(array.GetValue(NormalizeIndex(ToIntIndex(indexVal, GetPosition(instruction)), array.Length,
                        GetPosition(instruction))));
                }
                else if (collection is IList list)
                {
                    Stack.PushObject(list[NormalizeIndex(ToIntIndex(indexVal, GetPosition(instruction)), list.Count, GetPosition(instruction))]);
                }
                else if (collection is IDictionary dict)
                {
                    var indexObj = indexVal.ToObject();
                    if (!dict.Contains(indexObj!))
                    {
                        throw new KeyError(GetPosition(instruction), indexObj!);
                    }

                    Stack.PushObject(dict[indexObj!]);
                }
                else if (collection is DictionaryLangValue dictLangValue)
                {
                    var indexObj = indexVal.ToObject();
                    var keyToFind = ConvertToLangValueType(indexObj);

                    bool found = false;
                    foreach (var (key, value) in dictLangValue.Value)
                    {
                        if (key.Equal(keyToFind))
                        {
                            Stack.PushObject(value);
                            found = true;
                            break;
                        }
                    }

                    if (!found)
                    {
                        throw new KeyError(GetPosition(instruction), indexObj!);
                    }
                }
                else if (collection is BytesLangValue bytesValue)
                {
                    var index = ToIntIndex(indexVal, GetPosition(instruction));
                    Stack.PushObject(bytesValue.GetByte(index));
                }
                else if (collection is ILangList langList)
                {
                    var items = langList.GetItems().ToList();
                    int idx = ToIntIndex(indexVal, GetPosition(instruction));
                    if (idx < 0)
                    {
                        idx += items.Count;
                    }

                    if (idx < 0 || idx >= items.Count)
                    {
                        throw new IndexError(GetPosition(instruction), idx, items.Count);
                    }

                    // 桥接包装的原生对象（如冻结快照里的 VM 类实例）按虚拟机原生值取出，
                    // 否则后续字段/方法访问会落到 NativeObject 包装器而不是对象本身。
                    var item = items[idx];
                    Stack.PushObject(item is NativeAnyLangValue nativeAny
                        ? nativeAny.GetNativeObject()
                        : item);
                }
                else if (collection is string str)
                {
                    Stack.PushChar(str[NormalizeIndex(ToIntIndex(indexVal, GetPosition(instruction)), str.Length, GetPosition(instruction))]);
                }
                else if (collection is Tuple<object?, object?> tuple)
                {
                    if (!Runtime.VmTupleShape.TryGetElements(tuple, out var tupleItems))
                    {
                        throw new TypeError(GetPosition(instruction), "无法读取元组元素");
                    }

                    Stack.PushObject(tupleItems[NormalizeIndex(ToIntIndex(indexVal, GetPosition(instruction)), tupleItems.Length,
                        GetPosition(instruction))]);
                }
                else if (collection is BytecodeObjectInstance objInstance)
                {
                    if (TryCallOperatorMethod(objInstance, "_getitem", indexVal.ToObject(), out var itemResult))
                    {
                        Stack.PushObject(itemResult);
                    }
                    else
                    {
                        throw new InvalidOperationError(GetPosition(instruction),
                            $"类型 '{objInstance.ClassName}' 不支持索引访问（未定义 _getitem 方法）");
                    }
                }
                else
                {
                    if (collection is null or NullLangValue)
                    {
                        throw new NullReferenceError(GetPosition(instruction),
                            $"索引访问的目标为 null（索引 {indexVal.ToInt32()}）");
                    }

                    throw new TypeError(GetPosition(instruction), $"无法对类型 {DescribeValueType(collection)} 执行索引访问");
                }
            }
                break;

            case OpCode.SetIndex:
            {
                // 栈顶: value, index, collection
                var value = Stack.PopObject();
                var indexVal = Stack.Pop();
                var collection = Stack.PopObject();

                if (collection is Array array)
                {
                    array.SetValue(value, NormalizeIndex(ToIntIndex(indexVal, GetPosition(instruction)), array.Length,
                        GetPosition(instruction)));
                }
                else if (collection is IList list)
                {
                    int index = NormalizeIndex(ToIntIndex(indexVal, GetPosition(instruction)), list.Count, GetPosition(instruction));
                    if (Old8Lang.Execution.NativeListElementAnnotationStore
                            .GetElementAnnotation(list) is { } elementAnnotation)
                    {
                        if (!CheckTypeMatch(elementAnnotation, value))
                            throw new TypeError(GetPosition(instruction), elementAnnotation,
                                GetValueTypeName(value), $"列表元素类型不匹配（期望 {elementAnnotation}）");
                        value = CoerceDoubleObjectValue(elementAnnotation, value);
                    }
                    // 与 Add 快路径一致：并发模式下原生列表写入必须与其它写操作同锁。
                    if (_globalsState.IsConcurrent)
                    {
                        lock (list)
                        {
                            list[index] = value;
                        }
                    }
                    else
                    {
                        list[index] = value;
                    }
                }
                else if (collection is IDictionary dict)
                {
                    var key = indexVal.ToObject()!;
                    if (_globalsState.IsConcurrent)
                    {
                        lock (dict)
                        {
                            dict[key] = value;
                        }
                    }
                    else
                    {
                        dict[key] = value;
                    }
                }
                else if (collection is DictionaryLangValue dictLangValue)
                {
                    dictLangValue.EnsureMutable("Set");
                    var keyToSet = ConvertToLangValueType(indexVal.ToObject());
                    var valueToSet = ConvertToLangValueType(value);

                    bool found = false;
                    for (int i = 0; i < dictLangValue.Value.Count; i++)
                    {
                        var (key, _) = dictLangValue.Value[i];
                        if (key.Equal(keyToSet))
                        {
                            dictLangValue.Value[i] = (key, valueToSet);
                            found = true;
                            break;
                        }
                    }

                    if (!found)
                    {
                        dictLangValue.Value.Add((keyToSet, valueToSet));
                    }
                }
                else if (collection is ILangList langList)
                {
                    langList.Set(ConvertToLangValueType(indexVal.ToObject()), ConvertToLangValueType(value));
                }
                else if (collection is BytecodeObjectInstance objInstance)
                {
                    if (!TryCallBinaryOperatorMethod(objInstance, "_setitem", indexVal.ToObject(), value, out _))
                    {
                        throw new InvalidOperationError(GetPosition(instruction),
                            $"类型 '{objInstance.ClassName}' 不支持索引赋值（未定义 _setitem 方法）");
                    }
                }
                else
                {
                    throw new TypeError(GetPosition(instruction), $"无法对类型 {DescribeValueType(collection)} 执行索引赋值");
                }
            }
                break;

            case OpCode.NewRange:
            {
                bool includeEnd = ToBool(Stack.Pop());
                bool includeStart = ToBool(Stack.Pop());
                var step = instruction.Operand is true ? Stack.PopObject() : 1;
                var end = Stack.PopObject();
                var start = Stack.PopObject();
                Stack.PushRef(RangeLangValue.CreateRange(start, end, step, includeStart, includeEnd,
                    GetPosition(instruction)));
            }
                break;
        }
    }
}
