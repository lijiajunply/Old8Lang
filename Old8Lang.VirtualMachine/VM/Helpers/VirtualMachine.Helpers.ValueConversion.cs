using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VirtualMachine - 值转换
/// </summary>
public partial class VirtualMachine
{
    /// <summary>
    /// 把求值栈上的原生值无损地包成 <see cref="LangValueType"/>（异步任务结果、生成器 yield 值共用）。
    /// </summary>
    /// <remarks>
    /// 原先这里用的是只认基本类型的转换，集合、类实例、函数值等会静默变成 <c>VoidLangValue</c>，
    /// 表现为 <c>async func f() -&gt; list { return await g() }</c> 报「期望 list，但得到 VoidLangValue」、
    /// <c>yield {1, 2}</c> 之后迭代到空值。
    ///
    /// 显式 <c>return null</c> / <c>yield null</c> 与「没有返回值」必须区分：
    /// 无返回值的函数在 <c>CallFunction</c> 收尾时已经补了 <c>VoidLangValue</c>，
    /// 所以这里拿到裸 <c>null</c> 只可能来自显式 null，应包成 <c>NullLangValue</c>
    /// （解释器模式下 <c>Task(Completed: Null)</c> 就是这个口径）。
    /// </remarks>
    private LangValueType ConvertResultToLangValue(object? value)
    {
        return ToStaticClassArgument(value);
    }

    /// <summary>
    /// 用语言口径描述一个运行期值的类型，用于报错信息。
    /// </summary>
    /// <remarks>
    /// 直接拼 <c>value.GetType().Name</c> 会把 <c>List`1</c>、<c>Int32</c>、<c>Tuple`2</c>
    /// 这类 .NET 类型名泄露给使用者；统一走 <see cref="Old8Lang.Runtime.VMReflectionHelper"/>，
    /// 得到与 <c>TypeOf</c> / <c>TypeToString</c> 一致的语言类型名（<c>List</c> / <c>Int</c> / <c>Tuple</c>）。
    /// </remarks>
    private static string DescribeValueType(object? value) => value switch
    {
        // 静态类方法值（Task.Delay 这类裸引用）对外表现为函数
        VmStaticMethodValue => "Function",
        VmStaticClassValue sc => $"{sc.ClassName}Class",
        _ => Runtime.VMReflectionHelper.DescribeValueType(value)
    };

    /// <summary>
    /// 用语言口径描述一个 CLR 类型（只有 <see cref="Type"/> 可用时的报错场景）。
    /// </summary>
    private static string DescribeTypeName(Type type) =>
        Runtime.VMReflectionHelper.DescribeTypeName(type);

    /// <summary>
    /// 把 <see cref="ConvertResultToLangValue"/> 包出来的值还原成虚拟机栈上的原生表示（逆操作）。
    /// </summary>
    /// <remarks>
    /// 只还原虚拟机以原生形式存储的类型；<c>TaskLangValue</c> / <c>VMThreadLangValue</c> /
    /// 类型值 / 函数值等本身就是栈上的表示，原样保留。
    /// </remarks>
    internal static object? UnwrapToVmValue(object? value)
    {
        return value switch
        {
            null => null,
            VoidLangValue => VoidLangValue.Instance,
            NullLangValue => null,
            NativeAnyLangValue native => native.GetNativeObject(),
            IntLangValue intValue => intValue.Value,
            DoubleLangValue doubleValue => doubleValue.Value,
            BoolLangValue boolValue => boolValue.Value,
            CharLangValue charValue => charValue.Value,
            StringLangValue stringValue => stringValue.Value,
            ListLangValue list => list.Values.Select(UnwrapToVmValue).ToList(),
            ArrayLangValue array => array.RunResult.Select(UnwrapToVmValue).ToArray(),
            DictionaryLangValue dict => UnwrapDictionary(dict),
            TupleLangValue tuple => BuildVmTuple(tuple.ItemValues),
            _ => value
        };
    }

    private static Dictionary<object, object?> UnwrapDictionary(DictionaryLangValue dict)
    {
        var result = new Dictionary<object, object?>();
        foreach (var (key, value) in dict.Value)
        {
            // 字典键不能为 null，与解释器 ValueToObj 的兜底一致
            result[UnwrapToVmValue(key) ?? new object()] = UnwrapToVmValue(value);
        }

        return result;
    }

    /// <summary>
    /// 把元素列表编成虚拟机的嵌套元组表示（与 <c>OpCode.NewTuple</c> 的编码一致）
    /// </summary>
    private static object BuildVmTuple(List<LangValueType> items)
    {
        var elements = items.Select(UnwrapToVmValue).ToArray();
        return elements.Length switch
        {
            0 => new Tuple<object?, object?>(null, null),
            1 => new Tuple<object?, object?>(elements[0], null),
            2 => new Tuple<object?, object?>(elements[0], elements[1]),
            _ => BuildVmTupleChain(elements)
        };
    }

    private static object BuildVmTupleChain(object?[] elements)
    {
        object current = new Tuple<object?, object?>(elements[^2], elements[^1]);
        for (var i = elements.Length - 3; i >= 0; i--)
        {
            current = new Tuple<object?, object?>(elements[i], current);
        }

        return current;
    }

    /// <summary>
    /// 展平元组为列表（用于 match 表达式的元组解构）
    /// 例如：((1, 2), 3) -> [1, 2, 3]
    /// </summary>

    private List<object?> FlattenTupleHelper(TupleLangValue tuple)
    {
        return tuple.GetItems().Cast<object?>().ToList();
    }

    /// <summary>
    /// 在对象类继承链与已混入 Mixin 中查找运算符重载方法（同时支持主文件与导入模块中的类）。
    /// </summary>
    private FunctionMetadata? FindOperatorMethodInHierarchy(
        BytecodeObjectInstance obj,
        string methodName,
        out ConstantPool? moduleConstantPool)
    {
        moduleConstantPool = null;
        var ownerFile = ResolveClassBytecodeFile(obj, out var initialMetadata);
        if (ownerFile != _bytecodeFile)
        {
            moduleConstantPool = ownerFile.ConstantPool;
        }

        var current = initialMetadata ?? ownerFile.Classes.FirstOrDefault(c => c.Name == obj.ClassName);
        var guard = 0;
        var visitedMixins = new HashSet<string>(StringComparer.Ordinal);
        var collectedMixins = new List<string>();

        while (current != null && guard++ < 64)
        {
            var method = current.Methods.FirstOrDefault(m => m.Name == methodName);
            if (method != null)
                return method.Function;

            foreach (var mixinName in current.Mixins)
            {
                if (visitedMixins.Add(mixinName))
                {
                    collectedMixins.Add(mixinName);
                }
            }

            current = string.IsNullOrEmpty(current.BaseClassName)
                ? null
                : ownerFile.Classes.FirstOrDefault(c => c.Name == current.BaseClassName)
                  ?? _bytecodeFile.Classes.FirstOrDefault(c => c.Name == current.BaseClassName);
        }

        // 回退到实例已记录的 Mixin 列表（含递归父 Mixin）
        foreach (var mixinName in obj.Mixins)
        {
            if (visitedMixins.Add(mixinName))
            {
                collectedMixins.Add(mixinName);
            }
        }

        for (int i = 0; i < collectedMixins.Count; i++)
        {
            var mixinName = collectedMixins[i];
            var mixin = ownerFile.Mixins.FirstOrDefault(m => m.Name == mixinName)
                ?? _bytecodeFile.Mixins.FirstOrDefault(m => m.Name == mixinName);
            if (mixin == null)
                continue;

            var mixinMethod = mixin.Methods.FirstOrDefault(m => m.Name == methodName);
            if (mixinMethod != null)
                return mixinMethod.Function;

            foreach (var parentMixin in mixin.Mixins)
            {
                if (visitedMixins.Add(parentMixin))
                {
                    collectedMixins.Add(parentMixin);
                }
            }
        }

        return null;
    }

    private BytecodeFile ResolveClassBytecodeFile(BytecodeObjectInstance obj, out ClassMetadata? metadata)
    {
        metadata = obj.Metadata;
        if (metadata != null)
        {
            if (_bytecodeFile.Classes.Contains(metadata))
                return _bytecodeFile;

            var owningModule = FindClassModule(metadata);
            if (owningModule != null)
                return owningModule.BytecodeFile;
        }

        var mainClass = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == obj.ClassName);
        if (mainClass != null)
        {
            metadata ??= mainClass;
            return _bytecodeFile;
        }

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var module = _moduleRegistry.GetModule(moduleName);
            if (module == null)
                continue;

            var modClass = module.BytecodeFile.Classes.FirstOrDefault(c => c.Name == obj.ClassName);
            if (modClass != null)
            {
                metadata ??= modClass;
                return module.BytecodeFile;
            }
        }

        return _bytecodeFile;
    }

    private object? TryCallOperatorMethod(BytecodeObjectInstance obj, string methodName, object? operand)
    {
        return TryCallOperatorMethod(obj, methodName, operand, out var result) ? result : null;
    }

    private bool TryCallOperatorMethod(BytecodeObjectInstance obj, string methodName, object? operand, out object? result)
    {
        var func = FindOperatorMethodInHierarchy(obj, methodName, out var moduleConstantPool);
        if (func == null)
        {
            result = null;
            return false;
        }

        var args = new object?[] { obj, operand };
        result = ExecuteFunctionAndGetResult(func, args, moduleConstantPool);
        return true;
    }

    private bool TryCallUnaryOperatorMethod(BytecodeObjectInstance obj, string methodName, out object? result)
    {
        var func = FindOperatorMethodInHierarchy(obj, methodName, out var moduleConstantPool);
        if (func == null)
        {
            result = null;
            return false;
        }

        var args = new object?[] { obj };
        result = ExecuteFunctionAndGetResult(func, args, moduleConstantPool);
        return true;
    }

    private bool TryCallBinaryOperatorMethod(BytecodeObjectInstance obj, string methodName, object? arg1, object? arg2, out object? result)
    {
        var func = FindOperatorMethodInHierarchy(obj, methodName, out var moduleConstantPool);
        if (func == null)
        {
            result = null;
            return false;
        }

        var args = new object?[] { obj, arg1, arg2 };
        result = ExecuteFunctionAndGetResult(func, args, moduleConstantPool);
        return true;
    }

    /// <summary>
    /// 将虚拟机栈上的值转换为 LangValueType
    /// </summary>

    private LangValueType ConvertToLangValueType(object? value)
    {
        return value switch
        {
            null => new NullLangValue(),
            int i => new IntLangValue(i),
            long l => l is >= int.MinValue and <= int.MaxValue
                ? new IntLangValue((int)l)
                : new DoubleLangValue(l),
            short s => new IntLangValue(s),
            byte b => new IntLangValue(b),
            sbyte sb => new IntLangValue(sb),
            ushort us => new IntLangValue(us),
            uint ui => ui <= int.MaxValue
                ? new IntLangValue((int)ui)
                : new DoubleLangValue(ui),
            ulong ul => ul <= int.MaxValue
                ? new IntLangValue((int)ul)
                : new DoubleLangValue(ul),
            float f => new DoubleLangValue(f),
            double d => new DoubleLangValue(d),
            string s => new StringLangValue(s),
            bool b => new BoolLangValue(b),
            char c => new CharLangValue(c),
            LangValueType lvt => lvt,
            List<object?> list => ConvertListToLangValueType(list),
            object[] array => ConvertArrayToLangValueType(array),
            Dictionary<object, object?> dict => ConvertDictToLangValueType(dict),
            _ => throw new CastError(new SourcePosition(), DescribeValueType(value), "LangValueType")
        };
    }

    /// <summary>
    /// 将 List&lt;object?&gt; 转换为 ListLangValue
    /// </summary>
    private ListLangValue ConvertListToLangValueType(List<object?> list)
    {
        var items = new List<LangValueType>();
        foreach (var item in list)
        {
            items.Add(ConvertToLangValueType(item));
        }
        return new ListLangValue(items);
    }

    /// <summary>
    /// 将 object[] 转换为 ArrayLangValue
    /// </summary>
    private ArrayLangValue ConvertArrayToLangValueType(object[] array)
    {
        var items = new List<LangValueType>();
        foreach (var item in array)
        {
            items.Add(ConvertToLangValueType(item));
        }
        return new ArrayLangValue(items);
    }

    /// <summary>
    /// 将 Dictionary&lt;object, object?&gt; 转换为 DictionaryLangValue
    /// </summary>
    private DictionaryLangValue ConvertDictToLangValueType(Dictionary<object, object?> dict)
    {
        var result = new DictionaryLangValue();
        foreach (var (key, value) in dict)
        {
            var keyLangValue = ConvertToLangValueType(key);
            var valueLangValue = ConvertToLangValueType(value);
            result.Value.Add((keyLangValue, valueLangValue));
        }
        return result;
    }
}
