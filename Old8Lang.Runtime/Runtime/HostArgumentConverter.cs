using System.Collections;
using System.Linq.Expressions;
using System.Reflection;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Testing;

namespace Old8Lang.Runtime;

/// <summary>
/// 语言集合与函数值到宿主方法形参的严格转换，供三个后端的原生实例方法调用共用。
/// </summary>
/// <remarks>
/// 只支持字符串集合、字节数组、字符串字典和无返回值委托。元素不做隐式转换：
/// 把 <c>1</c> 当成路径、把 <c>256</c> 截断成 <c>0</c> 都会掩盖调用方的错误。
/// </remarks>
internal static class HostArgumentConverter
{
    /// <summary>目标形参是否由本转换器负责；其他类型沿用各后端的既有规则。</summary>
    public static bool Handles(Type target) =>
        target == typeof(string[]) || target == typeof(IEnumerable<string>) || target == typeof(byte[]) ||
        target == typeof(Dictionary<string, string>) || IsVoidDelegate(target);

    /// <summary>转换一个非空实参；失败时 <paramref name="failure"/> 说明原因。</summary>
    public static bool TryConvert(object value, Type target, NativeCallContext? context, out object? converted,
        out string? failure)
    {
        converted = null;
        if (IsVoidDelegate(target))
        {
            return TryBindDelegate(value, target, context, out converted, out failure);
        }

        var source = value is LangValueType langValue ? LangValueType.ValueToObj(langValue) : value;
        if (target == typeof(Dictionary<string, string>))
        {
            return TryConvertDictionary(source, out converted, out failure);
        }

        return target == typeof(byte[])
            ? TryConvertItems<byte>(source, " 0..255 的整数", TryGetByte, out converted, out failure)
            : TryConvertItems<string>(source, "字符串", TryGetString, out converted, out failure);
    }

    private delegate bool ItemReader<T>(object? item, out T result);

    private static bool TryConvertItems<T>(object? source, string expected, ItemReader<T> read, out object? converted,
        out string? failure)
    {
        converted = null;
        if (source is not IList items)
        {
            failure = "必须是列表或数组";
            return false;
        }

        var result = new T[items.Count];
        for (var index = 0; index < result.Length; index++)
        {
            if (!read(Unwrap(items[index]), out result[index]))
            {
                failure = $"第 {index + 1} 个元素必须是{expected}";
                return false;
            }
        }

        converted = result;
        failure = null;
        return true;
    }

    private static bool TryConvertDictionary(object? source, out object? converted, out string? failure)
    {
        converted = null;
        failure = "必须是键和值都为字符串的字典";
        if (source is not IDictionary entries)
        {
            return false;
        }

        var result = new Dictionary<string, string>(entries.Count);
        foreach (DictionaryEntry entry in entries)
        {
            if (Unwrap(entry.Key) is not string key || Unwrap(entry.Value) is not string text)
            {
                return false;
            }

            result[key] = text;
        }

        converted = result;
        failure = null;
        return true;
    }

    private static object? Unwrap(object? item) =>
        item is LangValueType langValue ? LangValueType.ValueToObj(langValue) : item;

    private static bool TryGetString(object? item, out string result)
    {
        result = item as string ?? "";
        return item is string;
    }

    private static bool TryGetByte(object? item, out byte result)
    {
        result = item switch
        {
            int number and >= byte.MinValue and <= byte.MaxValue => (byte)number,
            byte number => number,
            _ => 0
        };
        return item is byte or int and >= byte.MinValue and <= byte.MaxValue;
    }

    private static bool IsVoidDelegate(Type target) =>
        target.IsSubclassOf(typeof(MulticastDelegate)) && target.GetMethod("Invoke") is { } invoke &&
        invoke.ReturnType == typeof(void) && invoke.GetParameters().All(static p => !p.ParameterType.IsByRef);

    private static bool TryBindDelegate(object value, Type target, NativeCallContext? context, out object? converted,
        out string? failure)
    {
        converted = null;
        var parameters = target.GetMethod("Invoke")!.GetParameters();
        Func<object?[], object?> call;
        if (IlValueBridge.TryGetDelegate(value, out var function))
        {
            if (target.IsInstanceOfType(function))
            {
                converted = function;
                failure = null;
                return true;
            }

            var actual = function.GetType().GetMethod("Invoke")!.GetParameters();
            if (actual.Length != parameters.Length || actual.Where((parameter, index) =>
                    !parameter.ParameterType.IsAssignableFrom(LanguageType(parameters[index].ParameterType))).Any())
            {
                failure = $"必须是能接收 {parameters.Length} 个参数的函数";
                return false;
            }

            call = arguments => IlValueBridge.InvokeDelegate(function, arguments);
        }
        else
        {
            if (context is null || !context.TryBindCallback(value, out var bound) || bound is null)
            {
                failure = "必须是函数";
                return false;
            }

            if (bound.IsGenericOrGenerator)
            {
                failure = "不能是泛型函数或生成器函数";
                return false;
            }

            if (bound.DeclaredParameterCount < parameters.Length || bound.RequiredParameterCount > parameters.Length)
            {
                failure = $"必须是能接收 {parameters.Length} 个参数的函数";
                return false;
            }

            call = bound.InvokeDetached;
        }

        converted = CreateDelegate(target, parameters, new DelegateTarget(call));
        failure = null;
        return true;
    }

    private static Delegate CreateDelegate(Type target, ParameterInfo[] parameters, DelegateTarget callback)
    {
        var inputs = parameters.Select(static p => Expression.Parameter(p.ParameterType, p.Name)).ToArray();
        var arguments = Expression.NewArrayInit(typeof(object),
            inputs.Select(static input => Expression.Convert(input, typeof(object))));
        return Expression.Lambda(target,
            Expression.Call(Expression.Constant(callback), nameof(DelegateTarget.Invoke), null, arguments),
            inputs).Compile();
    }

    private static Type LanguageType(Type hostType) =>
        hostType == typeof(byte[]) ? typeof(object[])
        : hostType.IsAssignableTo(typeof(Exception)) ? typeof(ErrorLangValue)
        : hostType;

    /// <summary>宿主对象不直接交给脚本：字节数组变为整数数组，异常变为语言错误值。</summary>
    private static object? ToLanguageArgument(object? argument) => argument switch
    {
        byte[] bytes => Array.ConvertAll(bytes, static item => (object?)(int)item),
        // 与 catch 一致：直接抛出的值原样交给处理函数。
        LangThrownException thrown => thrown.GetNativePayload(),
        // 宿主等待异步处理函数时，抛出载体会被包成 CustomError。
        CustomError { AwaitedFailure: LangThrownException thrown } => thrown.GetNativePayload(),
        Exception exception => ToErrorValue(exception),
        _ => argument
    };

    private static ErrorLangValue ToErrorValue(Exception exception)
    {
        var captured = LangErrorRuntime.FromException(exception);
        return new ErrorLangValue(captured.Body, captured.Record, exception as Old8Exception);
    }

    /// <summary>宿主可在任意线程触发回调；异步函数在此等到结束，错误由宿主方法继续传播。</summary>
    private sealed class DelegateTarget(Func<object?[], object?> call)
    {
        public void Invoke(object?[] arguments)
        {
            using var taskScope = LangErrorRuntime.BeginTaskScope();
            CallbackCompletion.Wait(call(Array.ConvertAll(arguments, ToLanguageArgument)));
        }
    }
}
