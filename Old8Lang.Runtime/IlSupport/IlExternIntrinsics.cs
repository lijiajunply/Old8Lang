using System.Collections.Concurrent;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.ExternProviders;
using Old8Lang.Runtime;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>Roslyn 转译后端 extern 函数运行期调用原语：托管程序集反射调用与原生 P/Invoke。</summary>
public static class IlExternIntrinsics
{
    private static readonly ConcurrentDictionary<string, Delegate> NativeDelegates = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, MethodInfo> ManagedMethods = new(StringComparer.Ordinal);

    public static object? InvokeManaged(
        string assemblyName,
        string typeName,
        string methodName,
        string[] parameterTypeNames,
        object?[] positional,
        KeyValuePair<string, object?>[] named,
        SourcePosition position)
    {
        var method = ResolveManagedMethod(assemblyName, typeName, methodName, parameterTypeNames);
        var parameters = method.GetParameters();
        var finalArguments = new object?[parameters.Length];
        var provided = new bool[parameters.Length];
        for (var index = 0; index < positional.Length && index < parameters.Length; index++)
        {
            finalArguments[index] = ConvertArgument(positional[index], parameters[index].ParameterType, position);
            provided[index] = true;
        }

        foreach (var namedArgument in named)
        {
            var parameterIndex = Array.FindIndex(parameters, parameter =>
                string.Equals(parameter.Name, namedArgument.Key, StringComparison.Ordinal));
            if (parameterIndex < 0)
            {
                throw new ArgumentError(position, $"方法 '{method.Name}' 没有名为 '{namedArgument.Key}' 的参数");
            }

            finalArguments[parameterIndex] = ConvertArgument(namedArgument.Value, parameters[parameterIndex].ParameterType, position);
            provided[parameterIndex] = true;
        }

        for (var index = 0; index < parameters.Length; index++)
        {
            if (!provided[index])
            {
                if (parameters[index].HasDefaultValue)
                {
                    finalArguments[index] = parameters[index].DefaultValue;
                }
                else
                {
                    throw new ArgumentError(position, $"方法 '{method.Name}' 缺少参数 '{parameters[index].Name}'");
                }
            }
        }

        try
        {
            var result = MethodInvokerCache.Invoke(method, null, finalArguments);
            return result is LangValueType langValue ? IlDynamicIntrinsics.UnwrapResult(langValue) : result;
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    public static object? InvokeNative(
        string dllName,
        string functionName,
        string callingConvention,
        string[] parameterTypeNames,
        string returnTypeName,
        object?[] positional,
        SourcePosition position)
    {
        var key = $"{dllName}|{functionName}|{callingConvention}|{returnTypeName}|{string.Join(",", parameterTypeNames)}";
        var parameterTypes = parameterTypeNames.Select(ResolveClrType).ToArray();
        var returnType = ResolveClrType(returnTypeName);
        var nativeDelegate = NativeDelegates.GetOrAdd(key, _ =>
        {
            IntPtr handle;
            try
            {
                handle = NativeLibrary.Load(dllName);
            }
            catch (Exception exception) when (exception is DllNotFoundException or BadImageFormatException)
            {
                throw NativeExternBindingErrors.LibraryLoadFailure(dllName, exception.Message);
            }

            IntPtr pointer;
            try
            {
                pointer = NativeLibrary.GetExport(handle, functionName);
            }
            catch (EntryPointNotFoundException)
            {
                throw NativeExternBindingErrors.MissingSymbol(functionName);
            }

            var delegateType = CreateNativeDelegateType(functionName, parameterTypes, returnType,
                ParseCallingConvention(callingConvention));
            return Marshal.GetDelegateForFunctionPointer(pointer, delegateType);
        });

        var arguments = new object?[parameterTypes.Length];
        for (var index = 0; index < parameterTypes.Length; index++)
        {
            arguments[index] = index < positional.Length
                ? ConvertArgument(positional[index], parameterTypes[index], position)
                : parameterTypes[index].IsValueType ? Activator.CreateInstance(parameterTypes[index]) : null;
        }

        try
        {
            var result = nativeDelegate.DynamicInvoke(arguments);
            return result;
        }
        catch (TargetInvocationException exception) when (exception.InnerException is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception.InnerException).Throw();
            throw;
        }
    }

    private static MethodInfo ResolveManagedMethod(string assemblyName, string typeName, string methodName,
        string[] parameterTypeNames)
    {
        var key = $"{assemblyName}|{typeName}|{methodName}|{string.Join(",", parameterTypeNames)}";
        return ManagedMethods.GetOrAdd(key, _ =>
        {
            var assembly = AssemblyTypeCache.GetOrLoadAssembly(assemblyName);
            var type = AssemblyTypeCache.FindType(assembly, typeName)
                       ?? throw new InvalidOperationError(new SourcePosition(), $"找不到类型 '{typeName}'");
            MethodInfo? method;
            if (parameterTypeNames.Length > 0)
            {
                var parameterTypes = parameterTypeNames.Select(ResolveClrType).ToArray();
                method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance,
                    null, parameterTypes, null);
            }
            else
            {
                method = type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance)
                    .FirstOrDefault(candidate => candidate.Name == methodName);
            }

            return method ?? throw new InvalidOperationError(new SourcePosition(),
                $"在类型 '{typeName}' 中找不到方法 '{methodName}'");
        });
    }

    private static object? ConvertArgument(object? value, Type targetType, SourcePosition position)
    {
        var unwrapped = value is LangValueType langValue ? IlDynamicIntrinsics.UnwrapResult(langValue) : value;
        if (targetType == typeof(object) || unwrapped is null) return unwrapped;
        if (targetType.IsInstanceOfType(unwrapped)) return unwrapped;
        try
        {
            if (targetType.IsEnum)
            {
                return unwrapped is string text
                    ? Enum.Parse(targetType, text)
                    : Enum.ToObject(targetType, Convert.ToInt64(unwrapped, System.Globalization.CultureInfo.InvariantCulture));
            }

            return Convert.ChangeType(unwrapped, targetType, System.Globalization.CultureInfo.InvariantCulture);
        }
        catch (Exception exception) when (exception is InvalidCastException or FormatException or OverflowException or ArgumentException)
        {
            throw new TypeError(position, targetType.Name, unwrapped.GetType().Name, "外部函数参数类型不匹配");
        }
    }

    private static Type ResolveClrType(string typeName)
    {
        return typeName switch
        {
            "System.Void" or "void" => typeof(void),
            "System.Int32" or "int" or "Int32" => typeof(int),
            "System.Int64" or "long" or "Int64" => typeof(long),
            "System.Int16" or "short" => typeof(short),
            "System.Byte" or "byte" => typeof(byte),
            "System.SByte" or "sbyte" => typeof(sbyte),
            "System.UInt32" or "uint" => typeof(uint),
            "System.UInt64" or "ulong" => typeof(ulong),
            "System.UInt16" or "ushort" => typeof(ushort),
            "System.Double" or "double" => typeof(double),
            "System.Single" or "float" => typeof(float),
            "System.Decimal" or "decimal" => typeof(decimal),
            "System.Boolean" or "bool" => typeof(bool),
            "System.String" or "string" => typeof(string),
            "System.Char" or "char" => typeof(char),
            "System.Object" or "object" => typeof(object),
            _ => Type.GetType(typeName) ?? throw new TypeError(new SourcePosition(), typeName, "未知类型",
                $"无法解析 extern 类型 '{typeName}'")
        };
    }

    private static CallingConvention ParseCallingConvention(string callingConvention)
    {
        return callingConvention.ToLowerInvariant() switch
        {
            "stdcall" => CallingConvention.StdCall,
            "winapi" => CallingConvention.Winapi,
            _ => CallingConvention.Cdecl
        };
    }

    private static Type CreateNativeDelegateType(string functionName, Type[] parameterTypes, Type returnType,
        CallingConvention callingConvention)
    {
        var assemblyName = new AssemblyName($"Old8NativeExtern_{Guid.NewGuid():N}");
        var assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(assemblyName, AssemblyBuilderAccess.Run);
        var moduleBuilder = assemblyBuilder.DefineDynamicModule("ExternModule");
        var typeBuilder = moduleBuilder.DefineType(
            $"NativeExternDelegate_{functionName}",
            TypeAttributes.Public | TypeAttributes.Sealed,
            typeof(MulticastDelegate));

        var attributeConstructor = typeof(UnmanagedFunctionPointerAttribute)
            .GetConstructor([typeof(CallingConvention)])!;
        typeBuilder.SetCustomAttribute(new CustomAttributeBuilder(attributeConstructor, [callingConvention]));

        var constructor = typeBuilder.DefineConstructor(
            MethodAttributes.RTSpecialName | MethodAttributes.HideBySig | MethodAttributes.Public,
            CallingConventions.Standard,
            [typeof(object), typeof(IntPtr)]);
        constructor.SetImplementationFlags(MethodImplAttributes.Runtime | MethodImplAttributes.Managed);

        var invoke = typeBuilder.DefineMethod(
            "Invoke",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.Virtual,
            returnType,
            parameterTypes);
        invoke.SetImplementationFlags(MethodImplAttributes.Runtime | MethodImplAttributes.Managed);

        return typeBuilder.CreateType();
    }
}
