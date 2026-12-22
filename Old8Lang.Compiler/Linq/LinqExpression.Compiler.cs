using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using System.Collections;
using System.Reflection.Emit;
using Old8Lang.Compiler.CodeGeneration;

using Old8Lang.AST.Visitor;
using System.Globalization;

namespace Old8Lang.AST.Expression.Linq;

/// <summary>
/// LinqExpression 的编译器支持部分
/// 使用纯IL实现，不依赖VariateManager
/// </summary>
internal static partial class LinqExpressionRuntimeExtensions
{



    extension(LinqExpression node)
    {
        /// <summary>
        /// 生成 Where 子句的 IL 代码
        /// </summary>
        internal void GenerateWhereClauseIL(WhereClause whereClause, ILGenerator ilGenerator, LocalManager local)
        {
            // 栈顶是 IEnumerable
            // 我们需要生成类似于 source.Where(x => condition) 的代码

            // 创建一个 List 来存储过滤后的结果
            var resultLocal = ilGenerator.DeclareLocal(typeof(List<object>));
            ilGenerator.Emit(OpCodes.Newobj, typeof(List<object>).GetConstructor(Type.EmptyTypes)!);
            ilGenerator.Emit(OpCodes.Stloc, resultLocal);

            // 统一转换成 IEnumerable 再取枚举器（上游 join/orderby 的静态栈类型不一定是接口）
            ConvertToEnumerableStatic(ilGenerator);
            var enumeratorLocal = ilGenerator.DeclareLocal(typeof(IEnumerator));
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerable).GetMethod("GetEnumerator")!);
            ilGenerator.Emit(OpCodes.Stloc, enumeratorLocal);

            // 预先声明循环内使用的局部变量
            var currentLocal = ilGenerator.DeclareLocal(typeof(object));
            GetOrCreateRangeVariable(ilGenerator, local, node.FromClause.RangeVariable);
            // 循环标签
            var loopStart = ilGenerator.DefineLabel();
            var loopEnd = ilGenerator.DefineLabel();

            // 开始循环
            ilGenerator.MarkLabel(loopStart);
            ilGenerator.Emit(OpCodes.Ldloc, enumeratorLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetMethod("MoveNext")!);
            ilGenerator.Emit(OpCodes.Brfalse, loopEnd);

            // 获取当前元素
            ilGenerator.Emit(OpCodes.Ldloc, enumeratorLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetProperty("Current")!.GetMethod!);

            // 保存当前元素到局部变量
            ilGenerator.Emit(OpCodes.Stloc, currentLocal);

            // 将当前元素转换为LangValueType并存储到范围变量
            node.EmitBindRow(ilGenerator, local, currentLocal, whereClause);

            // 计算条件表达式
            whereClause.Condition.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 检查条件是否为真（需要按条件类型装箱：语言值比较返回的是原生 bool）
            var conditionType = whereClause.Condition.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            GenerateIsTruthy(ilGenerator, conditionType);

            // 如果条件为假，跳过添加
            var skipAdd = ilGenerator.DefineLabel();
            ilGenerator.Emit(OpCodes.Brfalse, skipAdd);

            // 添加到结果列表
            ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
            ilGenerator.Emit(OpCodes.Ldloc, currentLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetMethod("Add")!);

            ilGenerator.MarkLabel(skipAdd);

            // 继续循环
            ilGenerator.Emit(OpCodes.Br, loopStart);

            // 循环结束
            ilGenerator.MarkLabel(loopEnd);

            // 加载结果列表到栈上
            ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
        }

        /// <summary>
        /// 生成 Select 子句的 IL 代码
        /// </summary>
        internal void GenerateSelectClauseIL(SelectClause selectClause, ILGenerator ilGenerator, LocalManager local)
        {
            // 栈顶是 IEnumerable
            // 我们需要生成类似于 source.Select(x => projection) 的代码

            // 创建一个 List 来存储投影后的结果
            var resultLocal = ilGenerator.DeclareLocal(typeof(List<object>));
            ilGenerator.Emit(OpCodes.Newobj, typeof(List<object>).GetConstructor(Type.EmptyTypes)!);
            ilGenerator.Emit(OpCodes.Stloc, resultLocal);

            // 获取枚举器
            var enumeratorLocal = ilGenerator.DeclareLocal(typeof(IEnumerator));
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerable).GetMethod("GetEnumerator")!);
            ilGenerator.Emit(OpCodes.Stloc, enumeratorLocal);

            // 预先声明循环内使用的局部变量
            var currentLocal = ilGenerator.DeclareLocal(typeof(object));
            var projectionLocal = ilGenerator.DeclareLocal(typeof(LangValueType));
            GetOrCreateRangeVariable(ilGenerator, local, node.FromClause.RangeVariable);

            // 循环标签
            var loopStart = ilGenerator.DefineLabel();
            var loopEnd = ilGenerator.DefineLabel();

            // 开始循环
            ilGenerator.MarkLabel(loopStart);
            ilGenerator.Emit(OpCodes.Ldloc, enumeratorLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetMethod("MoveNext")!);
            ilGenerator.Emit(OpCodes.Brfalse, loopEnd);

            // 获取当前元素
            ilGenerator.Emit(OpCodes.Ldloc, enumeratorLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetProperty("Current")!.GetMethod!);

            // 保存当前元素到局部变量
            ilGenerator.Emit(OpCodes.Stloc, currentLocal);

            // 将当前元素转换为LangValueType并存储到范围变量
            node.EmitBindRow(ilGenerator, local, currentLocal, null);

            // 计算投影表达式
            selectClause.Projection.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            var projectionType = selectClause.Projection.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (projectionType.IsValueType) ilGenerator.Emit(OpCodes.Box, projectionType);
            GenerateConvertToLangValue(ilGenerator);

            // 保存投影结果
            ilGenerator.Emit(OpCodes.Stloc, projectionLocal);

            // 添加到结果列表
            ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
            ilGenerator.Emit(OpCodes.Ldloc, projectionLocal);
            GenerateConvertFromLangValue(ilGenerator);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetMethod("Add")!);

            // 继续循环
            ilGenerator.Emit(OpCodes.Br, loopStart);

            // 循环结束
            ilGenerator.MarkLabel(loopEnd);

            // 加载结果列表到栈上
            ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
        }

        /// <summary>
        /// 生成 OrderBy 子句的 IL 代码
        /// </summary>
        internal void GenerateOrderByClauseIL(OrderByClause orderByClause, ILGenerator ilGenerator, LocalManager local)
        {
            var rows = ilGenerator.DeclareLocal(typeof(List<object>));
            ilGenerator.Emit(OpCodes.Newobj, typeof(List<object>).GetConstructor(Type.EmptyTypes)!);
            ilGenerator.Emit(OpCodes.Stloc, rows);
            ConvertToEnumerableStatic(ilGenerator);
            var enumerator = ilGenerator.DeclareLocal(typeof(IEnumerator));
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerable).GetMethod("GetEnumerator")!);
            ilGenerator.Emit(OpCodes.Stloc, enumerator);
            var current = ilGenerator.DeclareLocal(typeof(object));
            var loop = ilGenerator.DefineLabel();
            var end = ilGenerator.DefineLabel();
            ilGenerator.MarkLabel(loop);
            ilGenerator.Emit(OpCodes.Ldloc, enumerator);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetMethod("MoveNext")!);
            ilGenerator.Emit(OpCodes.Brfalse, end);
            ilGenerator.Emit(OpCodes.Ldloc, enumerator);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetProperty("Current")!.GetMethod!);
            ilGenerator.Emit(OpCodes.Stloc, current);
            node.EmitBindRow(ilGenerator, local, current, orderByClause);

            ilGenerator.Emit(OpCodes.Ldloc, rows);
            ilGenerator.Emit(OpCodes.Ldloc, current);
            ilGenerator.Emit(OpCodes.Ldc_I4, orderByClause.Orderings.Count);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            for (var i = 0; i < orderByClause.Orderings.Count; i++)
            {
                var expression = orderByClause.Orderings[i].KeyExpression;
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4, i);
                expression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                var type = expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                if (type.IsValueType) ilGenerator.Emit(OpCodes.Box, type);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }
            ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod(nameof(LinqCompilerHelper.AddSortRow))!);
            ilGenerator.Emit(OpCodes.Br, loop);
            ilGenerator.MarkLabel(end);
            ilGenerator.Emit(OpCodes.Ldloc, rows);
            ilGenerator.Emit(OpCodes.Ldc_I4, orderByClause.Orderings.Count);
            ilGenerator.Emit(OpCodes.Newarr, typeof(bool));
            for (var i = 0; i < orderByClause.Orderings.Count; i++)
            {
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4, i);
                ilGenerator.Emit(orderByClause.Orderings[i].IsAscending ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                ilGenerator.Emit(OpCodes.Stelem_I1);
            }
            ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod(nameof(LinqCompilerHelper.SortRows))!);
        }

        /// <summary>
        /// 生成 Let 子句的 IL 代码
        /// </summary>
        internal void GenerateLetClauseIL(LetClause letClause, ILGenerator ilGenerator, LocalManager local)
        {
            // Let 子句需要在遍历过程中计算表达式并存储到变量
            // 由于Let子句在循环内部执行，我们需要在循环外部声明变量

            // 栈顶是 IEnumerable
            // 创建一个 List 来存储带有let变量的结果
            var resultLocal = ilGenerator.DeclareLocal(typeof(List<object>));
            ilGenerator.Emit(OpCodes.Newobj, typeof(List<object>).GetConstructor(Type.EmptyTypes)!);
            ilGenerator.Emit(OpCodes.Stloc, resultLocal);

            // 获取枚举器
            var enumeratorLocal = ilGenerator.DeclareLocal(typeof(IEnumerator));
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerable).GetMethod("GetEnumerator")!);
            ilGenerator.Emit(OpCodes.Stloc, enumeratorLocal);

            // 预先声明循环内使用的局部变量
            var currentLocal = ilGenerator.DeclareLocal(typeof(object));
            GetOrCreateRangeVariable(ilGenerator, local, node.FromClause.RangeVariable);

            // 循环标签
            var loopStart = ilGenerator.DefineLabel();
            var loopEnd = ilGenerator.DefineLabel();

            // 开始循环
            ilGenerator.MarkLabel(loopStart);
            ilGenerator.Emit(OpCodes.Ldloc, enumeratorLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetMethod("MoveNext")!);
            ilGenerator.Emit(OpCodes.Brfalse, loopEnd);

            // 获取当前元素
            ilGenerator.Emit(OpCodes.Ldloc, enumeratorLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetProperty("Current")!.GetMethod!);

            // 保存当前元素到局部变量
            ilGenerator.Emit(OpCodes.Stloc, currentLocal);

            // 将当前元素转换为LangValueType并存储到范围变量
            node.EmitBindRow(ilGenerator, local, currentLocal, letClause);

            // 计算let表达式
            letClause.Expression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var letType = letClause.Expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (letType.IsValueType) ilGenerator.Emit(OpCodes.Box, letType);
            GenerateConvertToLangValue(ilGenerator);
            var letVarLocal = BindLinqVariable(ilGenerator, local, letClause.Variable);
            ilGenerator.Emit(OpCodes.Stloc, letVarLocal);

            // 添加当前元素到结果列表
            ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
            ilGenerator.Emit(OpCodes.Ldloc, currentLocal);
            ilGenerator.Emit(OpCodes.Ldstr, node.FromClause.RangeVariable);
            ilGenerator.Emit(OpCodes.Ldstr, letClause.Variable);
            ilGenerator.Emit(OpCodes.Ldloc, letVarLocal);
            ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod(nameof(LinqCompilerHelper.AddRowBinding))!);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetMethod("Add")!);

            // 继续循环
            ilGenerator.Emit(OpCodes.Br, loopStart);

            // 循环结束
            ilGenerator.MarkLabel(loopEnd);

            // 加载结果列表到栈上
            ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
        }
    }
}


/// <summary>
/// LINQ 编译器辅助类
/// 提供在IL中难以直接实现的辅助方法
/// </summary>
public static class LinqCompilerHelper
{
    private static readonly object NullGroupKey = new();
    private sealed class QueryRow
    {
        public readonly Dictionary<string, LangValueType> Bindings = new(StringComparer.Ordinal);
    }

    private sealed record SortRow(object? Value, object?[] Keys, int Index);

    /// <summary>记录排序键，保持每行的原始范围变量。</summary>
    public static void AddSortRow(List<object> rows, object? value, object?[] keys)
    {
        for (var i = 0; i < keys.Length; i++)
            if (keys[i] is LangValueType langValue) keys[i] = ConvertFromLangValue(langValue);
        rows.Add(new SortRow(value, keys, rows.Count));
    }

    /// <summary>按全部排序键稳定排序，并返回原查询行。</summary>
    public static List<object> SortRows(List<object> rows, bool[] ascending)
    {
        var sorted = rows.Cast<SortRow>().ToList();
        sorted.Sort((left, right) =>
        {
            for (var i = 0; i < ascending.Length; i++)
            {
                var comparison = CompareObjects(left.Keys[i], right.Keys[i]);
                if (comparison != 0) return ascending[i] ? comparison : -comparison;
            }
            return left.Index.CompareTo(right.Index);
        });
        return [.. sorted.Select(row => row.Value!)];
    }

    /// <summary>复制查询行并添加一个连接范围变量。</summary>
    public static object AddRowBinding(object? source, string primaryName, string name, LangValueType value)
    {
        var row = new QueryRow();
        if (source is QueryRow existing)
        {
            foreach (var (key, item) in existing.Bindings) row.Bindings[key] = item;
        }
        else
        {
            row.Bindings[primaryName] = ConvertToLangValue(source);
        }
        row.Bindings[name] = value;
        return row;
    }

    /// <summary>获取当前查询行的范围变量，尚未连接的源值作为主范围变量。</summary>
    public static LangValueType GetRowBinding(object? source, string name, bool primary)
    {
        if (source is QueryRow row && row.Bindings.TryGetValue(name, out var value)) return value;
        return primary ? ConvertToLangValue(source) : new NullLangValue();
    }

    /// <summary>
    /// 将 object 转换为 LangValueType
    /// </summary>
    public static LangValueType ConvertToLangValue(object? obj)
    {
        return obj switch
        {
            null => new NullLangValue(),
            LangValueType langValue => langValue,
            int intVal => new IntLangValue(intVal),
            double doubleVal => new DoubleLangValue(doubleVal),
            string strVal => new StringLangValue(strVal),
            bool boolVal => new BoolLangValue(boolVal),
            char charVal => new CharLangValue(charVal),
            _ => InstanceMethods.Core.IlValueBridge.Wrap(obj)
        };
    }

    /// <summary>
    /// 将 LangValueType 转换为 object
    /// </summary>
    public static object? ConvertFromLangValue(LangValueType? langValue)
    {
        return langValue switch
        {
            null => null,
            NullLangValue => null,
            IntLangValue intVal => intVal.Value,
            DoubleLangValue doubleVal => doubleVal.Value,
            StringLangValue strVal => strVal.Value,
            BoolLangValue boolVal => boolVal.Value,
            CharLangValue charVal => charVal.Value,
            _ => langValue
        };
    }

    /// <summary>
    /// 判断 LangValueType 是否为真
    /// </summary>
    public static bool IsTruthy(LangValueType? langValue)
    {
        return langValue switch
        {
            null => false,
            NullLangValue => false,
            BoolLangValue boolVal => boolVal.Value,
            IntLangValue intVal => intVal.Value != 0,
            DoubleLangValue doubleVal => doubleVal.Value != 0,
            StringLangValue strVal => !string.IsNullOrEmpty(strVal.Value),
            _ => true
        };
    }

    /// <summary>
    /// 对列表进行排序
    /// </summary>
    public static List<object> SortList(List<object> list, bool isAscending)
    {
        var result = new List<object>(list);
        result.Sort((a, b) =>
        {
            int comparison = CompareObjects(a, b);
            return isAscending ? comparison : -comparison;
        });
        return result;
    }

    /// <summary>
    /// 比较两个对象
    /// </summary>
    internal static int CompareObjects(object? a, object? b)
    {
        if (a == null && b == null) return 0;
        if (a == null) return -1;
        if (b == null) return 1;

        if (a is string leftString && b is string rightString)
            return string.CompareOrdinal(leftString, rightString);
        if (a is int or double && b is int or double)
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
    /// 添加元素到分组字典
    /// </summary>
    public static void AddToGroup(Dictionary<object, List<object>> groupDict, object? key, object element)
    {
        var actualKey = key ?? NullGroupKey;
        if (!groupDict.ContainsKey(actualKey))
        {
            groupDict[actualKey] = new List<object>();
        }
        groupDict[actualKey].Add(element);
    }

    /// <summary>
    /// 将分组字典转换为列表
    /// </summary>
    public static List<object> GroupDictToList(Dictionary<object, List<object>> groupDict)
    {
        var result = new List<object>();
        foreach (var kvp in groupDict)
        {
            var group = new Dictionary<string, object?>
            {
                ["Key"] = ReferenceEquals(kvp.Key, NullGroupKey) ? null : kvp.Key,
                ["Values"] = kvp.Value
            };
            result.Add(group);
        }
        return result;
    }

    /// <summary>
    /// 将结果转换为 ListLangValue
    /// </summary>
    public static ListLangValue ConvertToListLangValue(object source)
    {
        var langList = new List<LangValueType>();

        if (source is IEnumerable enumerable)
        {
            foreach (var item in enumerable)
            {
                langList.Add(ConvertToLangValue(item));
            }
        }

        return new ListLangValue(langList);
    }

    /// <summary>
    /// 比较两个键是否相等
    /// </summary>
    public static bool KeysEqual(object? key1, object? key2)
    {
        if (key1 is null && key2 is null)
            return true;
        if (key1 is null || key2 is null)
            return false;

        // 处理 LangValueType 的比较
        if (key1 is LangValueType lv1 && key2 is LangValueType lv2)
            return lv1.Equal(lv2);

        // 处理基本类型的比较
        return key1.Equals(key2);
    }

    /// <summary>
    /// 将 LangValueType 转换为 IEnumerable
    /// </summary>
    public static IEnumerable ConvertToEnumerable(object? value)
    {
        if (value is ILangList langList)
        {
            return langList.GetItems();
        }

        if (value is ArrayLangValue arrayValue)
        {
            return arrayValue.Values;
        }

        if (value is IEnumerable enumerable)
        {
            return enumerable;
        }

        throw new InvalidOperationException($"无法将类型 {value?.GetType().Name ?? "null"} 转换为 IEnumerable");
    }
}
