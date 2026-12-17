using System.Reflection;
using System.Runtime.ExceptionServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;

namespace Old8Lang.Compiler.Helpers;

/// <summary>IL 模式实参展开的运行期绑定：按 IL 函数委托签名重排命名参数、补默认值/params 并调用。</summary>
public static class IlSpreadCallRuntime
{
    public sealed class Candidate
    {
        private Delegate? _target;
        private MethodInfo? _resolvedMethod;

        public Candidate(string functionName, MethodInfo method, Type[] parameterTypes, string[] parameterNames,
            bool[] hasDefault, object?[] defaults, int paramsIndex)
            : this(functionName, parameterTypes, parameterNames, hasDefault, defaults, paramsIndex,
                false, method, method.DeclaringType, method.ReturnType)
        {
        }

        public Candidate(string functionName, Type[] parameterTypes, string[] parameterNames, bool[] hasDefault,
            object?[] defaults, int paramsIndex, bool isStatic, MethodInfo? method, Type? declaringType,
            Type returnType)
        {
            FunctionName = functionName;
            ParameterTypes = parameterTypes;
            ParameterNames = parameterNames;
            HasDefault = hasDefault;
            Defaults = defaults;
            ParamsIndex = paramsIndex;
            IsStatic = isStatic;
            Method = method;
            DeclaringType = declaringType;
            ReturnType = returnType;
        }

        public string FunctionName { get; }
        public Type[] ParameterTypes { get; }
        public string[] ParameterNames { get; }
        public bool[] HasDefault { get; }
        public object?[] Defaults { get; }
        public int ParamsIndex { get; }
        public bool IsStatic { get; }
        public MethodInfo? Method { get; }
        public Type? DeclaringType { get; }
        public Type ReturnType { get; }

        public Delegate Target => _target ??= CompiledDelegateRegistry.CreateMethodDelegate(Method!);

        public MethodInfo ResolveMethod(object? receiver)
        {
            if (Method is not null)
                return Method;
            if (_resolvedMethod is not null)
                return _resolvedMethod;

            var owner = receiver?.GetType() ?? DeclaringType;
            if (owner is null)
                throw new InvalidOperationError(new SourcePosition(), $"无法解析方法 '{FunctionName}'");

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                                       BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy;
            var found = owner.GetMethods(flags).FirstOrDefault(candidate =>
                candidate.Name == FunctionName &&
                candidate.GetParameters().Length == ParameterTypes.Length &&
                candidate.GetParameters().Select(p => p.ParameterType)
                    .SequenceEqual(ParameterTypes));
            if (found is null)
                throw new InvalidOperationError(new SourcePosition(), $"方法 '{FunctionName}' 未找到");
            return _resolvedMethod = found;
        }
    }

    private static readonly Dictionary<int, Candidate[]> CandidateSets = new();
    private static int _nextId;

    public static int RegisterSet(Candidate[] candidates)
    {
        var id = Interlocked.Increment(ref _nextId);
        CandidateSets[id] = candidates;
        return id;
    }

    public static object? Invoke(int setId, List<object?> positional, string[] namedNames, object?[] namedValues,
        int line, int column, string? fileName)
    {
        var position = new SourcePosition(line, column, fileName);
        var (best, bestArgs) = BindBest(setId, positional, namedNames, namedValues, position);
        try
        {
            var result = best.Target.DynamicInvoke(bestArgs);
            if (best.ReturnType == typeof(void))
                return null;
            return result;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    public static object? InvokeMethod(int setId, object? receiver, List<object?> positional, string[] namedNames,
        object?[] namedValues, int line, int column, string? fileName)
    {
        var position = new SourcePosition(line, column, fileName);
        var (best, bestArgs) = BindBest(setId, positional, namedNames, namedValues, position);
        try
        {
            var method = best.ResolveMethod(receiver);
            var target = method.IsStatic ? null : receiver;
            var result = method.Invoke(target, bestArgs);
            if (method.ReturnType == typeof(void))
                return null;
            return result;
        }
        catch (TargetInvocationException ex) when (ex.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    public static object? InvokeInitGuarded(int setId, object? receiver, List<object?> positional,
        string[] namedNames, object?[] namedValues, int line, int column, string? fileName)
    {
        if (receiver is not null)
            Old8Lang.Execution.PropertyInitGuard.Begin(receiver);
        try
        {
            return InvokeMethod(setId, receiver, positional, namedNames, namedValues, line, column, fileName);
        }
        finally
        {
            if (receiver is not null)
                Old8Lang.Execution.PropertyInitGuard.End(receiver);
        }
    }

    private static (Candidate Best, object?[] Args) BindBest(int setId, List<object?> positional,
        string[] namedNames, object?[] namedValues, SourcePosition position)
    {
        if (!CandidateSets.TryGetValue(setId, out var candidates) || candidates.Length == 0)
            throw new ArgumentError(position, "没有可绑定的函数重载");

        for (var i = 0; i < namedNames.Length; i++)
        {
            for (var j = i + 1; j < namedNames.Length; j++)
            {
                if (string.Equals(namedNames[i], namedNames[j], StringComparison.Ordinal))
                    throw new ArgumentError(position, $"参数 '{namedNames[i]}' 重复指定");
            }
        }

        Candidate? best = null;
        object?[]? bestArgs = null;
        var bestScore = -1;
        string? firstError = null;
        var typeMismatch = false;
        Type? expectedType = null;
        object? actualValue = null;
        string? actualParamName = null;

        foreach (var candidate in candidates)
        {
            if (!TryBind(candidate, positional, namedNames, namedValues, out var args, out var score,
                    out var error, out var isTypeError, out var mismatchExpected, out var mismatchValue,
                    out var mismatchParam))
            {
                firstError ??= error;
                if (isTypeError && !typeMismatch)
                {
                    typeMismatch = true;
                    expectedType = mismatchExpected;
                    actualValue = mismatchValue;
                    actualParamName = mismatchParam;
                }
                continue;
            }

            if (score > bestScore)
            {
                best = candidate;
                bestArgs = args;
                bestScore = score;
            }
        }

        if (best is null || bestArgs is null)
        {
            if (typeMismatch && expectedType is not null)
            {
                throw new TypeError(position, expectedType.Name,
                    actualValue?.GetType().Name ?? "Null",
                    $"参数 '{actualParamName ?? "?"}' 类型不匹配");
            }
            throw new ArgumentError(position, firstError ?? "函数参数绑定失败");
        }

        return (best, bestArgs);
    }

    private static bool TryBind(Candidate candidate, List<object?> positional, string[] namedNames,
        object?[] namedValues, out object?[] args, out int score, out string? error,
        out bool isTypeError, out Type? mismatchExpected, out object? mismatchValue, out string? mismatchParam)
    {
        args = [];
        score = 0;
        error = null;
        isTypeError = false;
        mismatchExpected = null;
        mismatchValue = null;
        mismatchParam = null;

        var paramCount = candidate.ParameterTypes.Length;
        var paramsIndex = candidate.ParamsIndex;
        var positionalLimit = paramsIndex >= 0 ? paramsIndex : paramCount;

        if (positional.Count - (paramsIndex >= 0 ? paramsIndex : positional.Count) > 0 && paramsIndex < 0)
        {
            error = $"函数 '{candidate.FunctionName}' 的参数过多：最多接受 {paramCount} 个，实际 {positional.Count} 个";
            return false;
        }

        foreach (var namedName in namedNames)
        {
            var idx = Array.IndexOf(candidate.ParameterNames, namedName);
            if (idx < 0)
            {
                error = $"函数 '{candidate.FunctionName}' 没有名为 '{namedName}' 的参数";
                return false;
            }
            if (idx < positional.Count)
            {
                error = $"参数 '{namedName}' 已经通过位置参数提供，不能重复指定";
                return false;
            }
        }

        var normalCount = paramsIndex >= 0 ? paramsIndex : paramCount;
        if (paramsIndex < 0 && positional.Count > normalCount)
            return false;

        var declared = new object?[paramCount];
        var filled = new bool[paramCount];
        var boundArgs = new List<object?>(paramCount);

        var required = 0;
        for (var i = 0; i < normalCount; i++)
        {
            if (i >= positional.Count && !candidate.HasDefault[i] &&
                Array.IndexOf(namedNames, candidate.ParameterNames[i]) < 0)
                required++;
        }

        if (positional.Count < required)
        {
            error = $"函数 '{candidate.FunctionName}' 的参数不足：期望至少 {required} 个，实际 {positional.Count} 个";
            return false;
        }

        for (var i = 0; i < paramCount; i++)
        {
            if (paramsIndex >= 0 && i == paramsIndex)
                continue;

            object? value;
            if (i < positional.Count)
            {
                value = positional[i];
            }
            else
            {
                var namedIdx = Array.IndexOf(namedNames, candidate.ParameterNames[i]);
                if (namedIdx >= 0)
                    value = namedValues[namedIdx];
                else if (candidate.HasDefault[i])
                    value = candidate.Defaults[i];
                else
                {
                    error = $"函数 '{candidate.FunctionName}' 缺少必需的参数 '{candidate.ParameterNames[i]}'";
                    return false;
                }
            }

            if (!TryConvert(value, candidate.ParameterTypes[i], out var converted, out var conversionScore))
            {
                isTypeError = true;
                mismatchExpected = candidate.ParameterTypes[i];
                mismatchValue = value;
                mismatchParam = candidate.ParameterNames[i];
                error = $"参数 '{candidate.ParameterNames[i]}' 类型不匹配";
                return false;
            }

            declared[i] = converted;
            filled[i] = true;
            score += conversionScore;
        }

        if (paramsIndex >= 0)
        {
            var arrayType = candidate.ParameterTypes[paramsIndex];
            var elementType = arrayType.GetElementType() ?? typeof(object);
            var restStart = Math.Min(positional.Count, paramsIndex);
            var restCount = Math.Max(0, positional.Count - restStart);
            var array = Array.CreateInstance(elementType, restCount);
            for (var i = 0; i < restCount; i++)
            {
                var value = positional[restStart + i];
                if (!TryConvert(value, elementType, out var converted, out var conversionScore))
                {
                    isTypeError = true;
                    mismatchExpected = elementType;
                    mismatchValue = value;
                    mismatchParam = candidate.ParameterNames[paramsIndex];
                    error = $"参数 '{candidate.ParameterNames[paramsIndex]}' 类型不匹配";
                    return false;
                }
                array.SetValue(converted, i);
                score += conversionScore;
            }
            declared[paramsIndex] = array;
            filled[paramsIndex] = true;
        }

        foreach (var filledFlag in filled)
        {
            if (!filledFlag)
            {
                error = $"函数 '{candidate.FunctionName}' 参数绑定失败";
                return false;
            }
        }

        for (var i = 0; i < paramCount; i++)
            boundArgs.Add(declared[i]);

        args = boundArgs.ToArray();
        return true;
    }

    private static bool TryConvert(object? value, Type targetType, out object? converted, out int score)
    {
        converted = value;
        score = 0;

        var effectiveTarget = targetType;
        if (effectiveTarget == typeof(object))
        {
            score = 1;
            return true;
        }

        if (value is null)
            return !effectiveTarget.IsValueType;

        var valueType = value.GetType();
        if (effectiveTarget == valueType)
        {
            score = 4;
            return true;
        }

        if (effectiveTarget.IsAssignableFrom(valueType))
        {
            score = 3;
            return true;
        }

        if (effectiveTarget == typeof(int))
        {
            switch (value)
            {
                case int i: converted = i; score = 4; return true;
                case long l: converted = checked((int)l); score = 2; return true;
                case short s: converted = (int)s; score = 3; return true;
                case byte b: converted = (int)b; score = 3; return true;
                case double d: converted = Convert.ToInt32(d); score = 2; return true;
                case float f: converted = (int)f; score = 2; return true;
            }
        }
        else if (effectiveTarget == typeof(double))
        {
            switch (value)
            {
                case int i: converted = (double)i; score = 2; return true;
                case long l: converted = (double)l; score = 2; return true;
                case float f: converted = (double)f; score = 2; return true;
                case decimal m: converted = (double)m; score = 2; return true;
            }
        }
        else if (effectiveTarget == typeof(long))
        {
            switch (value)
            {
                case int i: converted = (long)i; score = 2; return true;
                case double d: converted = (long)d; score = 2; return true;
            }
        }
        else if (effectiveTarget == typeof(bool))
        {
            if (value is bool b)
            {
                converted = b;
                score = 4;
                return true;
            }
        }
        else if (effectiveTarget == typeof(string))
        {
            converted = value.ToString();
            score = 0;
            return true;
        }
        else if (effectiveTarget == typeof(char) && value is string str && str.Length == 1)
        {
            converted = str[0];
            score = 1;
            return true;
        }
        else if (effectiveTarget == typeof(LangValueType) && value is LangValueType)
        {
            score = 4;
            return true;
        }

        return false;
    }
}
