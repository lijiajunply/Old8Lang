using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.InteropServices;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.Interpreter;

namespace Old8Lang.ExternProviders;

/// <summary>
/// C/C++ 原生 DLL 提供者（P/Invoke）
/// </summary>
public class NativeDllProvider : IExternProvider
{
    /// <summary>
    /// 支持 IL 模式
    /// </summary>
    public bool SupportsCompilation => true;

    /// <summary>
    /// 解释模式：登记原生 DLL 函数；符号解析推迟到首次调用（与其他两种模式一致）。
    /// </summary>
    public void LoadFunctions(
        string source,
        List<ExternFunctionDeclaration> functions,
        CallingConventionType defaultCallingConvention,
        VariateManager manager)
    {
        foreach (var funcDecl in functions)
        {
            var callingConv = funcDecl.CallingConvention != CallingConventionType.Cdecl
                ? funcDecl.CallingConvention
                : defaultCallingConvention;

            var targetName = funcDecl.Alias ?? funcDecl.FunctionName;

            // 签名本身是声明期可判定的错误，仍在导入阶段校验并建好委托类型；
            // 只把「打开库、查符号」推迟到首次调用（与 IL、VM 的解析时点一致）。
            var delegateType = CreateDelegateType(funcDecl, callingConv);

            // 导入阶段只登记函数，不打开库、不查符号：缺库/缺符号统一在首次调用时
            // 报 IO_ERROR / METHOD_NOT_FOUND_ERROR，与 IL、VM 的解析时点一致。
            var funcValue = new NativeDelegateFuncLangValue(
                targetName,
                () => ResolveNativeDelegate(source, funcDecl, delegateType));
            manager.AddClassAndFunc(funcValue);
        }
    }

    /// <summary>
    /// 首次调用时解析库与符号并创建 P/Invoke 委托。
    /// </summary>
    private Delegate ResolveNativeDelegate(
        string source,
        ExternFunctionDeclaration funcDecl,
        Type delegateType)
    {
        IntPtr libHandle;
        try
        {
            libHandle = NativeLibrary.Load(source);
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            throw NativeExternBindingErrors.LibraryLoadFailure(source, ex.Message);
        }

        IntPtr funcPtr;
        try
        {
            funcPtr = NativeLibrary.GetExport(libHandle, funcDecl.FunctionName);
        }
        catch (EntryPointNotFoundException)
        {
            throw NativeExternBindingErrors.MissingSymbol(funcDecl.FunctionName);
        }

        return Marshal.GetDelegateForFunctionPointer(funcPtr, delegateType);
    }

    /// <summary>
    /// IL 模式：生成 P/Invoke IL 代码
    /// </summary>
    public void GenerateIL(
        string source,
        List<ExternFunctionDeclaration> functions,
        CallingConventionType defaultCallingConvention,
        ILGenerator ilGenerator,
        LocalManager localManager)
    {
        foreach (var funcDecl in functions)
        {
            var callingConv = funcDecl.CallingConvention != CallingConventionType.Cdecl
                ? funcDecl.CallingConvention
                : defaultCallingConvention;

            var targetName = funcDecl.Alias ?? funcDecl.FunctionName;

            // 创建 P/Invoke 方法
            var pinvokeMethod = CreatePInvokeMethod(source, funcDecl, callingConv);

            // 构建参数类型签名（与 FunctionCallExpression 中的格式一致）
            var signature = funcDecl.FunctionSignature?.GetFuncValue();
            var paramTypes = signature?.Ids?
                .Select(p => ConvertOld8TypeToCSharpType(p.AssumptionType))
                .ToArray() ?? [];
            var paramTypeNames = string.Join("_", paramTypes.Select(t => t.Name));
            var delegateKey = $"{targetName}${paramTypeNames}";

            // 注册到局部变量管理器（使用带参数类型签名的键）
            localManager.DelegateVar.Add(delegateKey, pinvokeMethod);

            // 同时注册不带签名的键（用于泛型查找）
            localManager.DelegateVar.TryAdd(targetName, pinvokeMethod);
        }
    }

    /// <summary>
    /// 创建委托类型用于 P/Invoke
    /// </summary>
    private Type CreateDelegateType(ExternFunctionDeclaration funcDecl, CallingConventionType callingConv)
    {
        if (funcDecl.FunctionSignature is null)
        {
            throw new TypeError(default(SourcePosition), $"extern 函数 {funcDecl.FunctionName} 必须指定函数签名（参数类型和返回类型）");
        }

        var signature = funcDecl.FunctionSignature.GetFuncValue();
        var paramTypes = signature.Ids?
            .Select(p => ConvertOld8TypeToCSharpType(p.AssumptionType))
            .ToArray() ?? [];

        var returnType = ConvertOld8TypeToCSharpType(signature.Id?.AssumptionType);

        // 动态创建委托类型
        var assemblyName = new AssemblyName($"ExternDelegate_{Guid.NewGuid():N}");
        var assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(
            assemblyName,
            AssemblyBuilderAccess.Run);
        var moduleBuilder = assemblyBuilder.DefineDynamicModule("ExternModule");
        var typeBuilder = moduleBuilder.DefineType(
            $"ExternDelegate_{funcDecl.FunctionName}",
            TypeAttributes.Public | TypeAttributes.Sealed,
            typeof(MulticastDelegate));

        // 添加 UnmanagedFunctionPointer 特性
        var unmanagedAttr = new CustomAttributeBuilder(
            typeof(UnmanagedFunctionPointerAttribute).GetConstructor([typeof(CallingConvention)])!,
            [ConvertCallingConvention(callingConv)]);
        typeBuilder.SetCustomAttribute(unmanagedAttr);

        // 定义构造函数
        var ctorBuilder = typeBuilder.DefineConstructor(
            MethodAttributes.RTSpecialName | MethodAttributes.HideBySig | MethodAttributes.Public,
            CallingConventions.Standard,
            [typeof(object), typeof(IntPtr)]);
        // ReSharper disable once BitwiseOperatorOnEnumWithoutFlags // BCL 反射 Emit 枚举常量组合用法
        ctorBuilder.SetImplementationFlags(MethodImplAttributes.Runtime | MethodImplAttributes.Managed);

        // 定义 Invoke 方法
        var invokeBuilder = typeBuilder.DefineMethod(
            "Invoke",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.Virtual,
            returnType,
            paramTypes);
        // ReSharper disable once BitwiseOperatorOnEnumWithoutFlags // BCL 反射 Emit 枚举常量组合用法
        invokeBuilder.SetImplementationFlags(MethodImplAttributes.Runtime | MethodImplAttributes.Managed);

        return typeBuilder.CreateType();
    }

    /// <summary>
    /// 创建 P/Invoke 方法信息
    /// </summary>
    private MethodInfo CreatePInvokeMethod(string dllName, ExternFunctionDeclaration funcDecl, CallingConventionType callingConv)
    {
        if (funcDecl.FunctionSignature is null)
        {
            throw new TypeError(default(SourcePosition), $"extern 函数 {funcDecl.FunctionName} 必须指定函数签名（参数类型和返回类型）");
        }

        var signature = funcDecl.FunctionSignature.GetFuncValue();
        var paramTypes = signature.Ids?
            .Select(p => ConvertOld8TypeToCSharpType(p.AssumptionType))
            .ToArray() ?? [];

        var returnType = ConvertOld8TypeToCSharpType(signature.Id?.AssumptionType);

        // 动态创建类型和方法
        var assemblyName = new AssemblyName($"ExternPInvoke_{Guid.NewGuid():N}");
        var assemblyBuilder = AssemblyBuilder.DefineDynamicAssembly(
            assemblyName,
            AssemblyBuilderAccess.Run);
        var moduleBuilder = assemblyBuilder.DefineDynamicModule("ExternPInvokeModule");
        var typeBuilder = moduleBuilder.DefineType(
            $"ExternPInvoke_{funcDecl.FunctionName}",
            TypeAttributes.Public);

        // 定义 P/Invoke 方法
        var methodBuilder = typeBuilder.DefinePInvokeMethod(
            funcDecl.FunctionName,
            dllName,
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.PinvokeImpl,
            CallingConventions.Standard,
            returnType,
            paramTypes,
            ConvertCallingConvention(callingConv),
            CharSet.Auto);
        methodBuilder.SetImplementationFlags(
            // ReSharper disable once BitwiseOperatorOnEnumWithoutFlags // BCL 反射 Emit 枚举常量组合用法
            methodBuilder.GetMethodImplementationFlags() | MethodImplAttributes.PreserveSig);

        // 生成同签名的托管包装方法：CLR 在首次调用 P/Invoke 时才解析原生符号，
        // 包装用 try/catch 把解析失败翻译成语言错误（缺符号 METHOD_NOT_FOUND_ERROR、
        // 缺库 IO_ERROR），使 IL 的解析时点与错误码和解释器、VM 一致。
        var wrapperName = $"__extern_{funcDecl.FunctionName}";
        var wrapperBuilder = typeBuilder.DefineMethod(
            wrapperName,
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            returnType,
            paramTypes);
        EmitCallWithBindingDiagnostics(
            wrapperBuilder.GetILGenerator(),
            methodBuilder,
            dllName,
            funcDecl.FunctionName,
            returnType,
            paramTypes);

        var type = typeBuilder.CreateType();
        return type.GetMethod(wrapperName)!;
    }

    /// <summary>
    /// 生成 <c>try { return pinvoke(args); } catch (Exception ex) { throw Translate(...); }</c>。
    /// </summary>
    private static void EmitCallWithBindingDiagnostics(
        ILGenerator ilGenerator,
        MethodBuilder pinvokeMethod,
        string dllName,
        string functionName,
        Type returnType,
        Type[] paramTypes)
    {
        var translateMethod = typeof(NativeExternBindingErrors).GetMethod(
            nameof(NativeExternBindingErrors.Translate))!;

        LocalBuilder? resultLocal = returnType == typeof(void)
            ? null
            : ilGenerator.DeclareLocal(returnType);

        var endOfTry = ilGenerator.BeginExceptionBlock();

        for (var i = 0; i < paramTypes.Length; i++)
        {
            ilGenerator.Emit(OpCodes.Ldarg, i);
        }

        ilGenerator.Emit(OpCodes.Call, pinvokeMethod);

        if (resultLocal is not null)
        {
            ilGenerator.Emit(OpCodes.Stloc, resultLocal);
        }

        ilGenerator.Emit(OpCodes.Leave, endOfTry);

        ilGenerator.BeginCatchBlock(typeof(Exception));
        // 栈顶是捕获到的宿主异常；Translate(Exception, string, string) 只改绑定时失败，
        // 其他异常原样返回再由 throw 上抛，保持原生调用本身的异常语义。
        ilGenerator.Emit(OpCodes.Ldstr, dllName);
        ilGenerator.Emit(OpCodes.Ldstr, functionName);
        ilGenerator.Emit(OpCodes.Call, translateMethod);
        ilGenerator.Emit(OpCodes.Throw);

        ilGenerator.EndExceptionBlock();

        if (resultLocal is not null)
        {
            ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
        }

        ilGenerator.Emit(OpCodes.Ret);
    }

    /// <summary>
    /// 将 Old8Lang 类型转换为 C# 类型
    /// </summary>
    private Type ConvertOld8TypeToCSharpType(string? old8Type)
    {
        return old8Type?.ToLowerInvariant() switch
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
            null => typeof(void),
            _ => throw new TypeError(default(SourcePosition), $"不支持的 extern 类型: {old8Type}")
        };
    }

    /// <summary>
    /// 转换调用约定枚举
    /// </summary>
    private CallingConvention ConvertCallingConvention(CallingConventionType type)
    {
        return type switch
        {
            CallingConventionType.Cdecl => CallingConvention.Cdecl,
            CallingConventionType.StdCall => CallingConvention.StdCall,
            CallingConventionType.WinApi => CallingConvention.Winapi,
            _ => CallingConvention.Cdecl
        };
    }
}
