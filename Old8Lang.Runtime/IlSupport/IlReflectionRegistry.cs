using System.Runtime.CompilerServices;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Interpreter;
using Old8Lang.LangParser;
using BytecodeClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;
using Old8Lang.Runtime.Contracts;

namespace Old8Lang.Runtime.IlSupport;

/// <summary>Roslyn 转译生成类的反射元数据登记表（按 IRuntimeContext 隔离，避免并行用例串扰）。</summary>
public static class IlReflectionRegistry
{
    private static readonly ConditionalWeakTable<IRuntimeContext, Dictionary<string, BytecodeClassMetadata>> Tables = new();
    private static readonly ConditionalWeakTable<IRuntimeContext, Dictionary<string, Func<IlCallArguments, object?>>> Factories = new();

    private sealed class RegistrationOwner
    {
        public object? Module;
        public readonly HashSet<string> Parts = new(StringComparer.Ordinal);
    }

    private static readonly ConditionalWeakTable<IRuntimeContext, RegistrationOwner> Owners = new();

    /// <summary>
    /// 同一模块实例重复执行时元数据不变，只需登记一次；其间有其他模块登记过则重新登记。
    /// 登记表本就经工厂委托持有模块实例，这里不改变其生命周期。
    /// </summary>
    public static bool BeginRegistration(IRuntimeContext? manager, object module, string part)
    {
        if (manager is null) return false;
        var owner = Owners.GetOrCreateValue(manager);
        lock (owner)
        {
            if (!ReferenceEquals(owner.Module, module))
            {
                owner.Module = module;
                owner.Parts.Clear();
            }

            return owner.Parts.Add(part);
        }
    }

    public static void RegisterClass(
        IRuntimeContext? manager,
        string name,
        string? parentName,
        bool isInterface,
        bool isAbstract,
        bool isMixin,
        string[] interfaces,
        string[] mixins,
        string[] fields,
        string[] staticFields,
        string[] methods,
        string[] staticMethods)
    {
        if (manager is null)
        {
            return;
        }

        var table = Tables.GetValue(manager, static _ => new Dictionary<string, BytecodeClassMetadata>(StringComparer.Ordinal));
        var metadata = new BytecodeClassMetadata
        {
            Name = name,
            BaseClassName = string.IsNullOrEmpty(parentName) ? null : parentName,
            IsInterface = isInterface,
            IsAbstract = isAbstract,
            IsMixin = isMixin,
            InterfaceNames = [.. interfaces],
            ImplementsInterfaces = [.. interfaces],
            Mixins = [.. mixins]
        };
        foreach (var field in fields)
        {
            var parsed = ParseField(field, isStatic: false);
            if (parsed is not null) metadata.Fields.Add(parsed);
        }

        foreach (var field in staticFields)
        {
            var parsed = ParseField(field, isStatic: true);
            if (parsed is not null) metadata.StaticFields.Add(parsed);
        }

        foreach (var method in methods)
        {
            var parsed = ParseMethod(method, isStatic: false);
            if (parsed is not null) metadata.Methods.Add(parsed);
        }

        foreach (var method in staticMethods)
        {
            var parsed = ParseMethod(method, isStatic: true);
            if (parsed is not null) metadata.StaticMethods.Add(parsed);
        }

        lock (table)
        {
            table[name] = metadata;
        }
    }

    public static void RegisterFactory(IRuntimeContext? manager, string name, Func<IlCallArguments, object?> factory)
    {
        if (manager is null) return;
        var table = Factories.GetValue(manager,
            static _ => new Dictionary<string, Func<IlCallArguments, object?>>(StringComparer.Ordinal));
        lock (table)
        {
            table[name] = factory;
        }
    }

    public static bool TryCreateInstance(IRuntimeContext? manager, string name, object?[] positional,
        KeyValuePair<string, object?>[] named, out object? result)
    {
        result = null;
        if (manager is null || !Factories.TryGetValue(manager, out var table))
        {
            return false;
        }

        Func<IlCallArguments, object?>? factory;
        lock (table)
        {
            if (!table.TryGetValue(name, out factory)) return false;
        }

        result = factory(new IlCallArguments(positional, named));
        return true;
    }

    public static BytecodeClassMetadata? TryGet(IRuntimeContext? manager, string name)
    {
        if (manager is null || string.IsNullOrEmpty(name))
        {
            return null;
        }

        if (!Tables.TryGetValue(manager, out var table)) return null;
        lock (table)
        {
            return table.TryGetValue(name, out var metadata) ? metadata : null;
        }
    }

    public static bool Contains(IRuntimeContext? manager, string name) => TryGet(manager, name) is not null;

    public static Old8Lang.AST.Expression.AnyValues.ClassMetadata? TryGetAstMetadata(
        IRuntimeContext? manager, string? name)
    {
        var registered = TryGet(manager, name ?? string.Empty);
        if (registered is null) return null;
        var metadata = new Old8Lang.AST.Expression.AnyValues.ClassMetadata(
            registered.Name,
            registered.BaseClassName,
            [.. registered.InterfaceNames],
            [.. registered.Mixins],
            registered.IsInterface,
            registered.IsAbstract,
            registered.IsMixin,
            registered.IsRecord,
            isUnion: registered.IsUnion);
        foreach (var field in registered.Fields.Concat(registered.StaticFields))
        {
            var modifiers = new HashSet<AccessModifierType>();
            if (field.AccessModifier != AccessModifier.Public) modifiers.Add(AccessModifierType.Private);
            metadata.FieldTable.AddField(new FieldDefinition(
                field.Name,
                new NullLangValue(),
                modifiers,
                field.IsStatic,
                registered.Name,
                field.TypeName));
        }

        foreach (var method in registered.Methods.Concat(registered.StaticMethods))
        {
            var function = method.Function;
            var parameters = new List<LangId>();
            for (var index = 0; index < function.Parameters.Count; index++)
            {
                var type = index < function.ParameterTypes.Count ? function.ParameterTypes[index] : "object";
                parameters.Add(new LangId(function.Parameters[index], type, null, false, default));
            }

            var implementation = new FuncLangValue(
                new LangId(method.Name),
                parameters,
                new BlockStatement([]));
            var modifiers = new HashSet<AccessModifierType>();
            if (method.AccessModifier != AccessModifier.Public) modifiers.Add(AccessModifierType.Private);
            metadata.MethodTable.AddMethod(new LangMethodInfo(
                method.Name,
                implementation,
                modifiers,
                method.IsStatic,
                method.IsVirtual,
                method.IsAbstract,
                registered.Name));
        }

        return metadata;
    }

    public static IEnumerable<string> GetTypeNames(IRuntimeContext? manager)
    {
        if (manager is null || !Tables.TryGetValue(manager, out var table))
        {
            return [];
        }

        lock (table)
        {
            return [.. table.Keys];
        }
    }

    private static FieldMetadata? ParseField(string descriptor, bool isStatic)
    {
        var parts = descriptor.Split('\u001f');
        if (parts.Length < 5) return null;
        return new FieldMetadata
        {
            Name = parts[0],
            TypeName = string.IsNullOrEmpty(parts[1]) ? null : parts[1],
            IsStatic = parts[2] == "1" || isStatic,
            AccessModifier = parts[3] == "1" ? AccessModifier.Public : AccessModifier.Private,
            IsDefaultNull = parts[4] == "1"
        };
    }

    private static MethodMetadata? ParseMethod(string descriptor, bool isStatic)
    {
        var parts = descriptor.Split('\u001f');
        if (parts.Length < 7) return null;
        var parameterCount = int.TryParse(parts[4], out var parsedCount) ? parsedCount : 0;
        return new MethodMetadata
        {
            Name = parts[0],
            IsStatic = parts[1] == "1" || isStatic,
            AccessModifier = parts[2] == "1" ? AccessModifier.Public : AccessModifier.Private,
            IsAbstract = parts[3] == "1",
            IsVirtual = parts[5] == "1",
            Function = new FunctionMetadata
            {
                Name = parts[0],
                Parameters = [.. Enumerable.Repeat("", parameterCount)],
                ParameterTypes = [.. Enumerable.Repeat("object", parameterCount)],
                DefaultValues = [.. Enumerable.Repeat<object?>(null, parameterCount)],
                ReturnType = parts[6]
            }
        };
    }
}
