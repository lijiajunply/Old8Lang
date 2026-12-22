using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Specialization;

/// <summary>兼容旧调用点的泛型方法推断结果。</summary>
public sealed record InferredGenericTypeArguments(
    Dictionary<string, Type> Types,
    Dictionary<string, string> SourceNames);

/// <summary>
/// Runtime 与 IL 编译器之间的最小泛型特化/标准库解析契约。
/// Runtime 内的 IL 类型推断只依赖本接口，具体 IL 发射实现由 Old8Lang.Compiler 在加载时注册。
/// </summary>
public interface ICompilerIlSpecializationProvider
{
    Type CreateGenericClassSpecialization(
        TypeTemplate typeTemplate,
        Dictionary<string, Type> typeArguments,
        LocalManager local);

    InferredGenericTypeArguments? InferTypeArgumentsDetailed(
        FuncLangValue funcValue,
        List<LangExpression> callArguments,
        LocalManager local);

    string BuildSpecializationKey(string funcName, IEnumerable<string> typeArgNames);

    MethodInfo CreateSpecialization(
        FuncLangValue funcValue,
        Dictionary<string, Type> typeArguments,
        LocalManager local,
        IReadOnlyDictionary<string, string>? sourceTypeNames = null);

    Type ResolveSpecializedReturnType(
        FuncLangValue funcValue,
        GenericTypeResolver resolver,
        LocalManager local);

    bool TryResolveStandardLibraryFunction(
        LangExpression? expression,
        LocalManager local,
        [NotNullWhen(true)] out object? function,
        [NotNullWhen(true)] out Instance? call);

    Type GetStandardLibraryFunctionReturnType(object function);

    bool TryResolveStandardLibrary(
        LangExpression? left,
        LangExpression? right,
        LocalManager local,
        [NotNullWhen(true)] out UnifiedModule? module,
        [NotNullWhen(true)] out Instance? call);

    Type GetStandardLibraryReturnType(UnifiedModule module, Instance call);

    bool TryResolveStandardLibraryStaticMember(
        LangExpression? left,
        LangExpression? right,
        LocalManager local,
        [NotNullWhen(true)] out NativeAnyLangValue? target,
        out string memberName);

    bool TryResolveStandardLibraryNativeClass(
        LangExpression? left,
        LocalManager local,
        [NotNullWhen(true)] out NativeAnyLangValue? nativeClass);
}

/// <summary>Runtime 侧特化服务入口：由组合根显式注册具体实现，Runtime 不反射加载任何后端程序集。</summary>
public static class CompilerIlSpecialization
{
    private static volatile ICompilerIlSpecializationProvider? _provider;

    public static bool IsRegistered => _provider is not null;

    public static void Register(ICompilerIlSpecializationProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        _provider = provider;
    }

    private static ICompilerIlSpecializationProvider Provider
    {
        get
        {
            if (_provider is not null) return _provider;

            throw new InvalidOperationException(
                "IL 编译器特化提供者尚未注册：请在组合根引用 Old8Lang.Compiler 并调用 CompilerBackend.Register()。");
        }
    }

    public static Type CreateGenericClassSpecialization(
        TypeTemplate typeTemplate,
        Dictionary<string, Type> typeArguments,
        LocalManager local) =>
        Provider.CreateGenericClassSpecialization(typeTemplate, typeArguments, local);

    public static InferredGenericTypeArguments? InferTypeArgumentsDetailed(
        FuncLangValue funcValue,
        List<LangExpression> callArguments,
        LocalManager local) =>
        Provider.InferTypeArgumentsDetailed(funcValue, callArguments, local);

    public static string BuildSpecializationKey(string funcName, IEnumerable<string> typeArgNames) =>
        Provider.BuildSpecializationKey(funcName, typeArgNames);

    public static MethodInfo CreateSpecialization(
        FuncLangValue funcValue,
        Dictionary<string, Type> typeArguments,
        LocalManager local,
        IReadOnlyDictionary<string, string>? sourceTypeNames = null) =>
        Provider.CreateSpecialization(funcValue, typeArguments, local, sourceTypeNames);

    public static Type ResolveSpecializedReturnType(
        FuncLangValue funcValue,
        GenericTypeResolver resolver,
        LocalManager local) =>
        Provider.ResolveSpecializedReturnType(funcValue, resolver, local);

    public static bool TryResolveStandardLibraryFunction(
        LangExpression? expression,
        LocalManager local,
        [NotNullWhen(true)] out object? function,
        [NotNullWhen(true)] out Instance? call) =>
        Provider.TryResolveStandardLibraryFunction(expression, local, out function, out call);

    public static Type GetStandardLibraryFunctionReturnType(object function) =>
        Provider.GetStandardLibraryFunctionReturnType(function);

    public static bool TryResolveStandardLibrary(
        LangExpression? left,
        LangExpression? right,
        LocalManager local,
        [NotNullWhen(true)] out UnifiedModule? module,
        [NotNullWhen(true)] out Instance? call) =>
        Provider.TryResolveStandardLibrary(left, right, local, out module, out call);

    public static Type GetStandardLibraryReturnType(UnifiedModule module, Instance call) =>
        Provider.GetStandardLibraryReturnType(module, call);

    public static bool TryResolveStandardLibraryStaticMember(
        LangExpression? left,
        LangExpression? right,
        LocalManager local,
        [NotNullWhen(true)] out NativeAnyLangValue? target,
        out string memberName) =>
        Provider.TryResolveStandardLibraryStaticMember(left, right, local, out target, out memberName);

    public static bool TryResolveStandardLibraryNativeClass(
        LangExpression? left,
        LocalManager local,
        [NotNullWhen(true)] out NativeAnyLangValue? nativeClass) =>
        Provider.TryResolveStandardLibraryNativeClass(left, local, out nativeClass);
}
