using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Syntax;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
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
    /// <summary>
    /// 以发起导入的源文件目录解析导入原文，得到用于缓存/注册/循环检测的规范身份。
    /// 相对本地模块解析为规范化绝对路径；标准库与包名保留原解析结果。
    /// </summary>
    private string ResolveModuleIdentity(string moduleName)
    {
        if (_standardLibraries.IsStandardLibrary(moduleName))
            return moduleName;
        var resolved = _moduleLoader.ResolveModulePath(moduleName);
        if (string.IsNullOrEmpty(resolved))
            return moduleName;
        try
        {
            return Path.GetFullPath(resolved);
        }
        catch
        {
            return resolved;
        }
    }

    private string ResolveModuleRuntimeName(string moduleName)
    {
        if (_moduleIdentityByRawName.TryGetValue(moduleName, out var identity))
            return identity;
        return _moduleRegistry.ResolveAlias(_bytecodeFile.SourceFilePath, moduleName);
    }

    private string ResolveModuleRuntimeNameForFile(BytecodeFile declaringFile, string moduleName)
    {
        if (ReferenceEquals(declaringFile, _bytecodeFile) &&
            _moduleIdentityByRawName.TryGetValue(moduleName, out var identity))
        {
            return identity;
        }

        return _moduleRegistry.ResolveAlias(declaringFile.SourceFilePath, moduleName);
    }

    private void LoadModule(string moduleName)
    {
        var identity = ResolveModuleIdentity(moduleName);
        _moduleIdentityByRawName[moduleName] = identity;
        _moduleRegistry.RegisterAlias(_bytecodeFile.SourceFilePath, moduleName, identity);

        // 检查模块是否已加载
        if (_moduleRegistry.IsModuleLoaded(identity))
        {
            return; // 模块已加载，直接返回
        }

        // 检测循环依赖
        if (!_moduleRegistry.MarkModuleLoading(identity))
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
                _moduleRegistry.RegisterModule(identity, bytecode, ModuleGlobals.FromValues(symbols), moduleName);
                return;
            }

            // 加载并编译模块
            var moduleBytecode = _moduleLoader.LoadModule(moduleName);
            if (!string.IsNullOrWhiteSpace(moduleBytecode.SourceFilePath))
            {
                try
                {
                    identity = Path.GetFullPath(moduleBytecode.SourceFilePath);
                }
                catch
                {
                    // 保留预解析身份
                }
            }
            _moduleIdentityByRawName[moduleName] = identity;
            _moduleRegistry.RegisterAlias(_bytecodeFile.SourceFilePath, moduleName, identity);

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
                            loadedModule.Globals,
                            loadedModule.Name
                        );
                    }
                }
                foreach (var (aliasSource, aliasRawName, aliasIdentity) in _moduleRegistry.GetAliases())
                    moduleVM._moduleRegistry.RegisterAlias(aliasSource, aliasRawName, aliasIdentity);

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
                    if (depModuleName == identity)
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
                                depModule.Globals,
                                depModule.Name
                            );
                        }
                    }
                }
                foreach (var (aliasSource, aliasRawName, aliasIdentity) in moduleVM._moduleRegistry.GetAliases())
                    _moduleRegistry.RegisterAlias(aliasSource, aliasRawName, aliasIdentity);
            }

            // 注册模块
            _moduleRegistry.RegisterModule(identity, moduleBytecode, moduleGlobals, moduleName);
            NotifyModuleLoaded(identity);
        }
        catch (Exception ex)
        {
            throw new ImportError(new SourcePosition(), moduleName, $"加载模块 '{moduleName}' 失败: {ex.Message}");
        }
    }

    /// <summary>
    /// 当前执行函数所属模块文件里的类（按类名）：供模块函数体内的类名全局读取回退，
    /// 避免只在主 VM 全局表里查而报「名称未定义」。
    /// </summary>
    private bool TryResolveDefiningFileClass(CallFrame frame, string className, out ClassMetadata? metadata)
    {
        metadata = null;
        var definingFile = ResolveFrameBytecodeFile(frame);
        if (definingFile is null)
            return false;
        foreach (var candidate in definingFile.Classes)
        {
            if (candidate.Name == className)
            {
                metadata = candidate;
                return true;
            }
        }
        return false;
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

            var parent = ResolveDirectParent(current, currentFile);
            if (parent == null)
                yield break;

            current = parent.Value.ParentClass;
            currentFile = parent.Value.ParentFile;
        }
    }

    private readonly record struct DependencySymbol(bool Matched, object? Symbol, BytecodeFile? File);

    /// <summary>
    /// 按声明文件的静态导入依赖解析符号：按导入顺序倒序匹配（后导入覆盖先导入），
    /// 命中依赖后不再跨已加载模块按裸名回退，避免同名父类/Mixin 串到别的模块。
    /// </summary>
    private DependencySymbol ResolveSymbolFromDependencies(string localName, BytecodeFile declaringFile)
    {
        for (var i = declaringFile.Dependencies.Count - 1; i >= 0; i--)
        {
            var dependency = declaringFile.Dependencies[i];
            if (dependency.ImportedSymbols is { Count: > 0 })
            {
                ImportedSymbol? imported = null;
                for (var j = dependency.ImportedSymbols.Count - 1; j >= 0; j--)
                {
                    if (dependency.ImportedSymbols[j].EffectiveName == localName)
                    {
                        imported = dependency.ImportedSymbols[j];
                        break;
                    }
                }

                if (imported == null)
                {
                    continue;
                }

                var dependencyModule = ResolveModuleRuntimeNameForFile(declaringFile, dependency.ModuleName);
                var module = _moduleRegistry.GetModule(dependencyModule);
                if (module != null && module.TryGetSymbol(imported.OriginalName, out var symbol))
                {
                    return new DependencySymbol(true, symbol, module.BytecodeFile);
                }

                return new DependencySymbol(true, null, null);
            }

            if (dependency.ImportAll || string.IsNullOrEmpty(dependency.ModuleAlias))
            {
                var dependencyModule = ResolveModuleRuntimeNameForFile(declaringFile, dependency.ModuleName);
                var module = _moduleRegistry.GetModule(dependencyModule);
                if (module != null && module.TryGetSymbol(localName, out var symbol))
                {
                    return new DependencySymbol(true, symbol, module.BytecodeFile);
                }
            }
        }

        return new DependencySymbol(false, null, null);
    }

    /// <summary>
    /// 解析直接父类及其所属字节码文件：先查声明类所在文件，再按声明文件的导入依赖解析；
    /// 没有依赖信息（旧字节码）时才退回全局/已加载模块查找。
    /// </summary>
    private (ClassMetadata ParentClass, BytecodeFile ParentFile)? ResolveDirectParent(
        ClassMetadata classMetadata, BytecodeFile classFile)
    {
        var baseClassName = classMetadata.BaseClassName;
        if (string.IsNullOrEmpty(baseClassName))
            return null;

        var localBase = classFile.Classes.FirstOrDefault(candidate => candidate.Name == baseClassName);
        if (localBase != null)
            return (localBase, classFile);

        if (classFile.Dependencies.Count > 0)
        {
            var dependency = ResolveSymbolFromDependencies(baseClassName, classFile);
            if (!dependency.Matched)
                return null;

            return dependency.Symbol is ClassMetadata dependencyBase && dependency.File != null
                ? (dependencyBase, dependency.File)
                : null;
        }

        var baseClass = FindImportedClassMetadata(baseClassName);
        if (baseClass == null)
            return null;

        return (baseClass, ResolveClassFile(baseClass));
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
    /// 解析 Mixin 声明及其所属字节码文件：先查当前声明文件，再按声明文件的导入依赖解析；
    /// 没有依赖信息（旧字节码）时才退回已加载模块查找。
    /// </summary>
    private (MixinMetadata Mixin, BytecodeFile File)? ResolveMixinWithFile(string mixinName, BytecodeFile classFile)
    {
        var localMixin = classFile.Mixins.FirstOrDefault(candidate => candidate.Name == mixinName);
        if (localMixin != null)
            return (localMixin, classFile);

        if (classFile.Dependencies.Count > 0)
        {
            var dependency = ResolveSymbolFromDependencies(mixinName, classFile);
            if (!dependency.Matched)
                return null;

            return dependency.Symbol is MixinMetadata dependencyMixin && dependency.File != null
                ? (dependencyMixin, dependency.File)
                : null;
        }

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var moduleFile = _moduleRegistry.GetModule(moduleName)?.BytecodeFile;
            var importedMixin = moduleFile?.Mixins.FirstOrDefault(candidate => candidate.Name == mixinName);
            if (importedMixin != null)
                return (importedMixin, moduleFile!);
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

        bool requiresPropertyInitGuard = false;
        foreach (var (current, _) in hierarchy)
        {
            foreach (var method in current.Methods)
            {
                if (method.Name.StartsWith(Old8Lang.AST.PropertyRuntime.InitSetterPrefix, StringComparison.Ordinal))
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
            if (fieldNames[i].StartsWith(Old8Lang.AST.PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal))
            {
                requiredMarkerSlots.Add(i);
            }
        }

        layout.RequiredMarkerSlotIndices = requiredMarkerSlots.Count == 0 ? [] : requiredMarkerSlots.ToArray();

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
        List<Core.VmValue> defaultSlots,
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
    private sealed record DeferredFieldDefaultEntry(string FieldName, FunctionMetadata Function, ConstantPool ConstantPool);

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
            throw new Old8Lang.Error.AttributeError(new SourcePosition(), tagName, classMetadata.Name);
        }
        if (tag.Fields.Count > 0)
        {
            throw new Old8Lang.Error.ArgumentError(new SourcePosition(),
                $"union 标签 '{classMetadata.Name}.{tagName}' 需要负载，必须使用构造语法");
        }

        var classFile = ResolveClassFile(classMetadata);
        var layout = GetOrBuildClassLayout(classMetadata, classFile);
        var instance = AllocateObjectInstanceFromLayout(classMetadata, layout);
        var tagField = Old8Lang.AST.PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.TagFieldName);
        instance.TrySetFieldVmValue(tagField, Old8Lang.Bytecode.Core.VmValue.FromObject(tagName));
        if (!instance.HasField(tagField))
        {
            instance.Fields[tagField] = tagName;
        }
        var maxArity = classMetadata.UnionTags.Count == 0
            ? 0
            : classMetadata.UnionTags.Max(candidate => candidate.Fields.Count);
        for (var i = 0; i < maxArity; i++)
        {
            var argField = Old8Lang.AST.PropertyRuntime.BackingFieldName(UnionRuntimeSyntax.ArgFieldName(i));
            if (!instance.TrySetFieldVmValue(argField, Old8Lang.Bytecode.Core.VmValue.FromObject(null)))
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

    /// <summary>
    /// 验证构造函数参数类型
    /// </summary>

}
