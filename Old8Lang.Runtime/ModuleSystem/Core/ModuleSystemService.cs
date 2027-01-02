using Old8Lang.ModuleSystem.Loading;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.Symbols;
using Old8Lang.Interpreter;
using Old8Lang.Error;
using Old8Lang.AST.Statement;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.AnyValues;

using Old8Lang.AST.Visitor;

namespace Old8Lang.ModuleSystem.Core;

/// <summary>
/// 模块系统服务 - 提供统一的模块管理接口
/// 整合了解析、加载和符号管理功能
/// </summary>
public partial class ModuleSystemService
{
    private readonly ModuleLoader _loader = new();
    private readonly SymbolExtractor _symbolExtractor = new();
    private readonly SymbolRegistry _symbolRegistry = new();

    /// <summary>
    /// 导入模块的完整流程
    /// </summary>
    public ModuleImportResult ImportModule(
        string moduleName,
        VariateManager manager,
        ImportOptions options)
    {
        var result = new ModuleImportResult { ModuleName = moduleName };

        try
        {
            // 1. 解析模块
            var resolver = new ModuleResolver(manager.StandardLibraries);
            var resolution = resolver.ResolveModule(moduleName, manager.Path, manager);
            result.ResolutionResult = resolution;

            if (!resolution.IsSuccess)
            {
                // 使用新的构造函数，提供详细的错误信息
                result.Error = new ImportError(default(SourcePosition), moduleName, resolution);
                return result;
            }

            // 2. 处理不同类型的模块
            switch (resolution.ModuleType)
            {
                case ModuleType.StandardLibrary:
                    return HandleStandardLibraryImport(moduleName, manager, options, result);

                case ModuleType.LocalFile:
                case ModuleType.ThirdPartyPackage:
                case ModuleType.Submodule:
                    return HandleLocalModuleImport(
                        resolution.ResolvedPath!,
                        manager,
                        options,
                        result,
                        resolution.PackageInfo?.PackageName);

                default:
                    result.Error = new ImportError(default, moduleName, "未知的模块类型");
                    return result;
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            result.Error = ex;
            return result;
        }
    }

    /// <summary>
    /// 处理标准库导入
    /// </summary>
    private ModuleImportResult HandleStandardLibraryImport(
        string moduleName,
        VariateManager manager,
        ImportOptions options,
        ModuleImportResult result)
    {
        var sourceInfo = manager.StandardLibraries.GetLibraryInfo(moduleName);
        if (sourceInfo?.SourceCode is not null)
        {
            StandardLibraryLoader.ExecuteSourceModule(moduleName, sourceInfo, manager);
        }

        if (StandardLibraryLoader.TryLoadStandardLibrary(moduleName, manager, out var stdModule))
        {
            result.ModuleObject = stdModule;
            result.IsSuccess = true;

            // 注册到作用域
            if (options.ModuleAlias is not null)
            {
                _symbolRegistry.RegisterModule(manager, options.ModuleAlias, stdModule);
            }
            else if (!options.IsFromClause)
            {
                _symbolRegistry.RegisterModule(manager, moduleName, stdModule);
            }
            else if (stdModule is UnifiedModule fromModule && options.ImportSpecifiers is { Count: > 0 })
            {
                // import { F as G } from "Module"：按（别名）把符号登记到当前作用域
                foreach (var specifierName in options.ImportSpecifiers)
                {
                    var symbol = fromModule.GetSymbol(specifierName);
                    if (symbol is null)
                    {
                        result.IsSuccess = false;
                        result.Error = new ImportError(default, moduleName,
                            $"模块 '{moduleName}' 中未找到符号 '{specifierName}'");
                        return result;
                    }

                    var localName = options.SymbolAliases?.GetValueOrDefault(specifierName) ?? specifierName;
                    manager.Scopes[^1][localName] = symbol;
                    manager.MarkImportedSymbol(localName);
                }
            }
        }
        else
        {
            result.Error = new ImportError(default, moduleName, "标准库加载失败");
        }

        return result;
    }

    /// <summary>
    /// 处理本地模块导入
    /// </summary>
    private ModuleImportResult HandleLocalModuleImport(
        string modulePath,
        VariateManager manager,
        ImportOptions options,
        ModuleImportResult result,
        string? explicitModuleName = null)
    {
        // 获取绝对路径用于循环依赖检测
        var absolutePath = Path.GetFullPath(modulePath);
        var effectiveModuleName = !string.IsNullOrWhiteSpace(explicitModuleName)
            ? explicitModuleName
            : Path.GetFileNameWithoutExtension(modulePath);

        // 先检查循环依赖（在加载前检查）
        if (manager.ImportStack.Contains(absolutePath))
        {
            result.Error = new ImportError(default, modulePath, manager.ImportStack);
            return result;
        }

        // 加载模块（不会执行，只解析）
        var loadResult = _loader.LoadModule(modulePath, manager);
        if (!loadResult.IsSuccess || loadResult.Block is null)
        {
            result.Error = loadResult.Error ?? new ImportError(default, modulePath, "模块加载失败");
            return result;
        }

        result.Block = loadResult.Block;
        result.IsFromCache = loadResult.IsFromCache;

        // 模块在当前管理器里已经执行过：只重新登记符号，不重复执行模块体。
        // 重复执行会让模块里的赋值落回外层作用域（变量已存在时会向上写），
        // 结果反而是"符号不存在"（旧实现就是这么失败的）。
        if (manager.LoadedModuleExports.TryGetValue(absolutePath, out var knownExports))
        {
            manager.LoadedModuleProviders.TryGetValue(absolutePath, out var knownProvider);
            var cachedResult = RegisterKnownModuleSymbols(absolutePath, knownExports, knownProvider, manager, options, result, effectiveModuleName);
            if (cachedResult is not null)
            {
                return cachedResult;
            }
            // 无法从已知导出恢复时继续走下面的重新执行路径（防御性兜底）
        }

        // 执行模块代码（需要在 ImportStack 保护下执行，防止循环依赖）
        manager.ImportStack.Push(absolutePath);
        try
        {
            // 执行模块并提取符号
            if (options.IsFromClause)
            {
                // 命名导入：与别名导入一致，在独立模块作用域中执行，
                // 避免不同模块的同名类/函数/变量在调用方导入表中冲突。
                var moduleManager = CreateIsolatedModuleManager(manager, absolutePath);
                ExecuteModuleWithTypeAliases(loadResult.Block, moduleManager);

                HashSet<string> importedAliasNames;
                if (options.ImportSpecifiers is { Count: > 0 })
                {
                    importedAliasNames = TypeSystem.TypeAliasRuntime.ImportModuleAliases(loadResult.Block,
                        options.ImportSpecifiers, options.SymbolAliases);
                }
                else
                {
                    TypeSystem.TypeAliasRuntime.ImportAllModuleAliases(loadResult.Block, allowShadow: false);
                    importedAliasNames = new HashSet<string>(StringComparer.Ordinal);
                }
                var newImportInfos = moduleManager.ImportInfos.ToList();
                var isWildcardImport = options.ImportSpecifiers is null || options.ImportSpecifiers.Count == 0;
                if (isWildcardImport)
                {
                    _symbolExtractor.WrapConstantsAsImportInfo(moduleManager, newImportInfos);
                }

                // 同一个模块导出的函数共享模块捕获作用域：函数之间的写回互相可见。
                var moduleCaptureScope = moduleManager.Clone();
                UpdateFunctionCapturedScopes(newImportInfos, moduleManager, bindUnboundFunctions: true,
                    captureScope: moduleCaptureScope);

                var moduleName = Path.GetFileNameWithoutExtension(modulePath);
                Dictionary<string, LangValueType> symbols;
                if (options.ImportSpecifiers is not null && options.ImportSpecifiers.Count > 0)
                {
                    var valueSpecifiers = options.ImportSpecifiers
                        .Where(name => !importedAliasNames.Contains(name))
                        .ToList();
                    symbols = valueSpecifiers.Count > 0
                        ? _symbolExtractor.ExtractSpecificSymbols(moduleManager, valueSpecifiers, moduleName,
                            newImportInfos)
                        : new Dictionary<string, LangValueType>();
                }
                else
                {
                    symbols = ExtractSymbolsFromNewImportInfos(newImportInfos, moduleManager);
                }

                result.ExtractedSymbols = symbols;
                manager.LoadedModuleExports[absolutePath] =
                    ExtractSymbolsFromNewImportInfos(newImportInfos, moduleManager);
                manager.LoadedModuleProviders[absolutePath] = moduleManager;

                // 类/混合/接口不灌入调用方全局导入表：只按可见本地名登记到作用域，
                // 避免不同模块同名类互相冲突或泄漏原名；函数仍按解释器既有调用表登记。
                IEnumerable<ImportInfo> infosToMerge = moduleManager.ImportInfos;
                if (options.ImportSpecifiers is { Count: > 0 } importedNames)
                {
                    var requested = new HashSet<string>(importedNames, StringComparer.Ordinal);
                    infosToMerge = moduleManager.ImportInfos.Where(info =>
                        GetImportFunctionName(info) is not { } functionName || requested.Contains(functionName));
                }
                MergeSelectiveModuleImportInfos(manager, infosToMerge);
                var parentScope = manager.Scopes[^1];
                if (options.SymbolAliases is { Count: > 0 })
                {
                    foreach (var (originalName, value) in symbols)
                    {
                        var name = options.SymbolAliases.GetValueOrDefault(originalName, originalName);
                        parentScope[name] = UnwrapConstant(value);
                        manager.MarkImportedSymbol(name);
                        if (manager.IsModuleScope && IsSharedModuleVariable(value))
                        {
                            manager.LinkSharedBinding(name, moduleManager, originalName);
                        }
                    }
                }
                else
                {
                    foreach (var (name, value) in symbols)
                    {
                        parentScope[name] = UnwrapConstant(value);
                        manager.MarkImportedSymbol(name);
                        if (manager.IsModuleScope && IsSharedModuleVariable(value))
                        {
                            manager.LinkSharedBinding(name, moduleManager, name);
                        }
                    }
                }

                result.IsSuccess = true;
            }
            else if (options.ModuleAlias is not null)
            {
                // 带别名的导入: import "module" as alias
                // 在独立模块作用域中执行，避免不同模块的同名顶层变量互相覆盖或污染调用者作用域
                var moduleManager = CreateIsolatedModuleManager(manager, absolutePath);
                ExecuteModuleWithTypeAliases(loadResult.Block, moduleManager);

                // 更新模块内函数的捕获作用域，使模块函数持续绑定到本模块作用域
                UpdateFunctionCapturedScopes([.. moduleManager.ImportInfos], moduleManager, bindUnboundFunctions: true);

                // 提取符号创建模块对象
                var symbols = _symbolExtractor.ExtractSymbols(moduleManager);
                var moduleObj = UnifiedModule.FromSymbols(effectiveModuleName, symbols, default, moduleManager,
                    moduleManager);
                _symbolRegistry.RegisterModule(manager, options.ModuleAlias, moduleObj);
                result.ModuleObject = moduleObj;
                result.IsSuccess = true;
                manager.LoadedModuleExports[absolutePath] = symbols;
                manager.LoadedModuleProviders[absolutePath] = moduleManager;
            }
            else
            {
                // 普通导入: import "module"
                // 模块体在独立作用域中执行（其内部函数绑定到自身模块作用域，不会被其它模块同名变量覆盖），
                // 同时按 Old8Lang 语义注册模块对象并将导出符号注入当前作用域供直接调用与级联再导出。
                var moduleManager = CreateIsolatedModuleManager(manager, absolutePath);
                ExecuteModuleWithTypeAliases(loadResult.Block, moduleManager);

                TypeSystem.TypeAliasRuntime.ImportAllModuleAliases(loadResult.Block, allowShadow: false);

                // 与 from 子句共用同一份模块捕获作用域：各函数独立克隆会留下重绑前的导入表，
                // 模块函数经由导入函数写回提供方时读到的仍是旧环境（普通导入写回不传播）。
                var moduleCaptureScope = moduleManager.Clone();
                UpdateFunctionCapturedScopes([.. moduleManager.ImportInfos], moduleManager,
                    bindUnboundFunctions: true, captureScope: moduleCaptureScope);

                // 提取符号创建模块对象
                var symbols = _symbolExtractor.ExtractSymbols(moduleManager);
                var moduleObj = UnifiedModule.FromSymbols(effectiveModuleName, symbols, default, moduleManager,
                    moduleManager);
                _symbolRegistry.RegisterModule(manager, effectiveModuleName, moduleObj);
                RegisterPlainImportSymbols(manager, symbols, moduleManager);
                result.ModuleObject = moduleObj;
                result.IsSuccess = true;
                manager.LoadedModuleExports[absolutePath] = symbols;
                manager.LoadedModuleProviders[absolutePath] = moduleManager;
            }
        }
        finally
        {
            manager.ImportStack.Pop();
        }

        return result;
    }

    /// <summary>
    /// 已执行过的模块再次被导入时，直接从已知导出恢复符号，不再执行模块体。
    /// </summary>
    /// <returns>导入结果；如果无法从已知导出恢复（需要重新执行模块）则返回 null。</returns>
    private ModuleImportResult? RegisterKnownModuleSymbols(
        string absolutePath,
        Dictionary<string, LangValueType> knownExports,
        VariateManager? knownProvider,
        VariateManager manager,
        ImportOptions options,
        ModuleImportResult result,
        string? explicitModuleName = null)
    {
        var moduleName = !string.IsNullOrWhiteSpace(explicitModuleName)
            ? explicitModuleName
            : Path.GetFileNameWithoutExtension(absolutePath);
        var isWildcard = options.ImportSpecifiers is null || options.ImportSpecifiers.Count == 0;

        // 命名导入按指定符号取；通配符导入取模块的全部导出
        var requestedNames = isWildcard ? knownExports.Keys.ToList() : [.. options.ImportSpecifiers!];

        var symbols = new Dictionary<string, LangValueType>();
        var missing = new List<string>();

        foreach (var symbolName in requestedNames)
        {
            // 导入是值拷贝（与首次导入一致）：直接取模块导出时的值，
            // 不去当前作用域找同名变量，避免误把无关的全局变量当成模块导出。
            if (knownExports.TryGetValue(symbolName, out var storedValue))
            {
                symbols[symbolName] = storedValue;
                continue;
            }

            missing.Add(symbolName);
        }

        if (missing.Count > 0)
        {
            return null;
        }

        if (options.ModuleAlias is not null)
        {
            // import "module" as alias：重建模块对象
            var provider = knownProvider ?? manager;
            var moduleObj = UnifiedModule.FromSymbols(moduleName, symbols, default, provider, knownProvider);
            _symbolRegistry.RegisterModule(manager, options.ModuleAlias, moduleObj);
            result.ModuleObject = moduleObj;
        }
        else if (options.IsFromClause)
        {
            // import { a as b } from "module"：直接登记到当前作用域
            var currentScope = manager.Scopes[^1];
            foreach (var (originalName, value) in symbols)
            {
                var name = options.SymbolAliases?.GetValueOrDefault(originalName) ?? originalName;
                currentScope[name] = UnwrapConstant(value);
                manager.MarkImportedSymbol(name);
                if (manager.IsModuleScope && knownProvider is not null && IsSharedModuleVariable(value))
                {
                    manager.LinkSharedBinding(name, knownProvider, originalName);
                }
            }
        }
        else
        {
            // import "module"：重建模块对象，并将导出符号注入当前作用域
            var provider = knownProvider ?? manager;
            var moduleObj = UnifiedModule.FromSymbols(moduleName, symbols, default, provider, knownProvider);
            _symbolRegistry.RegisterModule(manager, moduleName, moduleObj);
            RegisterPlainImportSymbols(manager, symbols, knownProvider);
            result.ModuleObject = moduleObj;
        }

        result.ExtractedSymbols = symbols;
        result.IsSuccess = true;
        return result;
    }

    private static LangValueType UnwrapConstant(LangValueType value) =>
        value is ConstantLangValue constant ? constant.Value : value;

    private static void MergeSelectiveModuleImportInfos(
        VariateManager manager,
        IEnumerable<ImportInfo> moduleImportInfos)
    {
        foreach (var importInfo in moduleImportInfos)
        {
            if (importInfo.Position.FileName == Execution.ResultPrelude.FileName)
            {
                continue;
            }

            // 类型模板按调用方可见名（选择性原名/别名）绑定到作用域，不进入全局导入表，
            // 避免不同模块同名类在同一导入表里报重复定义。
            if (importInfo is TypeTemplate)
            {
                continue;
            }

            // 同名选择性导入按导入顺序后者覆盖前者：旧路径在调用方导入表上按函数名重绑，
            // 各别名在作用域中保留导入当时绑定的函数快照。
            var importedName = importInfo switch
            {
                FuncLangValue { Id: not null } func => func.Id.IdName,
                AsyncFuncLangValue { Id: not null } asyncFunc => asyncFunc.Id.IdName,
                _ => null
            };
            if (importedName is not null)
            {
                var currentInfos = manager.ImportInfos.ToList();
                var existingIndex = currentInfos.FindIndex(info => GetImportFunctionName(info) == importedName);
                if (existingIndex < 0)
                {
                    manager.AddClassAndFunc(importInfo);
                }
                else
                {
                    currentInfos[existingIndex] = importInfo;
                    currentInfos.RemoveAll(info => !ReferenceEquals(info, importInfo) &&
                        GetImportFunctionName(info) == importedName);
                    manager.ClearImportInfos();
                    manager.AddImportInfoRange(currentInfos);
                }

                continue;
            }

            if (!manager.ImportInfos.Contains(importInfo))
            {
                manager.AddClassAndFunc(importInfo);
            }
        }
    }

    private static string? GetImportFunctionName(ImportInfo info) => info switch
    {
        FuncLangValue { Id: not null } func => func.Id.IdName,
        AsyncFuncLangValue { Id: not null } asyncFunc => asyncFunc.Id.IdName,
        _ => null
    };

    private static void RegisterSelectiveImportedTypes(
        VariateManager manager,
        Dictionary<string, LangValueType> symbols)
    {
        foreach (var value in symbols.Values)
        {
            if (value is TypeTemplate template)
            {
                RegisterLegacySelectiveTypeTemplate(manager, template);
            }
        }
    }

    private static void RegisterLegacySelectiveTypeTemplate(VariateManager manager, TypeTemplate template)
    {
        // union 不进入调用方导入表：不同模块的同名联合类型按声明身份隔离。
        if (template.IsUnion)
        {
            return;
        }

        var existing = manager.ImportInfos.OfType<TypeTemplate>()
            .FirstOrDefault(item => item.ClassName == template.ClassName);
        if (existing is not null)
        {
            if (ReferenceEquals(existing, template))
            {
                return;
            }

            throw new DuplicateNameError(template.Position, template.ClassName, "类");
        }

        manager.AddClassAndFunc(template);
    }

    private static void RegisterPlainImportSymbols(
        VariateManager manager,
        Dictionary<string, LangValueType> symbols,
        VariateManager? provider = null)
    {
        var currentScope = manager.Scopes[^1];
        foreach (var (symbolName, symbolValue) in symbols)
        {
            // 契约（三模式一致）：普通 import "mod" 把模块导出（含顶层变量）提升到导入方作用域；
            // 跨模块同名顶层变量按导入顺序后者覆盖。模块别名成员与选择性导入仍按各自模块快照解析。
            currentScope[symbolName] = symbolValue;
            manager.MarkImportedSymbol(symbolName);
            if (manager.IsModuleScope && provider is not null && IsSharedModuleVariable(symbolValue))
            {
                manager.LinkSharedBinding(symbolName, provider, symbolName);
            }
            if (symbolValue is ImportInfo importInfo && !manager.ImportInfos.Contains(importInfo))
            {
                manager.AddClassAndFunc(importInfo);
            }
        }
    }

    private static bool IsSharedModuleVariable(LangValueType value) =>
        value is not (ImportInfo or IModuleObject) && !SymbolExtractor.IsPresetBuiltinStatic(value);

    /// <summary>
    /// 获取解析器
    /// </summary>
    public ModuleResolver Resolver => new();

    /// <summary>
    /// 获取加载器
    /// </summary>
    public ModuleLoader Loader => _loader;

    /// <summary>
    /// 获取符号提取器
    /// </summary>
    public SymbolExtractor SymbolExtractor => _symbolExtractor;

    /// <summary>
    /// 获取符号注册器
    /// </summary>
    public SymbolRegistry SymbolRegistry => _symbolRegistry;

    /// <summary>
    /// 为被导入模块创建独立的作用域管理器，共享宿主目录、循环依赖栈与已加载模块导出表。
    /// </summary>
    private static VariateManager CreateIsolatedModuleManager(VariateManager callerManager, string moduleAbsolutePath)
    {
        var manager = new VariateManager
        {
            LangInfo = callerManager.LangInfo,
            StandardLibraries = callerManager.StandardLibraries,
            DslPlugins = callerManager.DslPlugins,
            Extensions = callerManager.Extensions,
            Path = moduleAbsolutePath,
            Interpreter = callerManager.Interpreter,
            ImportStack = callerManager.ImportStack,
            LoadedModuleExports = callerManager.LoadedModuleExports,
            LoadedModuleProviders = callerManager.LoadedModuleProviders,
            IsModuleScope = true
        };
        // 模块作用域独立，但静态内建类（Task/Thread/Assert 等）与主脚本一致可见（CMD-111）。
        manager.Set(new LangId("Task"), Old8Lang.AST.Expression.StaticValues.TaskClassLangValue.GetInstance());
        manager.Set(new LangId("DateTime"), Old8Lang.AST.Expression.Value.DateTimeClassLangValue.GetInstance());
        manager.Set(new LangId("TimeSpan"), Old8Lang.AST.Expression.Value.TimeSpanClassLangValue.GetInstance());
        manager.Set(new LangId("Thread"), Old8Lang.AST.Expression.StaticValues.ThreadClassLangValue.GetInstance());
        manager.Set(new LangId("TaskScheduler"),
            Old8Lang.AST.Expression.StaticValues.TaskSchedulerClassLangValue.GetInstance());
        manager.Set(new LangId("Bytes"),
            Old8Lang.AST.Expression.StaticValues.BytesConstructor.GetInstance());
        manager.Set(new LangId("CancellationTokenSource"),
            Old8Lang.AST.Expression.StaticValues.CancellationTokenSourceConstructor.GetInstance());
        manager.Set(new LangId("TaskCompletionSource"),
            Old8Lang.AST.Expression.StaticValues.TaskCompletionSourceConstructor.GetInstance());
        manager.Set(new LangId("Assert"), Old8Lang.AST.Expression.StaticValues.AssertClassLangValue.GetInstance());
        manager.Set(new LangId("TestRunner"),
            Old8Lang.AST.Expression.StaticValues.TestRunnerClassLangValue.GetInstance());
        manager.Set(new LangId("Mock"), Old8Lang.AST.Expression.StaticValues.MockLibClassLangValue.GetInstance());
        return manager;
    }

    /// <summary>
    /// 更新函数的 CapturedScope，确保它们包含模块中定义的所有变量
    /// </summary>
    /// <param name="importInfos">新增的 ImportInfo 列表</param>
    /// <param name="manager">当前的变量管理器（包含模块执行后的完整作用域）</param>
    /// <param name="bindUnboundFunctions">是否同时为尚未绑定捕获作用域的模块顶层函数绑定作用域</param>
    /// <param name="captureScope">
    /// 供所有被更新的函数共享的捕获作用域。为空时为每个函数单独克隆 <paramref name="manager"/>；
    /// 传入共享实例可让同一模块的多个函数读写同一份模块状态。
    /// </param>
    private static void UpdateFunctionCapturedScopes(
        List<ImportInfo> importInfos,
        VariateManager manager,
        bool bindUnboundFunctions = false,
        VariateManager? captureScope = null)
    {
        // 创建一个映射，用于跟踪需要更新的函数
        var updatedFunctions = new Dictionary<string, ImportInfo>();

        // 遍历所有新增的 ImportInfo
        for (int i = 0; i < importInfos.Count; i++)
        {
            var importInfo = importInfos[i];

            // 只处理 FuncLangValue；原生方法（Method 非空）不需要捕获作用域，重新包装会丢掉方法签名。
            if (importInfo is FuncLangValue { Method: not null })
            {
                continue;
            }

            if (importInfo is FuncLangValue func && (bindUnboundFunctions || func.GetCapturedScope() is not null))
            {
                // 创建新的函数副本，使用当前的完整作用域
                var updatedFunc = new FuncLangValue(
                    func.Id,
                    func.Ids ?? [],
                    func.BlockStatement,
                    func.GenericParameters,
                    func.Position,
                    func.Id is null) // IsLambda
                {
                    CapturedScope = captureScope ?? manager.Clone(),
                    DocComment = func.DocComment,
                    Decorators = func.Decorators,
                    TypeArgumentMapping = func.TypeArgumentMapping,
                    Contract = func.Contract,
                    OwnerContract = func.OwnerContract,
                    ContractSyntax = func.ContractSyntax
                };

                // 替换列表中的函数
                importInfos[i] = updatedFunc;

                // 记录需要更新的函数
                if (func.Id?.IdName is not null)
                {
                    updatedFunctions[func.Id.IdName] = updatedFunc;
                }
            }
            // 同样处理 AsyncFuncLangValue
            else if (importInfo is AsyncFuncLangValue asyncFunc && (bindUnboundFunctions || asyncFunc.GetCapturedScope() is not null))
            {
                // 创建新的异步函数副本，使用当前的完整作用域
                var updatedAsyncFunc = new AsyncFuncLangValue(
                    asyncFunc.Id,
                    asyncFunc.Ids ?? [],
                    asyncFunc.BlockStatement,
                    asyncFunc.Position)
                {
                    CapturedScope = captureScope ?? manager.Clone(),
                    DocComment = asyncFunc.DocComment,
                    Decorators = asyncFunc.Decorators
                };

                // 替换列表中的函数
                importInfos[i] = updatedAsyncFunc;

                // 记录需要更新的函数
                if (asyncFunc.Id?.IdName is not null)
                {
                    updatedFunctions[asyncFunc.Id.IdName] = updatedAsyncFunc;
                }
            }
        }

        // 更新 manager.ImportInfos 中对应的函数
        if (updatedFunctions.Count > 0)
        {
            var importInfosList = manager.ImportInfos.ToList();
            bool hasChanges = false;

            for (int i = 0; i < importInfosList.Count; i++)
            {
                var info = importInfosList[i];
                string? funcName = info switch
                {
                    FuncLangValue f => f.Id?.IdName,
                    AsyncFuncLangValue af => af.Id?.IdName,
                    _ => null
                };

                if (funcName is not null && updatedFunctions.TryGetValue(funcName, out var updatedFunc))
                {
                    importInfosList[i] = updatedFunc;
                    hasChanges = true;
                }
            }

            if (hasChanges)
            {
                manager.ClearImportInfos();
                manager.AddImportInfoRange(importInfosList);
            }
        }

        // 共享捕获作用域是在重绑前克隆的，其 ImportInfos 还指向旧的函数对象；
        // 模块内部按裸名调用其它模块函数（如 incTwice 里的 inc）会走这份列表，
        // 旧函数的闭包指向已弹出的模块帧，读模块顶层变量会报未定义。
        // 重绑完成后同步一次，使模块内部的裸名调用与导出符号使用同一份环境。
        if (captureScope is not null)
        {
            captureScope.ClearImportInfos();
            captureScope.AddImportInfoRange(manager.ImportInfos);
        }
    }

    /// <summary>
    /// 从新增的 ImportInfo 列表中提取符号（用于通配符导入）
    /// </summary>
    /// <param name="newImportInfos">新增的 ImportInfo 列表</param>
    /// <param name="manager">变量管理器</param>
    /// <returns>符号字典</returns>
    private static Dictionary<string, LangValueType> ExtractSymbolsFromNewImportInfos(
        List<ImportInfo> newImportInfos,
        VariateManager manager)
    {
        var symbols = new Dictionary<string, LangValueType>();

        // 1. 从当前作用域（模块作用域）中提取变量和常量
        if (manager.Scopes.Count > 0)
        {
            var currentScope = manager.Scopes[^1];
            foreach (var (name, value) in currentScope)
            {
                // 跳过模块对象与隔离模块预置的内建静态类
                if (value is IModuleObject || SymbolExtractor.IsPresetBuiltinStatic(value))
                {
                    continue;
                }

                symbols[name] = value;
            }
        }

        // 2. 从 newImportInfos 中提取函数和类
        foreach (var importInfo in newImportInfos)
        {
            string? symbolName = importInfo switch
            {
                FuncLangValue { Id: not null } func => func.Id.IdName,
                AsyncFuncLangValue { Id: not null } asyncFunc => asyncFunc.Id.IdName,
                TypeTemplate template => template.ClassName,
                NativeAnyLangValue nativeAny => nativeAny.RegisterName,
                NativeStaticAny staticAny => staticAny.ClassName,
                ConstantLangValue constant => constant.Name,
                UnifiedModule module => module.ModuleName,
                _ => null
            };

            if (symbolName is not null)
            {
                symbols[symbolName] = importInfo;
            }
        }

        return symbols;
    }
}
