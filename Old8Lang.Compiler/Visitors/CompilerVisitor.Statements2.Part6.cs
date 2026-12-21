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
    /// 嵌套具名函数引用外层局部变量/形参时，按闭包编译并把委托绑定到当前局部槽位。
    /// 返回 false 时保持原来的独立 DynamicMethod 路径（顶层函数、无外层引用）。
    /// 递归的嵌套函数若同时引用外层绑定，会先登记自身委托槽位再收集捕获。
    /// </summary>
    private bool TryEmitNamedFunctionClosure(
        ILGenerator ilGenerator,
        LocalManager local,
        FuncLangValue func,
        string methodName,
        Type?[] parameterTypes)
    {
        if (func.Ids is null)
        {
            return false;
        }

        var selfReferencing = GlobalVariableAnalysis.ReferencesName(func.BlockStatement, methodName);

        var freeNames = GlobalVariableAnalysis.CollectFreeNames(func);

        // 自身名字不是外层绑定：能否解析成递归调用取决于闭包槽位，不参与「是否捕获外层」判断。
        var outerFreeNames = selfReferencing
            ? freeNames.Where(name => name != methodName).ToHashSet(StringComparer.Ordinal)
            : freeNames;
        var capturesOuterBinding = outerFreeNames.Any(name =>
            name != "this" &&
            (local.LocalVar.ContainsKey(name) ||
             local.ArgumentIndices.ContainsKey(name) ||
             local.CapturedLocals.ContainsKey(name) ||
             local.SharedCapturedLocals.ContainsKey(name)));

        // 类方法体（MethodBuilder，位于动态程序集模块）中声明具名函数时，独立
        // DynamicMethod 属于另一个模块：调用点 Call 以及 this 字段/方法引用都无法
        // 导入 token（"Unable to import a global method or field from a different module"）。
        // 与 lambda 一致改为闭包编译，经局部委托调用；引用 this 时一并捕获。
        // 已经是 DynamicMethod 的外层作用域（顶层函数、lambda）保持原直调路径，
        // 但引用 this 时独立 DynamicMethod 同样解析不到实例，也改走闭包。
        var requiresClosure = local.InClassEnv is not null &&
                              (!local.IsInDynamicMethod ||
                               GlobalVariableAnalysis.ReferencesThis(func.BlockStatement));

        // 块内声明会先于同块赋值语句编译（GenerateImportIl 提升），此刻外层局部还不在
        // LocalVar 里。对「本函数稍后会赋值」的名字先建共享捕获单元，后续赋值语句
        // （EmitDefaultSetValueToIl 优先写共享单元）与闭包读写同一份存储（R10）。
        var preparedPendingCapture = PreparePendingCaptureCells(ilGenerator, local, outerFreeNames);

        if (!capturesOuterBinding && !preparedPendingCapture && !requiresClosure)
        {
            // 没有外层引用（含仅自递归）时保持独立 DynamicMethod 路径。
            return false;
        }

        if (selfReferencing)
        {
            // 递归的嵌套具名函数要在捕获分析之前先登记自身委托槽位（object[1] 单元）：
            // 闭包体里的自调用从该单元取出委托动态调用，闭包创建后再把委托写回单元。
            // 否则自调用会让名字解析不到外层绑定，捕获分析在记录其它外层变量前中断。
            RegisterRecursiveSelfSlot(ilGenerator, local, methodName);
        }

        var closureMethod = func.EmitLambdaClosure(ilGenerator, local, methodName);
        EmitAssignDelegateToLocalSlot(methodName);

        local.LocalVarTypes[methodName] = typeof(Delegate);

        // 与 lambda 赋值一致：登记委托签名供调用点直调；不同路径返回类型不一致时汇合为 object。
        var delegateReturnType = closureMethod.ReturnType;
        if (local.LocalDelegateReturnTypes.TryGetValue(methodName, out var previousReturnType) &&
            previousReturnType != delegateReturnType)
        {
            delegateReturnType = typeof(object);
        }
        local.LocalDelegateReturnTypes[methodName] = delegateReturnType;

        var closureParameterTypes = parameterTypes.Select(type => type ?? typeof(object)).ToArray();
        if (closureMethod is MethodInfo closureMethodInfo)
        {
            // 显示类/持久化方法的真实形参可能比调用点推断更保守，按实际签名登记；
            // DynamicMethod 不支持读取形参信息，沿用 VisitFuncInit 推断的类型。
            try
            {
                closureParameterTypes = closureMethodInfo.GetParameters()
                    .Select(parameter => parameter.ParameterType)
                    .ToArray();
            }
            catch (NotSupportedException __o8Caught) { System.Diagnostics.Debug.WriteLine(__o8Caught); }
        }

        if (closureParameterTypes.Length <= 16 &&
            !closureParameterTypes.Any(static type => type.IsByRef || type.IsPointer) &&
            !closureMethod.ReturnType.IsByRef)
        {
            local.LocalDelegateTypes[methodName] =
                System.Linq.Expressions.Expression.GetDelegateType([.. closureParameterTypes, closureMethod.ReturnType]);
        }
        else
        {
            local.LocalDelegateTypes.Remove(methodName);
        }

        local.FuncParameters[methodName] = func.Ids;
        return true;
    }

    /// <summary>
    /// 递归的嵌套具名函数：在创建闭包前先登记自身名字的共享捕获单元（<c>object[1]</c>）。
    /// 闭包体按捕获槽位解析自调用，闭包创建后由 <c>EmitAssignDelegateToLocalSlot</c>
    /// 把委托写回同一单元（先建单元、后写委托，形成「先登记后收集」的两趟绑定）。
    /// 同时登记一个同名的 Delegate 局部槽位，让外层作用域里的后续调用按函数值解析。
    /// </summary>
    private static void RegisterRecursiveSelfSlot(ILGenerator ilGenerator, LocalManager local, string methodName)
    {
        if (!local.TryGetSharedCapturedLocal(methodName, out _))
        {
            var cellLocal = ilGenerator.DeclareLocal(typeof(object[]));
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            ilGenerator.Emit(OpCodes.Stloc, cellLocal);
            local.SharedCapturedLocals[methodName] = new SharedCapturedLocal(cellLocal, typeof(Delegate));
        }

        if (!local.LocalVar.ContainsKey(methodName))
        {
            local.AddLocalVar(methodName, ilGenerator.DeclareLocal(typeof(Delegate)));
        }
    }

    /// <summary>
    /// 为「本函数稍后会赋值、此刻尚未建立」的外层局部预建共享捕获单元（<c>object[1]</c>）。
    /// 只在名字属于当前函数体赋值集合（<see cref="LocalManager.OwnBody"/>）时预建；
    /// 返回是否至少预建了一个单元。
    /// </summary>
    private static bool PreparePendingCaptureCells(
        ILGenerator ilGenerator,
        LocalManager local,
        HashSet<string> freeNames)
    {
        var assignedLocals = local.OwnBody is { } ownBody
            ? GlobalVariableAnalysis.CollectAssignedLocalNames(ownBody)
            : null;
        if (assignedLocals is { Count: 0 } && local.LocalVarTypes.Count == 0)
        {
            return false;
        }

        var prepared = false;
        foreach (var name in freeNames)
        {
            if (name == "this" ||
                local.LocalVar.ContainsKey(name) ||
                local.ArgumentIndices.ContainsKey(name) ||
                local.CapturedLocals.ContainsKey(name) ||
                local.SharedCapturedLocals.ContainsKey(name) ||
                local.HasLocalBinding(name))
            {
                continue;
            }

            if (local.Globals is { } globals &&
                (globals.IsSlotScoped(name) || globals.IsGlobalScoped(name)))
            {
                continue;
            }

            var willBeLocal = assignedLocals is null
                ? local.LocalVarTypes.ContainsKey(name)
                : assignedLocals.Contains(name);
            if (!willBeLocal)
            {
                continue;
            }

            var cellType = local.LocalVarTypes.TryGetValue(name, out var knownType) && knownType is not null
                ? knownType
                : typeof(object);
            var cellLocal = ilGenerator.DeclareLocal(typeof(object[]));
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            ilGenerator.Emit(OpCodes.Stloc, cellLocal);
            local.SharedCapturedLocals[name] = new SharedCapturedLocal(cellLocal, cellType);
            prepared = true;
        }

        return prepared;
    }


    /// <summary>
    /// 把 `class C with M` / `implements I` 的 mixin/接口默认成员并入类模板，
    /// 供 IL 生成字段/方法。类自身成员优先；mixin 的解析顺序与解释器一致：
    /// 自身成员 &gt; `with` 列表中靠后的 mixin &gt; 靠前的 mixin &gt; `extends` 的父 mixin（递归），
    /// 因此按优先级从高到低遍历，先登记者胜出。
    /// </summary>
    /// <returns>
    /// mixin 静态数据字段名 → 声明它的 mixin 类名（连同成员信息）。这些字段不复制进本类模板：
    /// 裸名与限定名 <c>MixinName.field</c> 必须共享同一份类级存储，因此由调用方把
    /// <see cref="LocalManager.FieldVar"/> 重定向到声明 mixin 的静态字段（见 <c>VisitClassInit</c>）。
    /// </returns>
    private static Dictionary<string, (ClassMemberId MemberId, LangExpression Value, string OwnerName)>
        MergeMixinMembers(ClassInit node, LocalManager local)
    {
        var mixinStaticFields = new Dictionary<string, (ClassMemberId, LangExpression, string)>(StringComparer.Ordinal);

        var template = node.GetTypeTemplate();
        if (template.IsMixin)
        {
            // mixin 类型自身的方法体也可能裸名读写父 mixin 的静态字段（`mixin Q extends P`）。
            // 自身静态成员已在模板里，这里只登记父链静态数据字段的归属，不并入父 mixin 的其它成员。
            if (local.Interpreter?.Manager is { } mixinManager)
            {
                var visitedMixins = new HashSet<string>(StringComparer.Ordinal) { template.ClassName };
                CollectParentMixins(template);

                void CollectParentMixins(TypeTemplate source)
                {
                    void MergeParent(string name)
                    {
                        if (mixinManager.GetAny(new LangId(name)) is not TypeTemplate parent ||
                            !visitedMixins.Add(parent.ClassName))
                        {
                            return;
                        }

                        foreach (var (memberId, memberValue) in parent.StaticVariates)
                        {
                            if (memberValue is FuncLangValue or MethodOverloadList or TypeTemplate)
                            {
                                continue;
                            }

                            if (template.StaticVariates.Keys.Any(existing => existing.IdName == memberId.IdName) ||
                                template.Variates.Keys.Any(existing => existing.IdName == memberId.IdName))
                            {
                                continue;
                            }

                            mixinStaticFields.TryAdd(memberId.IdName, (memberId, memberValue, parent.ClassName));
                        }

                        CollectParentMixins(parent);
                    }

                    // 优先级与类一致：`with` 列表靠后者优先，`extends` 的父 mixin 最低。
                    for (var i = source.MixinNames.Count - 1; i >= 0; i--)
                    {
                        MergeParent(source.MixinNames[i]);
                    }

                    if (source.ParentClassName is not null)
                    {
                        MergeParent(source.ParentClassName);
                    }
                }
            }

            return mixinStaticFields;
        }

        if (local.Interpreter?.Manager is not { } manager)
        {
            return mixinStaticFields;
        }

        var mergedNames = new HashSet<string>(StringComparer.Ordinal);

        void MergeMembers(TypeTemplate source, bool includeFields)
        {
            foreach (var (memberId, memberValue) in source.Variates)
            {
                // 接口中只有签名的方法声明没有实现体，不并入实现类（缺失即调用错误）。
                if (memberValue is FuncLangValue { IsDeclarationOnly: true })
                {
                    continue;
                }

                if (!includeFields && memberValue is not FuncLangValue && memberValue is not MethodOverloadList)
                {
                    continue;
                }

                if (template.Variates.Keys.Any(existing => existing.IdName == memberId.IdName))
                {
                    continue;
                }

                template.Variates[memberId] = memberValue;
            }

            foreach (var (memberId, memberValue) in source.StaticVariates)
            {
                if (template.StaticVariates.Keys.Any(existing => existing.IdName == memberId.IdName))
                {
                    continue;
                }

                // 静态数据字段属于声明它的 mixin 类型：不能在本类再复制一份存储，
                // 否则裸名写入只改本类副本，`MixinName.field` 仍读旧值（三模式不一致）。
                // 这里只登记归属，VisitClassInit 把它重定向到 mixin 的静态字段。
                if (memberValue is not FuncLangValue and not MethodOverloadList and not TypeTemplate)
                {
                    if (!mixinStaticFields.ContainsKey(memberId.IdName))
                    {
                        mixinStaticFields[memberId.IdName] = (memberId, memberValue, source.ClassName);
                    }

                    continue;
                }

                template.StaticVariates[memberId] = memberValue;
            }
        }

        TypeTemplate? ResolveTemplate(string name)
        {
            if (manager.GetAny(new LangId(name)) is TypeTemplate fromManager)
            {
                return fromManager;
            }

            if (local.PendingClassDeclarations.TryGetValue(name, out var pending) &&
                pending is ClassInit pendingInit)
            {
                return pendingInit.GetTypeTemplate();
            }

            return null;
        }

        void MergeTemplate(TypeTemplate source, bool includeFields)
        {
            if (!mergedNames.Add(source.ClassName))
            {
                return;
            }

            // 自身成员优先级最高。
            MergeMembers(source, includeFields);

            // `with A, B`：靠后的 B 覆盖靠前的 A，与解释器的后混入者优先一致。
            for (var i = source.MixinNames.Count - 1; i >= 0; i--)
            {
                if (ResolveTemplate(source.MixinNames[i]) is { } declaredMixin)
                {
                    MergeTemplate(declaredMixin, includeFields);
                }
            }

            // `extends` 的父 mixin 优先级最低（与解释器一致）。
            if (source.ParentClassName is not null &&
                ResolveTemplate(source.ParentClassName) is { } parentTemplate)
            {
                MergeTemplate(parentTemplate, includeFields);
            }
        }

        for (var i = template.MixinNames.Count - 1; i >= 0; i--)
        {
            if (ResolveTemplate(template.MixinNames[i]) is { } mixin)
            {
                MergeTemplate(mixin, includeFields: true);
            }
        }

        foreach (var interfaceName in template.ImplementsNames)
        {
            if (ResolveTemplate(interfaceName) is { } interfaceTemplate)
            {
                MergeTemplate(interfaceTemplate, includeFields: false);
            }
        }

        return mixinStaticFields;
    }

    /// <summary>
    /// 登记函数绑定。导入模块体内联时按解释器语义「后定义覆盖先定义」；
    /// 普通同文件重名保留首个绑定（重名错误由静态检查报告）。
    /// </summary>
    private static void RegisterFunctionBinding(LocalManager target, string key, MethodInfo method)
    {
        if (target.IsImportingModule)
            target.DelegateVar[key] = method;
        else
            target.DelegateVar.TryAdd(key, method);
    }

    /// <summary>
    /// 登记函数参数列表，覆盖规则与 <see cref="RegisterFunctionBinding"/> 一致。
    /// </summary>
    private static void RegisterFunctionParameters(LocalManager target, string key, List<LangId>? parameters)
    {
        if (parameters is null) return;
        if (target.IsImportingModule)
            target.FuncParameters[key] = parameters;
        else
            target.FuncParameters.TryAdd(key, parameters);
    }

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
