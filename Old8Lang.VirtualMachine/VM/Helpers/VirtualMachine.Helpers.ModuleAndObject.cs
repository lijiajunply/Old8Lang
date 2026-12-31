using Old8Lang.Bytecode.Core;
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
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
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
                catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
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
                var moduleVM = Create(moduleBytecode, _jitPolicy, _baseDirectory, _standardLibraries, _dslPlugins);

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

                // 执行模块初始化：模块产物快照只在本模块初始化期间生效，返回后恢复调用方别名表。
                var aliasSnapshot = Old8Lang.TypeSystem.TypeAliasRuntime.SaveSnapshot();
                try
                {
                    moduleVM.Execute();
                }
                finally
                {
                    Old8Lang.TypeSystem.TypeAliasRuntime.RestoreSnapshot(aliasSnapshot);
                }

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

            method = SelectOverloadedMethod(metadata.StaticMethods, methodName, args, 0, namedArgCount,
                requireValidMatch: true);
            if (method != null)
            {
                return metadata;
            }
        }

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
}

