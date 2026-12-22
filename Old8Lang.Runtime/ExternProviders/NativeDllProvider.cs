using System.Runtime.InteropServices;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.ExternProviders;

/// <summary>
/// C/C++ 原生 DLL 提供者（P/Invoke）
/// </summary>
public class NativeDllProvider : IExternProvider
{
    /// <summary>支持 IL 模式</summary>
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
            if (funcDecl.FunctionSignature is null)
            {
                throw new TypeError(default(SourcePosition),
                    $"extern 函数 {funcDecl.FunctionName} 必须指定函数签名（参数类型和返回类型）");
            }

            var signature = funcDecl.FunctionSignature.GetFuncValue();
            var parameterTypes = signature.Ids?
                .Select(parameter => ConvertOld8TypeToClrType(parameter.AssumptionType))
                .ToArray() ?? [];
            var returnType = ConvertOld8TypeToClrType(signature.Id?.AssumptionType);
            var parameterNames = signature.Ids?
                .Select((parameter, index) => string.IsNullOrEmpty(parameter.IdName)
                    ? $"arg{index}"
                    : parameter.IdName)
                .ToArray() ?? [];
            var nativeConvention = ToCallingConvention(callingConv);

            var pointer = new Lazy<IntPtr>(() => ResolvePointer(source, funcDecl.FunctionName),
                LazyThreadSafetyMode.ExecutionAndPublication);
            var funcValue = new NativeDelegateFuncLangValue(
                targetName,
                arguments => ExternNativeInvoker.Invoke(
                    pointer.Value, parameterTypes, returnType, nativeConvention, arguments, default),
                parameterNames);
            manager.AddClassAndFunc(funcValue);
        }
    }

    private static IntPtr ResolvePointer(string source, string functionName)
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

        try
        {
            return NativeLibrary.GetExport(libHandle, functionName);
        }
        catch (EntryPointNotFoundException)
        {
            throw NativeExternBindingErrors.MissingSymbol(functionName);
        }
    }

    private static CallingConvention ToCallingConvention(CallingConventionType convention) =>
        convention switch
        {
            CallingConventionType.StdCall => CallingConvention.StdCall,
            CallingConventionType.WinApi => CallingConvention.Winapi,
            _ => CallingConvention.Cdecl
        };

    private static Type ConvertOld8TypeToClrType(string? old8Type)
    {
        return old8Type?.ToLowerInvariant() switch
        {
            "int" or "int32" => typeof(int),
            "long" or "int64" => typeof(long),
            "double" or "float" => typeof(double),
            "bool" => typeof(bool),
            "string" => typeof(string),
            "void" => typeof(void),
            "object" => typeof(object),
            "char" => typeof(char),
            "byte" => typeof(byte),
            "sbyte" => typeof(sbyte),
            "short" => typeof(short),
            "ushort" => typeof(ushort),
            "uint" => typeof(uint),
            "ulong" => typeof(ulong),
            "decimal" => typeof(decimal),
            null or "" => typeof(void),
            _ => throw new TypeError(default(SourcePosition), $"不支持的 extern 类型: {old8Type}")
        };
    }
}
