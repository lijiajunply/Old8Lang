using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>
/// Roslyn 转译后端标准库模块调用桥：通过宿主注册的标准库目录加载原生 C# 静态成员并调用，
/// 不执行用户 AST。用于 import "Math" / import "Csv" 等标准库导入。
/// </summary>
public static class IlStandardLibraryIntrinsics
{
    private static readonly ConditionalWeakTable<VariateManager, Dictionary<string, UnifiedModule>> ModuleCache = new();

    public static object? Invoke(
        VariateManager manager,
        string libraryName,
        string memberName,
        object?[] positional,
        KeyValuePair<string, object?>[] named,
        SourcePosition position)
    {
        var symbol = ResolveSymbol(manager, libraryName, memberName, position);
        if (symbol is FuncLangValue function)
        {
            var positionalExpressions = positional
                .Select(value => (LangExpression)new BridgedArgumentExpression(IlValueBridge.Wrap(value)))
                .ToList();
            var namedArguments = named
                .Select(argument => new NamedArgument(argument.Key,
                    new BridgedArgumentExpression(IlValueBridge.Wrap(argument.Value)), position))
                .ToList();
            var result = function.Run(manager, positionalExpressions, namedArguments, position);
            return IlDynamicIntrinsics.UnwrapResult(result);
        }

        if (symbol is NativeAnyLangValue nativeValue)
        {
            if (nativeValue.GetNativeObject() is null &&
                (string.Equals(memberName, nativeValue.ClassName, StringComparison.Ordinal) ||
                 string.Equals(memberName, nativeValue.RegisterName, StringComparison.Ordinal)))
            {
                var holder = nativeValue.CreateInstanceHolder();
                holder.New(positional, position);
                return holder.GetNativeObject();
            }

            return InvokeNativeMember(symbol, memberName, positional, named, manager, position);
        }

        if (symbol is NativeStaticAny)
        {
            return InvokeNativeMember(symbol, memberName, positional, named, manager, position);
        }

        if (positional.Length == 0 && named.Length == 0)
        {
            return ConvertValue(symbol);
        }

        throw new AttributeError(position, memberName, libraryName, isMethod: true);
    }

    internal static object? InvokeNativeMember(
        LangValueType receiver,
        string memberName,
        object?[] positional,
        KeyValuePair<string, object?>[] named,
        VariateManager manager,
        SourcePosition position)
    {
        var arguments = positional
            .Select(value => (LangExpression)new BridgedArgumentExpression(IlValueBridge.Wrap(value)))
            .ToList();
        var namedArguments = named
            .Select(argument => new NamedArgument(argument.Key,
                new BridgedArgumentExpression(IlValueBridge.Wrap(argument.Value)), position))
            .ToList();
        var instance = new Instance(new LangId(memberName, position: position), arguments, namedArguments, position);
        var result = receiver.Dot(instance, manager);
        return IlDynamicIntrinsics.UnwrapResult(result);
    }

    public static object? GetMember(VariateManager manager, string libraryName, string memberName,
        SourcePosition position)
    {
        var symbol = ResolveSymbol(manager, libraryName, memberName, position);
        return ConvertValue(symbol);
    }

    private static LangValueType ResolveSymbol(VariateManager manager, string libraryName, string memberName,
        SourcePosition position)
    {
        var modules = ModuleCache.GetValue(manager, _ => new Dictionary<string, UnifiedModule>(StringComparer.Ordinal));
        UnifiedModule module;
        lock (modules)
        {
            if (!modules.TryGetValue(libraryName, out module!))
            {
                var temporaryManager = new VariateManager
                {
                    StandardLibraries = manager.StandardLibraries,
                    Interpreter = manager.Interpreter
                };
                if (!StandardLibraryLoader.TryLoadStandardLibrary(libraryName, temporaryManager, out var loaded) ||
                    loaded is not UnifiedModule unified)
                {
                    throw new ImportError(position, libraryName, $"标准库 '{libraryName}' 加载失败");
                }

                module = unified;
                modules[libraryName] = module;
            }
        }

        return module.GetSymbol(memberName)
               ?? throw new AttributeError(position, memberName, libraryName, isMethod: true);
    }

    private static object? ConvertValue(LangValueType value)
    {
        if (value is FuncLangValue or NativeStaticAny)
        {
            return value;
        }

        if (value is NativeAnyLangValue nativeValue)
        {
            return nativeValue.GetNativeObject() is null ? nativeValue : nativeValue.GetNativeObject();
        }

        return value is LangValueType langValue ? IlDynamicIntrinsics.UnwrapResult(langValue) : value;
    }
}
