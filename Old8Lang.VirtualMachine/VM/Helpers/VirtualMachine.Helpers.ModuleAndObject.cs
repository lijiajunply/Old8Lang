using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

/// <summary>
/// VirtualMachine - 模块和对象
/// </summary>
public partial class VirtualMachine
{
    private void LoadModule(string moduleName)
    {
        // 检查模块是否已加载
        if (_moduleRegistry.IsModuleLoaded(moduleName))
        {
            return; // 模块已加载，直接返回
        }

        // 检测循环依赖
        if (!_moduleRegistry.MarkModuleLoading(moduleName))
        {
            throw new ImportError(new SourcePosition(), moduleName, $"检测到循环依赖：模块 '{moduleName}' 正在加载中");
        }

        try
        {
            if (_standardLibraries.IsStandardLibrary(moduleName))
            {
                if (_standardLibraries.GetLibraryInfo(moduleName)?.InterpreterOnly == true)
                {
                    throw new ModeUnsupportedError(new SourcePosition(), "VM", $"GUI 入口（模块 '{moduleName}'）");
                }

                var manager = new VariateManager { StandardLibraries = _standardLibraries };
                if (!StandardLibraryLoader.TryLoadStandardLibrary(moduleName, manager, out var loaded) ||
                    loaded is not UnifiedModule standardModule)
                    throw new InvalidOperationException($"无法加载标准库 '{moduleName}'");

                var symbols = standardModule.GetExportedSymbols().ToDictionary(
                    name => name, name => (object?)standardModule.GetSymbol(name));
                symbols[ModuleRegistry.ModuleObjectSymbol] = standardModule;
                var bytecode = new BytecodeFile
                {
                    Exports = symbols.Keys.ToDictionary(name => name,
                        name => new ExportedSymbol(name, ExportedSymbolType.Variable))
                };
                _moduleRegistry.RegisterModule(moduleName, bytecode, ModuleGlobals.FromValues(symbols));
                return;
            }

            // 加载并编译模块
            var moduleBytecode = _moduleLoader.LoadModule(moduleName);

            // 创建模块的全局变量存储（名字 -> 共享单元）
            var moduleGlobals = new ModuleGlobals();
            foreach (var globalVar in moduleBytecode.GlobalVariables)
            {
                moduleGlobals.Declare(globalVar);
            }

            // 执行模块的初始化代码（如果有入口点）
            if (moduleBytecode.EntryPointIndex >= 0)
            {
                // 创建临时虚拟机执行模块初始化
                var moduleVM = new VirtualMachine(moduleBytecode, _baseDirectory, _standardLibraries, _dslPlugins);

                // 模块初始化代码也在调试范围内：复用同一调试器与暂停回调，
                // 否则模块顶层语句（如初始化逻辑）里的断点永远不会命中。
                moduleVM.Debugger = Debugger;
                moduleVM.Profiler = Profiler;
                moduleVM.DebugPaused = DebugPaused;

                // 复制模块注册表（避免重复加载依赖）
                foreach (var loadedModuleName in _moduleRegistry.GetLoadedModuleNames())
                {
                    var loadedModule = _moduleRegistry.GetModule(loadedModuleName);
                    if (loadedModule != null)
                    {
                        moduleVM._moduleRegistry.RegisterModule(
                            loadedModuleName,
                            loadedModule.BytecodeFile,
                            loadedModule.Globals
                        );
                    }
                }

                // 继承「正在加载」状态：否则子模块虚拟机看不到当前调用链，
                // a -> b -> a 会在执行初始化时无限递归并最终栈溢出。
                foreach (var loadingModuleName in _moduleRegistry.GetLoadingModuleNames())
                {
                    moduleVM._moduleRegistry.MarkModuleLoading(loadingModuleName);
                }

                // 执行模块初始化
                moduleVM.Execute();

                // 获取模块的全局变量存储：导入别名按引用绑定到提供方模块的共享单元，
                // 其余名字复制当前值（都在同一份模块存储里，不再另建快照副本）。
                moduleGlobals = moduleVM.BuildModuleGlobals();

                // 传递性导入：将模块VM加载的所有依赖模块也注册到当前VM的模块注册表中
                foreach (var depModuleName in moduleVM._moduleRegistry.GetLoadedModuleNames())
                {
                    // 跳过当前正在加载的模块自己
                    if (depModuleName == moduleName)
                    {
                        continue;
                    }

                    // 如果当前VM还没有加载这个依赖模块，则注册它
                    if (!_moduleRegistry.IsModuleLoaded(depModuleName))
                    {
                        var depModule = moduleVM._moduleRegistry.GetModule(depModuleName);
                        if (depModule != null)
                        {
                            _moduleRegistry.RegisterModule(
                                depModuleName,
                                depModule.BytecodeFile,
                                depModule.Globals
                            );
                        }
                    }
                }
            }

            // 注册模块
            _moduleRegistry.RegisterModule(moduleName, moduleBytecode, moduleGlobals);
            NotifyModuleLoaded(moduleName);
        }
        catch (Exception ex)
        {
            throw new ImportError(new SourcePosition(), moduleName, $"加载模块 '{moduleName}' 失败: {ex.Message}");
        }
    }

    private LoadedModule? FindClassModule(ClassMetadata classMetadata)
    {
        if (_classByName.TryGetValue(classMetadata.Name, out var localClass) &&
            ReferenceEquals(localClass, classMetadata))
            return null;

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var module = _moduleRegistry.GetModule(moduleName);
            if (module?.BytecodeFile.Classes.Contains(classMetadata) == true)
                return module;
        }

        return null;
    }

    private static IEnumerable<ClassMetadata> GetClassHierarchy(ClassMetadata classMetadata, BytecodeFile classFile)
    {
        var visited = new HashSet<ClassMetadata>();
        ClassMetadata? current = classMetadata;
        while (current != null && visited.Add(current))
        {
            yield return current;
            var baseClassName = current.BaseClassName;
            current = baseClassName == null
                ? null
                : classFile.Classes.FirstOrDefault(candidate => candidate.Name == baseClassName);
        }
    }

    /// <summary>
    /// 模块感知的类层级解析：父类可能定义在另一个已加载模块里（跨模块继承）。
    /// 返回每一层及其所属字节码文件，字段默认值必须从该层自己的常量池读取，
    /// 否则导入类的继承字段会按入口文件的常量池取到错误值或丢失。
    /// </summary>
    private IEnumerable<(ClassMetadata Metadata, BytecodeFile File)> GetClassHierarchyWithFiles(
        ClassMetadata classMetadata, BytecodeFile classFile)
    {
        var visited = new HashSet<ClassMetadata>();
        var current = classMetadata;
        var currentFile = classFile;
        while (current != null && visited.Add(current))
        {
            yield return (current, currentFile);

            var baseClassName = current.BaseClassName;
            if (string.IsNullOrEmpty(baseClassName))
                yield break;

            var baseClass = currentFile.Classes.FirstOrDefault(candidate => candidate.Name == baseClassName);
            if (baseClass == null)
                baseClass = FindImportedClassMetadata(baseClassName);
            if (baseClass == null)
                yield break;

            current = baseClass;
            currentFile = ResolveClassFile(baseClass);
        }
    }

    private ClassMetadata? FindImportedClassMetadata(string className)
    {
        if (TryGetGlobalValue(className, out var globalValue) && globalValue is ClassMetadata globalClass)
            return globalClass;

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            if (TryGetModuleSymbolCached(moduleName, className, out var symbol) && symbol is ClassMetadata moduleClass)
                return moduleClass;
        }

        return null;
    }

    /// <summary>
    /// 沿类层级查找静态字段的声明类（子类同名声明优先）。
    /// </summary>
    /// <remarks>
    /// 静态字段只存一份，位于声明类；子类名限定访问（<c>派生类.父类静态字段</c>）
    /// 与子类实例方法体内的裸名访问都解析到同一份类级存储。
    /// </remarks>
    private ClassMetadata? FindStaticFieldOwnerInHierarchy(ClassMetadata startClass, string fieldName)
    {
        var classFile = ResolveClassFile(startClass);
        foreach (var (metadata, _) in GetClassHierarchyWithFiles(startClass, classFile))
        {
            if (metadata.StaticFieldValues.ContainsKey(fieldName))
            {
                return metadata;
            }
        }

        return null;
    }

    /// <summary>
    /// 沿类层级查找静态方法（返回声明它的类与选中的重载）。
    /// </summary>
    /// <remarks>
    /// 静态方法属于类型本身，经子类名调用继承的静态方法与解释器的按名回退一致：
    /// 最近的声明层优先并把父类同名方法遮蔽，因此某一层声明了同名方法后不再继续上溯；
    /// 该层没有与实参匹配的重载时返回该层而不回退，由调用方报「未找到方法」。
    /// </remarks>
    private ClassMetadata? FindStaticMethodInHierarchy(
        ClassMetadata startClass,
        string methodName,
        object?[] args,
        int namedArgCount,
        out MethodMetadata? method)
    {
        method = null;
        var classFile = ResolveClassFile(startClass);
        foreach (var (metadata, _) in GetClassHierarchyWithFiles(startClass, classFile))
        {
            if (!metadata.StaticMethods.Any(candidate => candidate.Name == methodName))
            {
                continue;
            }

            method = SelectOverloadedMethod(metadata.StaticMethods, methodName, args, 0, namedArgCount);
            return metadata;
        }

        return null;
    }

    private BytecodeFile ResolveClassFile(ClassMetadata classMetadata)
    {
        if (_bytecodeFile.Classes.Contains(classMetadata))
            return _bytecodeFile;

        return FindClassModule(classMetadata)?.BytecodeFile ?? _bytecodeFile;
    }

    private ClassInstanceLayout GetOrBuildClassLayout(ClassMetadata classMetadata, BytecodeFile classFile)
    {
        if (_classLayoutCache.TryGetValue(classMetadata, out var cached))
        {
            return cached;
        }

        var fieldNames = new List<string>();
        var fieldSlotByName = new Dictionary<string, int>(StringComparer.Ordinal);
        var defaultSlots = new List<Core.VmValue>();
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

                rawDefaultObjects.Add(rawVal);
                if (IsMutableFieldDefault(rawVal))
                {
                    mutableIndices.Add(slotIndex);
                    defaultSlots.Add(Core.VmValue.Null);
                }
                else
                {
                    defaultSlots.Add(Core.VmValue.FromObject(rawVal));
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
            fieldNames.ToArray(),
            fieldSlotByName,
            defaultSlots.ToArray(),
            rawDefaultObjects.ToArray(),
            mutableIndices.ToArray(),
            interfaces.ToArray(),
            mixins.ToArray(),
            assignableTypes.ToArray());

        _classLayoutCache[classMetadata] = layout;
        return layout;
    }

    private static void CollectMixinsForLayout(
        List<string>? mixinNames,
        BytecodeFile classFile,
        HashSet<string> visitedMixins,
        List<string> mixins,
        HashSet<string> assignableTypes,
        List<string> fieldNames,
        Dictionary<string, int> fieldSlotByName,
        List<Core.VmValue> defaultSlots,
        List<object?> rawDefaultObjects,
        List<int> mutableIndices)
    {
        if (mixinNames == null) return;
        foreach (var mixinName in mixinNames)
        {
            if (!visitedMixins.Add(mixinName)) continue;
            MixinMetadata? mixin = null;
            for (int i = 0; i < classFile.Mixins.Count; i++)
            {
                if (classFile.Mixins[i].Name == mixinName)
                {
                    mixin = classFile.Mixins[i];
                    break;
                }
            }

            if (mixin == null) continue;

            mixins.Add(mixinName);
            assignableTypes.Add(mixinName);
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
                var rawVal = index >= 0 && index < classFile.ConstantPool.Count
                    ? classFile.ConstantPool.GetConstant(index)
                    : null;

                rawDefaultObjects.Add(rawVal);
                if (IsMutableFieldDefault(rawVal))
                {
                    mutableIndices.Add(slotIndex);
                    defaultSlots.Add(Core.VmValue.Null);
                }
                else
                {
                    defaultSlots.Add(Core.VmValue.FromObject(rawVal));
                }
            }

            if (mixin.Mixins.Count > 0)
            {
                CollectMixinsForLayout(
                    mixin.Mixins,
                    classFile,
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
    private sealed record DeferredFieldDefaultEntry(string FieldName, FunctionMetadata Function, ConstantPool ConstantPool);

    /// <summary>非常量字段默认值的运行期求值计划。</summary>
    private sealed record DeferredFieldDefaultPlan(DeferredFieldDefaultEntry[] Entries);

    /// <summary>已确定「该布局没有非常量字段默认值」的哨兵，避免每次分配重复查找。</summary>
    private static readonly DeferredFieldDefaultPlan NoDeferredFieldDefaults = new([]);

    private BytecodeObjectInstance AllocateObjectInstanceFromLayout(ClassMetadata classMetadata, ClassInstanceLayout layout)
    {
        var obj = AllocateObjectInstanceFromLayoutCore(classMetadata, layout);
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
                ? Core.VmValue.FromObject(CloneFieldDefaultValue(layout.RawDefaultObjects[0]))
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
                var cloned = Core.VmValue.FromObject(CloneFieldDefaultValue(layout.RawDefaultObjects[slotIdx]));
                if (slotIdx == 0) slot0 = cloned;
                else slot1 = cloned;
            }

            return new Inline2BytecodeObjectInstance(classMetadata, layout, slot0, slot1);
        }

        var slots = new Core.VmValue[fieldCount];
        Array.Copy(layout.DefaultSlots, slots, fieldCount);
        for (int i = 0; i < mutableIndices.Length; i++)
        {
            int slotIdx = mutableIndices[i];
            slots[slotIdx] = Core.VmValue.FromObject(CloneFieldDefaultValue(layout.RawDefaultObjects[slotIdx]));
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
        var declaringClasses = new Dictionary<string, ClassMetadata>(StringComparer.Ordinal);
        var visited = new HashSet<ClassMetadata>();
        ClassMetadata? current = classMetadata;
        while (current != null && visited.Add(current))
        {
            foreach (var field in current.Fields)
            {
                declaringClasses.TryAdd(field.Name, current);
            }

            current = string.IsNullOrEmpty(current.BaseClassName)
                ? null
                : FindClassMetadataAcrossFiles(current.BaseClassName);
        }

        List<DeferredFieldDefaultEntry>? entries = null;
        foreach (var fieldName in layout.FieldNames)
        {
            if (!declaringClasses.TryGetValue(fieldName, out var declaringClass))
            {
                continue;
            }

            var classFile = FindClassModule(declaringClass)?.BytecodeFile ?? _bytecodeFile;
            var functionName = BytecodeCompiler.FieldDefaultInitializerName(declaringClass.Name, fieldName);
            var function = classFile.Functions.FirstOrDefault(f => f.Name == functionName);
            if (function == null)
            {
                continue;
            }

            (entries ??= []).Add(new DeferredFieldDefaultEntry(fieldName, function, classFile.ConstantPool));
        }

        return entries is null ? null : new DeferredFieldDefaultPlan(entries.ToArray());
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
                obj.TrySetFieldVmValue(entry.FieldName, Core.VmValue.FromObject(value));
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

    private BytecodeObjectInstance CreateObjectInstance(ClassMetadata classMetadata, object?[] constructorArgs)
    {
        // 创建对象实例
        var obj = new BytecodeObjectInstance(classMetadata.Name);

        // 初始化接口信息（包括父类实现的接口）
        var allInterfaces = new HashSet<string>();
        var currentClassForInterfaces = classMetadata;
        while (currentClassForInterfaces != null)
        {
            // 添加当前类实现的接口
            foreach (var interfaceName in currentClassForInterfaces.InterfaceNames)
                allInterfaces.Add(interfaceName);
            foreach (var interfaceName in currentClassForInterfaces.ImplementsInterfaces)
                allInterfaces.Add(interfaceName);

            // 查找父类
            if (!string.IsNullOrEmpty(currentClassForInterfaces.BaseClassName))
            {
                currentClassForInterfaces = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == currentClassForInterfaces.BaseClassName);
                if (currentClassForInterfaces == null)
                {
                    // 从模块中查找父类
                    foreach (var loadedModuleName in _moduleRegistry.GetLoadedModuleNames())
                    {
                        try
                        {
                            var symbol = _moduleRegistry.GetModuleSymbol(loadedModuleName, currentClassForInterfaces?.BaseClassName ?? "");
                            if (symbol is ClassMetadata baseClass)
                            {
                                currentClassForInterfaces = baseClass;
                                break;
                            }
                        }
                        catch
                        {
                            // 继续查找
                        }
                    }
                }
            }
            else
            {
                break;
            }
        }
        obj.Interfaces = allInterfaces.ToList();

        // 初始化所有字段为默认值（包括父类字段）
        var allFields = new List<FieldMetadata>();
        var currentClass = classMetadata;
        while (currentClass != null)
        {
            allFields.AddRange(currentClass.Fields);

            // 查找父类（首先从当前字节码文件，然后从模块）
            if (!string.IsNullOrEmpty(currentClass.BaseClassName))
            {
                currentClass = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == currentClass.BaseClassName);
                if (currentClass == null)
                {
                    // 从模块中查找父类
                    foreach (var loadedModuleName in _moduleRegistry.GetLoadedModuleNames())
                    {
                        try
                        {
                            var symbol =
                                _moduleRegistry.GetModuleSymbol(loadedModuleName, currentClass?.BaseClassName ?? "");
                            if (symbol is ClassMetadata baseClass)
                            {
                                currentClass = baseClass;
                                break;
                            }
                        }
                        catch
                        {
                            // 继续查找
                        }
                    }
                }
            }
            else
            {
                break;
            }
        }

        // 初始化所有字段（含常量池默认值深拷贝，确保导入类实例同样每实例独立）
        var ownerClassFile = FindClassModule(classMetadata)?.BytecodeFile ?? _bytecodeFile;
        foreach (var field in allFields)
        {
            if (!obj.Fields.ContainsKey(field.Name))
            {
                var index = field.DefaultValueIndex;
                var value = index >= 0 && index < ownerClassFile.ConstantPool.Count
                    ? CloneFieldDefaultValue(ownerClassFile.ConstantPool.GetConstant(index))
                    : null;
                obj.Fields[field.Name] = value;
            }
        }

        // 非常量字段默认值同样在实例创建时求值（与解释器一致）
        var ownerLayout = GetOrBuildClassLayout(classMetadata, ownerClassFile);
        var deferredPlan = ownerLayout.DeferredFieldDefaultsPlan;
        if (deferredPlan is null)
        {
            deferredPlan = BuildDeferredFieldDefaults(classMetadata, ownerLayout) ?? NoDeferredFieldDefaults;
            ownerLayout.DeferredFieldDefaultsPlan = deferredPlan;
        }

        if (deferredPlan is DeferredFieldDefaultPlan { Entries.Length: > 0 } deferredDefaults)
        {
            ApplyDeferredFieldDefaults(obj, deferredDefaults);
        }

        // 查找并调用构造函数（init方法；多个重载按实参个数/类型选择）
        // 继承来的 init 可能只声明在父类（含泛型特化父类 Base$int）上：
        // 解释器的成员表会把父类方法并入，VM 必须沿类层级查找，否则字段保持默认值（批次 44）。
        var initMethod = SelectInheritedInitMethod(classMetadata, constructorArgs);
        if (initMethod != null)
        {
            // 准备方法调用参数：第一个参数是 this（对象本身）
            var methodArgs = new object?[constructorArgs.Length + 1];
            methodArgs[0] = obj;
            Array.Copy(constructorArgs, 0, methodArgs, 1, constructorArgs.Length);

            // 检查参数类型
            ValidateConstructorParameterTypes(initMethod.Function, methodArgs, classMetadata.Name);

            // 调用构造函数
            CallFunction(initMethod.Function, methodArgs);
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
        var classFile = ResolveClassFile(classMetadata);
        foreach (var (metadata, _) in GetClassHierarchyWithFiles(classMetadata, classFile))
        {
            var initMethod = SelectOverloadedMethod(metadata.Methods, "init", constructorArgs, 1);
            if (initMethod != null)
            {
                return initMethod;
            }
        }

        return null;
    }

    /// <summary>
    /// 验证构造函数参数类型
    /// </summary>

}
