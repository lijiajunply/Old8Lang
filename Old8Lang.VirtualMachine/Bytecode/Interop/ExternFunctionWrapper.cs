using System.Runtime.InteropServices;
using System.Reflection;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.ExternProviders;

namespace Old8Lang.Bytecode.Interop;

/// <summary>
/// Extern 函数包装器 - 用于在虚拟机中调用外部函数
/// </summary>
public class ExternFunctionWrapper(
    string dllName,
    string funcName,
    ExternType externType,
    CallingConventionType callingConvention,
    string signatureStr,
    string? scriptBaseDirectory = null,
    IExternProviderRegistry? externProviders = null)
{
    private readonly IExternProviderRegistry _externProviders = externProviders ?? ExternProviderRegistry.Default;
    private readonly bool _hasExplicitRegistry = externProviders is not null;

    // 缓存的原生函数指针、句柄与反射方法
    private IntPtr _cachedFuncPtr;
    private IntPtr _cachedLibHandle;
    private MethodInfo? _cachedMethodInfo;
    private Type[]? _cachedNativeParamTypes;
    private Type? _cachedNativeReturnType;

    /// <summary>
    /// 调用 extern 函数
    /// </summary>
    public object? Invoke(object?[] args)
    {
        return externType switch
        {
            ExternType.NativeDll => InvokeNativeDll(args),
            ExternType.CSharpDll => InvokeCSharpDll(args),
            ExternType.PythonScript or ExternType.PythonModule or ExternType.JavaScript => InvokeScript(args),
            _ => throw new NotSupportedException($"不支持的 extern 类型: {externType}")
        };
    }

    private object? InvokeScript(object?[] args)
    {
        if (_externProviders.TryInvokeScript(externType, dllName, funcName, args, scriptBaseDirectory, out var result))
        {
            return result;
        }

        // 仅未注入宿主注册表的旧路径才回落进程默认表；显式注入时保持宿主隔离。
        if (!_hasExplicitRegistry &&
            ExternProviderRegistry.Default.TryInvokeScript(externType, dllName, funcName, args, scriptBaseDirectory,
                out result))
        {
            return result;
        }

        throw new InvalidOperationError(new SourcePosition(),
            $"{externType} 类型的 extern 调用需要脚本外部提供器；请在组合根通过 Old8HostBuilder.UseExternProviders 注册 Old8Lang.Extern.Scripting");
    }

    /// <summary>
    /// 调用 C# DLL 函数（与解释器/IL 的 CSharpDllProvider 统一解析格式）
    /// </summary>
    private object? InvokeCSharpDll(object?[] args)
    {
        if (_cachedMethodInfo == null)
        {
            string assemblyName;
            string typeName;
            string methodName;

            if (dllName.StartsWith("C#:", StringComparison.OrdinalIgnoreCase) ||
                dllName.StartsWith("cs:", StringComparison.OrdinalIgnoreCase) ||
                dllName.StartsWith("csharp:", StringComparison.OrdinalIgnoreCase) ||
                dllName.StartsWith("dotnetdll:", StringComparison.OrdinalIgnoreCase))
            {
                (assemblyName, typeName) = ExternProviders.CSharpDllProvider.ParseSource(dllName);
                methodName = funcName;
            }
            else if (funcName.LastIndexOf('.') is > 0 and var lastDot)
            {
                assemblyName = dllName;
                typeName = funcName[..lastDot];
                methodName = funcName[(lastDot + 1)..];
            }
            else
            {
                (assemblyName, typeName) = ExternProviders.CSharpDllProvider.ParseSource(dllName);
                methodName = funcName;
            }

            Assembly assembly;
            try
            {
                assembly = Runtime.AssemblyTypeCache.GetOrLoadAssembly(assemblyName);
            }
            catch (Exception ex)
            {
                throw new IOError(new SourcePosition(), $"无法加载程序集 '{assemblyName}': {ex.Message}");
            }

            var type = Runtime.AssemblyTypeCache.FindType(assembly, typeName);
            if (type == null)
            {
                throw new ClassNotFoundError(new SourcePosition(), typeName);
            }

            var (sigParamTypes, _) = ParseSignature(signatureStr);
            _cachedMethodInfo = sigParamTypes.Length > 0
                ? Runtime.AssemblyTypeCache.FindMethod(type, methodName, sigParamTypes)
                : Runtime.AssemblyTypeCache.FindMethod(type, methodName, null);

            _cachedMethodInfo ??= type
                .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == methodName);

            if (_cachedMethodInfo == null)
            {
                throw new MethodNotFoundError(new SourcePosition(), methodName, typeName);
            }
        }

        // 参数转换
        var parameters = _cachedMethodInfo.GetParameters();
        var convertedArgs = new object?[parameters.Length];

        // 处理参数数量不匹配（可能是可选参数）
        int argCount = Math.Min(args.Length, parameters.Length);

        for (int i = 0; i < argCount; i++)
        {
            convertedArgs[i] = ConvertArgument(args[i], parameters[i].ParameterType);
        }

        // 填充可选参数
        for (int i = argCount; i < parameters.Length; i++)
        {
            if (parameters[i].HasDefaultValue)
            {
                convertedArgs[i] = parameters[i].DefaultValue;
            }
            else
            {
                throw new ArgumentException($"参数数量不足且无默认值: {parameters[i].Name}");
            }
        }

        return _cachedMethodInfo.Invoke(null, convertedArgs); // 假设是静态方法
    }

    /// <summary>
    /// 调用原生 DLL 函数
    /// </summary>
    private object? InvokeNativeDll(object?[] args)
    {
        // 解析函数签名（缓存结果，避免每次调用重复解析）
        if (_cachedNativeParamTypes is null || _cachedNativeReturnType is null)
        {
            (_cachedNativeParamTypes, _cachedNativeReturnType) = ParseSignature(signatureStr);
        }

        var paramTypes = _cachedNativeParamTypes;
        var returnType = _cachedNativeReturnType;

        // 加载 DLL（如果尚未加载）
        if (_cachedLibHandle == IntPtr.Zero)
        {
            try
            {
                _cachedLibHandle = NativeLibrary.Load(dllName);
            }
            catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
            {
                // 与解释器/IL 一致：缺库或库格式错误统一报可捕获的 IO_ERROR。
                throw ExternProviders.NativeExternBindingErrors.LibraryLoadFailure(dllName, ex.Message);
            }
        }

        // 获取函数指针（如果尚未获取）
        if (_cachedFuncPtr == IntPtr.Zero)
        {
            try
            {
                _cachedFuncPtr = NativeLibrary.GetExport(_cachedLibHandle, funcName);
            }
            catch (EntryPointNotFoundException)
            {
                // 与解释器/IL 一致：缺符号统一报可捕获的 METHOD_NOT_FOUND_ERROR。
                throw ExternProviders.NativeExternBindingErrors.MissingSymbol(funcName);
            }
        }

        // 转换参数类型
        var convertedArgs = ConvertArguments(args, paramTypes);

        var callingConv = callingConvention switch
        {
            CallingConventionType.Cdecl => CallingConvention.Cdecl,
            CallingConventionType.StdCall => CallingConvention.StdCall,
            CallingConventionType.WinApi => CallingConvention.Winapi,
            _ => CallingConvention.Cdecl
        };

        return Runtime.IlSupport.ExternNativeInvoker.Invoke(
            _cachedFuncPtr,
            paramTypes,
            returnType,
            callingConv,
            convertedArgs,
            new SourcePosition());
    }

    /// <summary>
    /// 解析函数签名字符串
    /// </summary>
    private (Type[] paramTypes, Type returnType) ParseSignature(string signatureStr)
    {
        if (string.IsNullOrEmpty(signatureStr))
        {
            return ([], typeof(void));
        }

        var parts = signatureStr.Split(':');
        var paramTypesStr = parts[0];
        var returnTypeStr = parts.Length > 1 ? parts[1] : "void";

        var paramTypes = string.IsNullOrEmpty(paramTypesStr)
            ? []
            : paramTypesStr.Split(',').Select(ConvertOld8TypeToCSharpType).ToArray();

        var returnType = ConvertOld8TypeToCSharpType(returnTypeStr);

        return (paramTypes, returnType);
    }

    /// <summary>
    /// 将 Old8Lang 类型转换为 C# 类型
    /// </summary>
    private Type ConvertOld8TypeToCSharpType(string old8Type)
    {
        return old8Type.ToLowerInvariant() switch
        {
            "int" => typeof(int),
            "long" => typeof(long),
            "double" => typeof(double),
            "float" => typeof(float),
            "bool" => typeof(bool),
            "string" => typeof(string),
            "void" => typeof(void),
            "object" => typeof(object),
            "char" => typeof(char),
            "byte" => typeof(byte),
            "short" => typeof(short),
            "uint" => typeof(uint),
            "ulong" => typeof(ulong),
            "ushort" => typeof(ushort),
            _ => typeof(object)
        };
    }

    /// <summary>
    /// 转换参数类型
    /// </summary>
    private object?[] ConvertArguments(object?[] args, Type[] targetTypes)
    {
        if (args.Length != targetTypes.Length)
        {
            throw new ArgumentException($"参数数量不匹配: 期望 {targetTypes.Length} 个，实际 {args.Length} 个");
        }

        var convertedArgs = new object?[args.Length];
        for (int i = 0; i < args.Length; i++)
        {
            convertedArgs[i] = ConvertArgument(args[i], targetTypes[i]);
        }

        return convertedArgs;
    }

    /// <summary>
    /// 转换单个参数
    /// </summary>
    private object? ConvertArgument(object? arg, Type targetType)
    {
        if (arg == null)
            return null;

        if (targetType.IsAssignableFrom(arg.GetType()))
            return arg;

        // 尝试类型转换
        try
        {
            return Convert.ChangeType(arg, targetType);
        }
        catch
        {
            throw new InvalidCastException($"无法将参数从 {arg.GetType().Name} 转换为 {targetType.Name}");
        }
    }

    /// <summary>
    /// 释放资源
    /// </summary>
    ~ExternFunctionWrapper()
    {
        if (_cachedLibHandle != IntPtr.Zero)
        {
            try
            {
                NativeLibrary.Free(_cachedLibHandle);
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                // 忽略释放错误
            }
        }
    }
}
