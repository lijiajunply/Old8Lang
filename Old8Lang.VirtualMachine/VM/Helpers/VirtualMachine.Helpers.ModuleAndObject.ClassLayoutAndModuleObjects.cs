using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Syntax;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.Helpers.ModuleAndObject.</summary>
public partial class VirtualMachine
{

    private ClassInstanceLayout GetOrBuildClassLayout(ClassMetadata classMetadata, BytecodeFile classFile)
    {
        if (_classLayoutCache.TryGetValue(classMetadata, out var cached))
        {
            return cached;
        }

        var fieldNames = new List<string>();
        var fieldSlotByName = new Dictionary<string, int>(StringComparer.Ordinal);
        var defaultSlots = new List<VmValue>();
        var rawDefaultObjects = new List<object?>();
        var mutableIndices = new List<int>();
        var interfaces = new HashSet<string>(StringComparer.Ordinal);
        var mixins = new List<string>();
        var visitedMixins = new HashSet<string>(StringComparer.Ordinal);
        var assignableTypes = new HashSet<string>(StringComparer.Ordinal);

        var hierarchy = GetClassHierarchyWithFiles(classMetadata, classFile).ToList();
        foreach (var (current, currentFile) in hierarchy)
        {
            assignableTypes.Add(current.Name);
            var trimmedName = current.Name.TrimEnd('?');
            if (trimmedName.Length != current.Name.Length)
            {
                assignableTypes.Add(trimmedName);
            }

            if (!string.IsNullOrEmpty(current.BaseClassName))
            {
                assignableTypes.Add(current.BaseClassName);
                assignableTypes.Add(current.BaseClassName.TrimEnd('?'));
            }

            foreach (var iface in current.InterfaceNames)
            {
                interfaces.Add(iface);
                assignableTypes.Add(iface);
            }

            foreach (var iface in current.ImplementsInterfaces)
            {
                interfaces.Add(iface);
                assignableTypes.Add(iface);
            }

            foreach (var field in current.Fields)
            {
                if (fieldSlotByName.ContainsKey(field.Name))
                {
                    continue;
                }

                int slotIndex = fieldNames.Count;
                fieldNames.Add(field.Name);
                fieldSlotByName[field.Name] = slotIndex;

                var index = field.DefaultValueIndex;
                var rawVal = index >= 0 && index < currentFile.ConstantPool.Count
                    ? currentFile.ConstantPool.GetConstant(index)
                    : null;

                if (rawVal is not null && TypeSystem.TypeAliasRuntime.MayRequireValidation(field.TypeName))
                    TypeSystem.TypeAliasRuntime.ValidateValueAt(field.TypeName,
                        InstanceMethods.Core.IlValueBridge.Wrap(rawVal), default, field.Name);
                rawDefaultObjects.Add(rawVal);
                if (IsMutableFieldDefault(rawVal))
                {
                    mutableIndices.Add(slotIndex);
                    defaultSlots.Add(VmValue.Null);
                }
                else
                {
                    defaultSlots.Add(VmValue.FromObject(rawVal));
                }
            }
        }

        foreach (var (current, currentFile) in hierarchy)
        {
            CollectMixinsForLayout(
                current.Mixins,
                currentFile,
                visitedMixins,
                mixins,
                assignableTypes,
                fieldNames,
                fieldSlotByName,
                defaultSlots,
                rawDefaultObjects,
                mutableIndices);
        }

        var layout = new ClassInstanceLayout(
            classMetadata,
            [.. fieldNames],
            fieldSlotByName,
            [.. defaultSlots],
            [.. rawDefaultObjects],
            [.. mutableIndices],
            [.. interfaces],
            [.. mixins],
            [.. assignableTypes])
        {
            Hierarchy = [.. hierarchy.Select(static entry => entry.Item1)]
        };

        bool requiresPropertyInitGuard = false;
        foreach (var (current, _) in hierarchy)
        {
            foreach (var method in current.Methods)
            {
                if (method.Name.StartsWith(AST.PropertyRuntime.InitSetterPrefix, StringComparison.Ordinal))
                {
                    requiresPropertyInitGuard = true;
                    break;
                }
            }

            if (requiresPropertyInitGuard) break;
        }

        layout.RequiresPropertyInitGuard = requiresPropertyInitGuard;
        var requiredMarkerSlots = new List<int>();
        for (int i = 0; i < fieldNames.Count; i++)
        {
            if (fieldNames[i].StartsWith(AST.PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal))
            {
                requiredMarkerSlots.Add(i);
            }
        }

        layout.RequiredMarkerSlotIndices = requiredMarkerSlots.Count == 0 ? [] : [.. requiredMarkerSlots];

        _classLayoutCache[classMetadata] = layout;
        return layout;
    }

    private void CollectMixinsForLayout(
        List<string>? mixinNames,
        BytecodeFile classFile,
        HashSet<string> visitedMixins,
        List<string> mixins,
        HashSet<string> assignableTypes,
        List<string> fieldNames,
        Dictionary<string, int> fieldSlotByName,
        List<VmValue> defaultSlots,
        List<object?> rawDefaultObjects,
        List<int> mutableIndices)
    {
        if (mixinNames == null) return;
        foreach (var mixinName in mixinNames)
        {
            if (!visitedMixins.Add(mixinName)) continue;
            if (ResolveMixinWithFile(mixinName, classFile) is not { } resolution)
            {
                continue;
            }

            var (mixin, mixinFile) = resolution;
            mixins.Add(mixinName);
            assignableTypes.Add(mixinName);
            if (!string.Equals(mixin.Name, mixinName, StringComparison.Ordinal))
            {
                if (!mixins.Contains(mixin.Name))
                {
                    mixins.Add(mixin.Name);
                }

                assignableTypes.Add(mixin.Name);
                visitedMixins.Add(mixin.Name);
            }
            foreach (var field in mixin.Fields)
            {
                if (fieldSlotByName.ContainsKey(field.Name))
                {
                    continue;
                }

                int slotIndex = fieldNames.Count;
                fieldNames.Add(field.Name);
                fieldSlotByName[field.Name] = slotIndex;

                var index = field.DefaultValueIndex;
                var rawVal = index >= 0 && index < mixinFile.ConstantPool.Count
                    ? mixinFile.ConstantPool.GetConstant(index)
                    : null;

                if (rawVal is not null && TypeSystem.TypeAliasRuntime.MayRequireValidation(field.TypeName))
                    TypeSystem.TypeAliasRuntime.ValidateValueAt(field.TypeName,
                        InstanceMethods.Core.IlValueBridge.Wrap(rawVal), default, field.Name);
                rawDefaultObjects.Add(rawVal);
                if (IsMutableFieldDefault(rawVal))
                {
                    mutableIndices.Add(slotIndex);
                    defaultSlots.Add(VmValue.Null);
                }
                else
                {
                    defaultSlots.Add(VmValue.FromObject(rawVal));
                }
            }

            if (mixin.Mixins.Count > 0)
            {
                CollectMixinsForLayout(
                    mixin.Mixins,
                    mixinFile,
                    visitedMixins,
                    mixins,
                    assignableTypes,
                    fieldNames,
                    fieldSlotByName,
                    defaultSlots,
                    rawDefaultObjects,
                    mutableIndices);
            }
        }
    }

    private static bool IsMutableFieldDefault(object? value) =>
        value is List<object?> or object?[] or Dictionary<object, object?>;

    /// <summary>非常量字段默认值的单个初始化入口。</summary>
    private sealed record DeferredFieldDefaultEntry(FieldMetadata Field, FunctionMetadata Function, ConstantPool ConstantPool);

    /// <summary>非常量字段默认值的运行期求值计划。</summary>
    private sealed record DeferredFieldDefaultPlan(DeferredFieldDefaultEntry[] Entries);

    /// <summary>已确定「该布局没有非常量字段默认值」的哨兵，避免每次分配重复查找。</summary>
    private static readonly DeferredFieldDefaultPlan NoDeferredFieldDefaults = new([]);

    private BytecodeObjectInstance CreateVmNullaryUnion(ClassMetadata classMetadata, string tagName)
    {
        var tag = classMetadata.UnionTags.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, tagName, StringComparison.Ordinal));
        if (tag is null)
        {
            throw new AttributeError(new SourcePosition(), tagName, classMetadata.Name);
        }
        if (tag.Fields.Count > 0)
        {
            throw new ArgumentError(new SourcePosition(),
                $"union 标签 '{classMetadata.Name}.{tagName}' 需要负载，必须使用构造语法");
        }

        var classFile = ResolveClassFile(classMetadata);
        var layout = GetOrBuildClassLayout(classMetadata, classFile);
        var instance = AllocateObjectInstanceFromLayout(classMetadata, layout);
        var tagField = AST.PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.TagFieldName);
        instance.TrySetFieldVmValue(tagField, VmValue.FromObject(tagName));
        if (!instance.HasField(tagField))
        {
            instance.Fields[tagField] = tagName;
        }
        var maxArity = classMetadata.UnionTags.Count == 0
            ? 0
            : classMetadata.UnionTags.Max(candidate => candidate.Fields.Count);
        for (var i = 0; i < maxArity; i++)
        {
            var argField = AST.PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.ArgFieldName(i));
            if (!instance.TrySetFieldVmValue(argField, VmValue.FromObject(null)))
            {
                instance.Fields[argField] = null;
            }
        }
        return instance;
    }

    private BytecodeObjectInstance AllocateObjectInstanceFromLayout(ClassMetadata classMetadata, ClassInstanceLayout layout)
    {
        var obj = AllocateObjectInstanceFromLayoutCore(classMetadata, layout);
        AttachVmBusinessState(classMetadata, obj);
        // WHY: 非常量字段默认值延后到实例创建时求值（与解释器一致），常量默认值仍走预计算槽位。
        var plan = layout.DeferredFieldDefaultsPlan;
        if (plan is null)
        {
            plan = BuildDeferredFieldDefaults(classMetadata, layout) ?? NoDeferredFieldDefaults;
            layout.DeferredFieldDefaultsPlan = plan;
        }

        if (plan is DeferredFieldDefaultPlan { Entries.Length: > 0 } deferred)
        {
            ApplyDeferredFieldDefaults(obj, deferred);
        }

        CheckDefaultConstructorInvariants(classMetadata, obj);
        return obj;
    }

    private static BytecodeObjectInstance AllocateObjectInstanceFromLayoutCore(ClassMetadata classMetadata, ClassInstanceLayout layout)
    {
        int fieldCount = layout.FieldCount;
        if (fieldCount == 0)
        {
            return new BytecodeObjectInstance(classMetadata, layout, null);
        }

        var mutableIndices = layout.MutableDefaultSlotIndices;
        if (fieldCount == 1)
        {
            var slot0 = mutableIndices.Length > 0
                ? VmValue.FromObject(CloneFieldDefaultValue(layout.RawDefaultObjects[0]))
                : layout.DefaultSlots[0];
            return new Inline1BytecodeObjectInstance(classMetadata, layout, slot0);
        }

        if (fieldCount == 2)
        {
            var slot0 = layout.DefaultSlots[0];
            var slot1 = layout.DefaultSlots[1];
            for (int i = 0; i < mutableIndices.Length; i++)
            {
                int slotIdx = mutableIndices[i];
                var cloned = VmValue.FromObject(CloneFieldDefaultValue(layout.RawDefaultObjects[slotIdx]));
                if (slotIdx == 0) slot0 = cloned;
                else slot1 = cloned;
            }

            return new Inline2BytecodeObjectInstance(classMetadata, layout, slot0, slot1);
        }

        var slots = new VmValue[fieldCount];
        Array.Copy(layout.DefaultSlots, slots, fieldCount);
        for (int i = 0; i < mutableIndices.Length; i++)
        {
            int slotIdx = mutableIndices[i];
            slots[slotIdx] = VmValue.FromObject(CloneFieldDefaultValue(layout.RawDefaultObjects[slotIdx]));
        }

        return new BytecodeObjectInstance(classMetadata, layout, slots);
    }

    /// <summary>
    /// 收集布局中每个字段对应的 <c>&lt;field_default:类.字段&gt;</c> 初始化函数。
    /// 按 <see cref="ClassInstanceLayout.FieldNames"/> 的槽位顺序遍历，字段归属与布局一致（派生类先声明者优先），
    /// 初始化函数从其声明类所在的字节码文件查找（父类可能来自已加载模块）。
    /// </summary>
    private DeferredFieldDefaultPlan? BuildDeferredFieldDefaults(ClassMetadata classMetadata, ClassInstanceLayout layout)
    {
        var declaringClasses = new Dictionary<string, (ClassMetadata Metadata, BytecodeFile File)>(StringComparer.Ordinal);
        var startFile = ResolveClassFile(classMetadata);
        foreach (var (current, currentFile) in GetClassHierarchyWithFiles(classMetadata, startFile))
        {
            foreach (var field in current.Fields)
            {
                declaringClasses.TryAdd(field.Name, (current, currentFile));
            }
        }

        List<DeferredFieldDefaultEntry>? entries = null;
        foreach (var fieldName in layout.FieldNames)
        {
            if (!declaringClasses.TryGetValue(fieldName, out var declaring))
            {
                continue;
            }

            var classFile = declaring.File;
            var functionName = BytecodeCompiler.FieldDefaultInitializerName(declaring.Metadata.Name, fieldName);
            var function = classFile.Functions.FirstOrDefault(f => f.Name == functionName);
            if (function == null)
            {
                continue;
            }

            (entries ??= []).Add(new DeferredFieldDefaultEntry(
                declaring.Metadata.Fields.First(field => field.Name == fieldName), function, classFile.ConstantPool));
        }

        return entries is null ? null : new DeferredFieldDefaultPlan([.. entries]);
    }

    private ClassMetadata? FindClassMetadataAcrossFiles(string className)
    {
        var local = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == className);
        if (local != null)
        {
            return local;
        }

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var found = _moduleRegistry.GetModule(moduleName)?.BytecodeFile.Classes
                .FirstOrDefault(c => c.Name == className);
            if (found != null)
            {
                return found;
            }
        }

        return null;
    }

    private void ApplyDeferredFieldDefaults(BytecodeObjectInstance obj, DeferredFieldDefaultPlan plan)
    {
        foreach (var entry in plan.Entries)
        {
            var stackDepth = Stack.Count;
            try
            {
                CallFunction(entry.Function, [], entry.ConstantPool);
                var value = Stack.Count > stackDepth ? Stack.PopObject() : null;
                if (TypeSystem.TypeAliasRuntime.MayRequireValidation(entry.Field.TypeName))
                    TypeSystem.TypeAliasRuntime.ValidateValueAt(entry.Field.TypeName,
                        InstanceMethods.Core.IlValueBridge.Wrap(value), default, entry.Field.Name);
                obj.TrySetFieldVmValue(entry.Field.Name, VmValue.FromObject(value));
            }
            catch
            {
                while (Stack.Count > stackDepth)
                {
                    Stack.PopDiscard();
                }

                throw;
            }
        }
    }

    private BytecodeObjectInstance AllocateObjectInstance(ClassMetadata classMetadata, BytecodeFile classFile)
    {
        var layout = GetOrBuildClassLayout(classMetadata, classFile);
        return AllocateObjectInstanceFromLayout(classMetadata, layout);
    }

    /// <summary>
    /// 为每个新对象实例深拷贝可变集合字段初值，确保与解释器/IL 一致（每实例独立，不共享常量池集合）。
    /// </summary>
    private static object? CloneFieldDefaultValue(object? value) => value switch
    {
        null => null,
        List<object?> list => list.Select(CloneFieldDefaultValue).ToList(),
        object?[] array => array.Select(CloneFieldDefaultValue).ToArray(),
        Dictionary<object, object?> dict => dict.ToDictionary(
            kvp => CloneFieldDefaultValue(kvp.Key)!,
            kvp => CloneFieldDefaultValue(kvp.Value)),
        _ => value
    };

    /// <summary>
    /// 创建对象实例（用于从模块导入的类的实例化）
    /// </summary>

    private BytecodeObjectInstance CreateObjectInstance(ClassMetadata classMetadata, object?[] constructorArgs,
        SourcePosition? callPosition = null)
    {
        EnsureVmBusinessRegistration(classMetadata);
        var ownerClassFile = ResolveClassFile(classMetadata);
        var obj = AllocateObjectInstance(classMetadata, ownerClassFile);

        // 查找并调用构造函数（init方法；多个重载按实参个数/类型选择）
        // 继承来的 init 可能只声明在父类（含泛型特化父类 Base$int）上：
        // 解释器的成员表会把父类方法并入，VM 必须沿类层级查找，否则字段保持默认值（批次 44）。
        var initResolution = SelectInheritedInitMethodWithFile(classMetadata, constructorArgs);
        if (initResolution is { } init)
        {
            // 准备方法调用参数：第一个参数是 this（对象本身）
            var methodArgs = new object?[constructorArgs.Length + 1];
            methodArgs[0] = obj;
            Array.Copy(constructorArgs, 0, methodArgs, 1, constructorArgs.Length);

            // 检查参数类型
            ValidateConstructorParameterTypes(init.Method.Function, methodArgs, classMetadata.Name);

            // 调用构造函数
            var stackDepth = Stack.Count;
            try
            {
                CallFunction(init.Method.Function, methodArgs, init.File.ConstantPool);
            }
            finally
            {
                while (Stack.Count > stackDepth)
                    Stack.PopDiscard();
            }

            if (BusinessErrorRuntime.TryGetState(obj, out var initState))
            {
                var initPos = initState.Info.InitPosition.Line > 0
                    ? initState.Info.InitPosition
                    : callPosition ?? classMetadata.DeclarationPosition;
                BusinessErrorRuntime.EnsureInitialized(obj, initPos);
            }
        }
        else if (BusinessErrorRuntime.TryGetState(obj, out var defaultState))
        {
            var hasAnyInit = GetClassHierarchyWithFiles(classMetadata, ownerClassFile)
                .Any(layer => layer.Metadata.Methods.Any(method => method.Name == "init"));
            if (!hasAnyInit)
            {
                var defaultPos = defaultState.Info.InitPosition.Line > 0
                    ? defaultState.Info.InitPosition
                    : callPosition ?? classMetadata.DeclarationPosition;
                BusinessErrorRuntime.InitializeDefaultBusiness(
                    obj, constructorArgs, null, null,
                    defaultPos.Line, defaultPos.Column, defaultPos.FileName);
            }
        }

        return obj;
    }

    /// <summary>
    /// 沿类层级（子类 → 父类）查找最近一个能接受给定实参的 <c>init</c> 方法。
    /// </summary>
    /// <remarks>
    /// 子类未声明 <c>init</c> 时沿用父类构造是解释器已有的语义（方法表合并父类成员）；
    /// 泛型特化父类（<c>Base$int</c>）的 init 同样要参与，否则 `class D&lt;T&gt; extends Base&lt;T&gt;`
    /// 实例化后字段仍是默认值（批次 44）。只取第一个命中的层级，避免把父类 init 重复执行。
    /// </remarks>
    private MethodMetadata? SelectInheritedInitMethod(ClassMetadata classMetadata, object?[] constructorArgs)
    {
        return SelectInheritedInitMethodWithFile(classMetadata, constructorArgs)?.Method;
    }

    private (MethodMetadata Method, BytecodeFile File)? SelectInheritedInitMethodWithFile(
        ClassMetadata classMetadata,
        object?[] constructorArgs)
    {
        var classFile = ResolveClassFile(classMetadata);
        foreach (var (metadata, file) in GetClassHierarchyWithFiles(classMetadata, classFile))
        {
            var initMethod = SelectOverloadedMethod(metadata.Methods, "init", constructorArgs, 1);
            if (initMethod != null)
            {
                return (initMethod, file);
            }
        }

        return null;
    }
}
