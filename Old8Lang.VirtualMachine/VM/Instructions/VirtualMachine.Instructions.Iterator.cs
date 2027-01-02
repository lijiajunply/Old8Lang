using System.Collections;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private static readonly object NullGroupKey = new();

    /// <summary>
    /// 执行迭代器操作指令
    /// </summary>
    private void ExecuteIteratorOperation(Instruction instruction)
    {
        switch (instruction.OpCode)
        {
            case OpCode.GetIterator:
            {
                var collection = Stack.PopObject();

                // 字典要放在 IEnumerable 之前判断：Dictionary 本身也是 IEnumerable，
                // 落到下面那支会拿到 KeyValuePair 而不是 (键, 值) 元组。
                // 迭代元素统一为 (键, 值) 元组，与解释器一致：单标识符绑定整个元组，
                // 多标识符由 __for_in_unpack 按下标解构。顺序为插入顺序（依赖 NewDict 保序）。
                if (collection is IDictionary dict)
                {
                    var pairs = new List<object?>(dict.Count);
                    foreach (DictionaryEntry entry in dict)
                    {
                        // (键, 值) 是真正的二元组：登记形状，值即使本身是元组也不会被当成嵌套脊展开。
                        pairs.Add(Runtime.VmTupleShape.FromElements([entry.Key, entry.Value]));
                    }

                    Stack.PushObject(pairs.GetEnumerator());
                }
                else if (collection is IEnumerable enumerable)
                {
                    // ReSharper disable once GenericEnumeratorNotDisposed
                    var enumerator = enumerable.GetEnumerator();
                    Stack.PushRef(enumerator);
                }
                else if (collection is ILangList langList)
                {
                    // Old8Lang 列表只实现 ILangList（既不是 IList 也不是 IEnumerable），
                    // 必须单独处理，否则 await Task.WhenAll(...) 之类产出的列表值无法 for-in。
                    // ReSharper disable once GenericEnumeratorNotDisposed
                    Stack.PushRef(langList.GetItems().GetEnumerator());
                }
                else
                {
                    throw new TypeError(GetPosition(instruction), $"对象类型 {DescribeValueType(collection)} 不可迭代");
                }
            }
                break;

            case OpCode.IteratorMoveNext:
            {
                // 栈顶应该是迭代器，调用MoveNext后将bool结果压入栈
                // 注意：迭代器对象保持在栈上，以便后续的IteratorCurrent使用
                if (Stack.PeekObject() is IEnumerator enumerator)
                {
                    bool hasNext = enumerator.MoveNext();
                    Stack.PushBool(hasNext);
                }
                else
                {
                    var top = Stack.Count > 0 ? Stack.PeekObject() : null;
                    var topType = top?.GetType().FullName ?? "null";
                    throw new StateError(GetPosition(instruction), $"栈顶不是迭代器对象，而是: {topType}");
                }
            }
                break;

            case OpCode.IteratorCurrent:
            {
                // 栈顶应该是迭代器
                if (Stack.Count == 0)
                {
                    throw new StateError(GetPosition(instruction), "IteratorCurrent: 栈为空");
                }

                var top = Stack.PeekObject();
                if (top is IEnumerator enumerator)
                {
                    Stack.PushObject(enumerator.Current);
                }
                else
                {
                    // 调试：输出栈的详细信息
                    var stackContents = string.Join(", ",
                        Stack.ToObjectArrayTopToBottom().Select(x => x is null ? "null" : DescribeValueType(x)));
                    var topType = top?.GetType().FullName ?? "null";
                    throw new StateError(GetPosition(instruction),
                        $"IteratorCurrent 失败: 栈顶类型是 {topType}, 栈内容({Stack.Count}): [{stackContents}]");
                }
            }
                break;

            case OpCode.Slice:
            {
                // 栈顶: step, end, start, collection
                var stepVal = Stack.Pop();
                var endVal = Stack.Pop();
                var startVal = Stack.Pop();
                var collection = Stack.PopObject();

                int stepValInt = !stepVal.IsNull ? stepVal.ToInt32() : 1;
                if (stepValInt == 0)
                {
                    throw new InvalidOperationError(GetPosition(instruction), "切片步长不能为0");
                }

                // 省略的边界保持 null，由切片助手按步长方向补默认值。
                int? startIdx = !startVal.IsNull ? startVal.ToInt32() : null;
                int? endIdx = !endVal.IsNull ? endVal.ToInt32() : null;

                if (collection is Array array)
                {
                    var result = VmSlicingHelper.SliceArray(array, startIdx, endIdx, stepValInt);
                    Stack.PushObject(result);
                }
                else if (collection is IList list)
                {
                    var result = VmSlicingHelper.SliceList(list, startIdx, endIdx, stepValInt);
                    Stack.PushObject(result);
                }
                else if (collection is string str)
                {
                    var result = VmSlicingHelper.SliceString(str, startIdx, endIdx, stepValInt);
                    Stack.PushObject(result);
                }
                else if (collection is ILangList langList)
                {
                    var length = langList.GetLength();
                    var startValue = startIdx ?? (stepValInt > 0 ? 0 : length - 1);
                    var endValue = endIdx ?? (stepValInt > 0 ? length : -1);
                    Stack.PushObject(langList.Slice(startValue, endValue, stepValInt));
                }
                else if (collection is Tuple<object?, object?> tuple)
                {
                    var tupleAsList = Runtime.VmTupleShape.TryGetElements(tuple, out var sourceElements)
                        ? new List<object?>(sourceElements)
                        : [];

                    var sliceResult = VmSlicingHelper.SliceList(tupleAsList, startIdx, endIdx, stepValInt);
                    var slicedList = sliceResult as List<object?>;

                    if (slicedList == null)
                    {
                        slicedList = [];
                        if (sliceResult is IEnumerable enumerable)
                        {
                            foreach (var item in enumerable)
                            {
                                slicedList.Add(item);
                            }
                        }
                    }

                    object resultTuple = Runtime.VmTupleShape.FromElements([.. slicedList]);
                    Stack.PushObject(resultTuple);
                }
                else
                {
                    throw new TypeError(GetPosition(instruction), $"无法对类型 {DescribeValueType(collection)} 执行切片操作");
                }
            }
                break;

            case OpCode.NewGroupDict:
            {
                var groupDict = new Dictionary<object, List<object?>>(new ObjectEqualityComparer());
                Stack.PushRef(groupDict);
            }
                break;

            case OpCode.AddToGroup:
            {
                var element = Stack.PopObject();
                var key = Stack.PopObject();

                    if (Stack.PopObject() is not Dictionary<object, List<object?>> groupDict)
                    {
                        throw new TypeError(GetPosition(instruction), "AddToGroup 操作需要一个分组字典");
                    }

                    var actualKey = key ?? NullGroupKey;
                if (!groupDict.ContainsKey(actualKey))
                {
                    groupDict[actualKey] = [];
                }

                groupDict[actualKey].Add(element);
            }
                break;

            case OpCode.GroupDictToList:
            {
                    if (Stack.PopObject() is not Dictionary<object, List<object?>> groupDict)
                    {
                        throw new TypeError(GetPosition(instruction), "GroupDictToList 操作需要一个分组字典");
                    }

                    var resultList = new List<object?>();

                foreach (var kvp in groupDict)
                {
                    var group = new Dictionary<string, object?>
                    {
                        ["Key"] = ReferenceEquals(kvp.Key, NullGroupKey) ? null : kvp.Key,
                        ["Values"] = kvp.Value
                    };
                    resultList.Add(group);
                }

                Stack.PushRef(resultList);
            }
                break;
        }
    }
}
