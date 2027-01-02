using System.Collections;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Runtime;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Testing;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.Helpers.FunctionCall.</summary>
public partial class VirtualMachine
{

    private object? CallNativeFunction(string funcName, object?[] args, Core.Instruction? instruction = null)
    {
        if (funcName.StartsWith("__error_", StringComparison.Ordinal))
            return InvokeErrorNativeHelper(funcName, args);

        if (TryHandleLanguageExtensionNative(funcName, args, instruction, out var languageExtensionResult))
            return languageExtensionResult;

        // 静态类方法「取值为函数」：编译期用前缀改写，这里只产出可调用值，不执行方法。
        if (funcName.StartsWith(VmStaticClassRegistry.StaticMethodValuePrefix, StringComparison.Ordinal))
        {
            return new VmStaticMethodValue(funcName[VmStaticClassRegistry.StaticMethodValuePrefix.Length..]);
        }

        // 静态类本身作为一等值（如 value <- Task）
        if (funcName.StartsWith(VmStaticClassRegistry.StaticClassValuePrefix, StringComparison.Ordinal))
        {
            return new VmStaticClassValue(funcName[VmStaticClassRegistry.StaticClassValuePrefix.Length..]);
        }

        // 静态类 API（Task.Delay / Thread.Sleep / Assert.Equal ...）用的是带限定名的原生调用，
        // 编译期由 BytecodeVisitor 的静态类分支改写而来。
        // 分发放在全局函数注册表之前：注册表分支会把非 Old8Exception 的异常包成 InvalidOperationError，
        // 那会改写断言失败这类本应原样透传的错误。
        if (TryInvokeStaticClassMethod(funcName, args, instruction, out var staticClassResult))
        {
            return staticClassResult;
        }

        // 首先尝试从全局函数注册表中查找（支持重载）
        var overloadGroup = GlobalFunctionRegistry.Instance.GetOverloadGroup(funcName);
        if (overloadGroup != null)
        {
            // 在 VM 模式下，基于运行时参数值解析重载
            var globalFunction = ResolveOverloadForVM(overloadGroup, args);
            if (globalFunction != null)
            {
                // 仅当该全局函数无多态重载歧义（单重载）时缓存到调用点
                if (instruction != null && overloadGroup.Overloads.Count == 1)
                {
                    instruction.InlineCache = new NativeCallInlineCache(args.Length, globalFunction);
                }

                return InvokeGlobalFunction(globalFunction, funcName, args, instruction);
            }

            // 如果没有找到匹配的重载，抛出错误
            throw new InvalidOperationError(instruction is null ? default : GetPosition(instruction),
                $"找不到与参数类型匹配的 {funcName} 函数重载。参数类型: {string.Join(", ", args.Select(a => DescribeValueType(a)))}");
        }

        if (funcName == "__template_format")
        {
            var value = args.Length > 0 ? args[0] : null;
            var format = args.Length > 1 ? args[1] as string : null;
            var alignment = args.Length > 2 ? Convert.ToInt32(args[2]) : int.MinValue;
            var line = args.Length > 3 ? Convert.ToInt32(args[3]) : 0;
            var column = args.Length > 4 ? Convert.ToInt32(args[4]) : 0;
            return CommonTextRuntime.FormatTemplatePart(value, format, alignment, line, column);
        }

        // 处理特殊的辅助函数（不在全局函数注册表中）
        switch (funcName)
        {
            case "__set_typed":
                return CreateTypedSetFromNative(args, instruction);

            case "__test_decorator_register":
            {
                if (args.Length != 3 || args[0] is not string decoratorKind || args[1] is not string functionName)
                    throw new ArgumentError(new SourcePosition(), "测试装饰器登记参数无效");
                var callable = args[2];
                if (callable is not (ClosureValue or FunctionMetadata))
                    throw new TypeError(new SourcePosition(), "function", DescribeValueType(callable),
                        "测试装饰器只能用于函数");
                var callPosition = instruction is not null ? GetPosition(instruction) : new SourcePosition();
                void RunTestCallable() => CallbackCompletion.Wait(CallCallableSafely(callable, [], callPosition));
                Old8Lang.Runtime.Testing.TestDecoratorRegistry.RegisterAction(decoratorKind, functionName, RunTestCallable);
                return new VoidLangValue();
            }

            case "__validate_postfix":
            {
                var value = args.Length > 0 ? args[0] : null;
                if (value is not (int or double or long))
                {
                    var position = instruction is not null ? GetPosition(instruction) : new SourcePosition();
                    throw new InvalidOperationError(position,
                        Old8Lang.TypeSystem.PostfixUpdateRules.BuildNonNumericMessage(
                            Old8Lang.TypeSystem.PostfixUpdateRules.DescribeBoxed(value)));
                }

                return value;
            }

            case "__record_clone":
            {
                return RecordRuntime.CloneVmRecord(args.Length > 0 ? args[0] : null);
            }

            case "__record_with":
            {
                if (args.Length < 1)
                    throw new ArgumentError(new SourcePosition(), "record with 参数数量不足");
                var pairs = new object?[Math.Max(0, args.Length - 1)];
                Array.Copy(args, 1, pairs, 0, pairs.Length);
                return RecordRuntime.ApplyVmRecordUpdates(args[0]!, pairs);
            }

            case "__array_destructure_fixed":
            {
                // 定长数组解构。参数：[来源, 定长元素数]
                // 返回已校验并取齐的元素数组；长度不足时抛 INVALID_OPERATION_ERROR。
                if (args.Length < 2)
                {
                    throw new ArgumentError(new SourcePosition(), "数组解构赋值的参数数量不足");
                }

                return RestDestructuringRuntime.StageArrayFixed(
                    args[0], Convert.ToInt32(args[1]), null, true);
            }

            case "__tuple_destructure_fixed":
            {
                // 定长元组解构。参数：[来源, 元素数]
                // 返回已校验并取齐的元素数组；长度不足时抛 INVALID_OPERATION_ERROR。
                if (args.Length < 2)
                {
                    throw new ArgumentError(new SourcePosition(), "元组解构赋值的参数数量不足");
                }

                // 3 项以上的元组在 VM 里以嵌套 Tuple 表示，深层形状由 VmTupleShape 记录。
                var source = args[0];
                if (source is not null && VmTupleShape.TryGetElements(source, out var flatElements))
                {
                    source = flatElements;
                }

                return RestDestructuringRuntime.StageTupleFixed(
                    source, Convert.ToInt32(args[1]), null, true);
            }

            case "__tuple_destructure_get":
            {
                var source = args[0];
                var index = (int)args[1]!;
                object?[]? elements = null;
                if (VmTupleShape.TryGetElements(source, out var tupleShape))
                    elements = tupleShape;
                else if (source is ILangList langList)
                    elements = [.. langList.GetItems().Cast<object?>()];
                else if (source is IList list)
                    elements = [.. list.Cast<object?>()];
                if (elements is null)
                    throw new TypeError(new SourcePosition(), "元组解构赋值右侧必须是可索引的集合");
                if (index >= elements.Length)
                    throw new InvalidOperationError(new SourcePosition(), $"元组解构赋值索引 {index} 超出范围");
                return elements[index];
            }

            case "System.String::Concat":
            {
                // 字符串拼接/插值：按语言显示规则转换（bool -> true、列表 -> [1, 2]、
                // null -> null），与解释器/IL 一致；CLR ToString 会得到 True / System.Int32[]。
                if (args.Length > 0 && args[0] is object[] array)
                {
                    return string.Concat(array.Select(VMValueFormatter.ToDisplayString));
                }

                return string.Concat(args.Select(VMValueFormatter.ToDisplayString));
            }

            case "CheckRange":
                // 参数: value, start, end, includeStart, includeEnd
                // 只有数值类型参与范围比较；bool/string 等非数值一律视为不匹配，
                // 与解释器的 TryGetNumericValue 保持一致（不得抛宿主 FormatException）。
                if (args.Length >= 5)
                {
                    if (!TryGetRangeNumeric(args[0], out double value) ||
                        !TryGetRangeNumeric(args[1], out double start) ||
                        !TryGetRangeNumeric(args[2], out double end))
                    {
                        return false;
                    }

                    bool includeStart = Convert.ToBoolean(args[3]);
                    bool includeEnd = Convert.ToBoolean(args[4]);

                    bool inRange = true;
                    if (includeStart)
                        inRange &= value >= start;
                    else
                        inRange &= value > start;

                    if (includeEnd)
                        inRange &= value <= end;
                    else
                        inRange &= value < end;

                    return inRange;
                }

                return false;

            case "FlattenTuple":
                // 展平元组为列表（支持 TupleLangValue、VM 原生右嵌套 ITuple 以及列表）
                if (args.Length > 0)
                {
                    if (args[0] is TupleLangValue tuple)
                    {
                        return FlattenTupleHelper(tuple);
                    }

                    if (args[0] is System.Runtime.CompilerServices.ITuple vmTuple)
                    {
                        return FlattenVmTuple(vmTuple);
                    }

                    if (args[0] is IList listVal)
                    {
                        var copy = new List<object?>(listVal.Count);
                        foreach (var elem in listVal) copy.Add(elem);
                        return copy;
                    }
                }

                return new List<object?>();

            case "__list_append":
            {
                // 列表推导式内部收集元素。参数：[list, item]，原地追加，无返回值
                if (args.Length >= 2 && args[0] is IList targetList)
                {
                    targetList.Add(args[1]);
                }

                return null;
            }





            case "__spread_append":
            {
                // 数组/列表字面量展开。参数：[目标列表, 展开来源]，原地追加，无返回值
                if (args.Length >= 2 && args[0] is List<object?> targetList)
                {
                    SpreadRuntime.AppendObjectList(targetList, args[1]);
                    return null;
                }

                throw new TypeError(new SourcePosition(), "展开辅助函数的目标必须是列表");
            }

            case "__slice_assign":
            {
                // 切片赋值。参数：[集合, start, end, step, hasStart, hasEnd, values]
                // 语义与解释器一致（列表可增删、数组只允许等长、字符串不可写）。
                if (args.Length < 7)
                {
                    throw new ArgumentError(new SourcePosition(), "切片赋值的参数数量不足");
                }

                SliceAssignmentRuntime.Assign(
                    args[0],
                    Convert.ToInt32(args[1]),
                    Convert.ToInt32(args[2]),
                    Convert.ToInt32(args[3]),
                    Convert.ToBoolean(args[4]),
                    Convert.ToBoolean(args[5]),
                    args[6]);
                return null;
            }

            case "__list_to_array":
            {
                // 展开后的数组构造。参数：[列表]，返回 object[] 浅拷贝
                if (args.Length >= 1 && args[0] is List<object?> sourceList)
                    return sourceList.ToArray();

                throw new TypeError(new SourcePosition(), "数组构造辅助函数的参数必须是列表");
            }

            case "__object_destruct_field":
            {
                // 对象解构赋值读取实例字段。参数：[对象, 字段名]
                if (args.Length < 2)
                {
                    throw new ArgumentError(new SourcePosition(), "对象解构字段读取的参数数量不足");
                }

                return ObjectDestructuringRuntime.GetField(
                    args[0], args[1] as string ?? args[1]?.ToString() ?? string.Empty);
            }

            case "__lazy_of_type":
            {
                if (args.Length < 2)
                    throw new ArgumentError(new SourcePosition(), "OfType<T>() 缺少类型参数");
                var typeName = args[1] as string ?? args[1]?.ToString() ?? string.Empty;
                return LazySequenceInstanceRuntime.OfTypeVm(args[0], typeName);
            }

            case "__if_pattern_match":
            {
                if (args.Length < 2 || args[1] is not object?[] ifPatternDescriptor)
                    throw new ArgumentError(new SourcePosition(), "条件模式匹配缺少可解码的模式描述");
                return IfPatternRuntime.TryMatchDescriptor(ifPatternDescriptor, args[0]);
            }



            case "__structural_match":
            {
                // 结构模式匹配。参数：[匹配值, 常量池中的模式描述]
                // 返回 null（不匹配）或按绑定名顺序排列的绑定数组（匹配）。
                if (args.Length < 2 || args[1] is not object?[] descriptor)
                {
                    throw new ArgumentError(new SourcePosition(), "结构模式匹配缺少可解码的模式描述");
                }

                return StructuralPatternDescriptor.TryMatch(descriptor, args[0], ResolveVmUnionPatternType);
            }

            case "__rest_destructure":
            {
                // 数组剩余解构。参数：[来源, 定长元素数, 是否捕获尾部]
                // 返回 [定长元素..., 尾部列表或 null]，来源只在这里求值一次。
                if (args.Length < 3)
                {
                    throw new ArgumentError(new SourcePosition(), "数组剩余解构的参数数量不足");
                }

                return RestDestructuringRuntime.Stage(
                    args[0],
                    Convert.ToInt32(args[1]),
                    Convert.ToBoolean(args[2]));
            }

            case "__lazy_comprehension":
            {
                // 惰性推导式。参数：
                // [outerSource, levelCount, provider0, condition0, ..., providerN-1, conditionN-1, projection]
                if (args.Length < 3)
                {
                    throw new ArgumentError(new SourcePosition(), "惰性推导式的参数数量不足");
                }

                int levelCount = Convert.ToInt32(args[1]);
                var providers = new object?[levelCount];
                var conditions = new object?[levelCount];
                for (int i = 0; i < levelCount; i++)
                {
                    providers[i] = args[2 + i * 2];
                    conditions[i] = args[3 + i * 2];
                }

                var projection = args[2 + levelCount * 2];
                return NativeLazySequenceRuntime.CreateComprehension(
                    args[0],
                    providers,
                    conditions,
                    projection,
                    (callable, arguments) => CallFunctionObject(callable, arguments),
                    EnumerateVmLazySource);
            }

            case "__for_in_unpack":
            {
                // 多标识符 for-in（for k, v in ...）的绑定辅助。
                // 参数：[collection, item, arity] —— args[0]（原集合）已不再参与解构，
                // 但字节码调用点仍在传递它，保留该形参位置以免改动指令编码。
                if (args.Length < 3)
                {
                    return new List<object?>();
                }

                var item = args[1];
                int arity = Convert.ToInt32(args[2]);

                // 情况一：迭代元素本身是序列，直接解构。
                // 元组的直接元素按 VmTupleShape 还原（登记形状优先），(键, 值) 这种二元组的
                // 第二个元素本身可能就是元组，只有按形状取才不会被误当成右嵌套脊展开。
                if (item is System.Runtime.CompilerServices.ITuple
                    && VmTupleShape.TryGetElements(item, out var tupleElements))
                {
                    if (tupleElements.Length < arity)
                    {
                        throw new InvalidOperationError(new SourcePosition(),
                            $"元组解构赋值索引 {tupleElements.Length} 超出范围");
                    }

                    var exact = new List<object?>(arity);
                    for (int i = 0; i < arity; i++)
                    {
                        exact.Add(tupleElements[i]);
                    }

                    return exact;
                }

                if (item is IList itemList)
                {
                    if (itemList.Count < arity)
                    {
                        throw new InvalidOperationError(new SourcePosition(),
                            $"元组解构赋值索引 {itemList.Count} 超出范围");
                    }

                    var values = new List<object?>(arity);
                    for (int i = 0; i < arity; i++)
                    {
                        values.Add(itemList[i]);
                    }

                    return values;
                }

                if (item is Array itemArray)
                {
                    if (itemArray.Length < arity)
                    {
                        throw new InvalidOperationError(new SourcePosition(),
                            $"元组解构赋值索引 {itemArray.Length} 超出范围");
                    }

                    var values = new List<object?>(arity);
                    for (int i = 0; i < arity; i++)
                    {
                        values.Add(itemArray.GetValue(i));
                    }

                    return values;
                }

                // 情况二：元素是 Old8Lang 自身的序列值（元组、列表等只实现 ILangList，
                // 既不是 IList 也不是 ITuple）。字典字面量在虚拟机上走 NewDict 产出 .NET
                // Dictionary，但经 ConvertDictToLangValueType 之类的路径回到栈上时会是
                // DictionaryLangValue，其 GetItems() 产出的正是 TupleLangValue。
                if (item is ILangList itemLangList)
                {
                    var langItems = itemLangList.GetItems().ToList();
                    if (langItems.Count < arity)
                    {
                        throw new InvalidOperationError(new SourcePosition(),
                            $"元组解构赋值索引 {langItems.Count} 超出范围");
                    }

                    return langItems.GetRange(0, arity).Cast<object?>().ToList();
                }

                throw new TypeError(new SourcePosition(),
                    $"无法将 {DescribeValueType(item)} 解构为 {arity} 个变量，" +
                    "请确认迭代的是键值对集合（字典或由元组组成的列表）");
            }

            case "GetCount":
                // 获取集合元素数量
                if (args.Length > 0)
                {
                    return args[0] switch
                    {
                        string str => str.Length,
                        Array array => array.Length,
                        IList list => list.Count,
                        // Old8Lang 列表只实现 ILangList（见 GetIndex 的同类分支）
                        ILangList langList => langList.GetLength(),
                        _ => 0
                    };
                }

                return 0;

            case "ResourceManagerTryDispose":
                if (args.Length > 0)
                {
                    int resourceId = Convert.ToInt32(args[0]);
                    Concurrency.ResourceManager.TryDispose(resourceId);
                }

                return null;

            case "LinqOrderBy":
                // 对列表进行排序（升序或降序）
                // 参数: list, isAscending
                if (args.Length >= 2 && args[0] is IList listToSort)
                {
                    bool isAscending = Convert.ToBoolean(args[1]);
                    return SortList(listToSort, isAscending);
                }
                return args.Length > 0 ? args[0] : new List<object?>();

            case "LinqThenBy":
                // 对已排序的列表进行二次排序（当前简化实现，与OrderBy相同）
                // 参数: list, isAscending
                if (args.Length >= 2 && args[0] is IList listToThenSort)
                {
                    bool isAscending = Convert.ToBoolean(args[1]);
                    return SortList(listToThenSort, isAscending);
                }
                return args.Length > 0 ? args[0] : new List<object?>();

            case "LinqSortByKeys":
                // 参数: rows ([projectedValue, key0, key1, ...]), ascendingFlags (bool[])
                if (args.Length >= 2 && args[0] is IList keyedRows && args[1] is IList ascFlags)
                {
                    return SortRowsByKeys(keyedRows, ascFlags);
                }
                return new List<object?>();

            case "LinqGroupSortedEntries":
                // 参数: rows ([groupKey, groupElem, sortKey0, sortKey1, ...]), ascendingFlags (bool[])
                if (args.Length >= 2 && args[0] is IList groupRows && args[1] is IList groupAscFlags)
                {
                    return GroupSortedEntries(groupRows, groupAscFlags);
                }
                return new List<object?>();

            default:
                throw new MethodNotFoundError(new SourcePosition(), funcName);
        }
    }

    /// <summary>按各重载声明的参数名绑定原生全局函数调用。</summary>
    private object? CallNamedNativeFunction(string name, object?[] positional, string[] names, object?[] values,
        Core.Instruction instruction)
    {
        var group = GlobalFunctionRegistry.Instance.GetOverloadGroup(name);
        var candidates = new List<(IGlobalFunction Function, object?[] Arguments, int Score)>();
        if (group != null && names.Length == values.Length)
        {
            foreach (var function in group.Overloads)
            {
                var parameterNames = function.ParameterNames;
                var count = positional.Length + names.Length;
                if (parameterNames == null || count < function.MinParameterCount ||
                    (function.MaxParameterCount >= 0 && count > function.MaxParameterCount) ||
                    count > parameterNames.Length)
                    continue;

                var args = new object?[count];
                var filled = new bool[count];
                Array.Copy(positional, args, positional.Length);
                Array.Fill(filled, true, 0, positional.Length);
                var valid = true;
                for (var i = 0; i < names.Length; i++)
                {
                    var index = Array.IndexOf(parameterNames, names[i]);
                    if (index < 0 || index >= count || filled[index])
                    {
                        valid = false;
                        break;
                    }
                    args[index] = values[i];
                    filled[index] = true;
                }
                if (!valid || filled.Any(value => !value))
                    continue;

                var types = args.Select(OverloadResolver.GetRuntimeValueType).ToList();
                var score = OverloadResolver.CalculateTotalMatchScore(function, types);
                if (score >= 0)
                    candidates.Add((function, args, score));
            }
        }

        if (candidates.Count == 0)
            throw new ArgumentError(new SourcePosition(), $"函数 {name} 的命名参数无效、重复或缺少必需参数");

        var selected = candidates.OrderByDescending(candidate => candidate.Score).First();
        return InvokeGlobalFunction(selected.Function, name, selected.Arguments, instruction);
    }
}
