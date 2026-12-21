using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Specialization;

/// <summary>Old8Lang.Compiler 程序集加载时注册的特化/标准库解析实现。</summary>
internal sealed class CompilerIlSpecializationProvider : ICompilerIlSpecializationProvider
{
    public Type CreateGenericClassSpecialization(
        TypeTemplate typeTemplate,
        Dictionary<string, Type> typeArguments,
        LocalManager local) =>
        GenericClassSpecializer.CreateSpecialization(typeTemplate, typeArguments, local);

    public InferredGenericTypeArguments? InferTypeArgumentsDetailed(
        FuncLangValue funcValue,
        List<LangExpression> callArguments,
        LocalManager local) =>
        GenericMethodSpecializer.InferTypeArgumentsDetailed(funcValue, callArguments, local);

    public string BuildSpecializationKey(string funcName, IEnumerable<string> typeArgNames) =>
        GenericMethodSpecializer.BuildSpecializationKey(funcName, typeArgNames);

    public MethodInfo CreateSpecialization(
        FuncLangValue funcValue,
        Dictionary<string, Type> typeArguments,
        LocalManager local,
        IReadOnlyDictionary<string, string>? sourceTypeNames = null) =>
        GenericMethodSpecializer.CreateSpecialization(funcValue, typeArguments, local, sourceTypeNames);

    public Type ResolveSpecializedReturnType(
        FuncLangValue funcValue,
        GenericTypeResolver resolver,
        LocalManager local) =>
        GenericMethodSpecializer.ResolveSpecializedReturnType(funcValue, resolver, local);

    public bool TryResolveStandardLibraryFunction(
        LangExpression? expression,
        LocalManager local,
        [NotNullWhen(true)] out object? function,
        [NotNullWhen(true)] out Instance? call) =>
        StandardLibraryILHelper.TryResolveFunction(expression, local, out function, out call);

    public Type GetStandardLibraryFunctionReturnType(object function) =>
        StandardLibraryILHelper.GetFunctionReturnType(function);

    public bool TryResolveStandardLibrary(
        LangExpression? left,
        LangExpression? right,
        LocalManager local,
        [NotNullWhen(true)] out UnifiedModule? module,
        [NotNullWhen(true)] out Instance? call) =>
        StandardLibraryILHelper.TryResolve(left, right, local, out module, out call);

    public Type GetStandardLibraryReturnType(UnifiedModule module, Instance call) =>
        StandardLibraryILHelper.GetReturnType(module, call);

    public bool TryResolveStandardLibraryStaticMember(
        LangExpression? left,
        LangExpression? right,
        LocalManager local,
        [NotNullWhen(true)] out NativeAnyLangValue? target,
        out string memberName) =>
        StandardLibraryILHelper.TryResolveStaticMember(left, right, local, out target, out memberName);

    public bool TryResolveStandardLibraryNativeClass(
        LangExpression? left,
        LocalManager local,
        [NotNullWhen(true)] out NativeAnyLangValue? nativeClass) =>
        StandardLibraryILHelper.TryResolveNativeClass(left, local, out nativeClass);
}

#pragma warning disable CA2255
/// <summary>程序集加载即注册 Runtime 侧桥接实现。</summary>
internal static class CompilerIlSpecializationModuleInitializer
{
    [ModuleInitializer]
    internal static void Initialize() =>
        CompilerIlSpecialization.Register(new CompilerIlSpecializationProvider());
}
#pragma warning restore CA2255
