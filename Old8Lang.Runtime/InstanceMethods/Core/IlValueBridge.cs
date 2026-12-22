using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;
using System.Globalization;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>
/// IL 模式下「原生值」与「Old8Lang 值」之间的桥接。
/// </summary>
/// <remarks>
/// IL 模式下局部变量保存的是原生 .NET 值（列表是 <c>List&lt;T&gt;</c>、数组是 <c>T[]</c>、
/// 字典是 <c>Dictionary&lt;K,V&gt;</c>，函数值是 .NET 委托），而实例方法的实现体是按
/// <see cref="LangValueType"/> 写的。这个桥接类负责两个方向的转换：
/// <list type="bullet">
/// <item>调用 helper 之前：<see cref="Wrap"/> 把接收者转成 Old8Lang 值，
/// <see cref="WrapFunction"/> 把编译好的委托包装成函数值；</item>
/// <item>调用函数值回调之前：<see cref="Unwrap"/> 把 Old8Lang 参数值转回原生值。</item>
/// </list>
/// 注意：这里只转换基础类型、字符串、字符、集合与函数值；其余类型原样传递。
/// </remarks>
public static class IlValueBridge
{
    /// <summary>
    /// 把 IL 模式下的原生值转换为 Old8Lang 值，集合会递归转换元素并保持嵌套字典深度填充与循环引用安全。
    /// </summary>
    public static LangValueType Wrap(object? value) => WrapCore(value, visited: null);

    /// <summary>
    /// 动态相等比较：CLR 枚举按底层 int32 参与比较，与解释器 EnumLangValue.Equal 一致。
    /// </summary>
    /// <remarks>
    /// 枚举值放进 object 槽位后会以装箱枚举保存，<c>object.Equals(enum(1), 1)</c>
    /// 是 false；解释器/虚拟机则按数值判等。
    /// </remarks>
    public static bool EqualsForDynamic(object? left, object? right) =>
        Equals(NormalizeEnum(left), NormalizeEnum(right));

    private static object? NormalizeEnum(object? value) =>
        value is Enum enumValue ? Convert.ToInt32(enumValue) : value;

    private static LangValueType WrapCore(object? value, Dictionary<object, LangValueType>? visited)
    {
        switch (value)
        {
            case null:
                return new NullLangValue();
            case LangValueType langValue:
                return langValue;
            // IL 模式枚举按 int32 承载但保留枚举类型；桥接到语言层时统一当 Int。
            case Enum enumValue:
                return new IntLangValue(Convert.ToInt32(enumValue));
            case bool boolValue:
                return new BoolLangValue(boolValue);
            case int intValue:
                return new IntLangValue(intValue);
            case long longValue:
                return new IntLangValue((int)longValue);
            case short shortValue:
                return new IntLangValue(shortValue);
            case byte byteValue:
                return new IntLangValue(byteValue);
            case sbyte sbyteValue:
                return new IntLangValue(sbyteValue);
            case double doubleValue:
                return new DoubleLangValue(doubleValue);
            case float floatValue:
                return new DoubleLangValue(floatValue);
            case decimal decimalValue:
                return new DoubleLangValue((double)decimalValue);
            case string stringValue:
                return StringLangValue.Create(stringValue);
            case char charValue:
                return new CharLangValue(charValue);
            case Old8Lang.Runtime.IlSupport.IlCallable callable:
                return new Old8Lang.Runtime.IlSupport.IlCallableFuncLangValue(callable);
            case Delegate function:
                return WrapFunction(function);
            case Task task:
                return ToTaskLangValue(task);
            case IDictionary dictionary:
            {
                visited ??= new Dictionary<object, LangValueType>(ReferenceEqualityComparer.Instance);
                if (visited.TryGetValue(dictionary, out var existing))
                {
                    return existing;
                }

                // 同时填充 Value 与 Tuples（不走解释器二次求值，避免嵌套字典重复条目或自引用栈溢出）
                var dictionaryValue = new DictionaryLangValue();
                visited[dictionary] = dictionaryValue;
                foreach (DictionaryEntry entry in dictionary)
                {
                    var wrappedKey = WrapCore(entry.Key, visited);
                    var wrappedVal = WrapCore(entry.Value, visited);
                    dictionaryValue.Value.Add((wrappedKey, wrappedVal));
                    var tuple = new TupleLangValue(wrappedKey, wrappedVal);
                    tuple.ItemValues.Add(wrappedKey);
                    tuple.ItemValues.Add(wrappedVal);
                    dictionaryValue.Tuples.Add(tuple);
                }

                return dictionaryValue;
            }
            case Array array:
            {
                visited ??= new Dictionary<object, LangValueType>(ReferenceEqualityComparer.Instance);
                if (visited.TryGetValue(array, out var existing))
                {
                    return existing;
                }

                // 数组包成 ArrayLangValue（而不是 ListLangValue）：解释器里两者是不同的值类型，
                // 例如 FlatMap 只扁平化列表、不扁平化数组，包错会导致跨模式语义分歧。
                var wrappedArray = new ArrayLangValue(new LangValueType[array.Length]);
                visited[array] = wrappedArray;
                var idx = 0;
                foreach (var element in array)
                {
                    wrappedArray.RunResult[idx++] = WrapCore(element, visited);
                }

                return wrappedArray;
            }
            case System.Runtime.CompilerServices.ITuple nativeTuple:
            {
                // IL 里的元组是 ValueTuple / Tuple，直接包成 NativeAny 会让
                // 「元组解构 match」「元组实例方法」这些语言层逻辑认不出来。
                var tupleElements = new List<LangExpression>();
                var itemValues = new List<LangValueType>();
                for (var index = 0; index < nativeTuple.Length; index++)
                {
                    var wrappedItem = WrapCore(nativeTuple[index], visited);
                    tupleElements.Add(wrappedItem);
                    itemValues.Add(wrappedItem);
                }

                var tupleValue = new TupleLangValue(tupleElements);
                tupleValue.ItemValues.AddRange(itemValues);
                return tupleValue;
            }
            case Old8Lang.Runtime.NativeLazySequenceValue:
            case Old8Lang.Runtime.IlSupport.IlSingleShotSequence:
            case Old8Lang.Runtime.IlSupport.IlSyncGenerator:
                return new NativeAnyLangValue(value);
            case IEnumerable enumerable:
            {
                visited ??= new Dictionary<object, LangValueType>(ReferenceEqualityComparer.Instance);
                if (visited.TryGetValue(enumerable, out var existing))
                {
                    return existing;
                }

                var wrappedList = new ListLangValue(new List<LangValueType>());
                visited[enumerable] = wrappedList;
                foreach (var item in enumerable)
                {
                    wrappedList.Values.Add(WrapCore(item, visited));
                }

                return wrappedList;
            }
            default:
                // 已特化的 Old8Lang 类与宿主 CLR 对象都可能作为集合元素流经
                // 语言层实例方法。保留原对象的 NativeAny 包装，使其能够再次
                // Unwrap 回原生对象，而不是在桥接边界直接失败。
                return new NativeAnyLangValue(value);
        }
    }

    /// <summary>
    /// 把 Old8Lang 值转换回 IL 模式下的原生值。
    /// </summary>
    /// <summary>运行期判断：语言值取出底层原生值，其它值原样返回。</summary>
    public static object? UnwrapDynamic(object? value) =>
        value is LangValueType langValue ? Unwrap(langValue) : value;

    /// <summary>
    /// 按语言语义比较两个 IL 原生值是否相等，供 <c>==</c> / <c>!=</c> 在元组等结构值上使用。
    /// </summary>
    /// <remarks>
    /// 解释器的元组相等性由 <see cref="AST.Expression.Value.TupleLangValue.Equal"/> 逐元素递归比较，
    /// 而 CLR 的 <c>ceq</c> 只对引用/基元有意义（对值类型元组是未定义结果）。
    /// 这里先把两侧包装成语言值（<see cref="ValueTuple"/> 会递归变成带 ItemValues 的
    /// <see cref="AST.Expression.Value.TupleLangValue"/>），再复用同一套语言层比较，
    /// 因此长度不同、末元素不同、嵌套元组与 int/double 混合都能与解释器一致。
    /// </remarks>
    public static bool ValuesEqual(object? left, object? right) => Wrap(left).Equal(Wrap(right));

    public static object? Unwrap(LangValueType value)
    {
        switch (value)
        {
            case NullLangValue:
            case VoidLangValue:
                return null;
            case BoolLangValue boolValue:
                return boolValue.Value;
            case IntLangValue intValue:
                return intValue.Value;
            case DoubleLangValue doubleValue:
                return doubleValue.Value;
            case StringLangValue stringValue:
                return stringValue.Value;
            case CharLangValue charValue:
                return charValue.Value;
            case ListLangValue listValue:
                return listValue.Values.Select(Unwrap).ToList();
            case ArrayLangValue arrayValue:
                return arrayValue.GetItems().Select(Unwrap).ToArray();
            case DictionaryLangValue dictionaryValue:
            {
                // 解释器实现可能只填充 Tuples（Wrap 构造的字典）或只填充 Value（新建的字典），
                // 统一以 Value 为准，必要时先按 Tuples 求值一次。
                if (dictionaryValue.Value.Count == 0 && dictionaryValue.Tuples.Count > 0)
                {
                    dictionaryValue.Accept(RuntimeVisitors.CreateInterpreter(new VariateManager()));
                }

                var result = new Dictionary<object, object?>();
                foreach (var (key, itemValue) in dictionaryValue.Value)
                {
                    result[Unwrap(key)!] = Unwrap(itemValue);
                }

                return result;
            }
            case TupleLangValue tupleValue:
            {
                // 解释器实现返回的元组只带元素表达式，ItemValues 需要先经解释器访问填充。
                if (tupleValue.ItemValues.Count == 0)
                {
                    tupleValue.Accept(RuntimeVisitors.CreateInterpreter(new VariateManager()));
                }

                return tupleValue.ItemValues.Select(Unwrap).ToArray();
            }
            case IlDelegateFuncLangValue delegateFunc:
                return delegateFunc.Function;
            case Old8Lang.Runtime.IlSupport.IlCallableFuncLangValue callableFunc:
                return callableFunc.Callable;
            case NativeAnyLangValue nativeValue:
                return nativeValue.GetNativeObject();
            default:
                return value;
        }
    }

    /// <summary>
    /// 把 IL 运行期条件表达式的值严格校验为原生 <see cref="bool"/>。
    /// </summary>
    /// <remarks>
    /// <c>if</c> / <c>elif</c> 条件必须是布尔值：解释器、IL、虚拟机统一在运行期抛
    /// <see cref="TypeError"/>，不做隐式真值转换（与 <c>while</c> / <c>for</c> 条件的既有契约一致）。
    /// </remarks>
    public static bool RequireConditionBoolean(object? value)
    {
        return value switch
        {
            bool boolean => boolean,
            BoolLangValue boolValue => boolValue.Value,
            _ => throw new TypeError(new SourcePosition(0, 0),
                $"条件表达式必须是布尔类型，实际得到了 {(value is null ? "null" : value.GetType().Name)}")
        };
    }

    /// <summary>
    /// 把 IL 运行期的动态值转换为逻辑 / 条件判断所需的原生 <see cref="bool"/>。
    /// </summary>
    /// <remarks>
    /// 静态类型为 <c>object</c> 的表达式（未标注类字段上的方法调用、字典索引结果等）
    /// 运行期可能是装箱的 <see cref="bool"/> 或语言值 <see cref="BoolLangValue"/>。
    /// 直接把这种引用当作 <c>bool</c> 参与 <c>brfalse</c> / <c>xor</c> 会按引用是否为空判断，
    /// 得到恒真或垃圾结果。这里按语言语义严格转换，非布尔值报错（与解释器一致）。
    /// </remarks>
    public static bool ToBoolean(object? value)
    {
        return value switch
        {
            bool boolean => boolean,
            BoolLangValue boolValue => boolValue.Value,
            null => false,
            _ => throw new InvalidOperationError(new SourcePosition(0, 0),
                $"期望布尔类型，实际得到了 {value.GetType().Name}")
        };
    }

    /// <summary>
    /// 生成「加载表达式 → 值类型装箱 → 调用 <see cref="Wrap"/>」的 IL 序列。
    /// </summary>
    /// <remarks>
    /// <see cref="Wrap"/> 的形参是 <see cref="object"/>，IL 里把 <c>int</c>/<c>bool</c>/<c>double</c>
    /// 这类值类型直接传给它是**非法的**（CLR 不会自动装箱），必须显式 <c>box</c>。
    /// 所有实例方法的 IL 实现都应通过这个方法转换接收者与参数，避免漏装箱导致无效 IL。
    /// </remarks>
    public static void EmitLoadWrapped(LangExpression expression, ILGenerator ilGenerator, LocalManager local)
    {
        expression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

        // 函数字面量：栈上是编译好的委托，直接按函数值包装。
        // 不能走下面的 OutputType 判断——lambda 的 OutputType 是它函数体的返回类型（可能是值类型），
        // 按它装箱会把委托对象当成值类型处理。
        if (expression is FuncLangValue or LambdaExpression)
        {
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlValueBridge).GetMethod(nameof(WrapFunction))!);
            return;
        }

        Type? expressionType;
        try
        {
            expressionType = expression.Accept(new TypeInferenceVisitor(local));
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            expressionType = null;
        }

        if (expressionType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, expressionType);
        }

        ilGenerator.Emit(OpCodes.Call, typeof(IlValueBridge).GetMethod(nameof(Wrap))!);
    }

    /// <summary>
    /// 把 IL 模式下编译好的委托包装成函数值，使其可以被按 <see cref="LangValueType"/> 实现的实例方法使用。
    /// </summary>
    public static LangValueType WrapFunction(Delegate function) => new IlDelegateFuncLangValue(function);
    /// <summary>
    /// 尝试从函数值对象取出可调用的 .NET 委托：IL 模式下的函数值是原始委托，
    /// 或被 <see cref="IlDelegateFuncLangValue"/> 包装的委托。
    /// </summary>
    public static bool TryGetDelegate(object? value, [NotNullWhen(true)] out Delegate? function)
    {
        switch (value)
        {
            case Delegate del:
                function = del;
                return true;
            case IlDelegateFuncLangValue wrapped:
                function = wrapped.Function;
                return true;
            default:
                function = null;
                return false;
        }
    }


    /// <summary>
    /// 把 IL 模式下的原生 <see cref="Task"/> 包装成 <see cref="TaskLangValue"/>。
    /// </summary>
    /// <remarks>
    /// IL 模式下 <c>Task.Delay</c> 得到的是原生 <see cref="Task"/>，<c>Task.Run</c> 得到的是
    /// <c>Task&lt;object&gt;</c>；而 Task 的实例方法（Then / Catch / Finally / ContinueWith）都以
    /// <see cref="TaskLangValue"/> 为接收者。
    /// </remarks>
    public static TaskLangValue ToTaskLangValue(Task task)
    {
        switch (task)
        {
            case Task<LangValueType> typedTask:
                return new TaskLangValue(typedTask);
            case Task<object[]> arrayTask:
                var listTask = arrayTask.ContinueWith(
                    t => t.IsFaulted
                        ? throw (t.Exception.InnerException ?? t.Exception)
                        : (LangValueType)new ListLangValue(t.Result.Select(Wrap).ToList()),
                    CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously | TaskContinuationOptions.NotOnCanceled,
                    TaskScheduler.Default);
                TaskWhenAllCollector.MarkDerivedWhenAllComposition(arrayTask, listTask);
                return new TaskLangValue(listTask);
            case Task<object> objectTask:
                var wrappedTask = objectTask.ContinueWith(
                    t => t.IsFaulted
                        // 直接透传原始异常：否则 t.Result 抛出的 AggregateException 会被再包一层，
                        // Catch 拿到的消息会变成「One or more errors occurred. (真实消息)」。
                        ? throw (t.Exception.InnerException ?? t.Exception)
                        : Wrap(t.Result), CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously | TaskContinuationOptions.NotOnCanceled,
                    TaskScheduler.Default);
                TaskWhenAllCollector.MarkDerivedWhenAllComposition(objectTask, wrappedTask);
                return new TaskLangValue(wrappedTask);
            default:
                var voidTask = task.ContinueWith(
                    t => t.IsFaulted
                        ? throw (t.Exception.InnerException ?? t.Exception)
                        : (LangValueType)new VoidLangValue(), CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously | TaskContinuationOptions.NotOnCanceled,
                    TaskScheduler.Default);
                TaskWhenAllCollector.MarkDerivedWhenAllComposition(task, voidTask);
                return new TaskLangValue(voidTask);
        }
    }

    /// <summary>
    /// 调用委托，并把内部异常原样抛出（而不是包一层 <see cref="System.Reflection.TargetInvocationException"/>）。
    /// 对高频强类型委托直接模式匹配分派，避免 <see cref="Delegate.DynamicInvoke"/> 的反射与参数数组拷贝开销。
    /// </summary>
    public static object? InvokeDelegate(Delegate function, params object?[] arguments)
    {
        switch (arguments.Length)
        {
            case 0:
                if (TryInvokeDelegate0(function, out var r0)) return r0;
                break;
            case 1:
                if (TryInvokeDelegate1(function, arguments[0], out var r1)) return r1;
                break;
            case 2:
                if (TryInvokeDelegate2(function, arguments[0], arguments[1], out var r2)) return r2;
                break;
        }

        try
        {
            return function.DynamicInvoke(arguments);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    private static bool TryInvokeDelegate0(Delegate function, out object? result)
    {
        switch (function)
        {
            case Func<int> f: result = f(); return true;
            case Func<double> f: result = f(); return true;
            case Func<bool> f: result = f(); return true;
            case Func<string> f: result = f(); return true;
            case Func<object?> f: result = f(); return true;
            case Action a: a(); result = null; return true;
            default: result = null; return false;
        }
    }

    private static bool TryInvokeDelegate1(Delegate function, object? arg0, out object? result)
    {
        switch (function)
        {
            case Func<int, int> f when arg0 is int i0: result = f(i0); return true;
            case Func<object?, object?> f: result = f(arg0); return true;
            case Func<int, object?> f when arg0 is int i0: result = f(i0); return true;
            case Func<object?, int> f: result = f(arg0); return true;
            case Func<double, double> f when arg0 is double d0: result = f(d0); return true;
            case Func<int, bool> f when arg0 is int i0: result = f(i0); return true;
            case Func<string, string> f when arg0 is string s0: result = f(s0); return true;
            case Func<string, int> f when arg0 is string s0: result = f(s0); return true;
            case Action<int> a when arg0 is int i0: a(i0); result = null; return true;
            case Action<object?> a: a(arg0); result = null; return true;
            default: result = null; return false;
        }
    }

    private static bool TryInvokeDelegate2(Delegate function, object? arg0, object? arg1, out object? result)
    {
        switch (function)
        {
            case Func<int, int, int> f when arg0 is int i0 && arg1 is int i1: result = f(i0, i1); return true;
            case Func<object?, object?, object?> f: result = f(arg0, arg1); return true;
            case Func<double, double, double> f when arg0 is double d0 && arg1 is double d1: result = f(d0, d1); return true;
            case Action<int, int> a when arg0 is int i0 && arg1 is int i1: a(i0, i1); result = null; return true;
            case Action<object?, object?> a: a(arg0, arg1); result = null; return true;
            default: result = null; return false;
        }
    }

    /// <summary>
    /// IL 模式 <c>Task.Run</c> / <c>Task.StartNew</c>：在线程池上调用语言函数值，
    /// 并把函数返回的 <see cref="Task"/> / <see cref="Task{TResult}"/> 继续等待到结果。
    /// </summary>
    public static Task<object?> RunAsync(object? function, object?[] arguments)
    {
        return Task.Run(async () =>
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            return await AwaitResultAsync(InvokeFunctionValue(function, arguments));
        });
    }

    private static async Task<object?> AwaitResultAsync(object? result)
    {
        switch (result)
        {
            case Task<object> objectTask:
                return await objectTask;
            case Task task:
                await task;
                return null;
            default:
                return result;
        }
    }

    /// <summary>字符串重复（`"ab" * 3` 的解释器语义）。</summary>
    public static string RepeatString(string value, int count)
    {
        if (count <= 0 || value.Length == 0)
        {
            return string.Empty;
        }

        return string.Concat(Enumerable.Repeat(value, count));
    }

    /// <summary>
    /// 把动态类型的结果收敛到已有具体类型的槽位（循环内变量重赋值用）。
    /// </summary>
    /// <remarks>
    /// 未注解变量先按推断类型声明槽位；之后若被动态调用结果（object）重赋值，
    /// IL 不能在循环中途替换 LocalBuilder（循环开头已生成的 ldloc 仍指向旧槽）。
    /// 这里把运行期值转换成槽位类型再写回旧槽，保证循环内读到的始终是最新值。
    /// </remarks>
    public static object? CoerceDynamic(object? value, Type targetType)
    {
        if (value is LangValueType langValue)
        {
            value = Unwrap(langValue);
        }

        if (value is null)
        {
            return targetType.IsValueType ? Activator.CreateInstance(targetType) : null;
        }

        if (targetType.IsInstanceOfType(value))
        {
            return value;
        }

        if (targetType == typeof(int)) return Convert.ToInt32(value);
        if (targetType == typeof(double)) return Convert.ToDouble(value, CultureInfo.InvariantCulture);
        if (targetType == typeof(bool)) return Convert.ToBoolean(value);
        if (targetType == typeof(char)) return Convert.ToChar(value);
        if (targetType == typeof(string)) return value.ToString();

        return Convert.ChangeType(value, targetType);
    }

    /// <summary>
    /// 调用静态类型未知（例如 <c>object</c> 槽位）的函数值。
    /// </summary>
    /// <remarks>
    /// 函数返回值、字典 / 集合里取出的函数值在 IL 里的静态类型通常是 <c>object</c>，
    /// 无法走「已知委托类型的局部变量」那条快路径。这里按运行期实际类型调用；
    /// 非函数值报错而不是静默返回 null。
    /// </remarks>
    public static object? InvokeFunctionValue(object? function, object?[] arguments)
    {
        return function switch
        {
            null => null,
            Delegate del => InvokeDelegate(del, arguments),
            IlDelegateFuncLangValue wrapped => InvokeDelegate(wrapped.Function, arguments),
            _ => throw new InvalidOperationException($"对象 '{function}' 不是函数值，无法调用")
        };
    }

    /// <summary>
    /// 尝试从 IL 运行时函数值（原始委托或 <see cref="IlDelegateFuncLangValue"/>）中提取底层委托。
    /// </summary>
    public static bool TryExtractDelegate(object? function, out Delegate? del)
    {
        switch (function)
        {
            case Delegate d:
                del = d;
                return true;
            case IlDelegateFuncLangValue wrapped:
                del = wrapped.Function;
                return true;
            default:
                del = null;
                return false;
        }
    }

    /// <summary>零参数动态函数值调用快路径（免分配 object[]）。</summary>
    public static object? InvokeFunctionValue0(object? function)
    {
        var del = function switch
        {
            null => null,
            Delegate d => d,
            IlDelegateFuncLangValue wrapped => wrapped.Function,
            _ => throw new InvalidOperationException($"对象 '{function}' 不是函数值，无法调用")
        };
        if (del is null) return null;
        return TryInvokeDelegate0(del, out var r) ? r : InvokeDelegate(del, []);
    }

    /// <summary>单参数动态函数值调用快路径（免分配 object[]）。</summary>
    public static object? InvokeFunctionValue1(object? function, object? arg0)
    {
        var del = function switch
        {
            null => null,
            Delegate d => d,
            IlDelegateFuncLangValue wrapped => wrapped.Function,
            _ => throw new InvalidOperationException($"对象 '{function}' 不是函数值，无法调用")
        };
        if (del is null) return null;
        return TryInvokeDelegate1(del, arg0, out var r) ? r : InvokeDelegate(del, [arg0]);
    }

    /// <summary>双参数动态函数值调用快路径（免分配 object[]）。</summary>
    public static object? InvokeFunctionValue2(object? function, object? arg0, object? arg1)
    {
        var del = function switch
        {
            null => null,
            Delegate d => d,
            IlDelegateFuncLangValue wrapped => wrapped.Function,
            _ => throw new InvalidOperationException($"对象 '{function}' 不是函数值，无法调用")
        };
        if (del is null) return null;
        return TryInvokeDelegate2(del, arg0, arg1, out var r) ? r : InvokeDelegate(del, [arg0, arg1]);
    }

    /// <summary>
    /// 调用委托并把结果当作布尔值使用。
    /// </summary>
    public static bool InvokePredicate(Delegate function, object? argument)
    {
        var result = InvokeDelegate(function, argument);
        return result switch
        {
            null => false,
            bool boolValue => boolValue,
            BoolLangValue boolLangValue => boolLangValue.Value,
            _ => throw new ArgumentException($"谓词必须返回布尔值，实际返回 {result.GetType().Name}")
        };
    }

    /// <summary>
    /// 把原生值当作数值使用。
    /// </summary>
    public static double ToDouble(object? value) => value switch
    {
        int intValue => intValue,
        long longValue => longValue,
        short shortValue => shortValue,
        byte byteValue => byteValue,
        sbyte sbyteValue => sbyteValue,
        double doubleValue => doubleValue,
        float floatValue => floatValue,
        decimal decimalValue => (double)decimalValue,
        char charValue => charValue,
        IntLangValue intLangValue => intLangValue.Value,
        DoubleLangValue doubleLangValue => doubleLangValue.Value,
        CharLangValue charLangValue => charLangValue.Value,
        _ => throw new ArgumentException($"无法把 {value?.GetType().Name ?? "null"} 当作数值")
    };

    /// <summary>
    /// 把原生值当作整数使用。
    /// </summary>
    public static long ToInt64(object? value) => value switch
    {
        int intValue => intValue,
        long longValue => longValue,
        short shortValue => shortValue,
        byte byteValue => byteValue,
        sbyte sbyteValue => sbyteValue,
        double doubleValue => (long)doubleValue,
        float floatValue => (long)floatValue,
        decimal decimalValue => (long)decimalValue,
        char charValue => charValue,
        IntLangValue intLangValue => intLangValue.Value,
        DoubleLangValue doubleLangValue => (long)doubleLangValue.Value,
        CharLangValue charLangValue => charLangValue.Value,
        _ => throw new ArgumentException($"无法把 {value?.GetType().Name ?? "null"} 当作整数")
    };
}

/// <summary>
/// IL 模式下由编译好的 .NET 委托驱动的函数值。
/// </summary>
/// <remarks>
/// 继承 <see cref="FuncLangValue"/> 是为了兼容既有实例方法实现里
/// <c>is FuncLangValue</c> 的类型检查。形参列表按委托的真实参数构造，
/// 这样按 <c>func.Ids.Count</c> 区分「比较器模式 / 选择器模式」的实现（例如 SortBy）也能正确分支。
/// </remarks>
internal sealed class IlDelegateFuncLangValue(Delegate function)
    : FuncLangValue(null, BuildParameterIds(function), new BlockStatement([]), position: default, isLambda: true)
{
    /// <summary>
    /// 被包装的委托。
    /// </summary>
    public Delegate Function { get; } = function;

    private static List<LangId> BuildParameterIds(Delegate function)
    {
        // DynamicMethod 的参数名通常为 null；若全部回落成同一个 "arg"，
        // 解释器按名字绑定时会把参数个数算错（高阶函数调用报“参数 'arg' 缺少实参”）。
        // 用委托类型自身的 Invoke 签名：闭包委托的 Method 还包含捕获环境参数，
        // 与实际调用实参数量不一致。
        var parameters = function.GetType().GetMethod("Invoke")?.GetParameters()
                         ?? function.Method.GetParameters();
        return [.. parameters
            .Select((parameter, index) =>
                new LangId(parameter.Name ?? $"arg{index}"))];
    }
    public override TResult Accept<TResult>(IVisitor<TResult> visitor)
    {
        // IlDelegateFuncLangValue 已经是求值完成的运行时函数值；
        // 解释器求值实参时直接返回自身，避免被 VisitFuncLangValue 克隆成空函数体的 FuncLangValue。
        if (typeof(TResult) == typeof(LangValueType))
        {
            return (TResult)(object)this;
        }

        return base.Accept(visitor);
    }

    public override LangValueType Run(VariateManager variateManagerFunc, List<LangExpression> ids, object? obj = null)
    {
        var arguments = ids.Select(id => IlValueBridge.Unwrap(id.Accept(RuntimeVisitors.CreateInterpreter(variateManagerFunc)))).ToArray();
        var result = IlValueBridge.InvokeDelegate(Function, arguments);
        return IlValueBridge.Wrap(result);
    }

    public override LangValueType Run(VariateManager variateManagerFunc, List<LangExpression> positionalArgs,
        List<NamedArgument>? namedArgs, SourcePosition callPosition, object? obj = null)
    {
        if (namedArgs is null || namedArgs.Count == 0)
        {
            return Run(variateManagerFunc, positionalArgs, obj);
        }

        return base.Run(variateManagerFunc, positionalArgs, namedArgs, callPosition, obj);
    }

    public override string ToString() => Function.Method.Name;
}
