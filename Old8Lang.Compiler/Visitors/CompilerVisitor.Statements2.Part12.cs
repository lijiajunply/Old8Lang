using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using System.Reflection.Emit;
using Old8Lang.Compiler.Helpers;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AsyncGeneration;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Execution;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using System.Reflection;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from CompilerVisitor.Statements2.Part6.</summary>
partial class CompilerVisitor
{

    /// <summary>
    /// 访问 ImportStatement 节点（编译器）
    /// </summary>
    public object? VisitImportStatement(ImportStatement node)
    {

        string moduleName = node.ImportString;
        bool isDirectory = false;

        // 优先级 1: 标准库（Old8LangLib 和 Old8Lang.NetLib）
        // 在 IL 模式下，标准库由 C# 运行时提供，但我们需要验证其是否可用
        // 编译器始终由宿主创建的解释器驱动；没有解释器时使用共享空目录，绝不读取进程默认目录。
        var standardLibraries = local.Interpreter?.Manager.StandardLibraries ?? StandardLibraryCatalog.Empty;
        if (standardLibraries.IsStandardLibrary(moduleName))
        {
            if (standardLibraries.GetLibraryInfo(moduleName)?.InterpreterOnly == true)
            {
                throw new ModeUnsupportedError(node.Position, "IL", $"GUI 入口（模块 '{moduleName}'）");
            }

            // 验证标准库是否可用（程序集和类是否存在）
            if (!StandardLibraryLoader.ValidateStandardLibrary(moduleName, out var errorMessage, standardLibraries))
            {
                throw new ImportError(node.Position, moduleName,
                    $"编译时验证失败: {errorMessage}\n\n" +
                    "请确保标准库程序集已正确部署到运行时目录。");
            }

            if (!node.FromClause && StandardLibraryLoader.TryLoadStandardLibrary(
                    moduleName, new VariateManager { StandardLibraries = standardLibraries }, out var standardModule))
                local.GlobalStaticClasses[node.ModuleAlias ?? moduleName] = standardModule;
            else if (node.FromClause && StandardLibraryLoader.TryLoadStandardLibrary(
                         moduleName, new VariateManager { StandardLibraries = standardLibraries },
                         out var fromModule) && fromModule is UnifiedModule fromLibrary)
            {
                // import { F as G } from "Module"：把函数符号以别名登记，调用点按标准库函数发射
                foreach (var specifier in node.Specifiers)
                {
                    var symbol = fromLibrary.GetSymbol(specifier.Name)
                                 ?? throw new ImportError(node.Position, moduleName,
                                     $"模块 '{moduleName}' 中未找到符号 '{specifier.Name}'");
                    local.GlobalStaticClasses[specifier.Alias] = symbol;
                }
            }

            return null;
        }

        // 非顶层的模块别名导入（if/函数体里的 import "mod" as m）：顶层已在 Compiler 入口
        // 统一预登记；这里补上块内的同口径登记，否则别名成员访问会落到「变量未声明」。
        if (node.GetModuleAlias() is { } nestedAlias &&
            !local.ModuleAliases.Contains(nestedAlias) &&
            local.Interpreter is not null)
        {
            // 解释器按 manager.Path 解析相对模块路径；模块体内联期间它必须指向当前模块文件，
            // 否则模块目录与进程工作目录不同时（例如测试的临时目录）会报「无法导入模块」。
            var interpreterManager = local.Interpreter.Manager;
            var interpreterPath = interpreterManager.Path;
            interpreterManager.Path = local.FilePath;
            try
            {
                node.Accept(RuntimeVisitors.CreateInterpreter(interpreterManager));
            }
            finally
            {
                interpreterManager.Path = interpreterPath;
            }

            local.ModuleAliases.Add(nestedAlias);
        }

        // 使用 ModuleResolver 进行统一的模块解析
        var resolver = new ModuleResolver(standardLibraries);
        var resolution = resolver.ResolveModule(moduleName, local.FilePath);

        // 如果解析失败，抛出详细错误
        if (!resolution.IsSuccess)
        {
            throw new ImportError(node.Position, moduleName, resolution);
        }

        // 处理不同类型的模块
        string? resolvedPath = resolution.ResolvedPath;

        // 对于本地文件、第三方包和子模块，继续处理
        if (string.IsNullOrEmpty(resolvedPath))
        {
            // 这种情况不应该发生，因为 IsSuccess 为 false 时已经抛出异常
            throw new ImportError(node.Position, moduleName, "模块解析失败，但未提供详细信息");
        }

        // 获取绝对路径作为缓存键
        var moduleAbsolutePath = Path.GetFullPath(resolvedPath);

        // 循环导入：缓存块会沿 ImportStatement 互相展开，必须在进入前拦截。
        if (!local.ModuleImportStack.Add(moduleAbsolutePath))
        {
            throw new ImportError(node.Position, moduleName,
                $"检测到循环依赖：模块 '{moduleName}' 正在导入中");
        }

        // 别名导入只绑定别名对象、选择性导入只绑定列表内的名字（与解释器/VM 一致）：
        // 只有普通导入把模块顶层变量整体提升为导入方裸名。
        var isModuleAliasImport = node.GetModuleAlias() is not null;
        // 通配符 from（无符号列表）与普通导入一样提升模块全部导出。
        var isPlainImport = !isModuleAliasImport &&
                            (!node.FromClause || node.Specifiers.Count == 0);
        // 选择性导入只绑定列表内的符号，模块类不能以裸名泄漏；模块别名导入保持既有类表行为。
        var shouldHideModuleClasses = !isModuleAliasImport && node.FromClause && node.Specifiers.Count > 0;
        // 模块函数体可解析的导入变量名：普通导入不限，别名导入为空，选择性导入只含未改名的列表项。
        HashSet<string>? importedVariableFilter = isPlainImport
            ? null
            : isModuleAliasImport
                ? []
                : node.Specifiers.Where(s => s.Alias == s.Name)
                    .Select(s => s.Name)
                    .ToHashSet(StringComparer.Ordinal);

        try
        {
            // 检查模块缓存
            if (local.Interpreter?.ModuleCache.TryGetValue(moduleAbsolutePath, out var cachedBlock) == true)
            {
                // 使用缓存的模块
                var cachedOriginalPath = local.FilePath;
                local.FilePath = moduleAbsolutePath;
                // 缓存命中仍会重新发射模块内的声明（函数/类，GenerateImportIl 的 ImportStatements 部分），
                // 这些体里的模块变量必须按同一套「模块 + 变量名」隔离槽位解析，否则报「变量未声明」。
                var cachedModuleVariables = new HashSet<string>(StringComparer.Ordinal);
                foreach (var statement in cachedBlock.OtherStatements)
                {
                    CollectModuleAssignedNames(statement, cachedModuleVariables);
                }

                var cachedVariableMap = BuildModuleVariableMap(moduleAbsolutePath, cachedModuleVariables);
                var cachedPreviousModuleVariables = local.Globals?.ActiveModuleVariables;
                var cachedPreviousModuleImports = local.Globals?.ActiveModuleImports;
                if (local.Globals is not null)
                {
                    local.Globals.ActiveModuleVariables = cachedVariableMap;
                    // 缓存命中不再重放模块体，它自己 import 的变量沿用首次内联时记下的映射。
                    local.Globals.ActiveModuleImports = new Dictionary<string, string>(StringComparer.Ordinal);
                }

                try
                {
                    // 缓存命中：模块体已在首次导入时发射过，重复发射会让顶层副作用执行多次。
                    // 但仍会重发模块内的类声明，前向父链同样要先登记。
                    var cachedClassesBefore = new Dictionary<string, Type>(local.ClassVar, StringComparer.Ordinal);
                    var cachedGenericClassesBefore = new Dictionary<string, TypeTemplate>(local.GenericClasses, StringComparer.Ordinal);
                    RegisterForwardClassDeclarations(cachedBlock, local);
                    cachedBlock.GenerateImportIl(ilGenerator, local, includeBody: false);
                    // 别名/选择性导入不把模块类泄漏成导入方裸名；只有普通导入才提升。
                    if (shouldHideModuleClasses)
                    {
                        RestoreClassTable(cachedClassesBefore);
                        RestoreGenericClassTable(cachedGenericClassesBefore);
                    }
                }
                finally
                {
                    if (local.Globals is not null)
                    {
                        local.Globals.ActiveModuleVariables = cachedPreviousModuleVariables;
                        local.Globals.ActiveModuleImports = cachedPreviousModuleImports;
                    }

                    local.FilePath = cachedOriginalPath;
                }

                var cachedModuleExports =
                    local.FileModuleExports.TryGetValue(moduleAbsolutePath, out var cachedRegistered)
                        ? cachedRegistered
                        : null;
                RegisterFileModuleAliases(node, cachedModuleExports);
                RegisterModuleAliasExports(node, cachedModuleExports);
                PropagateModuleVariableSlots(cachedModuleExports, importedVariableFilter);
                return null;
            }

            // 执行导入并缓存
            var code = isDirectory ? Apis.FromDirectory(moduleAbsolutePath) : Apis.FromFile(moduleAbsolutePath);
            var importOriginalPath = local.FilePath;
            // 解释器上下文的 Manager.Path 也要指向模块文件：模块体内的嵌套别名导入会走解释器侧
            // 路径解析，保持空值会退化成「相对当前工作目录」，与解释器/VM 按模块自身目录解析不一致。
            var importOriginalManagerPath = local.Interpreter?.Manager.Path ?? "";
            local.FilePath = moduleAbsolutePath;
            if (local.Interpreter is not null)
            {
                local.Interpreter.Manager.Path = moduleAbsolutePath;
            }
            try
            {
                var block = local.Interpreter?.BuildModule(code, moduleAbsolutePath);

                // 缓存模块
                if (block is not null && local.Interpreter is not null)
                {
                    local.Interpreter.ModuleCache[moduleAbsolutePath] = block;
                }

                var wasImportingModule = local.IsImportingModule;
                local.IsImportingModule = true;
                // 模块体首次内联会把导出直接登记进当前 LocalManager。快照内联前后的差异，
                // 得到「这个模块自身导出了什么」；重复导入命中缓存时必须按这份快照解析别名，
                // 否则同名符号已被后导入的模块覆盖，别名会全部指向最后一个模块。
                var delegatesBefore = new Dictionary<string, MethodInfo>(local.DelegateVar, StringComparer.Ordinal);
                var parametersBefore = new Dictionary<string, List<LangId>>(local.FuncParameters, StringComparer.Ordinal);
                var classesBefore = new Dictionary<string, Type>(local.ClassVar, StringComparer.Ordinal);
                var genericFunctionsBefore = new Dictionary<string, FuncLangValue>(local.GenericFunctions, StringComparer.Ordinal);
                var genericClassesBefore = new Dictionary<string, TypeTemplate>(local.GenericClasses, StringComparer.Ordinal);
                var localsBefore = new HashSet<string>(local.LocalVar.Keys, StringComparer.Ordinal);
                // 模块顶层变量：内联前先算出名字集合，供「模块 + 变量名」隔离槽位使用。
                // 必须在编译模块体之前建立映射，模块体的赋值、函数体读取才会归到本模块槽位。
                var moduleAssignedNames = new HashSet<string>(StringComparer.Ordinal);
                foreach (var statement in block?.OtherStatements ?? [])
                {
                    CollectModuleAssignedNames(statement, moduleAssignedNames);
                }

                var moduleVariableMap = BuildModuleVariableMap(moduleAbsolutePath, moduleAssignedNames);
                var previousModuleVariables = local.Globals?.ActiveModuleVariables;
                var previousModuleImports = local.Globals?.ActiveModuleImports;
                // 本模块 import 进来的模块变量：内联期间由内层导入逐个登记，
                // 内联结束后并入导出快照，供导入方的函数体绑定到提供方槽位。
                var moduleImports = new Dictionary<string, string>(StringComparer.Ordinal);
                if (local.Globals is not null)
                {
                    local.Globals.ActiveModuleVariables = moduleVariableMap;
                    local.Globals.ActiveModuleImports = moduleImports;
                }

                FileModuleExports freshExports;
                try
                {
                    // 模块函数在独立 DynamicMethod 中执行，只能通过全局槽位读取模块顶层变量；
                    // 入口程序的 GlobalVariableAnalysis 看不到被内联的模块块，必须先按模块补齐槽位。
                    if (block is not null)
                    {
                        MergeImportedModuleGlobals(block);
                    }

                    try
                    {
                        if (block is not null)
                        {
                            RegisterForwardClassDeclarations(block, local);
                        }

                        block?.GenerateImportIl(ilGenerator, local, includeBody: true);
                    }
                    finally
                    {
                        local.IsImportingModule = wasImportingModule;
                    }

                    freshExports = CaptureModuleExports(
                        delegatesBefore, parametersBefore, classesBefore, genericFunctionsBefore, genericClassesBefore);
                    // 别名/选择性导入只绑定别名/列表内符号：函数与泛型函数也不能以裸名泄漏进导入方，
                    // 否则模块内注入的 CaptureAsync 等私有辅助会覆盖导入方同名用户声明。
                    if (!isPlainImport)
                    {
                        RestoreDelegateTable(delegatesBefore);
                        RestoreFuncParameters(parametersBefore);
                        RestoreGenericFunctionTable(genericFunctionsBefore);
                    }
                    // 别名/选择性导入只绑定列表内的符号：模块类不能以裸名泄漏进导入方。
                    if (shouldHideModuleClasses)
                    {
                        RestoreClassTable(classesBefore);
                        RestoreGenericClassTable(genericClassesBefore);
                    }
                    // 契约（三模式一致）：普通 import "mod" 把模块顶层变量提升到导入方作用域
                    // （裸名可读、后导入者覆盖）；这里按模块另记一份值快照供选择性导入与别名使用，
                    // 并把提升到全局槽位的模块变量复制回导入方裸名绑定。
                    CaptureModuleVariables(freshExports, localsBefore, moduleAssignedNames, moduleVariableMap);
                    if (isPlainImport)
                    {
                        PromoteModuleVariables(freshExports);
                    }
                    // 该模块作用域里可读的模块变量（自己声明的优先，其次是自己 import 进来的）：
                    // 导入方的函数体要靠它把裸名绑定到提供方模块的槽位。
                    foreach (var (name, slotName) in moduleVariableMap)
                    {
                        freshExports.VariableSlots[name] = slotName;
                    }

                    foreach (var (name, slotName) in moduleImports)
                    {
                        freshExports.VariableSlots.TryAdd(name, slotName);
                    }

                    local.FileModuleExports[moduleAbsolutePath] = freshExports;
                }
                finally
                {
                    if (local.Globals is not null)
                    {
                        local.Globals.ActiveModuleVariables = previousModuleVariables;
                        local.Globals.ActiveModuleImports = previousModuleImports;
                    }
                }
            }
            finally
            {
                local.FilePath = importOriginalPath;
                if (local.Interpreter is not null)
                {
                    local.Interpreter.Manager.Path = importOriginalManagerPath;
                }
            }

            local.FileModuleExports.TryGetValue(moduleAbsolutePath, out var freshRegistered);
            RegisterFileModuleAliases(node, freshRegistered);
            RegisterModuleAliasExports(node, freshRegistered);
            PropagateModuleVariableSlots(freshRegistered, importedVariableFilter);

            return null;
        }
        finally
        {
            local.ModuleImportStack.Remove(moduleAbsolutePath);
        }
    }
}
