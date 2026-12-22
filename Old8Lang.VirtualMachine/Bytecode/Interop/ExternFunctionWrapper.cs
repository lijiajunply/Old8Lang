using System.Runtime.InteropServices;
using System.Reflection;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Python.Runtime;
using Jint;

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
    string? scriptBaseDirectory = null)
{
    // 缓存的委托和函数指针
    private Delegate? _cachedDelegate;
    private IntPtr _cachedFuncPtr;
    private IntPtr _cachedLibHandle;
    private MethodInfo? _cachedMethodInfo;

    /// <summary>
    /// 调用 extern 函数
    /// </summary>
    public object? Invoke(object?[] args)
    {
        return externType switch
        {
            ExternType.NativeDll => InvokeNativeDll(args),
            ExternType.CSharpDll => InvokeCSharpDll(args),
            ExternType.PythonScript => InvokePythonScript(args),
            ExternType.PythonModule => InvokePythonModule(args),
            ExternType.JavaScript => InvokeJavaScript(args),
            _ => throw new NotSupportedException($"不支持的 extern 类型: {externType}")
        };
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
    /// 调用 Python 脚本函数
    /// </summary>
    private object? InvokePythonScript(object?[] args)
    {
        if (!PythonEngine.IsInitialized)
        {
            PythonEngine.Initialize();
            PythonEngine.BeginAllowThreads();
        }

        using (Py.GIL())
        {
            // _dllName 是脚本路径
            // _funcName 是函数名
            
            // 设置 sys.path
            dynamic sys = Py.Import("sys");
            string scriptDir = Path.GetDirectoryName(dllName) ?? ".";
            sys.path.append(scriptDir);
            
            string scriptName = Path.GetFileNameWithoutExtension(dllName);
            dynamic module = Py.Import(scriptName);
            dynamic func = module.GetAttr(funcName);
            
            // 转换参数
            var pyArgs = args.Select(a => a.ToPython()).ToArray();
            
            dynamic result = func.Invoke(pyArgs);
            return result.ToString(); // 简单转换返回值为字符串? 或者需要更复杂的转换
        }
    }
    
    /// <summary>
    /// 调用 Python 模块函数
    /// </summary>
    private object? InvokePythonModule(object?[] args)
    {
         if (!PythonEngine.IsInitialized)
        {
            PythonEngine.Initialize();
            PythonEngine.BeginAllowThreads();
        }

        using (Py.GIL())
        {
            // _dllName 格式为 "pymodule:ModuleName"
            string moduleName = dllName.Substring("pymodule:".Length);
            
            dynamic module = Py.Import(moduleName);
            dynamic func = module.GetAttr(funcName);
            
            var pyArgs = args.Select(a => a.ToPython()).ToArray();
            
            dynamic result = func.Invoke(pyArgs);
            return result.ToString();
        }
    }

    /// <summary>
    /// 调用 JavaScript 函数
    /// </summary>
    private object? InvokeJavaScript(object?[] args)
    {
        // _dllName 是 JS 文件路径，可能带解释器约定的 "js:" 前缀（如 "js:mod.js"）。
        // 虚拟机此前按字面路径读取，导致把 "js:mod.js" 当成文件名并抛宿主 FileNotFoundException。
        var scriptPath = dllName.StartsWith("js:", StringComparison.OrdinalIgnoreCase)
            ? dllName["js:".Length..]
            : dllName;

        // 与解释器 JavaScriptProvider 一致：绝对路径直接用，相对路径依次按工作目录、
        // 发起编译的源文件目录、进程目录解析。
        var fullPath = ResolveScriptPath(scriptPath);
        if (fullPath is null)
        {
            throw new InvalidOperationError(new SourcePosition(), $"JavaScript 脚本文件不存在：{scriptPath}");
        }

        string scriptContent = File.ReadAllText(fullPath);

        var engine = new Engine();
        engine.Execute(scriptContent);

        var jsArgs = args.Select(a => Jint.Native.JsValue.FromObject(engine, a)).ToArray();
        var result = engine.Invoke(funcName, Array.ConvertAll(jsArgs, static v => (object?)v));

        return result.ToObject();
    }

    /// <summary>
    /// 调用原生 DLL 函数
    /// </summary>
    private object? InvokeNativeDll(object?[] args)
    {
        // 解析函数签名
        var (paramTypes, returnType) = ParseSignature(signatureStr);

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

        // 创建委托（如果尚未创建）
        if (_cachedDelegate == null)
        {
            var delegateType = CreateDelegateType(paramTypes, returnType);
            _cachedDelegate = Marshal.GetDelegateForFunctionPointer(_cachedFuncPtr, delegateType);
        }

        // 转换参数类型
        var convertedArgs = ConvertArguments(args, paramTypes);

        // 调用委托
        var result = _cachedDelegate.DynamicInvoke(convertedArgs);
        return result;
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
    /// 创建委托类型（使用动态程序集，避免泛型类型）
    /// </summary>
    private Type CreateDelegateType(Type[] paramTypes, Type returnType)
    {
        // 动态创建委托类型
        var assemblyName = new AssemblyName($"ExternDelegate_{Guid.NewGuid():N}");
        var assemblyBuilder = System.Reflection.Emit.AssemblyBuilder.DefineDynamicAssembly(
            assemblyName,
            System.Reflection.Emit.AssemblyBuilderAccess.Run);
        var moduleBuilder = assemblyBuilder.DefineDynamicModule("ExternModule");
        var typeBuilder = moduleBuilder.DefineType(
            $"ExternDelegate_{funcName}",
            TypeAttributes.Public | TypeAttributes.Sealed,
            typeof(MulticastDelegate));

        // 添加 UnmanagedFunctionPointer 特性
        var callingConv = callingConvention switch
        {
            CallingConventionType.Cdecl => CallingConvention.Cdecl,
            CallingConventionType.StdCall => CallingConvention.StdCall,
            CallingConventionType.WinApi => CallingConvention.Winapi,
            _ => CallingConvention.Cdecl
        };

        var unmanagedAttr = new System.Reflection.Emit.CustomAttributeBuilder(
            typeof(UnmanagedFunctionPointerAttribute)
                .GetConstructor([typeof(CallingConvention)])!,
            [callingConv]);
        typeBuilder.SetCustomAttribute(unmanagedAttr);

        // 定义构造函数
        var ctorBuilder = typeBuilder.DefineConstructor(
            MethodAttributes.RTSpecialName |
            MethodAttributes.HideBySig |
            MethodAttributes.Public,
            CallingConventions.Standard,
            [typeof(object), typeof(IntPtr)]);
        ctorBuilder.SetImplementationFlags(
            // ReSharper disable once BitwiseOperatorOnEnumWithoutFlags // BCL 反射 Emit 枚举常量组合用法
            MethodImplAttributes.Runtime |
            MethodImplAttributes.Managed);

        // 定义 Invoke 方法
        var invokeBuilder = typeBuilder.DefineMethod(
            "Invoke",
            MethodAttributes.Public |
            MethodAttributes.HideBySig |
            MethodAttributes.NewSlot |
            MethodAttributes.Virtual,
            returnType,
            paramTypes);
        invokeBuilder.SetImplementationFlags(
            // ReSharper disable once BitwiseOperatorOnEnumWithoutFlags // BCL 反射 Emit 枚举常量组合用法
            MethodImplAttributes.Runtime |
            MethodImplAttributes.Managed);

        return typeBuilder.CreateType();
    }

    /// <summary>
    /// 解析 JavaScript 脚本路径：绝对路径直接检查，相对路径按工作目录、源文件目录、进程目录依次尝试。
    /// </summary>
    private string? ResolveScriptPath(string scriptPath)
    {
        if (Path.IsPathRooted(scriptPath))
        {
            return File.Exists(scriptPath) ? scriptPath : null;
        }

        var candidateDirectories = new[]
        {
            Directory.GetCurrentDirectory(),
            scriptBaseDirectory,
            AppContext.BaseDirectory
        };

        foreach (var directory in candidateDirectories)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                continue;
            }

            var candidate = Path.Combine(directory, scriptPath);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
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
