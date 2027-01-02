using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Syntax;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>非常量字段默认值的单个初始化入口。</summary>
    private sealed record DeferredFieldDefaultEntry(FieldMetadata Field, FunctionMetadata Function, ConstantPool ConstantPool, BytecodeFile File);

    /// <summary>非常量字段默认值的运行期求值计划。</summary>
    private sealed record DeferredFieldDefaultPlan(DeferredFieldDefaultEntry[] Entries);

    /// <summary>已确定「该布局没有非常量字段默认值」的哨兵，避免每次分配重复查找。</summary>
    private static readonly DeferredFieldDefaultPlan NoDeferredFieldDefaults = new([]);

    /// <summary>
    /// 收集布局中每个字段对应的 <c>&lt;field_default:类.字段&gt;</c> 初始化函数。
    /// 按 <see cref="ClassInstanceLayout.FieldNames"/> 的槽位顺序遍历，字段归属与布局一致（派生类先声明者优先），
    /// 初始化函数从其声明类所在的字节码文件查找（父类可能来自已加载模块）。
    /// </summary>
    private DeferredFieldDefaultPlan? BuildDeferredFieldDefaults(ClassMetadata classMetadata, ClassInstanceLayout layout)
    {
        List<DeferredFieldDefaultEntry>? entries = null;
        foreach (var fieldName in layout.FieldNames)
        {
            if (!layout.DeferredFieldOwners.TryGetValue(fieldName, out var declaring))
                continue;

            var ownerFile = declaring.File;
            if (declaring.Mixin is { } mixin && !ownerFile.Mixins.Contains(mixin))
            {
                foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
                {
                    var candidate = _moduleRegistry.GetModule(moduleName)?.BytecodeFile;
                    if (candidate is not null && candidate.Mixins.Contains(mixin))
                    {
                        ownerFile = candidate;
                        break;
                    }
                }
            }

            var function = FindFieldDefaultInitializer(ownerFile, declaring.OwnerName, fieldName)
                           ?? (string.Equals(declaring.SourceName, declaring.OwnerName, StringComparison.Ordinal)
                               ? null
                               : FindFieldDefaultInitializer(ownerFile, declaring.SourceName, fieldName))
                           ?? (ReferenceEquals(ownerFile, declaring.File)
                               ? null
                               : FindFieldDefaultInitializer(declaring.File, declaring.OwnerName, fieldName));
            if (function == null)
            {
                // 合并进类字段表的 mixin 字段在序列化往返后不再与 MixinMetadata 共享对象引用；
                // 按声明类的 mixin 列表精确找到对应 mixin 及其初始化函数。
                function = FindMixinFieldDefaultInitializer(classMetadata, fieldName, out ownerFile);
            }
            if (function == null)
                continue;

            (entries ??= []).Add(new DeferredFieldDefaultEntry(
                declaring.Field, function, ownerFile.ConstantPool, ownerFile));
        }

        return entries is null ? null : new DeferredFieldDefaultPlan([.. entries]);
    }

    private FunctionMetadata? FindMixinFieldDefaultInitializer(ClassMetadata classMetadata, string fieldName,
        out BytecodeFile ownerFile)
    {
        ownerFile = _bytecodeFile;
        var classFile = ResolveClassFile(classMetadata);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (layer, layerFile) in GetClassHierarchyWithFiles(classMetadata, classFile))
        {
            foreach (var mixinName in layer.Mixins)
            {
                if (FindMixinFieldDefaultInitializer(mixinName, layerFile, fieldName, visited,
                        out var function, out var foundFile))
                {
                    ownerFile = foundFile;
                    return function;
                }
            }
        }

        return null;
    }

    private bool FindMixinFieldDefaultInitializer(string mixinName, BytecodeFile contextFile, string fieldName,
        HashSet<string> visited, out FunctionMetadata? function, out BytecodeFile ownerFile)
    {
        function = null;
        ownerFile = contextFile;
        if (!visited.Add(mixinName)) return false;
        var resolution = ResolveMixinWithFile(mixinName, contextFile);
        if (resolution is not { } mixinResolution) return false;
        var (mixin, mixinFile) = mixinResolution;
        if (mixin.Fields.Any(field => field.Name == fieldName &&
                                      field.DefaultValueIndex == FieldMetadata.DeferredFieldInitializerMarker))
        {
            function = FindFieldDefaultInitializer(mixinFile, mixin.Name, fieldName)
                       ?? (string.Equals(mixinName, mixin.Name, StringComparison.Ordinal)
                           ? null
                           : FindFieldDefaultInitializer(mixinFile, mixinName, fieldName));
            if (function is not null)
            {
                ownerFile = mixinFile;
                return true;
            }
        }

        foreach (var parentMixin in mixin.Mixins)
        {
            if (FindMixinFieldDefaultInitializer(parentMixin, mixinFile, fieldName, visited,
                    out function, out ownerFile))
            {
                return true;
            }
        }

        return false;
    }

    private static FunctionMetadata? FindFieldDefaultInitializer(BytecodeFile file, string ownerName, string fieldName)
    {
        var functionName = BytecodeCompiler.FieldDefaultInitializerName(ownerName, fieldName);
        foreach (var function in file.Functions)
        {
            if (string.Equals(function.Name, functionName, StringComparison.Ordinal))
                return function;
        }

        return null;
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

    private readonly HashSet<ClassMetadata> _initializingStaticClasses =
        new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// 首次访问静态字段时执行该类的非常量静态字段初始化函数（按声明顺序一次）。
    /// </summary>
    private void EnsureStaticFieldsInitialized(ClassMetadata classMetadata)
    {
        if (classMetadata.StaticFieldsInitialized)
            return;
        lock (classMetadata)
        {
            if (classMetadata.StaticFieldsInitialized)
                return;
            if (!_initializingStaticClasses.Add(classMetadata))
                return;
            try
            {
            var classFile = ResolveClassFile(classMetadata);
            var moduleGlobals = FindLoadedModuleForFile(classFile)?.Globals;
            if (classMetadata.StaticFields.Any(field =>
                    field.DefaultValueIndex == FieldMetadata.DeferredFieldInitializerMarker))
            {
                foreach (var field in classMetadata.StaticFields)
                {
                    if (field.DefaultValueIndex != FieldMetadata.DeferredFieldInitializerMarker)
                        continue;

                    var functionName = BytecodeCompiler.FieldDefaultInitializerName(classMetadata.Name, field.Name);
                    var function = classFile.Functions.FirstOrDefault(candidate => candidate.Name == functionName) ??
                                   _bytecodeFile.Functions.FirstOrDefault(candidate => candidate.Name == functionName);
                    if (function is null)
                        continue;
                    var constantPool = classFile.Functions.Contains(function)
                        ? classFile.ConstantPool
                        : _bytecodeFile.ConstantPool;
                    var stackDepth = Stack.Count;
                    try
                    {
                        CallFunction(function, [], constantPool, moduleGlobals);
                        var value = Stack.Count > stackDepth ? Stack.PopObject() : null;
                        while (Stack.Count > stackDepth)
                            Stack.PopDiscard();
                        classMetadata.SetStaticFieldValue(field.Name,
                            ValidateFieldInitializerValue(field, value, classMetadata.Name,
                                classMetadata.GenericTypeMapping, classMetadata.DeclarationPosition));
                    }
                    catch
                    {
                        while (Stack.Count > stackDepth)
                            Stack.PopDiscard();
                        throw;
                    }
                }
            }

            // 全部求值成功后才置位，异常时后续访问会继续重试而不是静默得到 null。
            classMetadata.StaticFieldsInitialized = true;
            }
            finally
            {
                _initializingStaticClasses.Remove(classMetadata);
            }
        }
    }

    private void ApplyDeferredFieldDefaults(ClassMetadata classMetadata, BytecodeObjectInstance obj,
        DeferredFieldDefaultPlan plan)
    {
        using var activation = Old8Lang.Execution.ActivationGuard.Enter(classMetadata.DeclarationPosition, limit: 32);
        foreach (var entry in plan.Entries)
        {
            var stackDepth = Stack.Count;
            try
            {
                var moduleGlobals = FindLoadedModuleForFile(entry.File)?.Globals;
                CallFunction(entry.Function, [], entry.ConstantPool, moduleGlobals);
                var value = Stack.Count > stackDepth ? Stack.PopObject() : null;
                value = ValidateFieldInitializerValue(entry.Field, value, classMetadata.Name,
                    classMetadata.GenericTypeMapping, classMetadata.DeclarationPosition);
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

}
