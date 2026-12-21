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

partial class CompilerVisitor
{
    /// <summary>
    /// 判断选择性导入的符号是否由该模块导出：优先按模块自身的导出快照查，
    /// 没有快照时退回当前作用域里的同名登记。
    /// </summary>
    private bool HasModuleExport(string name, FileModuleExports? exports)
    {
        if (exports is not null)
        {
            var functionPrefix = $"{name}$";
            return exports.Delegates.Keys.Any(key =>
                       key == name || key.StartsWith(functionPrefix, StringComparison.Ordinal)) ||
                   exports.Classes.ContainsKey(name) ||
                   exports.GenericFunctions.ContainsKey(name) ||
                   exports.GenericClasses.ContainsKey(name) ||
                   exports.Variables.ContainsKey(name);
        }

        return local.DelegateVar.ContainsKey(name) ||
               local.ClassVar.ContainsKey(name) ||
               local.GenericFunctions.ContainsKey(name) ||
               local.GenericClasses.ContainsKey(name) ||
               local.LocalVar.ContainsKey(name) ||
               local.GlobalStaticClasses.ContainsKey(name) ||
               (local.Globals is { } globals && globals.IsSlot(name));
    }

    /// <summary>
    /// 为 <c>import { name as alias } from "./file.old8"</c> 登记文件模块别名。
    /// </summary>
    /// <remarks>
    /// 文件模块的 IL 编译把模块体内联进当前方法：函数、类、泛型与模块变量都直接登记在
    /// 当前 <see cref="LocalManager"/> 的同名键下。这里把这些条目复制到别名键，
    /// 让 <c>alias(...)</c> / <c>alias.member</c> 按普通名字解析，与解释器/VM 的别名导入一致。
    /// 标准库的别名导入已在上方按 <c>GlobalStaticClasses</c> 单独处理，不会走到这里。
    /// </remarks>
    private void RegisterFileModuleAliases(ImportStatement node, FileModuleExports? exports)
    {
        if (!node.FromClause || node.Specifiers.Count == 0)
        {
            return;
        }

        foreach (var specifier in node.Specifiers)
        {
            var name = specifier.Name;
            var alias = specifier.Alias;
            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(alias))
            {
                continue;
            }

            // 缺失符号与解释器/VM 同口径报 IMPORT_ERROR；此前 IL 静默跳过，程序继续执行。
            if (!HasModuleExport(name, exports))
            {
                throw new ImportError(node.Position, node.ImportString,
                    $"模块 '{node.ImportString}' 中未找到符号 '{name}'");
            }

            // 显式选择性导入按导入顺序覆盖既有绑定（与解释器/VM 的「后导入覆盖先导入」一致）。
            // 别名与原名相同的条目也要重新绑定：普通导入可能已被后导入模块的同名符号覆盖，
            // 只有显式导入本身才能把该模块的定义/值带进作用域。
            RegisterFunctionAlias(name, alias, exports);
            RegisterClassAlias(name, alias, exports);
            RegisterGenericAlias(name, alias, exports);
            RegisterVariableAlias(name, alias, exports);
            if (alias != name)
            {
                RegisterStaticClassAlias(name, alias);
            }
        }
    }

    /// <summary>
    /// 登记模块别名到该模块自身导出快照的映射，供 <c>alias.member</c> 按模块解析。
    /// </summary>
    private void RegisterModuleAliasExports(ImportStatement node, FileModuleExports? exports)
    {
        if (exports is null || node.GetModuleAlias() is not { } alias)
        {
            return;
        }

        local.ModuleAliasExports[alias] = exports;
    }

    /// <summary>
    /// 入口块编译前，先把排在函数/类声明之后的静态导入所提供模块变量登记到入口作用域。
    /// </summary>
    /// <remarks>
    /// 静态导入在 AST 里被提升进 <see cref="BlockStatement.ImportStatements"/>，但列表仍保留源码顺序：
    /// 函数声明写在 import 之前时，<c>GenerateImportIl</c> 会先编译函数体，此时
    /// <see cref="GlobalVariableScope.ActiveModuleImports"/> 尚未建立，函数体里的裸名读取
    /// 会报「变量未声明」（批次 51）。这里在编译任何语句之前按模块补齐槽位与映射，
    /// 只登记元数据、不内联模块体，模块体仍由后面的 ImportStatement 按原顺序发射。
    /// 导入在声明之前时映射已随导入建立，无需重复处理。
    /// </remarks>
    private void PreRegisterImportedModuleVariables(BlockStatement node)
    {
        if (local.Globals is not { ActiveModuleImports: not null } globals || local.Interpreter is not { } interpreter)
        {
            return;
        }

        var hasPriorDeclaration = false;
        foreach (var statement in node.ImportStatements)
        {
            if (statement is not ImportStatement import)
            {
                hasPriorDeclaration = true;
                continue;
            }

            if (hasPriorDeclaration)
            {
                PreRegisterImportedModuleVariables(import, globals, interpreter);
            }
        }
    }

    /// <summary>
    /// 解析单个导入并登记其模块变量的隔离槽位与入口/当前作用域映射（不发射模块体）。
    /// </summary>
    private void PreRegisterImportedModuleVariables(
        ImportStatement import,
        GlobalVariableScope globals,
        ILangInterpreter interpreter)
    {
        // 别名导入只绑定别名对象、选择性导入只绑定列出的符号：都没有提升裸名模块变量，
        // 预登记会让解释器/VM 报名称错误的程序在 IL 下被静默放行。
        HashSet<string>? exposedNames = null;
        if (import.GetModuleAlias() is not null)
        {
            return;
        }

        if (import.FromClause)
        {
            // 只处理不带改名的选择性导入：改名后的裸名是导入方的副本，不能绑定模块存储。
            exposedNames = new HashSet<string>(
                import.Specifiers.Where(specifier => specifier.Name == specifier.Alias).Select(s => s.Name),
                StringComparer.Ordinal);
            if (exposedNames.Count == 0)
            {
                return;
            }
        }

        var standardLibraries = interpreter.Manager.StandardLibraries;
        if (standardLibraries.IsStandardLibrary(import.ImportString))
        {
            return;
        }

        ModuleResolutionResult resolution;
        try
        {
            resolution = new ModuleResolver(standardLibraries).ResolveModule(import.ImportString, local.FilePath);
        }
        catch
        {
            // 真正的 ImportStatement 编译会按原口径报告解析错误。
            return;
        }

        if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath))
        {
            return;
        }

        var moduleAbsolutePath = Path.GetFullPath(resolution.ResolvedPath);
        if (local.FileModuleExports.TryGetValue(moduleAbsolutePath, out var knownExports))
        {
            RegisterPreRegisteredVariableSlots(globals, knownExports.VariableSlots, exposedNames);
            return;
        }

        BlockStatement? block;
        try
        {
            var isDirectory = Directory.Exists(moduleAbsolutePath);
            var code = isDirectory ? Apis.FromDirectory(moduleAbsolutePath) : Apis.FromFile(moduleAbsolutePath);
            block = interpreter.BuildModule(code, moduleAbsolutePath);
        }
        catch
        {
            // 解析失败由真正的导入环节报错，这里只放弃预登记。
            return;
        }

        if (block is null)
        {
            return;
        }

        var moduleAssignedNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var statement in block.OtherStatements)
        {
            CollectModuleAssignedNames(statement, moduleAssignedNames);
        }

        var moduleVariableMap = BuildModuleVariableMap(moduleAbsolutePath, moduleAssignedNames);
        var previousModuleVariables = globals.ActiveModuleVariables;
        var previousModuleImports = globals.ActiveModuleImports;
        var previousPath = local.FilePath;
        globals.ActiveModuleVariables = moduleVariableMap;
        globals.ActiveModuleImports = new Dictionary<string, string>(StringComparer.Ordinal);
        local.FilePath = moduleAbsolutePath;
        try
        {
            // 与导入内联时同口径：模块函数体引用的顶层变量提升为模块隔离槽位。
            MergeImportedModuleGlobals(block);
        }
        finally
        {
            globals.ActiveModuleVariables = previousModuleVariables;
            globals.ActiveModuleImports = previousModuleImports;
            local.FilePath = previousPath;
        }

        RegisterPreRegisteredVariableSlots(globals, moduleVariableMap, exposedNames);
    }

    /// <summary>把预登记的模块变量映射并入当前作用域；后导入者覆盖先导入者。</summary>
    private static void RegisterPreRegisteredVariableSlots(
        GlobalVariableScope globals,
        IReadOnlyDictionary<string, string> variableSlots,
        HashSet<string>? exposedNames)
    {
        if (globals.ActiveModuleImports is not { } imports)
        {
            return;
        }

        foreach (var (name, slotName) in variableSlots)
        {
            if (name.Length == 0 || name[0] == '\u0001' || !globals.IsSlot(slotName))
            {
                continue;
            }

            if (exposedNames is not null && !exposedNames.Contains(name))
            {
                continue;
            }

            imports[name] = slotName;
        }
    }

    /// <summary>
    /// 把刚导入模块的模块变量并入「当前模块 import 进来的变量」映射。
    /// </summary>
    /// <remarks>
    /// 嵌套导入（A 导入 B，A 的导出函数读 B 的模块变量）时，B 的变量落在 B 自己的隔离槽位上。
    /// A 的函数体编译进独立 <c>DynamicMethod</c>，看不到内联时建立的裸名局部槽，
    /// 只能按本映射把裸名解析到 B 的槽位（同一份存储）。后导入者覆盖先导入者，
    /// 模块自己的声明优先级由 <see cref="GlobalVariableScope.ResolveSlotName"/> 保证；
    /// 入口作用域也带本映射（批次 50），入口函数体才能读到导入提升的模块变量。
    /// <paramref name="onlyNames"/> 非空时只传播其中的名字（选择性导入只含未改名的列表项）。
    /// </remarks>
    private void PropagateModuleVariableSlots(FileModuleExports? exports, HashSet<string>? onlyNames)
    {
        if (exports is null || local.Globals is not { } globals || globals.ActiveModuleImports is not { } imports)
        {
            return;
        }

        foreach (var (name, slotName) in exports.VariableSlots)
        {
            if (name.Length == 0 || name[0] == '\u0001' || !globals.IsSlot(slotName))
            {
                continue;
            }

            if (onlyNames is not null && !onlyNames.Contains(name))
            {
                continue;
            }

            imports[name] = slotName;
        }
    }

    /// <summary>
    /// 计算模块内联前后各符号表的差异，得到该模块自身的导出快照。
    /// </summary>
    private FileModuleExports CaptureModuleExports(
        Dictionary<string, MethodInfo> delegatesBefore,
        Dictionary<string, List<LangId>> parametersBefore,
        Dictionary<string, Type> classesBefore,
        Dictionary<string, FuncLangValue> genericFunctionsBefore,
        Dictionary<string, TypeTemplate> genericClassesBefore)
    {
        var exports = new FileModuleExports();
        foreach (var (key, method) in local.DelegateVar)
        {
            if (!delegatesBefore.TryGetValue(key, out var previous) || !ReferenceEquals(previous, method))
            {
                exports.Delegates[key] = method;
            }
        }

        foreach (var (key, parameters) in local.FuncParameters)
        {
            if (exports.Delegates.ContainsKey(key) ||
                (!parametersBefore.TryGetValue(key, out var previous) || !ReferenceEquals(previous, parameters)))
            {
                exports.Parameters[key] = parameters;
            }
        }

        foreach (var (key, type) in local.ClassVar)
        {
            if (!classesBefore.TryGetValue(key, out var previous) || previous != type)
            {
                exports.Classes[key] = type;
            }
        }

        foreach (var (key, function) in local.GenericFunctions)
        {
            if (!genericFunctionsBefore.TryGetValue(key, out var previous) || !ReferenceEquals(previous, function))
            {
                exports.GenericFunctions[key] = function;
            }
        }

        foreach (var (key, template) in local.GenericClasses)
        {
            if (!genericClassesBefore.TryGetValue(key, out var previous) || !ReferenceEquals(previous, template))
            {
                exports.GenericClasses[key] = template;
            }
        }

        return exports;
    }

    /// <summary>
    /// 为模块顶层变量建立「导入那一刻的值快照」，登记进该模块的导出表（不改动裸名绑定）。
    /// </summary>
    /// <remarks>
    /// 契约（三模式一致）：普通 <c>import "mod"</c> 与解释器/VM 一样把模块顶层变量提升到
    /// 导入方作用域，裸名直接可读。IL 把模块体内联进同一方法，后导入模块的同名赋值会复写
    /// 同一个局部槽位；按模块另存一份值快照，<c>alias.member</c> 与选择性导入才能取回
    /// 「本模块」的值（与解释器模块对象的符号快照一致）。
    /// </remarks>
    private void CaptureModuleVariables(
        FileModuleExports exports,
        HashSet<string> localsBefore,
        HashSet<string> moduleAssignedNames,
        IReadOnlyDictionary<string, string> moduleVariableMap)
    {
        var candidates = new HashSet<string>(moduleAssignedNames, StringComparer.Ordinal);
        foreach (var name in local.LocalVar.Keys)
        {
            if (!localsBefore.Contains(name))
            {
                candidates.Add(name);
            }
        }

        foreach (var name in candidates)
        {
            if (name.Length == 0 || name[0] == '\u0001')
            {
                continue;
            }

            // 模块隔离槽位才是模块顶层变量的真实存储。导入方可能残留同名裸名局部变量
            // （上一个模块提升过来的），必须先取槽位快照，否则会把导入方的旧值当成模块导出值。
            if (local.Globals is { } globals && moduleVariableMap.TryGetValue(name, out var slotName) &&
                globals.IsSlot(slotName))
            {
                var slotType = globals.GetType(slotName);
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitLoadGlobal(
                    ilGenerator, local, slotName, slotType);
                var snapshot = ilGenerator.DeclareLocal(slotType);
                ilGenerator.Emit(OpCodes.Stloc, snapshot);
                exports.Variables[name] = snapshot;
                exports.VariableTypes[name] = slotType;
                continue;
            }

            if (local.LocalVar.TryGetValue(name, out var slot))
            {
                var slotType = local.LocalVarTypes.TryGetValue(name, out var known) ? known : slot.LocalType;
                var snapshot = ilGenerator.DeclareLocal(slotType);
                ilGenerator.Emit(OpCodes.Ldloc, slot);
                ilGenerator.Emit(OpCodes.Stloc, snapshot);
                exports.Variables[name] = snapshot;
                exports.VariableTypes[name] = slotType;
            }
        }
    }

    /// <summary>
    /// 把内联模块的顶层变量名映射到「模块 + 变量名」隔离槽位名。
    /// </summary>
    /// <remarks>
    /// 槽位名不能再是裸名：两个模块各自声明 <c>payload</c> 时，模块内函数必须读写
    /// 自己模块的槽位，否则后导入模块会覆盖先导入模块的值（批次 41 遗留）。
    /// 前缀带路径哈希，避免不同目录下的同名模块文件互相串味。
    /// </remarks>
    private static IReadOnlyDictionary<string, string> BuildModuleVariableMap(
        string moduleAbsolutePath,
        IEnumerable<string> moduleVariableNames)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        var prefix = BuildModuleVariablePrefix(moduleAbsolutePath);
        foreach (var name in moduleVariableNames)
        {
            if (name.Length == 0 || name[0] == '\u0001')
            {
                continue;
            }

            map[name] = prefix + name;
        }

        return map;
    }

    /// <summary>模块隔离槽位前缀：稳定 FNV-1a 哈希 + 模块路径，避免跨模块同名冲突。</summary>
    private static string BuildModuleVariablePrefix(string moduleAbsolutePath)
    {
        var hash = 2166136261u;
        foreach (var ch in moduleAbsolutePath)
        {
            hash ^= ch;
            hash *= 16777619u;
        }

        var sanitized = new string(moduleAbsolutePath
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : '_')
            .Take(48)
            .ToArray());
        return $"__o8module_{hash:x8}_{sanitized}_";
    }

    /// <summary>
    /// 把提升到模块隔离槽位的顶层变量复制回导入方的裸名绑定（普通导入的提升契约）。
    /// </summary>
    /// <remarks>
    /// 没有提升为槽位的模块变量在模块体内联时已直接写进导入方同名局部槽，裸名天然可读；
    /// 只有走隔离槽位的变量需要补这一步。后导入模块重复执行本方法即实现「后者覆盖先导入」。
    /// </remarks>
    private void PromoteModuleVariables(FileModuleExports exports)
    {
        if (local.Globals is not { } globals)
        {
            return;
        }

        foreach (var (name, snapshot) in exports.Variables.ToArray())
        {
            // 只有提升到模块隔离槽位的变量需要复制；其余在模块体内联时已写进导入方裸名绑定。
            var slotName = globals.ResolveSlotName(name);
            if (slotName == name || !globals.IsSlot(slotName))
            {
                continue;
            }

            if (!exports.VariableTypes.TryGetValue(name, out var snapshotType))
            {
                snapshotType = snapshot.LocalType;
            }

            if (globals.IsSlot(name))
            {
                ilGenerator.Emit(OpCodes.Ldloc, snapshot);
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitStoreGlobal(
                    ilGenerator, local, name, globals.GetType(name), snapshotType);
                continue;
            }

            if (local.LocalVar.TryGetValue(name, out var existing))
            {
                ilGenerator.Emit(OpCodes.Ldloc, snapshot);
                IlTypeCoercion.Emit(ilGenerator, snapshotType, existing.LocalType);
                ilGenerator.Emit(OpCodes.Stloc, existing);
                local.LocalVarTypes[name] = existing.LocalType;
                continue;
            }

            var promoted = ilGenerator.DeclareLocal(snapshotType);
            ilGenerator.Emit(OpCodes.Ldloc, snapshot);
            ilGenerator.Emit(OpCodes.Stloc, promoted);
            local.LocalVar[name] = promoted;
            local.LocalVarTypes[name] = snapshotType;
        }
    }

    /// <summary>
    /// 把被导入模块中会被模块函数体引用的顶层变量并入全局槽位表。
    /// </summary>
    /// <remarks>
    /// 模块函数编译成独立 <see cref="DynamicMethod"/>，只能通过全局槽位读取模块顶层变量；
    /// 入口程序的 <see cref="GlobalVariableAnalysis"/> 只分析入口块，内联的模块块必须按模块
    /// 单独分析后合并，否则模块函数体里的模块级变量会按「变量未声明」编译失败。
} 
