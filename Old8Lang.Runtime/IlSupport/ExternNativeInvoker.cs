using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Old8Lang.Error;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// 原生 extern 运行期调用器：用泛型非托管函数指针按动态签名调用导出的原生函数，
/// 不依赖动态生成委托类型。
/// </summary>
public static class ExternNativeInvoker
{
    private static readonly MethodInfo[] Methods = typeof(ExternNativeInvoker)
        .GetMethods(BindingFlags.NonPublic | BindingFlags.Static);

    public static bool IsSupportedType(Type type)
    {
        if (type == typeof(void)) return true;
        if (!type.IsValueType) return false;
        if (type.IsGenericType || type.IsByRef || type.IsPointer || type.ContainsGenericParameters) return false;
        return type == typeof(IntPtr) || type == typeof(UIntPtr) ||
               type == typeof(bool) || type == typeof(char) ||
               type == typeof(byte) || type == typeof(sbyte) ||
               type == typeof(short) || type == typeof(ushort) ||
               type == typeof(int) || type == typeof(uint) ||
               type == typeof(long) || type == typeof(ulong) ||
               type == typeof(float) || type == typeof(double);
    }

    public static object? Invoke(
        IntPtr pointer,
        Type[] parameterTypes,
        Type returnType,
        CallingConvention callingConvention,
        object?[] arguments,
        SourcePosition position)
    {
        if (parameterTypes.Length > 8)
        {
            throw new TypeError(position, "原生 extern 函数", $"参数数量 {parameterTypes.Length}",
                $"最多支持 8 个原生参数的 extern 函数");
        }

        foreach (var parameterType in parameterTypes)
        {
            if (!IsSupportedType(parameterType) && parameterType != typeof(string))
            {
                throw new TypeError(position, "原生 extern 函数", parameterType.Name,
                    $"原生 extern 暂不支持参数类型 '{parameterType.Name}'");
            }
        }

        if (!IsSupportedType(returnType) && returnType != typeof(string))
        {
            throw new TypeError(position, "原生 extern 函数", returnType.Name,
                $"原生 extern 暂不支持返回类型 '{returnType.Name}'");
        }

        var nativeParameterTypes = parameterTypes
            .Select(static type => type == typeof(string) ? typeof(IntPtr) : type)
            .ToArray();
        var nativeReturnType = returnType == typeof(string) ? typeof(IntPtr) : returnType;
        var allocatedPointers = new List<IntPtr>();
        var converted = new object?[parameterTypes.Length];
        for (var index = 0; index < parameterTypes.Length; index++)
        {
            var targetType = parameterTypes[index];
            var raw = index < arguments.Length
                ? arguments[index]
                : targetType.IsValueType ? Activator.CreateInstance(targetType) : null;
            if (targetType == typeof(string))
            {
                var text = IlExternIntrinsics.ConvertArgument(raw, typeof(string), position) is string convertedText
                    ? convertedText
                    : null;
                var pointerValue = text is null ? IntPtr.Zero : Marshal.StringToCoTaskMemUTF8(text);
                if (pointerValue != IntPtr.Zero) allocatedPointers.Add(pointerValue);
                converted[index] = pointerValue;
                continue;
            }
            converted[index] = IlExternIntrinsics.ConvertArgument(raw, targetType, position)!;
        }

        var isVoid = returnType == typeof(void);
        var name = isVoid ? $"Invoke{nativeParameterTypes.Length}Void" : $"Invoke{nativeParameterTypes.Length}";
        var genericArguments = isVoid
            ? nativeParameterTypes
            : [.. nativeParameterTypes, nativeReturnType];
        MethodInfo? method;
        try
        {
            method = Methods.FirstOrDefault(candidate =>
                candidate.Name == name && candidate.IsGenericMethodDefinition &&
                candidate.GetGenericArguments().Length == genericArguments.Length);
            if (method is null)
            {
                throw new NotSupportedException($"找不到原生调用入口 {name}");
            }
            method = method.MakeGenericMethod(genericArguments);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
        {
            throw new TypeError(position, "原生 extern 函数", string.Join(",", parameterTypes.Select(t => t.Name)),
                exception.Message);
        }

        var invokeArguments = new object?[2 + converted.Length];
        invokeArguments[0] = pointer;
        invokeArguments[1] = callingConvention;
        Array.Copy(converted, 0, invokeArguments, 2, converted.Length);
        try
        {
            var result = method.Invoke(null, invokeArguments);
            if (returnType == typeof(string))
            {
                var pointerValue = result is IntPtr rawPointer ? rawPointer : IntPtr.Zero;
                return pointerValue == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(pointerValue);
            }
            return result;
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
        finally
        {
            foreach (var pointerValue in allocatedPointers)
            {
                Marshal.FreeCoTaskMem(pointerValue);
            }
        }
    }

    private static unsafe TRet Invoke0<TRet>(IntPtr __ptr, CallingConvention __conv)
        where TRet : unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            return ((delegate* unmanaged[Cdecl]<TRet>)__ptr)();
        if (__conv == CallingConvention.StdCall)
            return ((delegate* unmanaged[Stdcall]<TRet>)__ptr)();
        return ((delegate* unmanaged<TRet>)__ptr)();
    }

    private static unsafe void Invoke0Void(IntPtr __ptr, CallingConvention __conv)
        
    {
        if (__conv == CallingConvention.Cdecl)
            ((delegate* unmanaged[Cdecl]<void>)__ptr)();
        else if (__conv == CallingConvention.StdCall)
            ((delegate* unmanaged[Stdcall]<void>)__ptr)();
        else
            ((delegate* unmanaged<void>)__ptr)();
    }

    private static unsafe TRet Invoke1<T1, TRet>(IntPtr __ptr, CallingConvention __conv, T1 __a1)
        where T1: unmanaged where TRet : unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            return ((delegate* unmanaged[Cdecl]<T1, TRet>)__ptr)(__a1);
        if (__conv == CallingConvention.StdCall)
            return ((delegate* unmanaged[Stdcall]<T1, TRet>)__ptr)(__a1);
        return ((delegate* unmanaged<T1, TRet>)__ptr)(__a1);
    }

    private static unsafe void Invoke1Void<T1>(IntPtr __ptr, CallingConvention __conv, T1 __a1)
        where T1: unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            ((delegate* unmanaged[Cdecl]<T1, void>)__ptr)(__a1);
        else if (__conv == CallingConvention.StdCall)
            ((delegate* unmanaged[Stdcall]<T1, void>)__ptr)(__a1);
        else
            ((delegate* unmanaged<T1, void>)__ptr)(__a1);
    }

    private static unsafe TRet Invoke2<T1, T2, TRet>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2)
        where T1: unmanaged where T2: unmanaged where TRet : unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            return ((delegate* unmanaged[Cdecl]<T1, T2, TRet>)__ptr)(__a1, __a2);
        if (__conv == CallingConvention.StdCall)
            return ((delegate* unmanaged[Stdcall]<T1, T2, TRet>)__ptr)(__a1, __a2);
        return ((delegate* unmanaged<T1, T2, TRet>)__ptr)(__a1, __a2);
    }

    private static unsafe void Invoke2Void<T1, T2>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2)
        where T1: unmanaged where T2: unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            ((delegate* unmanaged[Cdecl]<T1, T2, void>)__ptr)(__a1, __a2);
        else if (__conv == CallingConvention.StdCall)
            ((delegate* unmanaged[Stdcall]<T1, T2, void>)__ptr)(__a1, __a2);
        else
            ((delegate* unmanaged<T1, T2, void>)__ptr)(__a1, __a2);
    }

    private static unsafe TRet Invoke3<T1, T2, T3, TRet>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2, T3 __a3)
        where T1: unmanaged where T2: unmanaged where T3: unmanaged where TRet : unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            return ((delegate* unmanaged[Cdecl]<T1, T2, T3, TRet>)__ptr)(__a1, __a2, __a3);
        if (__conv == CallingConvention.StdCall)
            return ((delegate* unmanaged[Stdcall]<T1, T2, T3, TRet>)__ptr)(__a1, __a2, __a3);
        return ((delegate* unmanaged<T1, T2, T3, TRet>)__ptr)(__a1, __a2, __a3);
    }

    private static unsafe void Invoke3Void<T1, T2, T3>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2, T3 __a3)
        where T1: unmanaged where T2: unmanaged where T3: unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            ((delegate* unmanaged[Cdecl]<T1, T2, T3, void>)__ptr)(__a1, __a2, __a3);
        else if (__conv == CallingConvention.StdCall)
            ((delegate* unmanaged[Stdcall]<T1, T2, T3, void>)__ptr)(__a1, __a2, __a3);
        else
            ((delegate* unmanaged<T1, T2, T3, void>)__ptr)(__a1, __a2, __a3);
    }

    private static unsafe TRet Invoke4<T1, T2, T3, T4, TRet>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2, T3 __a3, T4 __a4)
        where T1: unmanaged where T2: unmanaged where T3: unmanaged where T4: unmanaged where TRet : unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            return ((delegate* unmanaged[Cdecl]<T1, T2, T3, T4, TRet>)__ptr)(__a1, __a2, __a3, __a4);
        if (__conv == CallingConvention.StdCall)
            return ((delegate* unmanaged[Stdcall]<T1, T2, T3, T4, TRet>)__ptr)(__a1, __a2, __a3, __a4);
        return ((delegate* unmanaged<T1, T2, T3, T4, TRet>)__ptr)(__a1, __a2, __a3, __a4);
    }

    private static unsafe void Invoke4Void<T1, T2, T3, T4>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2, T3 __a3, T4 __a4)
        where T1: unmanaged where T2: unmanaged where T3: unmanaged where T4: unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            ((delegate* unmanaged[Cdecl]<T1, T2, T3, T4, void>)__ptr)(__a1, __a2, __a3, __a4);
        else if (__conv == CallingConvention.StdCall)
            ((delegate* unmanaged[Stdcall]<T1, T2, T3, T4, void>)__ptr)(__a1, __a2, __a3, __a4);
        else
            ((delegate* unmanaged<T1, T2, T3, T4, void>)__ptr)(__a1, __a2, __a3, __a4);
    }

    private static unsafe TRet Invoke5<T1, T2, T3, T4, T5, TRet>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2, T3 __a3, T4 __a4, T5 __a5)
        where T1: unmanaged where T2: unmanaged where T3: unmanaged where T4: unmanaged where T5: unmanaged where TRet : unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            return ((delegate* unmanaged[Cdecl]<T1, T2, T3, T4, T5, TRet>)__ptr)(__a1, __a2, __a3, __a4, __a5);
        if (__conv == CallingConvention.StdCall)
            return ((delegate* unmanaged[Stdcall]<T1, T2, T3, T4, T5, TRet>)__ptr)(__a1, __a2, __a3, __a4, __a5);
        return ((delegate* unmanaged<T1, T2, T3, T4, T5, TRet>)__ptr)(__a1, __a2, __a3, __a4, __a5);
    }

    private static unsafe void Invoke5Void<T1, T2, T3, T4, T5>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2, T3 __a3, T4 __a4, T5 __a5)
        where T1: unmanaged where T2: unmanaged where T3: unmanaged where T4: unmanaged where T5: unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            ((delegate* unmanaged[Cdecl]<T1, T2, T3, T4, T5, void>)__ptr)(__a1, __a2, __a3, __a4, __a5);
        else if (__conv == CallingConvention.StdCall)
            ((delegate* unmanaged[Stdcall]<T1, T2, T3, T4, T5, void>)__ptr)(__a1, __a2, __a3, __a4, __a5);
        else
            ((delegate* unmanaged<T1, T2, T3, T4, T5, void>)__ptr)(__a1, __a2, __a3, __a4, __a5);
    }

    private static unsafe TRet Invoke6<T1, T2, T3, T4, T5, T6, TRet>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2, T3 __a3, T4 __a4, T5 __a5, T6 __a6)
        where T1: unmanaged where T2: unmanaged where T3: unmanaged where T4: unmanaged where T5: unmanaged where T6: unmanaged where TRet : unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            return ((delegate* unmanaged[Cdecl]<T1, T2, T3, T4, T5, T6, TRet>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6);
        if (__conv == CallingConvention.StdCall)
            return ((delegate* unmanaged[Stdcall]<T1, T2, T3, T4, T5, T6, TRet>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6);
        return ((delegate* unmanaged<T1, T2, T3, T4, T5, T6, TRet>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6);
    }

    private static unsafe void Invoke6Void<T1, T2, T3, T4, T5, T6>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2, T3 __a3, T4 __a4, T5 __a5, T6 __a6)
        where T1: unmanaged where T2: unmanaged where T3: unmanaged where T4: unmanaged where T5: unmanaged where T6: unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            ((delegate* unmanaged[Cdecl]<T1, T2, T3, T4, T5, T6, void>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6);
        else if (__conv == CallingConvention.StdCall)
            ((delegate* unmanaged[Stdcall]<T1, T2, T3, T4, T5, T6, void>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6);
        else
            ((delegate* unmanaged<T1, T2, T3, T4, T5, T6, void>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6);
    }

    private static unsafe TRet Invoke7<T1, T2, T3, T4, T5, T6, T7, TRet>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2, T3 __a3, T4 __a4, T5 __a5, T6 __a6, T7 __a7)
        where T1: unmanaged where T2: unmanaged where T3: unmanaged where T4: unmanaged where T5: unmanaged where T6: unmanaged where T7: unmanaged where TRet : unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            return ((delegate* unmanaged[Cdecl]<T1, T2, T3, T4, T5, T6, T7, TRet>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6, __a7);
        if (__conv == CallingConvention.StdCall)
            return ((delegate* unmanaged[Stdcall]<T1, T2, T3, T4, T5, T6, T7, TRet>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6, __a7);
        return ((delegate* unmanaged<T1, T2, T3, T4, T5, T6, T7, TRet>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6, __a7);
    }

    private static unsafe void Invoke7Void<T1, T2, T3, T4, T5, T6, T7>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2, T3 __a3, T4 __a4, T5 __a5, T6 __a6, T7 __a7)
        where T1: unmanaged where T2: unmanaged where T3: unmanaged where T4: unmanaged where T5: unmanaged where T6: unmanaged where T7: unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            ((delegate* unmanaged[Cdecl]<T1, T2, T3, T4, T5, T6, T7, void>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6, __a7);
        else if (__conv == CallingConvention.StdCall)
            ((delegate* unmanaged[Stdcall]<T1, T2, T3, T4, T5, T6, T7, void>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6, __a7);
        else
            ((delegate* unmanaged<T1, T2, T3, T4, T5, T6, T7, void>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6, __a7);
    }

    private static unsafe TRet Invoke8<T1, T2, T3, T4, T5, T6, T7, T8, TRet>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2, T3 __a3, T4 __a4, T5 __a5, T6 __a6, T7 __a7, T8 __a8)
        where T1: unmanaged where T2: unmanaged where T3: unmanaged where T4: unmanaged where T5: unmanaged where T6: unmanaged where T7: unmanaged where T8: unmanaged where TRet : unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            return ((delegate* unmanaged[Cdecl]<T1, T2, T3, T4, T5, T6, T7, T8, TRet>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6, __a7, __a8);
        if (__conv == CallingConvention.StdCall)
            return ((delegate* unmanaged[Stdcall]<T1, T2, T3, T4, T5, T6, T7, T8, TRet>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6, __a7, __a8);
        return ((delegate* unmanaged<T1, T2, T3, T4, T5, T6, T7, T8, TRet>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6, __a7, __a8);
    }

    private static unsafe void Invoke8Void<T1, T2, T3, T4, T5, T6, T7, T8>(IntPtr __ptr, CallingConvention __conv, T1 __a1, T2 __a2, T3 __a3, T4 __a4, T5 __a5, T6 __a6, T7 __a7, T8 __a8)
        where T1: unmanaged where T2: unmanaged where T3: unmanaged where T4: unmanaged where T5: unmanaged where T6: unmanaged where T7: unmanaged where T8: unmanaged
    {
        if (__conv == CallingConvention.Cdecl)
            ((delegate* unmanaged[Cdecl]<T1, T2, T3, T4, T5, T6, T7, T8, void>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6, __a7, __a8);
        else if (__conv == CallingConvention.StdCall)
            ((delegate* unmanaged[Stdcall]<T1, T2, T3, T4, T5, T6, T7, T8, void>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6, __a7, __a8);
        else
            ((delegate* unmanaged<T1, T2, T3, T4, T5, T6, T7, T8, void>)__ptr)(__a1, __a2, __a3, __a4, __a5, __a6, __a7, __a8);
    }

}
