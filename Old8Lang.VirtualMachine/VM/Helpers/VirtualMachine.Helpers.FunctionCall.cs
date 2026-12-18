using System.Collections;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Runtime;

// ReSharper disable once CheckNamespace

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VirtualMachine - 函数调用
/// </summary>
public partial class VirtualMachine
{
    /// <summary>
    /// 把结构模式中的 union 类型名解析到当前 VM 可见的声明身份。
    /// 支持选择性导入别名、模块别名限定路径和泛型声明外壳/特化。
    /// </summary>
    private UnionPatternResolution? ResolveVmUnionPatternType(string typeName)
    {
        var segments = typeName.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            return null;

        // 未限定的模式名优先在正在执行的函数所属字节码文件里解析：
        // 不同模块可以声明同名 union，函数体里的 `Box` 必须绑定到本模块的声明。
        if (segments.Length == 1 &&
            CallStack.TryPeek(out var currentFrame) &&
            currentFrame.DefiningFile is { } definingFile &&
            TryFindUnionClassInFile(definingFile, segments[0], out var localUnion))
        {
            return ToUnionPatternResolution(localUnion);
        }

        object? current = null;
        var found = TryGetGlobalValue(segments[0], out current);
        if (segments.Length > 1)
        {
            if (!found)
                return null;
            for (var i = 1; i < segments.Length && current is not null; i++)
            {
                current = current is VmModuleValue moduleValue &&
                          moduleValue.TryGetSymbol(segments[i], out var symbol)
                    ? symbol
                    : null;
            }
        }
        else if (!found && _classByName.TryGetValue(segments[0], out var classMetadata))
        {
            current = classMetadata;
        }

        if (current is ClassMetadata metadata)
            return ToUnionPatternResolution(metadata);

        // 泛型 union 可能只生成了特化类元数据（无静态外壳），按稳定声明名回查。
        var name = segments[^1];
        if (_classByName.TryGetValue(name, out var direct) && direct.IsUnion)
            return ToUnionPatternResolution(direct);
        foreach (var candidate in _classByName.Values)
        {
            if (candidate.IsUnion && string.Equals(candidate.UnionDeclarationName ?? candidate.Name,
                    name, StringComparison.Ordinal))
                return ToUnionPatternResolution(candidate);
        }
        foreach (var candidate in _bytecodeFile.Classes)
        {
            if (candidate.IsUnion && string.Equals(candidate.UnionDeclarationName ?? candidate.Name,
                    name, StringComparison.Ordinal))
                return ToUnionPatternResolution(candidate);
        }
        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var module = _moduleRegistry.GetModule(moduleName);
            if (module is null)
                continue;
            foreach (var candidate in module.BytecodeFile.Classes)
            {
                if (candidate.IsUnion && string.Equals(candidate.UnionDeclarationName ?? candidate.Name,
                        name, StringComparison.Ordinal))
                    return ToUnionPatternResolution(candidate);
            }
        }

        return null;
    }

    private static bool TryFindUnionClassInFile(BytecodeFile file, string typeName,
        out ClassMetadata metadata)
    {
        ClassMetadata? byDeclaration = null;
        foreach (var candidate in file.Classes)
        {
            if (!candidate.IsUnion)
                continue;
            if (string.Equals(candidate.Name, typeName, StringComparison.Ordinal))
            {
                metadata = candidate;
                return true;
            }
            if (byDeclaration is null &&
                string.Equals(candidate.UnionDeclarationName ?? candidate.Name, typeName,
                    StringComparison.Ordinal))
            {
                byDeclaration = candidate;
            }
        }

        if (byDeclaration is not null)
        {
            metadata = byDeclaration;
            return true;
        }

        metadata = null!;
        return false;
    }

    private static UnionPatternResolution ToUnionPatternResolution(ClassMetadata metadata) =>
        new(metadata.UnionIdentity, metadata.UnionDeclarationName ?? metadata.Name,
            metadata.UnionTypeArguments);

    private object? CallNativeFunction(string funcName, object?[] args, Core.Instruction? instruction = null)
    {
        if (funcName.StartsWith("__error_", StringComparison.Ordinal))
            return InvokeErrorNativeHelper(funcName, args);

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
        if (TryInvokeStaticClassMethod(funcName, args, out var staticClassResult))
        {
            return staticClassResult;
        }

        // 首先尝试从全局函数注册表中查找（支持重载）
        var overloadGroup = GlobalFunctionRegistry.Instance.GetOverloadGroup(funcName);
        if (overloadGroup != null)
        {
            try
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
                    return globalFunction.ExecuteInVM(args);
                }

                // 如果没有找到匹配的重载，抛出错误
                throw new InvalidOperationError(new SourcePosition(),
                    $"找不到与参数类型匹配的 {funcName} 函数重载。参数类型: {string.Join(", ", args.Select(a => DescribeValueType(a)))}");
            }
            catch (Old8Exception)
            {
                // Old8Lang 自有异常直接透传，避免重复包装带来的额外分配与丢失语义。
                throw;
            }
            catch (VmException)
            {
                // VM throw 语义异常也直接透传。
                throw;
            }
            catch (Exception ex)
            {
                throw new InvalidOperationError(new SourcePosition(), $"调用全局函数 {funcName} 时发生错误: {ex.Message}");
            }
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
                    args[0], Convert.ToInt32(args[1]));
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
                if (source is not null && Runtime.VmTupleShape.TryGetElements(source, out var flatElements))
                {
                    source = flatElements;
                }

                return RestDestructuringRuntime.StageTupleFixed(
                    source, Convert.ToInt32(args[1]));
            }

            case "__tuple_destructure_get":
            {
                var source = args[0];
                var index = (int)args[1]!;
                object?[]? elements = null;
                if (Runtime.VmTupleShape.TryGetElements(source, out var tupleShape))
                    elements = tupleShape;
                else if (source is ILangList langList)
                    elements = langList.GetItems().Cast<object?>().ToArray();
                else if (source is IList list)
                    elements = list.Cast<object?>().ToArray();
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
                    return string.Concat(array.Select(Runtime.VMValueFormatter.ToDisplayString));
                }

                return string.Concat(args.Select(Runtime.VMValueFormatter.ToDisplayString));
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

                return Old8Lang.Execution.ObjectDestructuringRuntime.GetField(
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
                    && Runtime.VmTupleShape.TryGetElements(item, out var tupleElements)
                    && tupleElements.Length >= arity)
                {
                    var exact = new List<object?>(arity);
                    for (int i = 0; i < arity; i++)
                    {
                        exact.Add(tupleElements[i]);
                    }

                    return exact;
                }

                if (item is IList itemList && itemList.Count >= arity)
                {
                    var values = new List<object?>(arity);
                    for (int i = 0; i < arity; i++)
                    {
                        values.Add(itemList[i]);
                    }

                    return values;
                }

                if (item is Array itemArray && itemArray.Length >= arity)
                {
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
                    if (langItems.Count >= arity)
                    {
                        return langItems.GetRange(0, arity).Cast<object?>().ToList();
                    }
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
    private object? CallNamedNativeFunction(string name, object?[] positional, string[] names, object?[] values)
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
        try
        {
            return selected.Function.ExecuteInVM(selected.Arguments);
        }
        catch (Old8Exception) { throw; }
        catch (VmException) { throw; }
        catch (Exception ex)
        {
            throw new InvalidOperationError(new SourcePosition(), $"调用全局函数 {name} 时发生错误: {ex.Message}");
        }
    }

    /// <summary>
    /// 展开虚拟机元组为元素列表
    /// </summary>
    /// <param name="tuple">元组</param>
    /// <returns>按顺序展开的元素列表</returns>
    /// <remarks>
    /// 元组的直接元素由 <see cref="Runtime.VmTupleShape"/> 记录：字节码构造元组时会登记源元素，
    /// 因此 <c>(1, (2, 3))</c> 与 <c>(1, 2, 3)</c> 能区分开。只有未登记的元组才回退到
    /// 「沿 Item2 展开」的旧编码启发式。
    /// </remarks>
    private static List<object?> FlattenVmTuple(System.Runtime.CompilerServices.ITuple tuple)
    {
        return Runtime.VmTupleShape.TryGetElements(tuple, out var elements)
            ? new List<object?>(elements)
            : [];
    }

    /// <summary>
    /// 尝试把范围模式的操作数转成数值
    /// </summary>
    /// <remarks>
    /// 与解释器的 TryGetNumericValue 对齐：只接受整数、浮点数与字符，
    /// bool、字符串、null 等一律返回 false，由调用方判定为不匹配。
    /// </remarks>
    private static bool TryGetRangeNumeric(object? operand, out double value)
    {
        switch (operand)
        {
            case int i:
                value = i;
                return true;
            case long l:
                value = l;
                return true;
            case double d:
                value = d;
                return true;
            case float f:
                value = f;
                return true;
            case char c:
                value = c;
                return true;
            case IntLangValue intVal:
                value = intVal.Value;
                return true;
            case DoubleLangValue doubleVal:
                value = doubleVal.Value;
                return true;
            case CharLangValue charVal:
                value = charVal.Value;
                return true;
            default:
                value = 0;
                return false;
        }
    }

    /// <summary>
    /// 对列表进行排序
    /// </summary>
    private static List<object?> SortList(IList list, bool isAscending)
    {
        var result = new List<object?>();
        foreach (var item in list)
        {
            result.Add(item);
        }

        result.Sort((a, b) =>
        {
            int comparison = CompareObjects(a, b);
            return isAscending ? comparison : -comparison;
        });

        return result;
    }

    private static List<object?> SortRowsByKeys(IList rows, IList ascFlags)
    {
        var ascending = new bool[ascFlags.Count];
        for (int i = 0; i < ascFlags.Count; i++)
            ascending[i] = Convert.ToBoolean(ascFlags[i]);

        var indexed = new List<(object? Value, object?[] Keys, int Index)>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i] is IList entry && entry.Count >= 1 + ascending.Length)
            {
                var keys = new object?[ascending.Length];
                for (int k = 0; k < ascending.Length; k++)
                    keys[k] = entry[1 + k];
                indexed.Add((entry[0], keys, i));
            }
        }

        indexed.Sort((left, right) =>
        {
            for (int k = 0; k < ascending.Length; k++)
            {
                int cmp = CompareObjects(left.Keys[k], right.Keys[k]);
                if (cmp != 0) return ascending[k] ? cmp : -cmp;
            }
            return left.Index.CompareTo(right.Index);
        });

        var result = new List<object?>(indexed.Count);
        foreach (var item in indexed)
            result.Add(item.Value);
        return result;
    }

    private static List<object?> GroupSortedEntries(IList rows, IList ascFlags)
    {
        var ascending = new bool[ascFlags.Count];
        for (int i = 0; i < ascFlags.Count; i++)
            ascending[i] = Convert.ToBoolean(ascFlags[i]);

        var indexed = new List<(object? GroupKey, object? Element, object?[] Keys, int Index)>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i] is IList entry && entry.Count >= 2 + ascending.Length)
            {
                var keys = new object?[ascending.Length];
                for (int k = 0; k < ascending.Length; k++)
                    keys[k] = entry[2 + k];
                indexed.Add((entry[0], entry[1], keys, i));
            }
        }

        indexed.Sort((left, right) =>
        {
            for (int k = 0; k < ascending.Length; k++)
            {
                int cmp = CompareObjects(left.Keys[k], right.Keys[k]);
                if (cmp != 0) return ascending[k] ? cmp : -cmp;
            }
            return left.Index.CompareTo(right.Index);
        });

        var groupDict = new Dictionary<object, List<object?>>();
        foreach (var item in indexed)
        {
            var actualKey = item.GroupKey ?? NullGroupKey;
            if (!groupDict.TryGetValue(actualKey, out var bucket))
            {
                bucket = [];
                groupDict[actualKey] = bucket;
            }
            bucket.Add(item.Element);
        }

        var result = new List<object?>(groupDict.Count);
        foreach (var kvp in groupDict)
        {
            result.Add(new Dictionary<string, object?>
            {
                ["Key"] = ReferenceEquals(kvp.Key, NullGroupKey) ? null : kvp.Key,
                ["Values"] = kvp.Value
            });
        }
        return result;
    }

    /// <summary>
    /// 比较两个对象
    /// </summary>
    private static int CompareObjects(object? a, object? b)
    {
        if (a == null && b == null) return 0;
        if (a == null) return -1;
        if (b == null) return 1;

        if (a is string leftStr && b is string rightStr)
            return string.CompareOrdinal(leftStr, rightStr);

        if (a is int or long or double or float or decimal &&
            b is int or long or double or float or decimal)
            return Convert.ToDouble(a).CompareTo(Convert.ToDouble(b));

        // 尝试使用 IComparable
        if (a is IComparable comparableA)
        {
            try
            {
                return comparableA.CompareTo(b);
            }
            catch
            {
                // 如果类型不兼容，使用字符串比较
            }
        }

        // 回退到字符串比较
        return string.Compare(a.ToString(), b.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// 对数组执行切片操作
    /// </summary>

    private object?[] ArrangeArgumentsWithNamed(FunctionMetadata function, object?[] positionalArgs,
        string[] namedArgNames, object?[] namedArgValues)
    {
        int paramCount = function.Parameters.Count;
        var args = new object?[paramCount];
        var filled = new bool[paramCount]; // 跟踪哪些参数位置已被填充

        // 检查顺序与错误消息与解释器（FuncLangValue.ValidateNamedArguments /
        // ReorderArgumentsWithNamedParameters）保持一致，保证三模式同码同文案。
        // 1. 位置参数过多
        if (positionalArgs.Length > paramCount)
        {
            throw new ArgumentError(new SourcePosition(),
                $"函数 '{function.Name}' 期望最多 {paramCount} 个参数，但位置参数提供了 {positionalArgs.Length} 个");
        }

        // 2. 重复命名参数
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in namedArgNames)
        {
            if (!seenNames.Add(name))
            {
                throw new ArgumentError(new SourcePosition(), $"命名参数 '{name}' 重复指定");
            }
        }

        // 3. 命名参数指向 params 参数
        if (function.ParamsParameterIndex >= 0 &&
            function.ParamsParameterIndex < paramCount)
        {
            var paramsName = function.Parameters[function.ParamsParameterIndex];
            if (namedArgNames.Contains(paramsName, StringComparer.Ordinal))
            {
                throw new ArgumentError(new SourcePosition(),
                    $"不支持对 params 参数 '{paramsName}' 使用命名参数");
            }
        }

        // 4. 先填充位置参数
        if (positionalArgs.Length > 0)
        {
            Array.Copy(positionalArgs, args, positionalArgs.Length);
            Array.Fill(filled, true, 0, positionalArgs.Length);
        }

        // 5. 再按参数名填充（未知参数名、与位置参数冲突）
        for (int i = 0; i < namedArgNames.Length; i++)
        {
            string paramName = namedArgNames[i];
            object? paramValue = namedArgValues[i];

            if (!function.TryGetParameterIndex(paramName, out var paramIndex))
            {
                throw new ArgumentError(new SourcePosition(),
                    $"函数 '{function.Name}' 没有名为 '{paramName}' 的参数");
            }

            if (paramIndex < positionalArgs.Length)
            {
                throw new ArgumentError(new SourcePosition(),
                    $"参数 '{paramName}' 已经通过位置参数提供，不能重复指定");
            }

            args[paramIndex] = paramValue;
            filled[paramIndex] = true;
        }

        // 6. 剩余槽位用默认值；params 槽位补空数组（与解释器一致），其余视为必需参数
        for (int i = 0; i < paramCount; i++)
        {
            if (filled[i])
            {
                continue;
            }

            if (i < function.DefaultValues.Count && function.DefaultValues[i] != null)
            {
                args[i] = function.DefaultValues[i];
                filled[i] = true;
            }
            else if (i == function.ParamsParameterIndex)
            {
                args[i] = Array.Empty<object?>();
                filled[i] = true;
            }
            else
            {
                throw new ArgumentError(new SourcePosition(),
                    $"函数 '{function.Name}' 的必需参数 '{function.Parameters[i]}' (第{i + 1}个参数) 未提供值");
            }
        }

        return args;
    }

    /// <summary>
    /// 在 VM 模式下基于运行时参数值解析重载
    /// </summary>
    private IGlobalFunction? ResolveOverloadForVM(OverloadGroup overloadGroup, object?[] args)
    {
        if (overloadGroup.Overloads.Count == 0)
            return null;

        // 如果只有一个重载，直接返回
        if (overloadGroup.Overloads.Count == 1)
            return overloadGroup.Overloads[0];

        // 获取参数的 Old8Lang 类型名称
        var paramTypes = args.Select(arg => OverloadResolver.GetRuntimeValueType(arg)).ToList();

        // 计算每个重载的匹配分数
        var candidates = new List<(IGlobalFunction func, int score)>();

        foreach (var overload in overloadGroup.Overloads)
        {
            var score = OverloadResolver.CalculateTotalMatchScore(overload, paramTypes);
            if (score >= 0)
            {
                candidates.Add((overload, score));
            }
        }

        if (candidates.Count == 0)
        {
            // 没有精确匹配，尝试找一个可以接受参数数量的重载
            foreach (var overload in overloadGroup.Overloads)
            {
                if (OverloadResolver.CanAcceptParameters(overload, paramTypes))
                {
                    return overload;
                }
            }
            return null;
        }

        // 选择分数最高的重载
        return candidates.OrderByDescending(c => c.score).First().func;
    }

    /// <summary>
    /// 惰性序列的虚拟机来源钩子：生成器是单次来源，必须在取得遍历器时守卫。
    /// </summary>
    private static IEnumerable<object?>? EnumerateVmLazySource(object? source)
    {
        if (source is BytecodeGeneratorLangValue generator)
        {
            return LazySequenceRuntime.GuardSingleShot(
                generator, () => ((IEnumerable)generator).Cast<object?>());
        }

        return null;
    }

    /// <inheritdoc />
    public IEnumerable<object?>? EnumerateSequenceSource(object? source) => EnumerateVmLazySource(source);
}
