using System.Reflection;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.InstanceMethods.Core;

namespace Old8Lang.Bytecode.VM;

/// <summary>
/// 字段读写内联缓存（支持单态快速命中与最多 4 槽多态缓存）
/// </summary>
internal sealed class FieldAccessInlineCache
{
    internal const int MaxPolymorphicEntries = 4;

    internal sealed class Entry(
        ClassMetadata classMetadata,
        AccessModifier accessModifier,
        string? fieldTypeName,
        bool isStatic,
        long ownerId)
    {
        public readonly ClassMetadata Class = classMetadata;
        public readonly AccessModifier Access = accessModifier;
        public readonly string? FieldTypeName = fieldTypeName;
        public readonly bool IsStatic = isStatic;
        public readonly long OwnerId = ownerId;
        public readonly FunctionMetadata.FastParameterTypeKind FastTypeKind = ResolveFastTypeKind(fieldTypeName);
    }

    private Entry? _primary;
    private Entry[]? _extra;
    private int _extraCount;

    public Entry? Lookup(ClassMetadata classMetadata, long ownerId)
    {
        var primary = _primary;
        if (primary != null && ReferenceEquals(primary.Class, classMetadata) && primary.OwnerId == ownerId)
        {
            return primary;
        }

        var extra = _extra;
        if (extra != null)
        {
            int count = _extraCount;
            for (int i = 0; i < count; i++)
            {
                var e = extra[i];
                if (ReferenceEquals(e.Class, classMetadata) && e.OwnerId == ownerId)
                {
                    return e;
                }
            }
        }

        return null;
    }

    public void Record(ClassMetadata classMetadata, AccessModifier accessModifier, string? fieldTypeName, bool isStatic, long ownerId)
    {
        var entry = new Entry(classMetadata, accessModifier, fieldTypeName, isStatic, ownerId);

        if (_primary == null || _primary.OwnerId != ownerId)
        {
            _primary = entry;
            _extraCount = 0;
            return;
        }

        if (ReferenceEquals(_primary.Class, classMetadata))
        {
            _primary = entry;
            return;
        }

        _extra ??= new Entry[MaxPolymorphicEntries - 1];
        for (int i = 0; i < _extraCount; i++)
        {
            if (ReferenceEquals(_extra[i].Class, classMetadata))
            {
                _extra[i] = entry;
                return;
            }
        }

        if (_extraCount < _extra.Length)
        {
            _extra[_extraCount++] = entry;
        }
    }

    private static FunctionMetadata.FastParameterTypeKind ResolveFastTypeKind(string? typeName)
    {
        if (string.IsNullOrEmpty(typeName))
        {
            return FunctionMetadata.FastParameterTypeKind.None;
        }

        return typeName switch
        {
            _ when typeName.Equals("int", StringComparison.OrdinalIgnoreCase) => FunctionMetadata.FastParameterTypeKind.Int,
            _ when typeName.Equals("double", StringComparison.OrdinalIgnoreCase) => FunctionMetadata.FastParameterTypeKind.Double,
            _ when typeName.Equals("string", StringComparison.OrdinalIgnoreCase) => FunctionMetadata.FastParameterTypeKind.String,
            _ when typeName.Equals("bool", StringComparison.OrdinalIgnoreCase) => FunctionMetadata.FastParameterTypeKind.Bool,
            _ when typeName.Equals("char", StringComparison.OrdinalIgnoreCase) => FunctionMetadata.FastParameterTypeKind.Char,
            _ when typeName.Equals("any", StringComparison.OrdinalIgnoreCase) => FunctionMetadata.FastParameterTypeKind.Any,
            _ when typeName.Equals("object", StringComparison.OrdinalIgnoreCase) => FunctionMetadata.FastParameterTypeKind.Object,
            _ => FunctionMetadata.FastParameterTypeKind.Other
        };
    }
}

/// <summary>
/// 对象方法调用内联缓存（支持单态与 4 槽多态，命中后可走栈上零分配快速路径）
/// </summary>
internal sealed class MethodCallInlineCache
{
    internal const int MaxPolymorphicEntries = 4;

    internal sealed class Entry(
        ClassMetadata classMetadata,
        MethodMetadata method,
        ConstantPool? moduleConstantPool,
        FunctionMetadata.FastParameterTypeKind[]? fastParamKinds,
        int expectedArgCount,
        long ownerId)
    {
        public readonly ClassMetadata Class = classMetadata;
        public readonly MethodMetadata Method = method;
        public readonly ConstantPool? ModuleConstantPool = moduleConstantPool;
        public readonly FunctionMetadata.FastParameterTypeKind[]? FastParamKinds = fastParamKinds;
        public readonly int ExpectedArgCount = expectedArgCount;
        public readonly long OwnerId = ownerId;
        public readonly bool CanFastPositional =
            method.AccessModifier == AccessModifier.Public &&
            !method.Function.IsAsync &&
            !method.Function.IsGenerator &&
            fastParamKinds != null;
    }

    private Entry? _primary;
    private Entry[]? _extra;
    private int _extraCount;

    public Entry? Lookup(ClassMetadata classMetadata, long ownerId)
    {
        var primary = _primary;
        if (primary != null && ReferenceEquals(primary.Class, classMetadata) && primary.OwnerId == ownerId)
        {
            return primary;
        }

        var extra = _extra;
        if (extra != null)
        {
            int count = _extraCount;
            for (int i = 0; i < count; i++)
            {
                var e = extra[i];
                if (ReferenceEquals(e.Class, classMetadata) && e.OwnerId == ownerId)
                {
                    return e;
                }
            }
        }

        return null;
    }

    public void Record(
        ClassMetadata classMetadata,
        MethodMetadata method,
        ConstantPool? moduleConstantPool,
        FunctionMetadata.FastParameterTypeKind[]? fastParamKinds,
        int expectedArgCount,
        long ownerId)
    {
        var entry = new Entry(classMetadata, method, moduleConstantPool, fastParamKinds, expectedArgCount, ownerId);

        if (_primary == null || _primary.OwnerId != ownerId)
        {
            _primary = entry;
            _extraCount = 0;
            return;
        }

        if (ReferenceEquals(_primary.Class, classMetadata))
        {
            _primary = entry;
            return;
        }

        _extra ??= new Entry[MaxPolymorphicEntries - 1];
        for (int i = 0; i < _extraCount; i++)
        {
            if (ReferenceEquals(_extra[i].Class, classMetadata))
            {
                _extra[i] = entry;
                return;
            }
        }

        if (_extraCount < _extra.Length)
        {
            _extra[_extraCount++] = entry;
        }
    }
}

/// <summary>
/// 内建类型实例方法 / 属性调用内联缓存
/// </summary>
internal sealed class BuiltinMethodInlineCache
{
    public readonly Type ReceiverType;
    public readonly int ArgCount;
    public readonly IInstanceMethod? InstanceMethod;
    public readonly PropertyInfo? Property;
    public readonly long OwnerId;

    public BuiltinMethodInlineCache(
        Type receiverType,
        int argCount,
        IInstanceMethod? instanceMethod,
        PropertyInfo? property,
        long ownerId)
    {
        ReceiverType = receiverType;
        ArgCount = argCount;
        InstanceMethod = instanceMethod;
        Property = property;
        OwnerId = ownerId;
    }
}

/// <summary>
/// 原生全局函数调用内联缓存（仅用于无类型重载歧义的 CallNative 调用点）
/// </summary>
internal sealed class NativeCallInlineCache(int argCount, IGlobalFunction globalFunction)
{
    public readonly int ArgCount = argCount;
    public readonly IGlobalFunction GlobalFunction = globalFunction;
}
