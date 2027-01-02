using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.ExternProviders;
using Old8Lang.Runtime;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private sealed record ManagedExternBinding(
        string AssemblyName,
        string TypeName,
        string MethodName,
        string[] ParameterTypeNames);

    private sealed record NativeExternBinding(
        string DllName,
        string FunctionName,
        string CallingConvention,
        string[] ParameterTypeNames,
        string ReturnTypeName);

    private readonly Dictionary<string, ManagedExternBinding> _managedExternFunctions = new(StringComparer.Ordinal);
    private readonly Dictionary<string, NativeExternBinding> _nativeExternFunctions = new(StringComparer.Ordinal);

    private void InitializeExterns()
    {
        _managedExternFunctions.Clear();
        _nativeExternFunctions.Clear();
        foreach (var statement in _program.ImportStatements.Concat(_program.OtherStatements))
        {
            switch (statement)
            {
                case NativeStatement native:
                    RegisterNativeStatement(native);
                    break;
                case ExternStatement externStatement:
                    RegisterExternStatement(externStatement);
                    break;
            }
        }
    }

    private void RegisterNativeStatement(NativeStatement node)
    {
        var assembly = ResolveNativeAssembly(node);
        if (!string.IsNullOrEmpty(node.Name))
        {
            throw Unsupported("R4 转译器暂不支持原生类导入", node.Position);
        }

        var type = FindNativeType(assembly, node);
        if (!string.IsNullOrEmpty(node.MethodName))
        {
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(method => string.Equals(method.Name, node.MethodName, StringComparison.Ordinal))
                .ToArray();
            if (methods.Length == 0)
            {
                throw new InvalidOperationError(node.Position,
                    $"找不到方法 {node.MethodName} 在 {node.ClassName} 类中");
            }

            var localName = string.IsNullOrEmpty(node.NativeName) ? node.MethodName : node.NativeName!;
            RegisterManagedBinding(localName, assembly, type, methods[0], emptySignature: methods.Length > 1);
            return;
        }

        if (node.ImportAll)
        {
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(method => method.DeclaringType != typeof(object))
                .ToArray();
            if (methods.Length == 0)
            {
                throw new InvalidOperationError(node.Position, $"类 {node.ClassName} 中没有找到公共静态方法");
            }

            foreach (var method in methods)
            {
                RegisterManagedBinding(method.Name, assembly, type, method, emptySignature: true);
            }

            return;
        }

        if (node.MethodList is { Count: > 0 })
        {
            foreach (var methodName in node.MethodList)
            {
                var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .Where(method => string.Equals(method.Name, methodName, StringComparison.Ordinal))
                    .ToArray();
                if (methods.Length == 0)
                {
                    throw new InvalidOperationError(node.Position,
                        $"找不到方法 {methodName} 在 {node.ClassName} 类中");
                }

                foreach (var method in methods)
                {
                    RegisterManagedBinding(methodName, assembly, type, method, emptySignature: methods.Length > 1);
                }
            }
        }
    }

    private Assembly ResolveNativeAssembly(NativeStatement node)
    {
        var simpleName = node.DllName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            ? node.DllName[..^4]
            : node.DllName;
        var loaded = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly =>
            string.Equals(assembly.GetName().Name, simpleName, StringComparison.OrdinalIgnoreCase));
        if (loaded is not null) return loaded;
        try
        {
            var path = DllPathResolver.ResolveDllPath(node.DllName, null, _sourcePath, _standardLibraries);
            return Assembly.LoadFrom(path);
        }
        catch (Exception exception) when (exception is FileNotFoundException or IOException or BadImageFormatException
                                              or ArgumentException or NotSupportedException)
        {
            throw new ImportError(node.Position, node.DllName,
                $"IL 模式：导入原生库失败：无法加载程序集 '{node.DllName}'：{exception.Message}");
        }
    }

    private Type FindNativeType(Assembly assembly, NativeStatement node)
    {
        var type = assembly.GetType($"{node.DllName}.{node.ClassName}")
                   ?? assembly.GetType(node.ClassName);
        if (type is null)
        {
            try
            {
                type = assembly.GetTypes().FirstOrDefault(candidate =>
                    string.Equals(candidate.Name, node.ClassName, StringComparison.Ordinal) ||
                    string.Equals(candidate.FullName, node.ClassName, StringComparison.Ordinal));
            }
            catch (ReflectionTypeLoadException exception)
            {
                type = exception.Types.FirstOrDefault(candidate =>
                    candidate is not null &&
                    string.Equals(candidate.Name, node.ClassName, StringComparison.Ordinal));
            }
        }

        return type ?? throw new TypeError(node.Position, $"在程序集 '{node.DllName}' 中找不到类型 '{node.ClassName}'");
    }

    private void RegisterManagedBinding(string localName, Assembly assembly, Type type, MethodInfo method,
        bool emptySignature)
    {
        var parameterTypeNames = emptySignature
            ? []
            : method.GetParameters().Select(parameter => parameter.ParameterType.FullName ?? parameter.ParameterType.Name)
                .ToArray();
        _managedExternFunctions[localName] = new ManagedExternBinding(
            assembly.GetName().Name ?? assembly.FullName ?? "",
            type.FullName ?? type.Name,
            method.Name,
            parameterTypeNames);
    }

    private void RegisterExternStatement(ExternStatement node)
    {
        // IL 只支持静态可绑定的原生/C# DLL；动态脚本类 extern 统一按原有错误契约拒绝。
        if (node.ExternType is not (ExternType.CSharpDll or ExternType.NativeDll))
        {
            throw new InvalidOperationError(node.Position,
                $"{node.ExternType} 类型的 extern 函数不支持 IL 模式，仅支持解释模式执行。");
        }

        if (node.ExternType == ExternType.CSharpDll)
        {
            RegisterCSharpExternStatement(node);
            return;
        }

        if (node.ExternType == ExternType.NativeDll)
        {
            RegisterNativeExternStatement(node);
            return;
        }

        throw Unsupported($"R4 转译器暂不支持 extern 类型 {node.ExternType}", node.Position);
    }

    private void RegisterCSharpExternStatement(ExternStatement node)
    {
        var (assemblyName, className) = CSharpDllProvider.ParseSource(node.DllName);
        Assembly assembly;
        try
        {
            assembly = AssemblyTypeCache.GetOrLoadAssembly(assemblyName);
        }
        catch (Exception exception) when (exception is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            throw new ImportError(node.Position, assemblyName, $"无法加载 C# 程序集 '{assemblyName}': {exception.Message}");
        }

        var type = AssemblyTypeCache.FindType(assembly, className)
                   ?? throw new InvalidOperationError(node.Position,
                       $"在程序集 '{assemblyName}' 中找不到类型 '{className}'");
        foreach (var function in node.Functions)
        {
            var signature = function.FunctionSignature?.GetFuncValue();
            var parameterTypes = signature?.Ids?
                .Select(parameter => ConvertOld8TypeToClrType(parameter.AssumptionType, node.Position))
                .ToArray() ?? [];
            MethodInfo? method = null;
            if (parameterTypes.Length > 0)
            {
                method = type.GetMethod(function.FunctionName,
                    BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance,
                    null, parameterTypes, null);
            }

            method ??= type.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance)
                .FirstOrDefault(candidate => string.Equals(candidate.Name, function.FunctionName, StringComparison.Ordinal)
                                             && candidate.GetParameters().Length == parameterTypes.Length);
            if (method is null)
            {
                throw new InvalidOperationError(node.Position,
                    $"在类型 '{className}' 中找不到方法 '{function.FunctionName}'");
            }

            var localName = function.Alias ?? function.FunctionName;
            _managedExternFunctions[localName] = new ManagedExternBinding(
                assemblyName,
                type.FullName ?? type.Name,
                method.Name,
                [.. method.GetParameters().Select(parameter =>
                    parameter.ParameterType.FullName ?? parameter.ParameterType.Name)]);
        }
    }

    private void RegisterNativeExternStatement(ExternStatement node)
    {
        foreach (var function in node.Functions)
        {
            var signature = function.FunctionSignature?.GetFuncValue()
                            ?? throw new TypeError(node.Position,
                                $"extern 函数 {function.FunctionName} 必须指定函数签名（参数类型和返回类型）");
            var parameterTypeNames = signature.Ids?
                .Select(parameter => ConvertOld8TypeToClrType(parameter.AssumptionType, node.Position).FullName!)
                .ToArray() ?? [];
            var returnType = ConvertOld8TypeToClrType(signature.Id?.AssumptionType, node.Position);
            var callingConvention = function.CallingConvention != CallingConventionType.Cdecl
                ? function.CallingConvention
                : node.DefaultCallingConvention;
            var localName = function.Alias ?? function.FunctionName;
            _nativeExternFunctions[localName] = new NativeExternBinding(
                node.DllName,
                function.FunctionName,
                callingConvention.ToString(),
                parameterTypeNames,
                returnType.FullName ?? returnType.Name);
        }
    }

    private static Type ConvertOld8TypeToClrType(string? old8Type, SourcePosition position)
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
            _ => throw new TypeError(position, $"不支持的 extern 类型: {old8Type}")
        };
    }

    private static string EmitStringArray(string[] values)
    {
        if (values.Length == 0) return "global::System.Array.Empty<string>()";
        return "new string[] { " + string.Join(", ", values.Select(CSharpLiteralEncoder.String)) + " }";
    }
}
