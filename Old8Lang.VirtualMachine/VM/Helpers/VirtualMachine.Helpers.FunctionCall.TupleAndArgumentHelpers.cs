using System.Collections;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Generators;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Runtime;
using System.Globalization;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.Helpers.FunctionCall.</summary>
public partial class VirtualMachine
{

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
        return VmTupleShape.TryGetElements(tuple, out var elements)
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
            return Convert.ToDouble(a, CultureInfo.InvariantCulture).CompareTo(Convert.ToDouble(b, CultureInfo.InvariantCulture));

        // 尝试使用 IComparable
        if (a is IComparable comparableA)
        {
            try
            {
                return comparableA.CompareTo(b);
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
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
        string[] namedArgNames, object?[] namedArgValues, SourcePosition position)
    {
        int paramCount = function.Parameters.Count;
        var args = new object?[paramCount];
        var filled = new bool[paramCount]; // 跟踪哪些参数位置已被填充

        // 检查顺序与错误消息与解释器（FuncLangValue.ValidateNamedArguments /
        // ReorderArgumentsWithNamedParameters）保持一致，保证三模式同码同文案。
        // 1. 位置参数过多
        if (positionalArgs.Length > paramCount)
        {
            throw new ArgumentError(position,
                $"函数 '{function.Name}' 期望最多 {paramCount} 个参数，但位置参数提供了 {positionalArgs.Length} 个");
        }

        // 2. 重复命名参数
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in namedArgNames)
        {
            if (!seenNames.Add(name))
            {
                throw new ArgumentError(position, $"命名参数 '{name}' 重复指定");
            }
        }

        // 3. 命名参数指向 params 参数
        if (function.ParamsParameterIndex >= 0 &&
            function.ParamsParameterIndex < paramCount)
        {
            var paramsName = function.Parameters[function.ParamsParameterIndex];
            if (namedArgNames.Contains(paramsName, StringComparer.Ordinal))
            {
                throw new ArgumentError(position,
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
                throw new ArgumentError(position,
                    $"函数 '{function.Name}' 没有名为 '{paramName}' 的参数");
            }

            if (paramIndex < positionalArgs.Length)
            {
                throw new ArgumentError(position,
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

            if (i < function.DefaultValues.Count && function.DefaultValues[i] is { } constantDefault)
            {
                args[i] = ReferenceEquals(constantDefault, FunctionMetadata.NullDefaultSentinel)
                    ? null
                    : constantDefault;
                filled[i] = true;
            }
            else if (function.GetDefaultInitializerIndex(i) >= 0)
            {
                args[i] = OmittedDefaultArgument;
                filled[i] = true;
            }
            else if (i == function.ParamsParameterIndex)
            {
                args[i] = Array.Empty<object?>();
                filled[i] = true;
            }
            else
            {
                throw new ArgumentError(position,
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
                generator, () => (generator).Cast<object?>());
        }

        return null;
    }

    /// <inheritdoc />
    public IEnumerable<object?>? EnumerateSequenceSource(object? source) => EnumerateVmLazySource(source);
}
