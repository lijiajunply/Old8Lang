using System.Reflection;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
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
        int slotIndex,
        long ownerId)
    {
        public readonly ClassMetadata Class = classMetadata;
        public readonly AccessModifier Access = accessModifier;
        public readonly string? FieldTypeName = fieldTypeName;
        public readonly bool IsStatic = isStatic;
        public readonly int SlotIndex = slotIndex;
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

    public void Record(ClassMetadata classMetadata, AccessModifier accessModifier, string? fieldTypeName, bool isStatic, int slotIndex, long ownerId)
    {
        var entry = new Entry(classMetadata, accessModifier, fieldTypeName, isStatic, slotIndex, ownerId);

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
        long ownerId,
        LoadedModule? definingModule,
        ClassMetadata? declaringClass)
    {
        public readonly ClassMetadata Class = classMetadata;
        public readonly MethodMetadata Method = method;
        public readonly ConstantPool? ModuleConstantPool = moduleConstantPool;
        public readonly FunctionMetadata.FastParameterTypeKind[]? FastParamKinds = fastParamKinds;
        public readonly int ExpectedArgCount = expectedArgCount;
        public readonly long OwnerId = ownerId;
        public readonly LoadedModule? DefiningModule = definingModule;
        public readonly ClassMetadata? DeclaringClass = declaringClass;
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

    /// <summary>
    /// 该类型能否写入缓存。槽位全被本虚拟机的其他类型占满时返回 false，
    /// 高多态调用点据此跳过注定作废的唯一性证明与条目分配。
    /// </summary>
    public bool CanRecord(ClassMetadata classMetadata, long ownerId) =>
        _primary is not { } primary || primary.OwnerId != ownerId ||
        _extraCount < MaxPolymorphicEntries - 1 ||
        Lookup(classMetadata, ownerId) is not null;

    public void Record(
        ClassMetadata classMetadata,
        MethodMetadata method,
        ConstantPool? moduleConstantPool,
        FunctionMetadata.FastParameterTypeKind[]? fastParamKinds,
        int expectedArgCount,
        long ownerId,
        LoadedModule? definingModule = null,
        ClassMetadata? declaringClass = null)
    {
        var entry = new Entry(
            classMetadata,
            method,
            moduleConstantPool,
            fastParamKinds,
            expectedArgCount,
            ownerId,
            definingModule,
            declaringClass);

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

/// <summary>
/// NewObject 指令单态内联缓存（缓存类元数据与预计算实例布局）
/// </summary>
internal sealed class NewObjectInlineCache(
    ClassMetadata classMetadata,
    ClassInstanceLayout layout,
    long ownerId)
{
    public readonly ClassMetadata Class = classMetadata;
    public readonly ClassInstanceLayout Layout = layout;
    public readonly long OwnerId = ownerId;
}

/// <summary>
/// OpCode.Call 直达内联缓存（具名函数、顶层闭包及装饰器包装后的函数调用）
/// </summary>
/// <remarks>
/// 按函数索引解析的具名函数不受同名全局重新赋值影响（与解释器、编译委托一致），缓存函数本身；
/// 其余调用缓存全局槽，每次读取当前绑定。
/// </remarks>
internal sealed class GlobalCallInlineCache
{
    private readonly GlobalSlot? _slot;
    private readonly VmValue _boundFunction;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, GlobalSlot>? _globals;
    private readonly string? _name;

    public readonly int ArgCount;
    public readonly long OwnerId;

    public GlobalCallInlineCache(GlobalSlot slot, int argCount, long ownerId)
    {
        _slot = slot;
        ArgCount = argCount;
        OwnerId = ownerId;
    }

    public GlobalCallInlineCache(VmValue boundFunction, int argCount, long ownerId)
    {
        _boundFunction = boundFunction;
        ArgCount = argCount;
        OwnerId = ownerId;
    }

    public GlobalCallInlineCache(VmValue boundFunction, string name,
        System.Collections.Concurrent.ConcurrentDictionary<string, GlobalSlot> globals, int argCount, long ownerId)
    {
        _boundFunction = boundFunction;
        _name = name;
        _globals = globals;
        ArgCount = argCount;
        OwnerId = ownerId;
    }

    public VmValue GetTarget()
    {
        if (_slot is not null) return _slot.GetValue();
        // 具名函数首次缓存时可能还没有全局槽；之后同名重赋值会创建/更新槽位。
        if (_globals is not null && _name is not null && _globals.TryGetValue(_name, out var liveSlot))
            return liveSlot.GetValue();
        return _boundFunction;
    }
}

/// <summary>
/// OpCode.MakeClosure 模板缓存（复用捕获名称数组、槽位下标与冻结字典，避免每次创建闭包重复分配）
/// </summary>
internal sealed class MakeClosureTemplateCache(
    FunctionMetadata function,
    string[] localCapturedNames,
    int[] localCaptureOperands,
    System.Collections.Frozen.FrozenDictionary<string, int>? frozenIndex,
    long ownerId)
{
    public readonly FunctionMetadata Function = function;
    public readonly string[] LocalCapturedNames = localCapturedNames;
    public readonly int[] LocalCaptureOperands = localCaptureOperands;
    public readonly System.Collections.Frozen.FrozenDictionary<string, int>? FrozenIndex = frozenIndex;
    public readonly long OwnerId = ownerId;
}

/// <summary>
/// OpCode.Jump 的 finally 展开缓存：记录该跳转指令所在 try/catch 区域中带 finally 的条目
/// （按异常表顺序，即内层到外层），避免每次跳转都重新扫描异常表。
/// </summary>
internal sealed class JumpFinallyUnwindCache(ExceptionTableEntry[] entries)
{
    /// <summary>该跳转不需要展开任何 finally。</summary>
    public static readonly JumpFinallyUnwindCache None = new([]);

    public readonly ExceptionTableEntry[] Entries = entries;
}

/// <summary>
/// OpCode.Call 类构造函数内联缓存（缓存类元数据、实例布局与 init 构造方法元数据，
/// 命中后直接分配对象并从求值栈零装箱传递 init 参数）。
/// </summary>
internal sealed class ClassConstructorInlineCache(
    ClassMetadata classMetadata,
    ClassInstanceLayout layout,
    MethodMetadata? initMethod,
    FunctionMetadata.FastParameterTypeKind[]? initFastParamKinds,
    int argCount,
    long ownerId)
{
    public readonly ClassMetadata Class = classMetadata;
    public readonly ClassInstanceLayout Layout = layout;
    public readonly MethodMetadata? InitMethod = initMethod;
    public readonly FunctionMetadata.FastParameterTypeKind[]? InitFastParamKinds = initFastParamKinds;
    public readonly int ArgCount = argCount;
    public readonly long OwnerId = ownerId;
}
