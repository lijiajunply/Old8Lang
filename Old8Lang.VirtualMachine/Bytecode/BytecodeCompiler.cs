using Old8Lang.AST.Expression;
using Old8Lang.Runtime;
using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Visitor;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.Dsl;
using Old8Lang.TypeSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode;

/// <summary>
/// 字节码编译器 - 将AST编译为字节码
/// </summary>
public class BytecodeCompiler : IBytecodeCompiler
{
    public ConstantPool ConstantPool { get; } = new();
    private readonly BytecodeFile _bytecodeFile = new();

    /// <summary>
    /// 当前编译的源文件路径。指令自身没有文件名时用它兜底，
    /// 这样主文件与模块文件编译出的指令都能带上真实路径（跨文件断点依赖）。
    /// </summary>
    public string? SourceFilePath { get; set; }

    /// <summary>
    /// 编译期解析 <c>import</c> 目标模块、登记导入符号名时使用的参考文件路径。
    /// </summary>
    /// <remarks>
    /// 优先取 <see cref="SourceFilePath"/>；命令行只把文件名传给解释器而不传给编译器时，
    /// 退回 AST 记录的文件名。它只用于编译期取模块顶层姓名，不写入字节码，
    /// 因此不会改变运行时相对导入的解析基准。
    /// </remarks>
    public string? ImportResolutionFileName { get; set; }
    private readonly Stack<Scope> _scopes = new();
    private FunctionMetadata? _currentFunction;
    private ClassMetadata? _currentClass;

    /// <summary>
    /// 批量声明类时延迟编译的方法体（父链、接口默认方法可能晚于子类登记）。
    /// </summary>
    /// <remarks>
    /// 类表按源码顺序构建时，子类方法体的编译发生在父类登记之前：方法体里的裸字段名、
    /// 隐式 <c>this.method()</c> 与构造函数查找都要沿 <see cref="ClassMetadata.BaseClassName"/>
    /// 上溯，父链缺失会退化成全局变量/函数名（运行期 NAME_ERROR）。
    /// 批处理先登记全部类元数据与方法签名占位，再统一编译方法体，父链与接口默认方法对所有类都完整。
    /// </remarks>
    private readonly List<DeferredClassMethodBody> _deferredClassMethodBodies = [];

    /// <summary>批处理期间为 true：<see cref="DeclareClass"/> 只登记方法签名，方法体入队。</summary>
    private bool _deferClassMethodBodies;

    /// <summary>延迟编译的类方法体（含批处理期间并入的接口默认方法）。</summary>
    /// <param name="Owner">方法所属类（编译时作为 <see cref="_currentClass"/>）。</param>
    /// <param name="Method">声明阶段已登记的签名占位，编译后回填 <see cref="MethodMetadata.Function"/>。</param>
    /// <param name="Body">方法体（含形参默认值等声明信息）。</param>
    /// <param name="TypeParameterMapping">声明时刻的泛型类型实参映射，编译方法体时必须复原。</param>
    private sealed record DeferredClassMethodBody(
        ClassMetadata Owner,
        MethodMetadata Method,
        FuncLangValue Body,
        Dictionary<string, string> TypeParameterMapping);

    /// <summary>
    /// 正在编译的函数体作用域栈：每层记录本函数体内声明的嵌套具名函数（源名 → 函数索引）。
    /// </summary>
    /// <remarks>
    /// 不同外层函数可以各写一个同名嵌套函数（如都叫 <c>inner</c>），二者是不同的函数体，
    /// 不能按名字共用同一份编译结果。函数表本身仍按源名保存（运行期按名取全局绑定、
    /// 索引直达时的名字校验都依赖它），本栈只负责把「调用点看到的名字」解析到本层声明。
    /// </remarks>
    private readonly Stack<Dictionary<string, int>> _nestedFunctionScopes = new();
    private readonly HashSet<ClassMetadata> _businessRegistrationInProgress =
        new(ReferenceEqualityComparer.Instance);


    /// <summary>
    /// 解释器实例，用于类型检查
    /// </summary>
    private ILangInterpreter? _interpreter;

    /// <summary>
    /// 解释器实例，用于类型检查；赋值时同步使用其模块目录。
    /// </summary>
    public ILangInterpreter? Interpreter
    {
        get => _interpreter;
        set
        {
            _interpreter = value;
            if (value is not null)
            {
                StandardLibraries = value.Manager.StandardLibraries;
                DslPlugins = value.Manager.DslPlugins;
            }
        }
    }

    /// <summary>
    /// 编译字节码时可见的标准库目录。
    /// </summary>
    public StandardLibraryCatalog StandardLibraries { get; set; } = StandardLibraryCatalog.Empty;

    /// <summary>
    /// 编译字节码时可见的 DSL 插件目录；目录内容写入指令操作数，执行时仍由虚拟机目录解析。
    /// </summary>
    public DslPluginDirectory DslPlugins { get; set; } = DslPluginDirectory.Empty;


    /// <summary>
    /// 创建使用指定模块目录的字节码编译器。
    /// </summary>
    /// <param name="standardLibraries">宿主提供的模块目录。</param>
    public BytecodeCompiler(StandardLibraryCatalog standardLibraries)
    {
        StandardLibraries = standardLibraries ?? throw new ArgumentNullException(nameof(standardLibraries));

        // 初始化全局作用域
        _scopes.Push(new Scope(null));
    }

    /// <summary>
    /// 是否启用类型检查（默认：true）
    /// </summary>
    public bool EnableTypeChecking { get; set; } = true;

    /// <summary>
    /// 是否启用字节码编译期优化遍（常量折叠、死代码消除、窥孔优化、超级指令融合、局部槽位压缩，默认：true）
    /// </summary>
    public bool EnableOptimization { get; set; } = true;

    /// <summary>
    /// 是否启用类型推断（默认：true）
    /// </summary>
    public bool EnableTypeInference { get; set; } = true;

    /// <summary>
    /// 本次编译的删除分析结果（`del` 目标名与 `const` 声明名）。
    /// </summary>
    /// <remarks>
    /// 未使用 `del` 的程序得到空集合，普通变量读写不附加任何检查指令。
    /// </remarks>
    public DeletionScope Deletion { get; private set; } = DeletionScope.Empty;

    /// <summary>指定名称是否可能被 `del` 删除。</summary>
    public bool MayBeDeleted(string name) =>
        Deletion.DeletedNames.Count > 0 && Deletion.DeletedNames.Contains(name);

    private readonly HashSet<string> _importedNames = new(StringComparer.Ordinal);

    /// <summary>登记模块导入引入的符号名（含别名），这些名字不能删除。</summary>
    public void RegisterImportedName(string name)
    {
        if (!string.IsNullOrEmpty(name))
            _importedNames.Add(name);
    }

    /// <summary>查询名称是否由模块导入引入。</summary>
    public bool IsImportedName(string name) => _importedNames.Contains(name);

    private readonly HashSet<string> _declaredFunctionNames = new(StringComparer.Ordinal);

    /// <summary>查询当前编译单元是否声明了同名用户函数（函数声明不可删除）。</summary>
    public bool HasFunction(string name) => _declaredFunctionNames.Contains(name);

    // ===== 泛型支持 =====

    /// <summary>
    /// 泛型类定义缓存：key = 类名
    /// </summary>
    public readonly Dictionary<string, TypeTemplate> GenericClasses = new();

    private readonly Dictionary<string, string> _activeGenericTemplateKeys = new(StringComparer.Ordinal);

    /// <summary>
    /// 特化类方法体里引用裸模板名（如 `Box&lt;T&gt;` 的工厂体写 `Box(...)`）时，
    /// 绑定到当前正在生成的特化所属模板键，避免同名跨模块模板串用。
    /// </summary>
    public string? SetActiveGenericTemplateKey(string className, string templateKey)
    {
        var existed = _activeGenericTemplateKeys.TryGetValue(className, out var previous);
        _activeGenericTemplateKeys[className] = templateKey;
        return existed ? previous : null;
    }

    public void RestoreActiveGenericTemplateKey(string className, string? previous)
    {
        if (previous is null)
            _activeGenericTemplateKeys.Remove(className);
        else
            _activeGenericTemplateKeys[className] = previous;
    }

    public string ResolveActiveGenericTemplateKey(string className)
    {
        return _activeGenericTemplateKeys.TryGetValue(className, out var key) ? key : className;
    }

    /// <summary>
    /// 泛型函数定义缓存：key = 函数名
    /// </summary>
    public readonly Dictionary<string, FuncLangValue> GenericFunctions = new();

    /// <summary>
    /// 调用点函数签名模式解析出的 Lambda 形参源类型名栈。
    /// 编译泛型调用实参时压入，Lambda 函数体编译成新函数元数据时读取（保留 list&lt;User&gt; 等元素类型）。
    /// </summary>
    public Stack<IReadOnlyList<string>?> ExpectedLambdaParamTypeNames { get; } = new();

    /// <summary>
    /// 当前类型参数映射（用于编译泛型特化类/函数）
    /// key = 类型参数名（如 "T"），value = 实际类型名（如 "Number"）
    /// </summary>
    public Dictionary<string, string> CurrentTypeParameterMapping { get; set; } = new();

    /// <summary>
    /// 获取当前正在编译的函数是否是异步函数
    /// </summary>
    public bool IsCurrentFunctionAsync => _currentFunction?.IsAsync ?? false;

    /// <summary>
    /// 当前编译单元是否需要完整的异常捕获信息（throw 位置、捕获记录、处理器链）。
    /// </summary>
    /// <remarks>
    /// 由 <see cref="Old8Lang.Execution.ErrorSyntaxScanner.NeedsVmErrorCapture"/> 在编译入口计算：
    /// 不需要的单元（无过滤器、无命名 catch 绑定、catch 体内无 throw、无裸 throw / from）走
    /// 无捕获快路径，避免每次 try/throw 的 <c>__error_*</c> 原生调用与记录分配；
    /// 其余单元保持完整捕获路径。
    /// </remarks>
    public bool NeedsErrorCapture { get; private set; } = true;

    /// <summary>
    /// 当前正在编译的方法所属类名；不在类成员编译期间时为 null。
    /// </summary>
    /// <remarks>
    /// 方法体内的 lambda / 嵌套函数在词法上属于这个类，运行期判断 private/protected 成员访问
    /// 权限时应沿用类方法身份（见虚拟机的 <c>IsAccessAllowedFromCallStack</c>）。
    /// </remarks>
    public string? CurrentClassName => _currentClass?.Name;

    /// <summary>
    /// 创建使用进程默认模块目录的字节码编译器。
    /// </summary>
    /// <remarks>
    /// 这是 CLI 与既有测试使用的兼容路径：构造时快照
    /// <see cref="StandardLibraryRegistry.DefaultCatalog"/>。嵌入式宿主应通过宿主组合根创建
    /// 字节码编译器，或使用传入目录的构造器，避免读取进程默认目录。
    /// </remarks>
    public BytecodeCompiler()
        : this(StandardLibraryRegistry.DefaultCatalog)
    {
    }

    /// <summary>
    /// 按源码顺序遍历顶层语句：先声明/静态导入，再普通语句。
    /// 用普通迭代器替换 <c>ImportStatements.Concat(OtherStatements)</c>，避免首次编译触发 LINQ Concat 的 JIT。
    /// </summary>
    private static IEnumerable<OldStatement> EnumerateTopLevelStatements(BlockStatement block)
    {
        foreach (var statement in block.ImportStatements)
        {
            yield return statement;
        }

        foreach (var statement in block.OtherStatements)
        {
            yield return statement;
        }
    }

    /// <summary>
    /// 编译AST到字节码文件
    /// </summary>
    public BytecodeFile Compile(BlockStatement ast) => Compile(ast, null);

    /// <summary>
    /// 编译AST到字节码文件，并记录本次编译的源文件路径。
    /// </summary>
    /// <param name="ast">语法树</param>
    /// <param name="sourceFilePath">源文件路径（可为空；为空时沿用上一次的路径）</param>
    public BytecodeFile Compile(BlockStatement ast, string? sourceFilePath = null)
    {
        if (!string.IsNullOrWhiteSpace(sourceFilePath))
        {
            SourceFilePath = sourceFilePath;
        }

        ImportResolutionFileName = string.IsNullOrWhiteSpace(SourceFilePath)
            ? ast.Position.FileName
            : SourceFilePath;

        // 源文件路径顺带记到字节码上（不序列化）：虚拟机执行时据此把
        // `import "./x.old8"` 解析到源文件所在目录，与解释器/IL 保持一致。
        _bytecodeFile.SourceFilePath = SourceFilePath;

        _bytecodeFile.ConstantPool = ConstantPool;

        Old8Lang.Runtime.Contracts.ContractProgramValidator.ValidateProgram(ast, ImportResolutionFileName);

        // `del` 的保守分析：收集删除目标名与 const 声明名，供读写点决定是否附加删除检查。
        Deletion = DeletionAnalysis.Analyze(ast);

        // 异常捕获信息的保守分析：只作用于顶层语句；函数/类方法/lambda 体在各自的编译入口单独判定。
        NeedsErrorCapture = ErrorSyntaxScanner.NeedsVmErrorCapture(ast);

        // 第零阶段：类型检查（如果启用）
        if (EnableTypeChecking && Interpreter != null)
        {
            PerformTypeChecking(ast);
        }

        // 第一阶段：预处理，扫描所有顶层变量声明（全局变量）
        PreprocessGlobalVariables(ast);

        // 记录静态导入依赖，供虚拟机按声明模块的导入作用域解析跨模块父类与 Mixin。
        CollectModuleDependencies(ast);

        // 模块导入带来的符号名必须在类/函数体编译之前登记：类方法与函数体先于顶层语句编译，
        // 否则它们对导入变量的赋值会被误判成「新声明的局部变量」（Todo 2456）。
        PreprocessImportNames(ast);

        // 顶层 lock(全局标识符) 的锁定标记提前登记（T10）：函数体先于顶层语句编译，
        // 顺序登记会漏掉函数体里对同名全局的 del 检查。
        foreach (var lockedName in LockedBindingAnalysis.CollectTopLevelLockedNames(ast))
        {
            if (IsGlobalVariable(lockedName))
            {
                _lockedGlobals.Add(lockedName);
            }
        }

        // 第二阶段：预处理，注册所有类定义
        PreprocessClassDefinitions(ast);

        // 第三阶段：预处理，注册所有函数定义
        PreprocessFunctionDefinitions(ast);

        // 第四阶段：预处理，注册所有扩展方法定义
        PreprocessExtensionDefinitions(ast);

        // 创建主函数(入口点)
        var mainFunc = new FunctionMetadata
        {
            Name = "<main>",
            Parameters = []
        };

        _currentFunction = mainFunc;
        EnterScope();

        // 使用BytecodeVisitor生成字节码
        var visitor = RuntimeVisitors.CreateBytecode(this);
        ast.Accept(visitor);

        mainFunc.Instructions = visitor.GetInstructions();
        mainFunc.MaxStackSize = visitor.MaxStackSize;
        mainFunc.LocalCount = _scopes.Peek().LocalCount;

        LeaveScope();

        _bytecodeFile.Functions.Add(mainFunc);
        _bytecodeFile.EntryPointIndex = _bytecodeFile.Functions.Count - 1;

        if (EnableOptimization)
        {
            Optimization.BytecodeOptimizer.Optimize(_bytecodeFile);
        }

        return _bytecodeFile;
    }

    /// <summary>
    /// 执行类型检查
    /// </summary>
    private void PerformTypeChecking(BlockStatement ast)
    {
        if (Interpreter == null)
        {
            return;
        }

        try
        {
            // 初始化类型检查器
            TypeChecker.Initialize(Interpreter.Manager);

            // 只注册函数和类定义，不执行其他语句
            // 这样可以避免在类型检查阶段执行 PrintLine 等语句
            RegisterTypeDefinitions(ast, Interpreter.Manager);

            // 虚拟机使用自描述字节码槽位，不依赖 CLR 类型；
            // 类型推断结果没有消费方，这里不再做一次丢弃结果的「空跑」。
        }
        catch (Exception ex)
        {
            // 类型检查失败时，输出警告但不中断编译
            Console.WriteLine($"[虚拟机类型检查警告] {ex.Message}");
        }
    }

    /// <summary>
    /// 只注册函数和类定义，不执行其他语句
    /// </summary>
    private void RegisterTypeDefinitions(BlockStatement ast, VariateManager manager)
    {
        var pushedPending = manager.PushPendingClassDeclarations(ast);
        try
        {
            // 注册 ImportStatements 中的函数和类定义
            foreach (var statement in ast.ImportStatements)
            {
                if (statement is FuncInit or ClassInit or AsyncFuncInit)
                {
                    statement.Accept(RuntimeVisitors.CreateInterpreter(manager));
                }
            }

            // 注册 OtherStatements 中的函数和类定义
            foreach (var statement in ast.OtherStatements)
            {
                if (statement is FuncInit or ClassInit or AsyncFuncInit)
                {
                    statement.Accept(RuntimeVisitors.CreateInterpreter(manager));
                }
            }
        }
        finally
        {
            if (pushedPending)
            {
                manager.PopPendingClassDeclarations();
            }
        }
    }

    /// <summary>
    /// 预处理阶段：扫描所有顶层变量声明（全局变量）
    /// 这样在编译方法体时，可以正确识别全局变量
    /// </summary>
    private void PreprocessGlobalVariables(BlockStatement ast)
    {
        // 遍历 OtherStatements 中的变量声明
        foreach (var statement in ast.OtherStatements)
        {
            if (statement is SetStatement { Id: not null } setStatement)
            {
                // 顶层无注解的 `_ <- ...` 本身就是弃元，不提升为全局绑定；
                // 带注解（含 const）的声明仍按普通变量处理。
                if (setStatement.Id.IdName == "_" && string.IsNullOrEmpty(setStatement.Id.AssumptionType))
                {
                    continue;
                }

                // 顶层的变量声明是全局变量；保留类型注解，
                // 供函数体等后续无注解写入时继续按原注解校验（G1/R06）。
                DeclareGlobalVariable(setStatement.Id.IdName, setStatement.Id.AssumptionType);
            }
        }
    }

    /// <summary>
    /// 预处理阶段：登记 import 语句引入的名字（模块别名、选择性导入名、plain import 的模块顶层变量名）。
    /// </summary>
    /// <remarks>
    /// 这些名字在运行期是「已存在的绑定」，函数体里的 <c>名字 &lt;- 值</c> 必须写回该绑定，
    /// 而不是新声明一个同名局部变量；与解释器按作用域查找绑定的语义保持一致（Todo 2456）。
    /// 普通文件模块的导出名只有在编译期能解析到模块文件时才登记；
    /// 标准库与动态导入不在此列（运行期按模块对象解析）。
    /// </remarks>
    private void CollectModuleDependencies(BlockStatement ast)
    {
        foreach (var statement in EnumerateTopLevelStatements(ast))
        {
            if (statement is not ImportStatement import || import.IsDynamicImport)
            {
                continue;
            }

            var moduleName = import.GetImportString();
            if (string.IsNullOrWhiteSpace(moduleName))
            {
                continue;
            }

            var dependency = new ModuleDependency(moduleName);
            if (import.GetFromClause())
            {
                var specifiers = import.GetImportSpecifiers();
                if (specifiers.Count > 0)
                {
                    dependency.ImportedSymbols = specifiers
                        .Select(specifier => new ImportedSymbol(
                            specifier.Name,
                            specifier.Alias == specifier.Name ? null : specifier.Alias))
                        .ToList();
                }
                else
                {
                    dependency.ImportAll = true;
                }
            }
            else if (import.GetModuleAlias() is { } moduleAlias)
            {
                dependency.ModuleAlias = moduleAlias;
            }
            else
            {
                dependency.ImportAll = true;
            }

            _bytecodeFile.Dependencies.Add(dependency);
        }
    }

    private void PreprocessImportNames(BlockStatement ast)
    {
        foreach (var statement in EnumerateTopLevelStatements(ast))
        {
            if (statement is not ImportStatement import || import.IsDynamicImport)
            {
                continue;
            }

            var moduleName = import.GetImportString();
            if (StandardLibraries.IsStandardLibrary(moduleName))
            {
                continue;
            }

            if (import.GetFromClause())
            {
                var specifiers = import.GetImportSpecifiers();
                if (specifiers.Count > 0)
                {
                    foreach (var specifier in specifiers)
                    {
                        RegisterImportedName(specifier.Alias);
                    }
                    RegisterImportedClassSyntaxes(moduleName, specifiers.Select(s => (s.Name, s.Alias)));
                }
                else
                {
                    // import * from "module"
                    RegisterPlainImportedVariableNames(moduleName);
                }

                continue;
            }

            if (import.GetModuleAlias() is { } moduleAlias)
            {
                RegisterImportedName(moduleAlias);
                RegisterModuleAliasClasses(moduleName, moduleAlias);
                continue;
            }

            // import "module"
            RegisterPlainImportedVariableNames(moduleName);
        }
    }

    /// <summary>
    /// 编译期登记 plain import（<c>import "mod"</c>）带来的模块顶层变量名。
    /// </summary>
    /// <remarks>
    /// 运行时导入发生在编译之后，编译器若不知道这些名字，模块函数体里的
    /// <c>x &lt;- 值</c> 会被当成新声明的局部变量，写入落不到提供方模块的存储上（Todo 2456）。
    /// 这里按运行时同一条路径解析模块、只解析出 AST，取顶层变量名登记为导入名；
    /// 解析不到（运行时才可见的路径、解析失败等）时保持旧行为，不影响编译结果。
    /// </remarks>
    private void RegisterPlainImportedVariableNames(string moduleName)
    {
        try
        {
            var resolver = new ModuleResolver(StandardLibraries);
            var resolution = resolver.ResolveModule(moduleName, ImportResolutionFileName);
            if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath))
            {
                return;
            }

            var resolvedPath = resolution.ResolvedPath;
            if (!File.Exists(resolvedPath) || !RuntimeVisitors.HasInterpreterHost)
            {
                return;
            }

            var host = RuntimeVisitors.CreateInterpreterHost(StandardLibraries);
            var block = host.BuildModule(File.ReadAllText(resolvedPath), resolvedPath);
            foreach (var statement in block.OtherStatements)
            {
                // 顶层无注解的 `_ <- ...` 是弃元，不会成为模块变量（与全局变量预处理一致）
                if (statement is SetStatement { Id: not null } setStatement &&
                    (setStatement.Id.IdName != "_" || !string.IsNullOrEmpty(setStatement.Id.AssumptionType)))
                {
                    RegisterImportedName(setStatement.Id.IdName);
                }
            }

            foreach (var statement in EnumerateTopLevelStatements(block))
            {
                if (statement is ClassInit importedClass)
                {
                    _importedClassSyntaxes.TryAdd(importedClass.Syntax.ClassName, importedClass.Syntax);
                    RegisterImportedGenericClass(importedClass.Syntax.ClassName, importedClass.Syntax);
                }
            }
        }
        catch (Exception)
        {
            // 编译期探测失败不改变编译结果：运行时仍按原有导入流程装载模块。
        }
    }

    /// <summary>
    /// 登记导入模块中的泛型类模板：入口文件在编译期特化跨模块泛型类时需要模板，
    /// 否则泛型构造/静态访问会报找不到泛型类定义。
    /// </summary>
    private void RegisterImportedGenericClass(string localName, ClassSyntax syntax)
    {
        if (syntax.GenericParameters is not { Count: > 0 })
        {
            return;
        }

        var template = ClassSyntaxRuntimeFactory.Create(syntax);
        GenericClasses.TryAdd(template.ClassName, template);
        if (!string.Equals(localName, template.ClassName, StringComparison.Ordinal))
            GenericClasses.TryAdd(localName, template);
    }

    private readonly Dictionary<(string ModuleAlias, string ClassName), string> _moduleAliasGenericClasses = new();

    /// <summary>登记模块别名导入模块里的泛型类模板，供 <c>m.Type&lt;T&gt;</c> 编译时解析。</summary>
    private void RegisterModuleAliasClasses(string moduleName, string moduleAlias)
    {
        try
        {
            var resolver = new ModuleResolver(StandardLibraries);
            var resolution = resolver.ResolveModule(moduleName, ImportResolutionFileName);
            if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath))
            {
                return;
            }

            var resolvedPath = resolution.ResolvedPath;
            if (!File.Exists(resolvedPath) || !RuntimeVisitors.HasInterpreterHost)
            {
                return;
            }

            var host = RuntimeVisitors.CreateInterpreterHost(StandardLibraries);
            var block = host.BuildModule(File.ReadAllText(resolvedPath), resolvedPath);
            foreach (var statement in EnumerateTopLevelStatements(block))
            {
                if (statement is not ClassInit importedClass ||
                    importedClass.Syntax.GenericParameters is not { Count: > 0 })
                {
                    continue;
                }

                var template = ClassSyntaxRuntimeFactory.Create(importedClass.Syntax);
                GenericClasses.TryAdd(template.ClassName, template);
                GenericClasses.TryAdd(BuildModuleScopedGenericKey(template.ClassName, resolvedPath), template);
                _moduleAliasGenericClasses[(moduleAlias, importedClass.Syntax.ClassName)] =
                    BuildModuleScopedGenericKey(template.ClassName, resolvedPath);
            }
        }
        catch (Exception)
        {
            // 探测失败不影响常规导入流程
        }
    }

    private static string BuildModuleScopedGenericKey(string className, string resolvedPath)
    {
        ulong hash = 14695981039346656037UL;
        foreach (var ch in resolvedPath + "|" + className)
        {
            hash ^= ch;
            hash *= 1099511628211UL;
        }
        return $"{className}__m{hash:x16}";
    }

    /// <summary>把模块别名限定的泛型类名解析到本文件编译期的泛型模板键。</summary>
    public bool TryResolveModuleAliasGenericClass(string moduleAlias, string className, out string localName)
    {
        if (_moduleAliasGenericClasses.TryGetValue((moduleAlias, className), out var resolved))
        {
            localName = resolved;
            return true;
        }

        localName = string.Empty;
        return false;
    }

    private readonly Dictionary<string, ClassSyntax> _pendingClassSyntaxes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ClassSyntax> _importedClassSyntaxes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _nonInheritableSymbolNames = new(StringComparer.Ordinal);

    private void RegisterImportedClassSyntaxes(string moduleName, IEnumerable<(string Name, string Alias)> specifiers)
    {
        try
        {
            var resolver = new ModuleResolver(StandardLibraries);
            var resolution = resolver.ResolveModule(moduleName, ImportResolutionFileName);
            if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath))
            {
                return;
            }

            var resolvedPath = resolution.ResolvedPath;
            if (!File.Exists(resolvedPath) || !RuntimeVisitors.HasInterpreterHost)
            {
                return;
            }

            var host = RuntimeVisitors.CreateInterpreterHost(StandardLibraries);
            var block = host.BuildModule(File.ReadAllText(resolvedPath), resolvedPath);
            var moduleClasses = new Dictionary<string, ClassSyntax>(StringComparer.Ordinal);
            foreach (var statement in EnumerateTopLevelStatements(block))
            {
                if (statement is ClassInit importedClass)
                {
                    moduleClasses.TryAdd(importedClass.Syntax.ClassName, importedClass.Syntax);
                }
            }

            foreach (var specifier in specifiers)
            {
                if (moduleClasses.TryGetValue(specifier.Name, out var syntax))
                {
                    _importedClassSyntaxes.TryAdd(specifier.Alias, syntax);
                    RegisterImportedGenericClass(specifier.Alias, syntax);
                }
            }
        }
        catch (Exception)
        {
            // 探测失败不影响常规导入流程
        }
    }

    /// <summary>
    /// 在当前编译上下文中解析类的 TypeTemplate（冒号继承按符号种类分类且不污染共享静态缓存）。
    /// </summary>
    public TypeTemplate ResolveClassTemplate(ClassInit node)
    {
        if (!ClassSyntaxRuntimeFactory.ContainsColonInheritance(node.Syntax))
        {
            return node.GetTypeTemplate();
        }

        var classified = ClassInheritanceClassifier.Classify(node.Syntax, ResolveInheritableSymbol);
        return ClassSyntaxRuntimeFactory.CreateResolved(node.Syntax, classified, ResolveClassTemplate);
    }

    private ResolvedInheritableSymbol ResolveInheritableSymbol(string name)
    {
        if (ClassInheritanceClassifier.IsBuiltinNonInheritableName(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
        }

        if (_pendingClassSyntaxes.TryGetValue(name, out var pendingSyntax))
        {
            var kind = pendingSyntax.IsInterface
                ? InheritableSymbolKind.Interface
                : pendingSyntax.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                pendingSyntax.ClassName,
                pendingSyntax.GenericParameters is { Count: > 0 },
                pendingSyntax.GenericParameters?.Count ?? 0);
        }

        if (_importedClassSyntaxes.TryGetValue(name, out var importedSyntax))
        {
            var kind = importedSyntax.IsInterface
                ? InheritableSymbolKind.Interface
                : importedSyntax.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                importedSyntax.ClassName,
                importedSyntax.GenericParameters is { Count: > 0 },
                importedSyntax.GenericParameters?.Count ?? 0);
        }

        if (GetInterfaceMetadata(name) is not null)
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.Interface, name);
        }

        if (GenericClasses.TryGetValue(name, out var genericTemplate))
        {
            var kind = genericTemplate.IsInterface
                ? InheritableSymbolKind.Interface
                : genericTemplate.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                genericTemplate.ClassName,
                genericTemplate.IsGeneric,
                genericTemplate.GenericParameters?.Count ?? 0);
        }

        if (GetClassMetadata(name) is not null)
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.Class, name);
        }

        if (_nonInheritableSymbolNames.Contains(name) || IsGlobalVariable(name) || IsImportedName(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
        }

        if (LangErrorTypes.IsSubclassable(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.Class, name);
        }

        return new ResolvedInheritableSymbol(InheritableSymbolKind.Unknown, name);
    }

    /// <summary>
    /// 预处理阶段：遍历AST，注册所有类定义
    /// </summary>
    /// <remarks>
    /// 分三步：先登记泛型类模板（否则「子类在前、泛型父类在后」解析父链时看不到模板），
    /// 再登记全部类元数据（类名/父链/字段/方法签名），最后统一编译方法体。
    /// 父类、mixin、接口都可能写在子类之后，方法体里的裸字段名与隐式 <c>this.method()</c>
    /// 必须等所有类名与签名就位后才有完整父链可查。
    /// </remarks>
    private void PreprocessClassDefinitions(BlockStatement ast)
    {
        _pendingClassSyntaxes.Clear();
        _nonInheritableSymbolNames.Clear();
        foreach (var statement in EnumerateTopLevelStatements(ast))
        {
            switch (statement)
            {
                case ClassInit classInit:
                    _pendingClassSyntaxes.TryAdd(classInit.Syntax.ClassName, classInit.Syntax);
                    break;
                case EnumInit enumInit:
                    _nonInheritableSymbolNames.Add(enumInit.EnumName);
                    break;
                case FuncInit { Id: not null } funcInit:
                    _nonInheritableSymbolNames.Add(funcInit.Id.IdName);
                    break;
            }
        }

        // 第一遍：登记所有顶层泛型类模板。
        // 非泛型子类继承写在后面的泛型父类（class IntBox extends Box / class Box<T>）时，
        // ResolveDeclaredParentClassName 要查 GenericClasses；模板缺席会退回裸父类名而丢掉父链。
        foreach (var statement in EnumerateTopLevelStatements(ast))
        {
            if (statement is ClassInit classInit &&
                classInit.Syntax.GenericParameters is { Count: > 0 })
            {
                var genericTemplate = ResolveClassTemplate(classInit);
                RegisterGenericClass(genericTemplate.ClassName, genericTemplate);
            }
        }

        // 第二遍：登记全部类元数据与方法签名，方法体入队延迟编译
        var visitor = RuntimeVisitors.CreateBytecode(this);
        BeginClassDeclarationBatch();
        try
        {
            // 遍历 ImportStatements 中的类定义
            foreach (var statement in ast.ImportStatements)
            {
                if (statement is ClassInit classInit)
                {
                    // 编译类定义
                    classInit.Accept(visitor);
                }
            }

            // 遍历 OtherStatements 中的类定义
            foreach (var statement in ast.OtherStatements)
            {
                if (statement is ClassInit classInit)
                {
                    // 编译类定义
                    classInit.Accept(visitor);
                }
            }
        }
        catch
        {
            // 声明中途失败时复位批处理状态，避免同一编译器实例的后续编译仍处于延迟模式
            CancelClassDeclarationBatch();
            throw;
        }

        try
        {
            RegisterBusinessClasses();
        }
        catch
        {
            CancelClassDeclarationBatch();
            throw;
        }

        // 第三遍：统一编译方法体（含批处理期间并入的接口默认方法）
        CompleteClassDeclarationBatch();
    }

    /// <summary>
    /// 登记本文件的业务异常类型。父类在本文件内未知（模块导入）时留待运行期按模块身份登记。
    /// </summary>
    private void RegisterBusinessClasses()
    {
        foreach (var classMetadata in _bytecodeFile.Classes.ToArray())
        {
            TryRegisterBusinessClass(classMetadata);
        }
    }

    private bool TryRegisterBusinessClass(ClassMetadata metadata)
    {
        if (metadata.IsBusinessExceptionClass.HasValue)
            return metadata.IsBusinessExceptionClass.Value;
        if (!_businessRegistrationInProgress.Add(metadata))
            return false;

        try
        {
            if (metadata.IsInterface || metadata.IsMixin || string.IsNullOrEmpty(metadata.BaseClassName))
            {
                metadata.IsBusinessExceptionClass = false;
                return false;
            }

            var parentName = metadata.BaseClassName;
            BusinessErrorInfo? parentInfo = null;

            var localParent = GetClassMetadata(parentName);
            if (localParent != null)
            {
                if (!TryRegisterBusinessClass(localParent))
                {
                    // 父类本身依赖导入身份、尚未在编译期定下是否业务异常时，
                    // 子类也必须留到运行期判定，不能提前缓存为非业务类。
                    if (!localParent.IsBusinessExceptionClass.HasValue)
                        return false;
                    metadata.IsBusinessExceptionClass = false;
                    return false;
                }

                if (!BusinessErrorRuntime.TryGetInfo(localParent, out parentInfo))
                {
                    metadata.IsBusinessExceptionClass = false;
                    return false;
                }
            }
            else if (_importedClassSyntaxes.ContainsKey(parentName) || IsImportedName(parentName))
            {
                // 导入类型在编译期没有稳定身份，交由运行期按声明文件的模块依赖解析。
                return false;
            }
            else if (_nonInheritableSymbolNames.Contains(parentName) || IsGlobalVariable(parentName))
            {
                metadata.IsBusinessExceptionClass = false;
                return false;
            }
            else if (!LangErrorTypes.IsSubclassable(parentName))
            {
                metadata.IsBusinessExceptionClass = false;
                return false;
            }

            if (metadata.DeclaredMemberPositions.Count > 0)
            {
                BusinessErrorRuntime.ValidateReservedMembers(
                    metadata.Name,
                    metadata.DeclaredMemberPositions.Select(kv => (kv.Key, kv.Value)));
            }

            var initPosition = metadata.InitPosition.Line > 0 ? metadata.InitPosition : metadata.DeclarationPosition;
            var info = BusinessErrorRuntime.Register(
                metadata.Name,
                metadata,
                parentName,
                metadata.HasExplicitInit,
                initPosition,
                resolveBusinessParent: name =>
                {
                    var parent = GetClassMetadata(name);
                    return parent != null && BusinessErrorRuntime.TryGetInfo(parent, out var info) ? info : null;
                },
                isShadowedByNonBusiness: name =>
                    GetClassMetadata(name) != null || _nonInheritableSymbolNames.Contains(name) ||
                    IsGlobalVariable(name) || IsImportedName(name));

            metadata.BusinessInfo = info;
            metadata.IsBusinessExceptionClass = true;
            return true;
        }
        finally
        {
            _businessRegistrationInProgress.Remove(metadata);
        }
    }

    /// <summary>
    /// 开始类声明批处理：<see cref="DeclareClass"/> 只登记类元数据与方法签名，方法体进入延迟队列。
    /// </summary>
    public void BeginClassDeclarationBatch() => _deferClassMethodBodies = true;

    /// <summary>
    /// 结束类声明批处理并编译所有延迟的方法体。
    /// </summary>
    public void CompleteClassDeclarationBatch()
    {
        _deferClassMethodBodies = false;
        try
        {
            CompileDeferredClassMethodBodies();
        }
        finally
        {
            _deferredClassMethodBodies.Clear();
        }
    }

    /// <summary>放弃类声明批处理：复位延迟模式并丢弃队列（编译已失败时调用）。</summary>
    public void CancelClassDeclarationBatch()
    {
        _deferClassMethodBodies = false;
        _deferredClassMethodBodies.Clear();
    }

    private void CompileDeferredClassMethodBodies()
    {
        // 编译方法体时可能生成新的泛型特化类（它们此刻不再延迟，直接编译）。
        // 队列在遍历中可能增长，因此按批取走再处理。
        while (_deferredClassMethodBodies.Count > 0)
        {
            var batch = _deferredClassMethodBodies.ToArray();
            _deferredClassMethodBodies.Clear();

            foreach (var deferred in batch)
            {
                var oldClass = _currentClass;
                var oldMapping = CurrentTypeParameterMapping;
                _currentClass = deferred.Owner;
                CurrentTypeParameterMapping = deferred.TypeParameterMapping;
                try
                {
                    CompileClassMethodBody(deferred.Owner, deferred.Method, deferred.Body);
                }
                finally
                {
                    _currentClass = oldClass;
                    CurrentTypeParameterMapping = oldMapping;
                }
            }
        }
    }

    /// <summary>
    /// 预处理阶段：遍历AST，注册所有函数定义
    /// </summary>
    private void PreprocessFunctionDefinitions(BlockStatement ast)
    {
        // 先登记所有函数的返回类型注解：调用点可能前向引用写在后面的函数
        RegisterFunctionSignatures(ast);

        // 登记函数声明名：`del` 不允许删除函数声明
        foreach (var statement in EnumerateTopLevelStatements(ast))
        {
            switch (statement)
            {
                case FuncInit { Id.IdName: { } funcName }:
                    _declaredFunctionNames.Add(funcName);
                    break;
                case AsyncFuncInit { Id.IdName: { } asyncName }:
                    _declaredFunctionNames.Add(asyncName);
                    break;
            }
        }

        // 遍历所有语句，找到函数定义并编译它们
        // 这样在编译 Spawn(funcName) 时，函数索引已经存在
        var visitor = RuntimeVisitors.CreateBytecode(this);

        // 遍历 ImportStatements 中的函数定义
        foreach (var statement in ast.ImportStatements)
        {
            if (statement is FuncInit funcInit)
            {
                // 编译函数定义
                funcInit.Accept(visitor);
            }
            else if (statement is AsyncFuncInit asyncFuncInit)
            {
                // 编译异步函数定义
                asyncFuncInit.Accept(visitor);
            }
        }

        // 遍历 OtherStatements 中的函数定义
        foreach (var statement in ast.OtherStatements)
        {
            if (statement is FuncInit funcInit)
            {
                // 编译函数定义
                funcInit.Accept(visitor);
            }
            else if (statement is AsyncFuncInit asyncFuncInit)
            {
                // 编译异步函数定义
                asyncFuncInit.Accept(visitor);
            }
        }
    }

    /// <summary>
    /// 预处理阶段：登记非泛型、非异步函数的返回类型注解。
    /// </summary>
    private void RegisterFunctionSignatures(BlockStatement ast)
    {
        foreach (var statement in EnumerateTopLevelStatements(ast))
        {
            if (statement is not FuncInit funcInit)
                continue;

            // 泛型函数的返回注解是类型参数，留给调用点推断；异步函数的返回值要 await 后才有类型
            if (funcInit.Syntax.GenericParameters is { Count: > 0 } || funcInit.Syntax.IsAsync)
                continue;

            if (funcInit.Id is { IdName: not null } id)
                DeclareFunctionSignature(id.IdName, id.AssumptionType);
        }
    }

    /// <summary>
    /// 预处理阶段：遍历AST，注册所有扩展方法定义
    /// </summary>
    private void PreprocessExtensionDefinitions(BlockStatement ast)
    {
        PreprocessExtensionDefinitions(
            ast,
            ImportResolutionFileName,
            new HashSet<string>(StringComparer.Ordinal));
    }

    private void PreprocessExtensionDefinitions(
        BlockStatement ast,
        string? currentFilePath,
        HashSet<string> visited)
    {
        if (!string.IsNullOrWhiteSpace(currentFilePath))
        {
            try
            {
                visited.Add(Path.GetFullPath(currentFilePath));
            }
            catch (Exception)
            {
                // 非法路径交给后续模块解析报错
            }
        }

        // 遍历所有语句，找到扩展方法定义并编译它们
        var imports = new List<ImportStatement>();

        // 遍历 ImportStatements 中的扩展方法定义
        foreach (var statement in ast.ImportStatements)
        {
            if (statement is ExtensionDeclaration extensionDecl)
            {
                CompileExtensionDeclaration(extensionDecl);
            }
            else if (statement is ImportStatement import && !import.IsDynamicImport)
            {
                imports.Add(import);
            }
        }

        // 遍历 OtherStatements 中的扩展方法定义
        foreach (var statement in ast.OtherStatements)
        {
            if (statement is ExtensionDeclaration extensionDecl)
            {
                CompileExtensionDeclaration(extensionDecl);
            }
            else if (statement is ImportStatement import && !import.IsDynamicImport)
            {
                imports.Add(import);
            }
        }

        foreach (var import in imports)
        {
            var moduleName = import.GetImportString();
            if (string.IsNullOrWhiteSpace(moduleName))
            {
                continue;
            }

            if (StandardLibraries.IsStandardLibrary(moduleName))
            {
                var sourceInfo = StandardLibraries.GetLibraryInfo(moduleName);
                if (sourceInfo?.SourceCode is { } sourceCode && RuntimeVisitors.HasInterpreterHost)
                {
                    var sourceKey = $"<std:{moduleName}>";
                    if (visited.Add(moduleName))
                    {
                        BlockStatement sourceBlock;
                        try
                        {
                            var host = RuntimeVisitors.CreateInterpreterHost(StandardLibraries);
                            sourceBlock = host.BuildModule(sourceCode, sourceKey);
                        }
                        catch (Exception)
                        {
                            continue;
                        }

                        PreprocessExtensionDefinitions(sourceBlock, sourceKey, visited);
                    }
                }

                continue;
            }

            ModuleResolutionResult resolution;
            try
            {
                resolution = new ModuleResolver(StandardLibraries).ResolveModule(moduleName, currentFilePath);
            }
            catch (Exception)
            {
                continue;
            }

            if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath))
            {
                continue;
            }

            var resolvedPath = Path.GetFullPath(resolution.ResolvedPath);
            if (!visited.Add(resolvedPath) || (!File.Exists(resolvedPath) && !Directory.Exists(resolvedPath)) ||
                !RuntimeVisitors.HasInterpreterHost)
            {
                continue;
            }

            BlockStatement moduleBlock;
            try
            {
                var code = Directory.Exists(resolvedPath)
                    ? Apis.FromDirectory(resolvedPath)
                    : Apis.FromFile(resolvedPath);
                var host = RuntimeVisitors.CreateInterpreterHost(StandardLibraries);
                moduleBlock = host.BuildModule(code, resolvedPath);
            }
            catch (Exception)
            {
                // 解析失败交由真正的模块加载流程报告
                continue;
            }

            PreprocessExtensionDefinitions(moduleBlock, resolvedPath, visited);
        }
    }

    /// <summary>
    /// 编译扩展方法声明
    /// </summary>
    private void CompileExtensionDeclaration(ExtensionDeclaration extensionDecl)
    {
        var extensionMetadata = new ExtensionMetadata
        {
            TargetTypeName = extensionDecl.TargetTypeName,
            TargetGenericParameters = extensionDecl.TargetGenericParameters is { Count: > 0 }
                ? [.. extensionDecl.TargetGenericParameters]
                : []
        };

        // 编译每个扩展方法
        foreach (var method in extensionDecl.GetExtensionMethods())
        {
            // 将扩展方法编译为普通函数
            // 扩展方法的第一个隐式参数是 'this'
            var parameters = new List<string> { "this" };
            parameters.AddRange(method.Ids!.Select(id => id.IdName));

            var parameterTypes = new List<string> { extensionDecl.TargetTypeName };
            // 扩展方法通常没有显式类型注解，使用空字符串
            parameterTypes.AddRange(Enumerable.Repeat("", method.Ids!.Count));

            var defaultValues = new List<object?>();
            // this 参数没有默认值
            defaultValues.Add(null);
            // 其他参数也没有默认值（扩展方法目前不支持默认参数）
            defaultValues.AddRange(Enumerable.Repeat<object?>(null, method.Ids!.Count));

            // 生成唯一的函数名：TargetType$MethodName
            var funcName = $"{extensionDecl.TargetTypeName}${method.Id!.IdName}";

            var extensionDiscards = ComputeDiscardParameters(method.Ids);
            if (extensionDiscards is not null)
            {
                extensionDiscards.Insert(0, false); // 扩展方法的 this 参数占首位
            }

            var funcMetadata = CompileFunction(
                funcName,
                parameters,
                parameterTypes,
                defaultValues,
                method.BlockStatement,
                paramsParameterIndex: -1,
                capturedVars: null,
                returnType: "",
                discardParameters: extensionDiscards,
                declarationPosition: method.Position
            );

            // 标记为扩展方法
            funcMetadata.IsExtensionMethod = true;

            extensionMetadata.Methods.Add(funcMetadata);
            _bytecodeFile.Functions.Add(funcMetadata);
        }

        _bytecodeFile.Extensions.Add(extensionMetadata);
    }

    /// <summary>
    /// 为「将被本函数体内嵌套闭包捕获的本层局部变量」提前分配槽位
    /// </summary>
    /// <remarks>
    /// 字节码里嵌套闭包（lambda 或具名函数）的声明被提升到兄弟语句之前，而它们可能按引用
    /// 捕获本函数的局部变量。提前分配槽位才能让闭包在编译时拿到该变量的下标。
    /// 只处理「本层自己的局部名 ∩ 嵌套闭包需要的名字」这个交集：嵌套闭包引用的全局名若
    /// 也在此声明，会把它遮蔽成局部变量。
    /// </remarks>
    private void PredeclareLocalsCapturedByNestedClosures(BlockStatement body, List<string> parameters)
    {
        var preScan = new ClosureCaptureAnalyzer();
        preScan.AnalyzeCaptures(body, parameters);

        foreach (var neededName in preScan.NamesNeededByNestedClosures)
        {
            if (preScan.AssignedVariables.Contains(neededName))
            {
                DeclareLocalVariable(neededName);
            }
        }
    }

    /// <summary>
    /// 编译函数定义
    /// </summary>
    public FunctionMetadata CompileFunction(string funcName, List<string> parameters, List<string> parameterTypes, List<object?> defaultValues,
        BlockStatement body, int paramsParameterIndex = -1, List<string>? capturedVars = null, string returnType = "",
        IReadOnlyList<bool>? discardParameters = null, SourcePosition declarationPosition = default,
        Old8Lang.Runtime.Contracts.BoundFunctionContract? contract = null,
        Old8Lang.Runtime.Contracts.BoundClassContract? ownerContract = null)
    {
        // 检测函数是否包含yield语句
        bool isGenerator = ContainsYieldStatement(body);

        var func = new FunctionMetadata
        {
            Name = funcName,
            DeclarationPosition = declarationPosition,
            Parameters = parameters,
            ParameterTypes = parameterTypes,
            DefaultValues = defaultValues,
            ReturnType = returnType,
            ParamsParameterIndex = paramsParameterIndex,
            IsAsync = false,
            IsGenerator = isGenerator, // 设置生成器标记
            GenericTypeMapping = CurrentTypeParameterMapping.Count > 0
                ? new Dictionary<string, string>(CurrentTypeParameterMapping)
                : null,
            Contract = contract,
            OwnerContract = ownerContract
        };

        return CompileFunctionBody(func, parameters, body, capturedVars, discardParameters);
    }

    /// <summary>
    /// 编译异步函数
    /// </summary>
    public FunctionMetadata CompileAsyncFunction(string funcName, List<string> parameters, List<string> parameterTypes, List<object?> defaultValues,
        BlockStatement body, int paramsParameterIndex = -1, string returnType = "", List<string>? capturedVars = null,
        IReadOnlyList<bool>? discardParameters = null, SourcePosition declarationPosition = default)
    {
        var func = new FunctionMetadata
        {
            Name = funcName,
            DeclarationPosition = declarationPosition,
            Parameters = parameters,
            ParameterTypes = parameterTypes,
            DefaultValues = defaultValues,
            ReturnType = returnType,
            ParamsParameterIndex = paramsParameterIndex,
            IsAsync = true // 标记为异步函数
        };

        return CompileFunctionBody(func, parameters, body, capturedVars, discardParameters);
    }

    /// <summary>
    /// 编译异步生成器函数
    /// </summary>
    public FunctionMetadata CompileAsyncGeneratorFunction(string funcName, List<string> parameters, List<string> parameterTypes,
        List<object?> defaultValues, BlockStatement body, int paramsParameterIndex = -1, string returnType = "",
        IReadOnlyList<bool>? discardParameters = null, SourcePosition declarationPosition = default)
    {
        // 检测函数是否包含yield语句
        bool isGenerator = ContainsYieldStatement(body);

        var func = new FunctionMetadata
        {
            Name = funcName,
            DeclarationPosition = declarationPosition,
            Parameters = parameters,
            ParameterTypes = parameterTypes,
            DefaultValues = defaultValues,
            ReturnType = returnType,
            ParamsParameterIndex = paramsParameterIndex,
            IsAsync = true, // 标记为异步函数
            IsGenerator = isGenerator // 标记为生成器函数
        };

        return CompileFunctionBody(func, parameters, body, null, discardParameters);
    }

    /// <summary>
    /// 在隔离的函数作用域中编译函数体并归并元数据（同步、异步与异步生成器共用）。
    /// </summary>
    private FunctionMetadata CompileFunctionBody(
        FunctionMetadata func,
        List<string> parameters,
        BlockStatement body,
        List<string>? capturedVars,
        IReadOnlyList<bool>? discardParameters)
    {
        var oldFunc = _currentFunction;
        _currentFunction = func;
        // 本函数体有独立的嵌套函数命名空间：同名嵌套函数按所在外层函数区分
        _nestedFunctionScopes.Push(new Dictionary<string, int>(StringComparer.Ordinal));
        // 捕获变量的声明注解从外层作用域快照进来（必须在压入隔离作用域前读取）
        _capturedVarAnnotationStack.Push(_currentCapturedVarAnnotations);
        _currentCapturedVarAnnotations = SnapshotCapturedVarAnnotations(capturedVars, oldFunc);
        _capturedReadonlyStack.Push(_currentCapturedReadonlyNames);
        _currentCapturedReadonlyNames = SnapshotCapturedReadonlyNames(capturedVars);
        // 函数有独立的作用域和局部变量索引空间，不继承父作用域
        _scopes.Push(new Scope(null));

        DeclareParameters(parameters, discardParameters);

        // 嵌套闭包会按引用捕获本函数的局部变量，提前为这些变量分配槽位
        PredeclareLocalsCapturedByNestedClosures(body, parameters);

        // 保存捕获的变量列表到函数元数据
        //
        // 捕获来的名字**不**声明为本函数的局部变量：它们在运行期由闭包环境按名解析，
        // 环境里存的是与外层共用的共享单元（UpValueCell），因此读写都直接落到外层那个
        // 变量上。此前把捕获值复制进局部变量的做法是一次性快照，外层之后再赋值闭包看不到，
        // 闭包内的赋值也传不回去。
        if (capturedVars is { Count: > 0 })
        {
            func.CapturedVariables = new List<string>(capturedVars);
        }

        // 编译函数体
        var visitor = RuntimeVisitors.CreateBytecode(this);

        // 异常捕获信息按函数体单独判定：同一字节码文件里的函数/类方法/lambda 各自走快路径或完整捕获。
        var savedNeedsErrorCapture = NeedsErrorCapture;
        NeedsErrorCapture = ErrorSyntaxScanner.NeedsVmErrorCapture(body);

        // 嵌套函数/闭包有独立的局部槽位空间：编译期间挂起外层 try...else 的绑定捕获，
        // 避免函数体局部同名变量混入外层成功分支的可见集合。
        var savedTryElseCaptures = _tryElseCaptures.Count > 0 ? _tryElseCaptures.ToArray() : null;
        if (savedTryElseCaptures is not null)
            _tryElseCaptures.Clear();

        try
        {
            body.Accept(visitor);
            func.Instructions = visitor.GetInstructions();
            func.MaxStackSize = visitor.MaxStackSize;

            func.LocalCount = _scopes.Peek().LocalCount;

            LeaveScope();
        }
        finally
        {
            NeedsErrorCapture = savedNeedsErrorCapture;
            if (savedTryElseCaptures is not null)
            {
                _tryElseCaptures.Clear();
                _tryElseCaptures.AddRange(savedTryElseCaptures);
            }
        }
        _currentCapturedVarAnnotations = _capturedVarAnnotationStack.Pop();
        _currentCapturedReadonlyNames = _capturedReadonlyStack.Pop();
        _nestedFunctionScopes.Pop();
        _currentFunction = oldFunc;

        _bytecodeFile.Functions.Add(func);

        return func;
    }

    /// <summary>
    /// 声明函数参数为局部变量。
    /// </summary>
    /// <remarks>
    /// 弃元形参仍需占据参数槽位（实参按位置绑定到 <c>Locals[i]</c>），
    /// 但用一个不可见的隐藏名声明，使函数体内不存在可读的 `_` 绑定。
    /// </remarks>
    /// <summary>
    /// 计算形参中哪些是弃元（所有名为 `_` 的形参）。
    /// </summary>
    private static List<bool>? ComputeDiscardParameters(IReadOnlyList<LangId>? ids)
    {
        if (ids is not { Count: > 0 })
        {
            return null;
        }

        var hasDiscard = false;
        foreach (var id in ids)
        {
            if (id.IdName == "_")
            {
                hasDiscard = true;
                break;
            }
        }

        if (!hasDiscard)
        {
            return null;
        }

        var result = new List<bool>(ids.Count);
        foreach (var id in ids)
        {
            result.Add(id.IdName == "_");
        }

        return result;
    }

    private void DeclareParameters(List<string> parameters, IReadOnlyList<bool>? discardParameters)
    {
        for (var i = 0; i < parameters.Count; i++)
        {
            var isDiscard = discardParameters is not null &&
                            i < discardParameters.Count &&
                            discardParameters[i];
            DeclareLocalVariable(isDiscard ? $"<discard_param_{i}>" : parameters[i]);
        }
    }

    /// <summary>
    /// 检查是否是异步函数
    /// </summary>
    public bool IsAsyncFunction(string funcName)
    {
        return _bytecodeFile.Functions.Any(f => f.Name == funcName && f.IsAsync);
    }

    /// <summary>
    /// 检查是否是生成器函数
    /// </summary>
    public bool IsGeneratorFunction(string funcName)
    {
        return _bytecodeFile.Functions.Any(f => f.Name == funcName && f.IsGenerator);
    }

    /// <summary>
    /// 获取函数在字节码文件中的索引
    /// </summary>
    /// <remarks>
    /// 函数体内的同名嵌套函数按所在外层函数区分：先查当前作用域链上登记的声明，
    /// 再回落到函数表按名查找（顶层函数、lambda 等）。
    /// </remarks>
    public int GetFunctionIndex(string funcName)
    {
        if (TryGetNestedFunctionIndex(funcName, out var nestedIndex))
        {
            return nestedIndex;
        }

        for (int i = 0; i < _bytecodeFile.Functions.Count; i++)
        {
            if (_bytecodeFile.Functions[i].Name == funcName)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 取函数元数据在函数表中的索引；未登记时返回 -1。
    /// </summary>
    public int GetFunctionIndex(FunctionMetadata function) => _bytecodeFile.Functions.IndexOf(function);

    /// <summary>
    /// 按键取函数元数据；索引无效时返回 <c>null</c>。
    /// </summary>
    public FunctionMetadata? GetFunctionMetadata(int functionIndex) =>
        functionIndex >= 0 && functionIndex < _bytecodeFile.Functions.Count
            ? _bytecodeFile.Functions[functionIndex]
            : null;

    // ===== 顶层函数重载 =====

    /// <summary>
    /// 同名顶层函数的签名登记：函数名 → 各重载在函数表中的索引（按声明顺序）。
    /// </summary>
    /// <remarks>
    /// 函数表本身允许同名条目，这里额外记录哪些索引属于顶层重载组，
    /// 调用点据此区分「同名不同签名的专用重载」与嵌套函数、泛型特化等其它同名条目。
    /// </remarks>
    private readonly Dictionary<string, List<int>> _topLevelOverloadsByName = new(StringComparer.Ordinal);

    /// <summary>
    /// 同签名的顶层函数是否已经编译过（预处理阶段与主流程各访问一次声明）。
    /// </summary>
    public bool HasTopLevelOverload(string funcName, IReadOnlyList<string> parameterTypes)
    {
        if (!_topLevelOverloadsByName.TryGetValue(funcName, out var indices))
            return false;

        foreach (var index in indices)
        {
            if (HasSameParameterTypes(GetFunctionMetadata(index), parameterTypes))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 登记一个顶层函数重载。
    /// </summary>
    public void RegisterTopLevelOverload(string funcName, IReadOnlyList<string> parameterTypes, int functionIndex)
    {
        if (functionIndex < 0)
            return;

        if (!_topLevelOverloadsByName.TryGetValue(funcName, out var indices))
        {
            indices = [];
            _topLevelOverloadsByName[funcName] = indices;
        }

        if (!indices.Contains(functionIndex))
            indices.Add(functionIndex);
    }

    /// <summary>
    /// 按实参静态类型挑选非泛型专用重载：只有唯一一个重载的全部形参类型都与实参精确相符时返回其索引，
    /// 其余情况（无重载、类型未知、无精确匹配或存在歧义）返回 -1，由调用方回退到泛型或按名解析。
    /// </summary>
    /// <remarks>
    /// 这与解释器的分派口径一致：参数类型精确匹配的非泛型重载优先于泛型兜底。
    /// 类型未知的实参不参与判定，避免把本该交给泛型的调用静态绑定到恰好唯一的非泛型重载上。
    /// </remarks>
    public int ResolveTopLevelOverloadIndex(string funcName, IReadOnlyList<string?> argumentTypeNames)
    {
        if (!_topLevelOverloadsByName.TryGetValue(funcName, out var indices))
            return -1;

        // 词法作用域里的同名嵌套函数仍按原有遮蔽规则处理
        if (TryGetNestedFunctionIndex(funcName, out _))
            return -1;

        var exactMatches = new List<int>();
        foreach (var index in indices)
        {
            var function = GetFunctionMetadata(index);
            if (function is null ||
                function.ParameterTypes.Count != argumentTypeNames.Count ||
                function.ParamsParameterIndex >= 0)
            {
                continue;
            }

            if (AreAllParameterTypesMatched(function.ParameterTypes, argumentTypeNames))
                exactMatches.Add(index);
        }

        return exactMatches.Count == 1 ? exactMatches[0] : -1;
    }

    private static bool HasSameParameterTypes(FunctionMetadata? function, IReadOnlyList<string> parameterTypes)
    {
        if (function is null || function.ParameterTypes.Count != parameterTypes.Count)
            return false;

        for (var i = 0; i < parameterTypes.Count; i++)
        {
            if (!string.Equals(function.ParameterTypes[i].Trim(), parameterTypes[i].Trim(),
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    private static bool AreAllParameterTypesMatched(List<string> parameterTypes,
        IReadOnlyList<string?> argumentTypeNames)
    {
        for (var i = 0; i < parameterTypes.Count; i++)
        {
            var parameterType = parameterTypes[i].Trim();
            var argumentType = argumentTypeNames[i]?.Trim();

            // 形参无注解或实参类型未知都不算精确匹配
            if (parameterType.Length == 0 || string.IsNullOrEmpty(argumentType))
                return false;

            if (!string.Equals(parameterType, argumentType, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 是否正在编译某个函数体（顶层主函数不计）。
    /// </summary>
    public bool IsCompilingFunctionBody => _nestedFunctionScopes.Count > 0;

    /// <summary>
    /// 当前函数体内是否已声明过同名嵌套函数（只查本层作用域）。
    /// </summary>
    public bool IsNestedFunctionDeclaredHere(string funcName) =>
        _nestedFunctionScopes.Count > 0 && _nestedFunctionScopes.Peek().ContainsKey(funcName);

    /// <summary>
    /// 登记本函数体内声明的嵌套函数，供本函数体（含其中的闭包）解析调用目标。
    /// </summary>
    public void RegisterNestedFunction(string funcName, int funcIndex)
    {
        if (_nestedFunctionScopes.Count > 0)
        {
            _nestedFunctionScopes.Peek()[funcName] = funcIndex;
        }
    }

    private bool TryGetNestedFunctionIndex(string funcName, out int funcIndex)
    {
        foreach (var scope in _nestedFunctionScopes)
        {
            if (scope.TryGetValue(funcName, out funcIndex))
            {
                return true;
            }
        }

        funcIndex = -1;
        return false;
    }

    /// <summary>
    /// 把函数标记为带装饰器
    /// </summary>
    /// <remarks>
    /// 装饰器在运行期会用包装后的函数覆盖同名全局绑定，所以调用这类函数时
    /// 不能再按函数索引直达函数体（详见 <see cref="FunctionMetadata.IsDecorated"/>）。
    /// </remarks>
    public void MarkFunctionDecorated(string funcName)
    {
        int funcIndex = GetFunctionIndex(funcName);
        if (funcIndex >= 0)
        {
            _bytecodeFile.Functions[funcIndex].IsDecorated = true;
        }
    }

    /// <summary>
    /// 把函数标记为「需要闭包环境才能调用」
    /// </summary>
    /// <remarks>
    /// 嵌套具名函数捕获外层局部变量时，声明处发出 MakeClosure，捕获值存在调用点绑定的
    /// ClosureValue 里。调用这类函数时必须走绑定查找才能取到该环境，不能按函数索引直达
    /// 函数体（详见 <see cref="FunctionMetadata.NeedsClosureEnvironment"/>）。
    /// </remarks>
    public void MarkFunctionNeedsClosureEnvironment(string funcName)
    {
        int funcIndex = GetFunctionIndex(funcName);
        if (funcIndex >= 0)
        {
            _bytecodeFile.Functions[funcIndex].NeedsClosureEnvironment = true;
        }
    }

    /// <summary>
    /// 取某个函数编译时记录下来的捕获变量列表
    /// </summary>
    /// <remarks>
    /// 同一个函数声明可能被访问多次（预处理阶段与主流程各一次），而每次的可见作用域
    /// 未必相同。构造 MakeClosure 的操作数必须与编译函数体时用的那份列表一致，
    /// 否则闭包环境的槽位对不上，因此统一回读元数据里记录的那一份。
    /// </remarks>
    public List<string> GetFunctionCapturedVariables(string funcName)
    {
        int funcIndex = GetFunctionIndex(funcName);
        return funcIndex >= 0
            ? new List<string>(_bytecodeFile.Functions[funcIndex].CapturedVariables)
            : [];
    }

    // ===== 作用域管理 =====

    private sealed class TryElseCaptureEntry(TryStatement node, IReadOnlySet<string>? allowed)
    {
        public TryStatement Node { get; } = node;
        public IReadOnlySet<string>? Allowed { get; } = allowed;
        public Dictionary<string, TryElseVmBinding> Bindings { get; } = new(StringComparer.Ordinal);

        /// <summary>try 体已编译完：停止继续收集，但绑定保留到 else 编译结束。</summary>
        public bool Sealed { get; set; }
    }

    private readonly record struct TryElseVmBinding(int Index, string Type, bool IsReadonly, bool IsLocked);

    private readonly List<TryElseCaptureEntry> _tryElseCaptures = [];

    /// <summary>
    /// 开始捕获 try 体内被块作用域弹出的局部绑定：else 只能读取确定赋值分析允许的名字。
    /// </summary>
    public void BeginTryElseCapture(TryStatement node)
    {
        foreach (var existing in _tryElseCaptures)
        {
            if (ReferenceEquals(existing.Node, node))
                return;
        }

        IReadOnlySet<string>? allowed = null;
        if (TryElseDefiniteAssignmentValidator.TryGetElseVisibleNames(node, out var names))
            allowed = names;

        _tryElseCaptures.Add(new TryElseCaptureEntry(node, allowed));
    }

    /// <summary>try 体编译完：catch/finally 里的分支变量不属于成功路径，停止收集。</summary>
    public void EndTryElseCapture(TryStatement node)
    {
        for (var i = _tryElseCaptures.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_tryElseCaptures[i].Node, node))
                continue;
            _tryElseCaptures[i].Sealed = true;
            return;
        }
    }

    public void RemoveTryElseCapture(TryStatement node)
    {
        for (var i = _tryElseCaptures.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_tryElseCaptures[i].Node, node))
                continue;
            _tryElseCaptures.RemoveAt(i);
            return;
        }
    }

    private void CaptureTryElseBindings(Scope scope)
    {
        if (_tryElseCaptures.Count == 0)
            return;

        var entry = _tryElseCaptures[^1];
        if (entry.Sealed)
            return;

        foreach (var (name, index, type, isReadonly, isLocked) in scope.GetOwnBindings())
        {
            if (entry.Allowed is { } allowed && !allowed.Contains(name))
                continue;
            entry.Bindings[name] = new TryElseVmBinding(index, type, isReadonly, isLocked);
        }
    }

    /// <summary>
    /// 为 else 推入新作用域并并回 try 体内被弹出的分支绑定；调用方在 else 结束后
    /// 用 <see cref="LeaveScope"/> 弹出。外层已可见的同名绑定不覆盖（与解释器一致）。
    /// </summary>
    public void BeginTryElseBindings(TryStatement node)
    {
        EnterScope();

        TryElseCaptureEntry? entry = null;
        for (var i = _tryElseCaptures.Count - 1; i >= 0; i--)
        {
            if (!ReferenceEquals(_tryElseCaptures[i].Node, node))
                continue;
            entry = _tryElseCaptures[i];
            break;
        }

        if (entry is null)
            return;

        var scope = _scopes.Peek();
        foreach (var (name, binding) in entry.Bindings)
        {
            if (scope.HasLocal(name))
                continue;
            scope.BindExisting(name, binding.Index, binding.Type, binding.IsReadonly, binding.IsLocked);
        }
    }

    public void EnterScope()
    {
        _scopes.Push(new Scope(_scopes.Peek()));
    }

    public void LeaveScope()
    {
        CaptureTryElseBindings(_scopes.Peek());
        _scopes.Pop();
    }

    public int DeclareLocalVariable(string name, string type = "")
    {
        var scope = _scopes.Peek();

        // try...else：try 体内同名局部已在成功路径捕获过槽位时复用同一槽位。
        // if/else 等兄弟块各自声明同名变量时写同一个槽位，else 读到的值与实际执行路径一致。
        if (!scope.HasLocal(name) && TryGetActiveTryElseBinding(name, out var captured))
        {
            scope.BindExisting(name, captured.Index,
                string.IsNullOrEmpty(type) ? captured.Type : type,
                captured.IsReadonly, captured.IsLocked);
            RecordLocalVariableName(captured.Index, name);
            return captured.Index;
        }

        var index = scope.DeclareLocal(name, type);
        RecordLocalVariableName(index, name);
        return index;
    }

    private bool TryGetActiveTryElseBinding(string name, out TryElseVmBinding binding)
    {
        binding = default;
        if (_tryElseCaptures.Count == 0)
            return false;

        var entry = _tryElseCaptures[^1];
        return !entry.Sealed && entry.Bindings.TryGetValue(name, out binding);
    }

    private void RecordLocalVariableName(int index, string name)
    {
        if (_currentFunction != null &&
            !string.IsNullOrEmpty(name) &&
            !name.StartsWith('<') &&
            !name.StartsWith('$'))
        {
            _currentFunction.LocalVariableNames[index] = name;
        }
    }

    /// <summary>
    /// 在当前作用域临时遮蔽同名绑定（用于 catch 捕获变量）：分配独立槽位，
    /// 结束时恢复外层/作用域原有映射，处理体内新声明仍留在当前作用域。
    /// </summary>
    public int BeginCatchBinding(string name)
    {
        var index = _scopes.Peek().BeginBindingShadow(name);
        if (_currentFunction != null &&
            !string.IsNullOrEmpty(name) &&
            !name.StartsWith('<') &&
            !name.StartsWith('$'))
        {
            _currentFunction.LocalVariableNames[index] = name;
        }

        return index;
    }

    public void EndCatchBinding(string name)
    {
        _scopes.Peek().EndBindingShadow(name);
    }

    public bool IsLocalVariable(string name)
    {
        return _scopes.Peek().HasLocal(name);
    }

    /// <summary>全局绑定被 lock() 锁定的名字（T10）：全局槽位跨函数共享，标记随编译单元存活。</summary>
    private readonly HashSet<string> _lockedGlobals = new(StringComparer.Ordinal);

    /// <summary>顶层（全局槽位）声明为 const 的绑定名；函数体写同名全局槽位时据此拒绝。</summary>
    private readonly HashSet<string> _readonlyGlobals = new(StringComparer.Ordinal);

    /// <summary>在当前最近绑定所在作用域登记锁定标记（T10）。</summary>
    public void MarkLockedVariable(string name)
    {
        if (_scopes.Peek().TryGetBindingScope(name, out var bindingScope))
        {
            bindingScope.MarkLockedHere(name);
            return;
        }

        // 非局部绑定（全局变量）：函数体编译使用独立作用域链，标记放在编译单元级
        _lockedGlobals.Add(name);
    }

    /// <summary>最近绑定是否带锁定标记（T10）；局部组合同名遮蔽互不影响。</summary>
    public bool IsLockedVariable(string name)
    {
        return _scopes.Peek().TryGetBindingScope(name, out var bindingScope)
            ? bindingScope.IsLockedHere(name)
            : _lockedGlobals.Contains(name);
    }

    /// <summary>
    /// 在最近绑定所在作用域登记 `const` 只读标记。
    /// </summary>
    /// <remarks>
    /// `const` 跟着绑定走：函数里的声明登记在该函数自己的作用域，随作用域退出一起消失；
    /// 只有写到全局槽位的声明才登记到编译单元级集合，供其它函数拒绝写同名全局绑定。
    /// </remarks>
    public void MarkReadonly(string name)
    {
        if (_scopes.Peek().TryGetBindingScope(name, out var bindingScope))
        {
            bindingScope.MarkReadonlyHere(name);
            return;
        }

        if (IsGlobalVariable(name))
        {
            _readonlyGlobals.Add(name);
        }
    }

    /// <summary>最近绑定是否为 `const` 只读绑定；同名局部遮蔽全局时只看局部标记。</summary>
    public bool IsReadonlyName(string name)
    {
        if (_scopes.Peek().TryGetBindingScope(name, out var bindingScope))
        {
            return bindingScope.IsReadonlyHere(name);
        }

        // 闭包捕获来的外层 const：捕获集合按名快照，写回外层绑定时拒绝。
        if (_currentCapturedReadonlyNames.Contains(name))
        {
            return true;
        }

        // 函数体先于顶层语句编译：顶层 const 的只读标记由预分析（仅函数/类体之外）
        // 提前可见，与顶层 lock 标记的处理一致，避免顺序登记漏掉函数体里的写入。
        return IsGlobalVariable(name) &&
               (_readonlyGlobals.Contains(name) || Deletion.ReadonlyNames.Contains(name));
    }

    public int GetLocalIndex(string name)
    {
        return _scopes.Peek().GetLocalIndex(name);
    }

    public string GetLocalType(string name)
    {
        return _scopes.Peek().GetLocalType(name);
    }

    /// <summary>
    /// 当前正在编译的函数所捕获变量的声明注解：变量名 → 注解（G1）。
    /// </summary>
    /// <remarks>
    /// 捕获来的变量不在本函数作用域里声明，写回校验只能从这张表取注解；
    /// 注解在编译闭包时从外层作用域快照进来，并沿嵌套闭包继续传递。
    /// </remarks>
    private Dictionary<string, string> _currentCapturedVarAnnotations = new(StringComparer.Ordinal);

    /// <summary>嵌套编译闭包时保存外层函数的捕获注解表。</summary>
    private readonly Stack<Dictionary<string, string>> _capturedVarAnnotationStack = new();

    /// <summary>当前函数捕获到的外层 `const` 绑定名（写回时按只读拒绝）。</summary>
    private HashSet<string> _currentCapturedReadonlyNames = new(StringComparer.Ordinal);

    /// <summary>嵌套编译闭包时保存外层函数的捕获只读集合。</summary>
    private readonly Stack<HashSet<string>> _capturedReadonlyStack = new();

    /// <summary>
    /// 从调用方作用域快照捕获变量的只读标记：外层声明为 `const` 的捕获绑定
    /// 在闭包里同样不可写（与解释器的作用域判定一致）。
    /// </summary>
    private HashSet<string> SnapshotCapturedReadonlyNames(List<string>? capturedVars)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (capturedVars is null)
        {
            return names;
        }

        foreach (var name in capturedVars)
        {
            if (IsReadonlyName(name))
            {
                names.Add(name);
            }
        }

        return names;
    }

    /// <summary>
    /// 查询当前函数捕获变量的声明注解；没有注解时返回空串。
    /// </summary>
    public string GetCapturedVariableType(string name)
    {
        return _currentCapturedVarAnnotations.GetValueOrDefault(name, "");
    }

    private Dictionary<string, string> SnapshotCapturedVarAnnotations(
        List<string>? capturedVars,
        FunctionMetadata? outerFunction)
    {
        var annotations = new Dictionary<string, string>(StringComparer.Ordinal);
        if (capturedVars is null)
            return annotations;

        foreach (var name in capturedVars)
        {
            // 直接捕获外层局部/形参：从调用方作用域和形参注解取；外层也是捕获来的：沿捕获注解表传递。
            var type = _scopes.Peek().GetLocalType(name);
            if (string.IsNullOrEmpty(type) && outerFunction is not null)
            {
                var index = outerFunction.Parameters.IndexOf(name);
                if (index >= 0 && index < outerFunction.ParameterTypes.Count)
                    type = outerFunction.ParameterTypes[index];
            }
            if (string.IsNullOrEmpty(type))
                type = _currentCapturedVarAnnotations.GetValueOrDefault(name, "");

            if (DeletionAnalysis.IsConstAnnotation(type))
                type = type["const".Length..].Trim();

            if (!string.IsNullOrEmpty(type))
                annotations[name] = type;
        }

        return annotations;
    }

    /// <summary>
    /// 检查变量是否是当前类的静态字段（静态成员属于类型本身，读写都不经过 this）。
    /// </summary>
    public bool IsStaticClassField(string name)
    {
        return GetStaticFieldOwner(name) != null;
    }

    /// <summary>
    /// 解析静态字段的声明类型名：本类静态字段优先，其次按混入优先级查找 mixin 的静态外壳类，
    /// 最后沿父类链上溯（更近的类遮蔽更远父类的同名静态成员）。
    /// </summary>
    /// <remarks>
    /// mixin 的静态成员挂在同名「静态外壳」类上（<see cref="DeclareMixinStaticHolder"/>），
    /// 类只记录混入名。类方法体里的裸名静态字段必须落到声明它的 mixin 类型上，
    /// 才能与限定名 <c>MixinName.field</c> 共享同一份存储；泛型特化类（<c>Holder$int</c>）
    /// 同理落到未特化的外壳类 <c>Holder</c>。返回空表示不是静态字段。
    /// </remarks>
    public string? GetStaticFieldOwner(string name)
    {
        if (_currentClass == null)
        {
            return null;
        }

        var visitedMixins = new HashSet<string>(StringComparer.Ordinal);
        foreach (var metadata in EnumerateCurrentClassHierarchy())
        {
            if (metadata.StaticFields.Any(f => f.Name == name))
            {
                return metadata.Name;
            }

            // 泛型特化类（Holder$int / static 外壳）的静态字段声明在未特化类名的外壳上，
            // 特化本体只共享外壳的静态值字典；方法体裸名必须落到外壳，才能与
            // Holder.count / Holder<int>.count 读同一份存储。
            if (ResolveGenericStaticShellName(metadata) is { } shellName &&
                GetClassMetadata(shellName) is { } shell &&
                shell.StaticFields.Any(f => f.Name == name))
            {
                return shellName;
            }

            // 每层先看本层 mixin：更近的类遮蔽更远父类的静态字段。
            var mixinOwner = FindMixinStaticFieldOwner(metadata.Mixins, name, visitedMixins);
            if (mixinOwner != null)
            {
                return mixinOwner;
            }
        }

        return null;
    }

    /// <summary>
    /// 把泛型特化类名（<c>Holder$int</c>）映射回声明静态字段的未特化外壳类名（<c>Holder</c>）。
    /// </summary>
    /// <remarks>
    /// 特化类由 <see cref="EnsureSpecializedClass"/> 命名（模板名 + <c>$</c> + 实参）；
    /// 静态成员只在 <see cref="DeclareGenericStaticShell"/> 的外壳类上声明一份。
    /// 非特化类返回 <c>null</c>。
    /// </remarks>
    private string? ResolveGenericStaticShellName(ClassMetadata metadata)
    {
        foreach (var templateName in GenericClasses.Keys)
        {
            if (metadata.Name.Length > templateName.Length + 1 &&
                metadata.Name[templateName.Length] == '$' &&
                metadata.Name.StartsWith(templateName, StringComparison.Ordinal))
            {
                return templateName;
            }
        }

        return null;
    }

    /// <summary>
    /// 按混入优先级（列表正序）在 mixin 链上查找声明静态字段的外壳类名。
    /// </summary>
    private string? FindMixinStaticFieldOwner(List<string> mixinNames, string name, HashSet<string> visited)
    {
        foreach (var mixinName in mixinNames)
        {
            if (!visited.Add(mixinName))
            {
                continue;
            }

            // 静态外壳与 mixin 同名；外壳只含静态成员，命中即归它所有。
            if (GetClassMetadata(mixinName) is { } holder &&
                holder.StaticFields.Any(f => f.Name == name))
            {
                return mixinName;
            }

            var mixin = _bytecodeFile.Mixins.FirstOrDefault(m => m.Name == mixinName);
            if (mixin is { Mixins.Count: > 0 })
            {
                var owner = FindMixinStaticFieldOwner(mixin.Mixins, name, visited);
                if (owner != null)
                {
                    return owner;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// 沿当前类 → 父类链枚举类元数据（父类按 <see cref="ClassMetadata.BaseClassName"/> 解析）。
    /// </summary>
    /// <remarks>
    /// mixin 方法体编译时 <see cref="_currentClass"/> 是临时的字段上下文，不在字节码文件里，
    /// 此时链到此为止（其字段已合并在上下文自身）。
    /// </remarks>
    private IEnumerable<ClassMetadata> EnumerateCurrentClassHierarchy()
    {
        var visited = new HashSet<ClassMetadata>();
        ClassMetadata? current = _currentClass;
        while (current is not null && visited.Add(current))
        {
            yield return current;

            if (string.IsNullOrEmpty(current.BaseClassName))
            {
                yield break;
            }

            current = _bytecodeFile.Classes.FirstOrDefault(candidate => candidate.Name == current.BaseClassName);
        }
    }

    /// <summary>
    /// 当前类（含父类链）是否声明了指定名称的实例字段。
    /// </summary>
    public bool IsInstanceFieldInClassChain(string name)
    {
        return _currentClass is not null &&
               EnumerateCurrentClassHierarchy().Any(metadata => metadata.Fields.Any(f => f.Name == name));
    }

    /// <summary>
    /// 检查变量是否是当前类或其父类的字段（实例字段优先，其次静态字段）。
    /// </summary>
    public bool IsClassField(string name)
    {
        return IsInstanceFieldInClassChain(name) || GetStaticFieldOwner(name) is not null;
    }

    /// <summary>
    /// 分配局部变量（用于异常变量等临时变量）
    /// </summary>
    public int AllocateLocal(string name = "")
    {
        // 如果没有提供名称，生成一个临时名称
        if (string.IsNullOrEmpty(name))
        {
            name = $"<temp_{Guid.NewGuid():N}>";
        }

        return DeclareLocalVariable(name);
    }

    /// <summary>
    /// 释放局部变量（用于临时变量）
    /// 注意：这是一个占位方法，实际的局部变量管理由作用域处理
    /// </summary>
    public void FreeLocal(int localIndex)
    {
        // 在当前实现中，局部变量在作用域结束时自动释放
        // 这个方法主要用于代码可读性，表明临时变量不再使用
    }

    /// <summary>
    /// 添加常量到常量池
    /// </summary>
    public int AddConstant(object? value)
    {
        if (value is null)
            throw new ArgumentNullException(nameof(value), "常量池不接受 null 常量");
        return ConstantPool.AddConstant(value);
    }

    /// <summary>
    /// 添加异常表条目到当前函数
    /// </summary>
    public void AddExceptionTableEntry(ExceptionTableEntry entry)
    {
        _currentFunction?.ExceptionTable.Add(entry);
    }

    /// <summary>
    /// 全局变量名 → 类型注解。
    /// </summary>
    /// <remarks>
    /// 全局变量槽位本身不保存类型；这里记录 SetStatement 上的注解（<c>x:int &lt;- ...</c>），
    /// 供泛型调用点的类型实参推断使用（形参注解在 <see cref="FunctionMetadata.ParameterTypes"/>）。
    /// </remarks>
    public readonly Dictionary<string, string> GlobalVariableTypes = new();

    public void DeclareGlobalVariable(string name, string type = "")
    {
        if (!_bytecodeFile.GlobalVariables.Contains(name))
            _bytecodeFile.GlobalVariables.Add(name);

        if (!string.IsNullOrEmpty(type))
            GlobalVariableTypes[name] = type;
    }

    /// <summary>
    /// 查询全局变量的类型注解；没有注解时返回空串。
    /// </summary>
    public string GetGlobalVariableType(string name)
    {
        return GlobalVariableTypes.GetValueOrDefault(name, "");
    }

    /// <summary>
    /// 查询当前函数形参的类型注解。
    /// </summary>
    /// <remarks>
    /// 形参在 <c>CompileFunction</c> 里以 <c>DeclareLocalVariable(param)</c> 声明，
    /// 类型只保存在函数元数据的 <see cref="FunctionMetadata.ParameterTypes"/> 中，
    /// 因此 <c>GetLocalType</c> 查不到；泛型调用点的推断需要它。
    /// </remarks>
    public string GetParameterType(string name)
    {
        if (_currentFunction is null)
            return "";

        var index = _currentFunction.Parameters.IndexOf(name);
        if (index < 0 || index >= _currentFunction.ParameterTypes.Count)
            return "";

        return _currentFunction.ParameterTypes[index];
    }

    /// <summary>
    /// 当前函数是否存在同名形参（即使形参没有类型注解，也会遮蔽同名的全局绑定）。
    /// </summary>
    public bool IsParameter(string name)
    {
        return _currentFunction is not null && _currentFunction.Parameters.Contains(name);
    }

    /// <summary>
    /// 查询已编译函数的返回类型注解；函数不存在或没有注解时返回空串。
    /// </summary>
    public string GetFunctionReturnType(string name)
    {
        var function = _bytecodeFile.Functions.FirstOrDefault(f => f.Name == name);
        if (!string.IsNullOrEmpty(function?.ReturnType))
            return function.ReturnType;

        return _declaredReturnTypes.GetValueOrDefault(name, "");
    }

    /// <summary>
    /// 正在生成的泛型特化函数名。
    /// </summary>
    /// <remarks>
    /// 必须放在编译器级别而不是 visitor 上：<see cref="CompileFunction"/> 会新建 visitor 编译特化体，
    /// 函数元数据也要等编译结束才登记，visitor 级的防递归标记看不到外层正在生成的特化，
    /// 递归/互递归泛型调用会无限生成特化直到栈溢出。
    /// </remarks>
    private readonly HashSet<string> _functionsBeingSpecialized = new();

    /// <summary>
    /// 函数名 → 返回类型注解（预处理阶段登记，供前向引用的调用点做类型推断）。
    /// </summary>
    /// <remarks>
    /// <see cref="PreprocessFunctionDefinitions"/> 按源码顺序编译函数体，
    /// 被调函数即使写在后面，也能从这里拿到返回注解（已编译函数以函数表里的元数据为准）。
    /// 泛型函数不登记：它们的返回注解是类型参数（<c>T</c>），要按调用点推断后再替换。
    /// </remarks>
    private readonly Dictionary<string, string> _declaredReturnTypes = new();

    /// <summary>
    /// 登记函数声明的返回类型注解；空注解不登记。
    /// </summary>
    public void DeclareFunctionSignature(string name, string returnType)
    {
        if (!string.IsNullOrEmpty(returnType))
            _declaredReturnTypes[name] = returnType;
    }

    /// <summary>
    /// 标记一个泛型特化函数开始生成；已经在生成中时返回 <c>false</c>。
    /// </summary>
    public bool TryBeginSpecializingFunction(string name) => _functionsBeingSpecialized.Add(name);

    /// <summary>
    /// 标记一个泛型特化函数生成结束。
    /// </summary>
    public void EndSpecializingFunction(string name) => _functionsBeingSpecialized.Remove(name);

    public bool IsGlobalVariable(string name)
    {
        return _bytecodeFile.GlobalVariables.Contains(name);
    }

    /// <summary>nameof 编译期可见名字：局部/全局、函数、导入、类与枚举声明。</summary>
    public bool HasVisibleBinding(string name)
    {
        return IsLocalVariable(name) || IsGlobalVariable(name) || HasFunction(name) || IsImportedName(name) ||
               IsKnownClassTypeName(name) || _currentClass?.Name == name;
    }

    /// <summary>当前编译上下文是否把指定名字声明为类型。</summary>
    public bool IsKnownClassTypeName(string name)
    {
        return GetClassMetadata(name) is not null || _pendingClassSyntaxes.ContainsKey(name) ||
               _importedClassSyntaxes.ContainsKey(name) || GenericClasses.ContainsKey(name);
    }

    /// <summary>nameof 点链首段对应的声明类型名；无法证明时返回 null。</summary>
    public string? ResolveVisibleTypeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        if (IsKnownClassTypeName(name) || _currentClass?.Name == name)
            return name;

        if (IsLocalVariable(name))
        {
            var declared = NormalizeNameOfTypeName(GetLocalType(name));
            if (declared is not null)
                return declared;

            var parameter = NormalizeNameOfTypeName(GetParameterType(name));
            if (parameter is not null)
                return parameter;

            var hint = NormalizeNameOfTypeName(GetNameOfTypeHint(name));
            if (hint is not null)
                return hint;
        }

        if (IsGlobalVariable(name))
        {
            var declared = NormalizeNameOfTypeName(GetGlobalVariableType(name));
            if (declared is not null)
                return declared;
            var hint = NormalizeNameOfTypeName(GetNameOfTypeHint(name));
            if (hint is not null)
                return hint;
        }

        return null;
    }

    /// <summary>按声明查找类型的成员，并返回该成员的声明类型（无法证明具体类型时为 null）。</summary>
    public bool TryGetDeclaredMemberType(string? typeName, string memberName, out string? memberType)
    {
        memberType = null;
        var normalized = NormalizeNameOfTypeName(typeName);
        if (normalized is null)
            return false;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        return TryGetDeclaredMemberTypeCore(normalized, memberName, visited, out memberType);
    }

    private bool TryGetDeclaredMemberTypeCore(string typeName, string memberName, HashSet<string> visited,
        out string? memberType)
    {
        memberType = null;
        if (!visited.Add(typeName))
            return false;

        var metadata = GetClassMetadata(typeName);
        if (metadata is not null)
        {
            var fields = metadata.Fields.Concat(metadata.StaticFields)
                .Where(f => f.Name == memberName).ToList();
            if (fields.Count > 0)
            {
                memberType = SingleNormalizedTypeName(fields.Select(f => f.TypeName));
                return true;
            }

            var methods = metadata.Methods.Concat(metadata.StaticMethods)
                .Where(m => m.Name == memberName).ToList();
            if (methods.Count > 0)
            {
                memberType = SingleNormalizedTypeName(methods.Select(m => m.Function.ReturnType));
                return true;
            }

            if (metadata.DeclaredMemberPositions.ContainsKey(memberName))
            {
                var nestedName = typeName + "." + memberName;
                memberType = GetClassMetadata(nestedName) is not null ? nestedName : null;
                return true;
            }

            if (metadata.BaseClassName is not null &&
                TryGetDeclaredMemberTypeCore(metadata.BaseClassName, memberName, visited, out memberType))
                return true;
            foreach (var iface in metadata.InterfaceNames.Concat(metadata.ImplementsInterfaces).Concat(metadata.Mixins))
                if (TryGetDeclaredMemberTypeCore(iface, memberName, visited, out memberType))
                    return true;
        }

        if (_pendingClassSyntaxes.TryGetValue(typeName, out var pending))
            return TryGetTemplateMemberType(typeName, ClassSyntaxRuntimeFactory.Create(pending), memberName, visited, out memberType);
        if (_importedClassSyntaxes.TryGetValue(typeName, out var imported))
            return TryGetTemplateMemberType(typeName, ClassSyntaxRuntimeFactory.Create(imported), memberName, visited, out memberType);
        if (GenericClasses.TryGetValue(typeName, out var template))
            return TryGetTemplateMemberType(typeName, template, memberName, visited, out memberType);
        return false;
    }

    private bool TryGetTemplateMemberType(string typeName, TypeTemplate template, string memberName,
        HashSet<string> visited, out string? memberType)
    {
        memberType = null;
        foreach (var pair in template.Variates)
        {
            if (pair.Key.IdName != memberName)
                continue;
            memberType = ResolveTemplateMemberType(typeName, pair.Key, pair.Value);
            return true;
        }

        foreach (var pair in template.StaticVariates)
        {
            if (pair.Key.IdName != memberName)
                continue;
            memberType = ResolveTemplateMemberType(typeName, pair.Key, pair.Value);
            return true;
        }

        if (template.ParentClassName is not null &&
            TryGetDeclaredMemberTypeCore(template.ParentClassName, memberName, visited, out memberType))
            return true;
        foreach (var mixin in template.MixinNames)
            if (TryGetDeclaredMemberTypeCore(mixin, memberName, visited, out memberType))
                return true;
        foreach (var iface in template.ImplementsNames)
            if (TryGetDeclaredMemberTypeCore(iface, memberName, visited, out memberType))
                return true;
        return false;
    }

    private static string? ResolveTemplateMemberType(string ownerTypeName, ClassMemberId memberId,
        LangExpression value)
    {
        switch (value)
        {
            case TypeTemplate nested:
                return nested.ClassName.Contains('.') || string.IsNullOrEmpty(ownerTypeName)
                    ? nested.ClassName
                    : ownerTypeName + "." + nested.ClassName;
            case FuncLangValue function:
                return NormalizeNameOfTypeName(function.Id?.AssumptionType);
            case MethodOverloadList overloads:
                return SingleNormalizedTypeName(overloads.Overloads.Select(o => o.Id?.AssumptionType));
        }

        return NormalizeNameOfTypeName(memberId.AssumptionType);
    }

    private static string? SingleNormalizedTypeName(IEnumerable<string?> annotations)
    {
        string? single = null;
        foreach (var annotation in annotations)
        {
            var normalized = NormalizeNameOfTypeName(annotation);
            if (normalized is null)
                return null;
            if (single is not null && single != normalized)
                return null;
            single = normalized;
        }

        return single;
    }

    private static string? NormalizeNameOfTypeName(string? annotation)
    {
        if (string.IsNullOrWhiteSpace(annotation))
            return null;
        var normalized = annotation.Trim();
        if (normalized.StartsWith("const", StringComparison.Ordinal) && normalized.Length > 5 &&
            char.IsWhiteSpace(normalized[5]))
            normalized = normalized[5..].Trim();
        if (normalized.EndsWith('?'))
            normalized = normalized[..^1].Trim();
        if (normalized.Length == 0)
            return null;
        foreach (var ch in normalized)
            if (!(char.IsLetterOrDigit(ch) || ch is '_' or '.' or '$'))
                return null;
        return normalized;
    }

    public void RecordNameOfTypeHint(string name, string? typeName)
    {
        var normalized = NormalizeNameOfTypeName(typeName);
        if (IsGlobalVariable(name) && !IsLocalVariable(name))
        {
            if (normalized is null)
                _globalNameOfTypeHints.Remove(name);
            else
                _globalNameOfTypeHints[name] = normalized;
            return;
        }

        _scopes.Peek().SetNameOfTypeHint(name, normalized);
    }

    public string GetNameOfTypeHint(string name)
    {
        var local = _scopes.Peek().GetNameOfTypeHint(name);
        if (!string.IsNullOrEmpty(local))
            return local;
        return _globalNameOfTypeHints.GetValueOrDefault(name, "");
    }

    public string GetLocalBindingNameOfTypeHint(string name)
    {
        return _scopes.Peek().GetBindingNameOfTypeHint(name);
    }

    private readonly Dictionary<string, string> _globalNameOfTypeHints = new(StringComparer.Ordinal);

    /// <summary>
    /// 检查变量是否在当前函数的捕获变量列表中
    /// </summary>
    public bool IsCapturedVariable(string name)
    {
        return _currentFunction?.CapturedVariables.Contains(name) ?? false;
    }

    /// <summary>
    /// 检查当前是否在主函数的顶层作用域中
    /// </summary>
    /// <returns>如果在主函数的顶层作用域中返回true</returns>
    public bool IsInMainFunctionTopLevel()
    {
        // 主函数名为 "<main>"，且作用域深度为 2（全局作用域 + 主函数作用域）
        return _currentFunction?.Name == "<main>" && _scopes.Count == 2;
    }

    // ===== 原生函数检查 =====

    public bool IsNativeFunction(string name)
    {
        return name switch
        {
            // 基础IO
            "PrintLine" or "Print" or "ReadLine" or
                // 类型转换
                "ToStr" or "ToInt" or "ToDouble" or "ToBool" or
                // 并发原语
                "Sleep" or "GetCurrentThreadId" or
                "MutexCreate" or "MutexLock" or "MutexUnlock" or "MutexDispose" or
                "ChannelCreate" or "ChannelSend" or "ChannelReceive" or "ChannelClose" or
                "SemaphoreCreate" or "SemaphoreAcquire" or "SemaphoreRelease" or
                // 线程相关
                "Spawn" or "spawn" => true,
            _ => false
        };
    }

    // ===== 类定义管理 =====

    public void DeclareClass(string className, List<string> fields)
    {
        DeclareClass(className, fields.Select(f => (f, "", (LangExpression?)null)).ToList(), [], [], null);
    }

    public void DeclareClass(string className, List<(string fieldName, LangExpression? initialValue)> fields,
        List<(string fieldName, LangExpression initialValue)> staticFields,
        List<(string methodName, FuncLangValue funcValue, bool isStatic, AccessModifier accessModifier)> methods,
        string? parentClassName,
        List<string>? implementsNames = null,
        List<string>? mixinNames = null)
    {
        // 转换为带类型的字段列表（类型为空字符串）
        var fieldsWithTypes = fields.Select(f => (f.fieldName, "", f.initialValue)).ToList();
        var staticFieldsWithTypes = staticFields.Select(f => (f.fieldName, "", f.initialValue)).ToList();
        DeclareClass(className, fieldsWithTypes, staticFieldsWithTypes, methods, parentClassName, implementsNames, mixinNames);
    }

    public void DeclareClass(string className, List<(string fieldName, string fieldType, LangExpression? initialValue)> fields,
        List<(string fieldName, string fieldType, LangExpression initialValue)> staticFields,
        List<(string methodName, FuncLangValue funcValue, bool isStatic, AccessModifier accessModifier)> methods,
        string? parentClassName,
        List<string>? implementsNames = null,
        List<string>? mixinNames = null)
    {
        var fieldsWithAccess = fields.Select(f => (f.fieldName, f.fieldType, f.initialValue, AccessModifier.Public)).ToList();
        var staticFieldsWithAccess = staticFields.Select(f => (f.fieldName, f.fieldType, f.initialValue, AccessModifier.Public)).ToList();
        DeclareClass(className, fieldsWithAccess, staticFieldsWithAccess, methods, parentClassName, implementsNames, mixinNames);
    }

    public void DeclareClass(
        string className,
        List<(string fieldName, string fieldType, LangExpression? initialValue, AccessModifier accessModifier)> fields,
        List<(string fieldName, string fieldType, LangExpression initialValue, AccessModifier accessModifier)> staticFields,
        List<(string methodName, FuncLangValue funcValue, bool isStatic, AccessModifier accessModifier)> methods,
        string? parentClassName,
        List<string>? implementsNames = null,
        List<string>? mixinNames = null,
        SourcePosition position = default,
        bool hasExplicitInit = false,
        SourcePosition initPosition = default,
        Dictionary<string, SourcePosition>? declaredMemberPositions = null,
        bool isRecord = false,
        List<RecordFieldMetadata>? recordFields = null,
        bool isUnion = false,
        List<UnionTagMetadata>? unionTags = null,
        string? unionDeclarationName = null,
        object? unionIdentity = null,
        List<string>? unionTypeArguments = null,
        Old8Lang.Runtime.Contracts.BoundClassContract? classContract = null)
    {
        var classMetadata = new ClassMetadata
        {
            Name = className,
            BaseClassName = parentClassName,
            InterfaceNames = implementsNames ?? [],
            ImplementsInterfaces = implementsNames ?? [],
            // 与 MixinMetadata.Mixins 一样按「优先级从高到低」存储：`with A, B` 里 B 优先。
            // 分派与字段布局都按列表正序取第一个匹配项，避免两处再各写一次倒序逻辑。
            Mixins = ToMixinPriorityOrder(mixinNames),
            GenericTypeMapping = CurrentTypeParameterMapping.Count > 0
                ? new Dictionary<string, string>(CurrentTypeParameterMapping)
                : null,
            DeclarationPosition = position,
            HasExplicitInit = hasExplicitInit,
            InitPosition = initPosition,
            DeclaredMemberPositions = declaredMemberPositions != null
                ? new Dictionary<string, SourcePosition>(declaredMemberPositions, StringComparer.Ordinal)
                : new Dictionary<string, SourcePosition>(StringComparer.Ordinal),
            IsRecord = isRecord,
            RecordFields = recordFields ?? [],
            IsUnion = isUnion,
            UnionTags = unionTags ?? [],
            UnionDeclarationName = unionDeclarationName,
            UnionIdentity = unionIdentity ?? new object(),
            UnionTypeArguments = unionTypeArguments ?? [],
            Contract = classContract
        };

        // 处理实例字段
        foreach (var (fieldName, fieldType, initialValue, accessModifier) in fields)
        {
            var fieldMetadata = new FieldMetadata
            {
                Name = fieldName,
                AccessModifier = accessModifier,
                IsStatic = false,
                TypeName = string.IsNullOrEmpty(fieldType) ? null : fieldType
            };

            // 如果有初始值，计算并添加到常量池
            if (initialValue != null && TryEvaluateConstantExpression(initialValue, out var constantValue))
            {
                // 处理 null 默认值
                if (constantValue == null)
                {
                    fieldMetadata.IsDefaultNull = true;
                    fieldMetadata.DefaultValueIndex = -1;
                }
                else
                {
                    int constantIndex = ConstantPool.AddConstant(constantValue);
                    fieldMetadata.DefaultValueIndex = constantIndex;
                }
            }
            else if (initialValue != null)
            {
                // WHY: 非常量默认值不能在编译期求值，编译成 <field_default:类.字段> 函数，实例创建时按运行期作用域求值。
                CompileDeferredFieldInitializer(className, fieldName, initialValue);
                fieldMetadata.IsDefaultNull = true;
                fieldMetadata.DefaultValueIndex = -1;
            }
            else
            {
                // 没有初始值，默认为 null
                fieldMetadata.IsDefaultNull = true;
                fieldMetadata.DefaultValueIndex = -1;
            }

            classMetadata.Fields.Add(fieldMetadata);
        }

        // 递归合并混入的 Mixin 字段（类自身字段优先，不覆盖已有同名字段）
        if (mixinNames is { Count: > 0 })
        {
            var visitedMixins = new HashSet<string>(StringComparer.Ordinal);
            MergeMixinFieldsIntoClass(classMetadata, mixinNames, visitedMixins);
        }

        // 处理静态字段
        foreach (var (fieldName, fieldType, initialValue, accessModifier) in staticFields)
        {
            // 计算静态字段的初始值并添加到常量池
            var constantValue = EvaluateConstantExpression(initialValue);

            // 创建静态字段元数据
            var staticFieldMetadata = new FieldMetadata
            {
                Name = fieldName,
                AccessModifier = accessModifier,
                IsStatic = true,
                TypeName = string.IsNullOrEmpty(fieldType) ? null : fieldType
            };

            // 处理 null 默认值
            if (constantValue == null)
            {
                staticFieldMetadata.IsDefaultNull = true;
                staticFieldMetadata.DefaultValueIndex = -1;
            }
            else
            {
                int constantIndex = ConstantPool.AddConstant(constantValue);
                staticFieldMetadata.DefaultValueIndex = constantIndex;
            }

            classMetadata.StaticFields.Add(staticFieldMetadata);
        }

        // 先将类元数据添加到字节码文件中
        // 这样在编译方法体时，IsClassName 可以正确识别类名
        _bytecodeFile.Classes.Add(classMetadata);

        // 父类可能晚于子类声明，继承环只能在后声明的那个类登记时暴露（A -> B -> A）。
        // 不拦截的话，构造函数查找与字段布局会沿父链无限上溯。
        EnsureInheritanceChainIsAcyclic(classMetadata, position);

        // 先登记全部方法签名（占位元数据），再编译方法体：
        // 方法体里的隐式 this 调用、构造函数查找与父链判断都按方法表名匹配，
        // 签名先就位才能让「子类写在父类之前」的继承方法与 init 被发现。
        var methodBodies = new List<(MethodMetadata Method, FuncLangValue Body)>(methods.Count);
        foreach (var (methodName, funcValue, isStatic, accessModifier) in methods)
        {
            var methodMetadata = CreateClassMethodMetadata(methodName, isStatic, accessModifier,
                funcValue.Id?.AssumptionType ?? "");
            if (isStatic)
            {
                classMetadata.StaticMethods.Add(methodMetadata);
            }
            else
            {
                classMetadata.Methods.Add(methodMetadata);
            }

            methodBodies.Add((methodMetadata, funcValue));
        }

        if (_deferClassMethodBodies)
        {
            // 批处理：方法体等全部类登记完再编译，泛型实参映射要随队列保存
            var mapping = new Dictionary<string, string>(CurrentTypeParameterMapping);
            foreach (var (methodMetadata, funcValue) in methodBodies)
            {
                _deferredClassMethodBodies.Add(
                    new DeferredClassMethodBody(classMetadata, methodMetadata, funcValue, mapping));
            }

            return;
        }

        // 保存当前类上下文
        var oldClass = _currentClass;
        _currentClass = classMetadata;

        try
        {
            // 编译所有方法
            foreach (var (methodMetadata, funcValue) in methodBodies)
            {
                CompileClassMethodBody(classMetadata, methodMetadata, funcValue);
            }
        }
        finally
        {
            // 恢复之前的类上下文
            _currentClass = oldClass;
        }
    }

    /// <summary>
    /// 创建类方法元数据占位（只含签名，方法体编译后回填）。
    /// </summary>
    private static MethodMetadata CreateClassMethodMetadata(string methodName, bool isStatic,
        AccessModifier accessModifier, string returnType = "") => new()
    {
        Name = methodName,
        IsStatic = isStatic,
        AccessModifier = accessModifier,
        Function = new FunctionMetadata { Name = methodName, ReturnType = returnType }
    };

    /// <summary>
    /// 拒绝继承成环（<c>class A extends B</c> 与 <c>class B extends A</c>）。
    /// </summary>
    /// <remarks>
    /// 父链查找（构造函数选择、字段布局、方法分派）都会沿 <see cref="ClassMetadata.BaseClassName"/>
    /// 上溯，成环会让这些循环无法终止。解释器在该形态下是运行期栈溢出，VM 在编译期直接报可捕获的
    /// 语言错误，比挂死更容易定位。
    /// </remarks>
    private void EnsureInheritanceChainIsAcyclic(ClassMetadata classMetadata, SourcePosition position)
    {
        var visited = new HashSet<ClassMetadata>();
        var path = new List<string>();
        ClassMetadata? current = classMetadata;
        while (current is not null)
        {
            if (!visited.Add(current))
            {
                path.Add(current.Name);
                throw new TypeError(position,
                    $"类 '{classMetadata.Name}' 的继承链存在循环：{string.Join(" -> ", path)}");
            }

            path.Add(current.Name);
            current = string.IsNullOrEmpty(current.BaseClassName)
                ? null
                : GetClassMetadata(current.BaseClassName);
        }
    }

    /// <summary>
    /// 把接口默认方法并入已经声明过的类（用于「类写在接口之前」的源码顺序）。
    /// 类自身的同名方法优先，已有同名方法时跳过。
    /// </summary>
    /// <remarks>
    /// 默认方法按「类自身的方法」编译：<c>this</c> 的声明类型是类名，
    /// 方法体里直接写字段名与类方法一致地解析成 <c>this.字段</c>。
    /// </remarks>
    public void AppendInterfaceDefaultMethods(
        string className,
        List<(string methodName, FuncLangValue funcValue)> defaultMethods)
    {
        var classMetadata = GetClassMetadata(className);
        if (classMetadata == null || defaultMethods.Count == 0)
        {
            return;
        }

        // 先把默认方法的签名登记进类方法表（类自身同名方法优先，已存在则跳过），
        // 再编译方法体：类方法体里的隐式 this 调用与其他类的编译都要先看到方法存在。
        var pendingBodies = new List<(MethodMetadata Method, FuncLangValue Body)>();
        foreach (var (methodName, funcValue) in defaultMethods)
        {
            if (classMetadata.Methods.Any(m => m.Name == methodName))
            {
                continue;
            }

            var methodMetadata = CreateClassMethodMetadata(methodName, isStatic: false, AccessModifier.Public,
                funcValue.Id?.AssumptionType ?? "");
            classMetadata.Methods.Add(methodMetadata);
            pendingBodies.Add((methodMetadata, funcValue));
        }

        if (pendingBodies.Count == 0)
        {
            return;
        }

        if (_deferClassMethodBodies)
        {
            // 批处理：与类方法体一起延迟编译，泛型实参映射随队列保存
            var mapping = new Dictionary<string, string>(CurrentTypeParameterMapping);
            foreach (var (methodMetadata, funcValue) in pendingBodies)
            {
                _deferredClassMethodBodies.Add(
                    new DeferredClassMethodBody(classMetadata, methodMetadata, funcValue, mapping));
            }

            return;
        }

        var oldClass = _currentClass;
        _currentClass = classMetadata;

        try
        {
            foreach (var (methodMetadata, funcValue) in pendingBodies)
            {
                CompileClassMethodBody(classMetadata, methodMetadata, funcValue);
            }
        }
        finally
        {
            _currentClass = oldClass;
        }
    }

    /// <summary>
    /// 按类方法的调用约定编译一个方法（实例方法的第一个形参是 <c>this</c>），
    /// 并把结果回填到已登记的签名占位上。
    /// 调用方负责把 <see cref="_currentClass"/> 指向目标类，字段名才能解析成字段访问。
    /// </summary>
    private void CompileClassMethodBody(ClassMetadata classMetadata, MethodMetadata methodMetadata,
        FuncLangValue funcValue)
    {
        var className = classMetadata.Name;
        var methodName = methodMetadata.Name;
        var isStatic = methodMetadata.IsStatic;

        // 提取方法参数
        var paramNames = new List<string>();
        var paramTypes = new List<string>();
        if (funcValue.Ids is not null)
        {
            foreach (var id in funcValue.Ids)
            {
                paramNames.Add(id.IdName);
                paramTypes.Add(id.AssumptionType);
            }
        }

        // 提取默认参数值（函数类型注解不算默认值）
        var defaultValues = new List<object?>();
        if (funcValue.Ids != null)
        {
            foreach (var param in funcValue.Ids)
            {
                defaultValues.Add(param.DefaultValue != null && !IsFunctionTypeAnnotation(param.DefaultValue)
                    ? EvaluateConstantExpression(param.DefaultValue)
                    : null);
            }
        }

        // 实例方法需要在参数列表开头添加 this 参数
        // 因为 CallMethod 指令会将对象作为第一个参数传递
        if (!isStatic)
        {
            paramNames.Insert(0, "this");
            paramTypes.Insert(0, className); // this 的类型是类名
            defaultValues.Insert(0, null);
        }

        // 编译方法体
        var classMethodDiscards = ComputeDiscardParameters(funcValue.Ids);
        if (classMethodDiscards is not null && !isStatic)
        {
            classMethodDiscards.Insert(0, false); // 实例方法的 this 参数占首位
        }

        funcValue.EnsureContractsBound();
        methodMetadata.Function = CompileFunction(
            $"{className}.{methodName}",
            paramNames,
            paramTypes,
            defaultValues,
            funcValue.BlockStatement,
            discardParameters: classMethodDiscards,
            declarationPosition: funcValue.Position,
            contract: funcValue.Contract,
            ownerContract: funcValue.OwnerContract
        );
    }

    public bool IsClassName(string name)
    {
        return _bytecodeFile.Classes.Any(c => c.Name == name);
    }

    /// <summary>
    /// 类方法体内按裸名引用嵌套类时解析为完整名（<c>Outer.Inner</c>）。
    /// 嵌套类以完整名登记在类表中，方法体内的 <c>Inner()</c> 只有经此映射
    /// 才能按类实例化处理，而不是当成未定义函数。
    /// </summary>
    public bool TryResolveNestedClassName(string name, out string qualifiedName)
    {
        qualifiedName = name;
        if (_currentClass is null || string.IsNullOrEmpty(_currentClass.Name))
        {
            return false;
        }

        var candidate = _currentClass.Name + "." + name;
        if (GetClassMetadata(candidate) is null)
        {
            return false;
        }

        qualifiedName = candidate;
        return true;
    }

    /// <summary>
    /// 获取类元数据
    /// </summary>
    public ClassMetadata? GetClassMetadata(string name)
    {
        return _bytecodeFile.Classes.FirstOrDefault(c => c.Name == name);
    }

    /// <summary>
    /// 当前是否正在编译类方法体本身（而不是方法体内嵌套的 lambda / 具名函数）。
    /// 实例方法的第一个形参固定是 <c>this</c>，闭包里的 <c>this</c> 只能来自捕获环境。
    /// </summary>
    public bool IsCompilingClassMethodBody =>
        _currentClass is not null &&
        _currentFunction is { Parameters.Count: > 0, ParameterTypes.Count: > 0 } function &&
        function.Parameters[0] == "this" &&
        function.ParameterTypes[0] == _currentClass.Name;

    /// <summary>
    /// 类（含父类链）是否声明了指定名称的实例方法。
    /// 供类方法体内的裸方法调用按隐式 <c>this.method()</c> 解析。
    /// </summary>
    /// <remarks>
    /// 方法体编译期的「当前类」也可能是一个 mixin（<see cref="DeclareMixin"/> 以 mixin 名
    /// 作 <c>this</c> 的声明类型）：mixin 方法体里的裸名调用要沿 mixin 自身与父 mixin
    /// 的方法表解析，运行期再按实现类的实际类型分派。
    /// </remarks>
    public bool IsInstanceMethodInClassChain(string className, string methodName)
    {
        // mixin 与同名静态外壳类可能同时存在，先按 mixin 处理：
        // 外壳类只登记静态成员，查不到实例方法。
        if (_bytecodeFile.Mixins.Any(mixin => mixin.Name == className))
        {
            return IsInstanceMethodInMixin(className, methodName, new HashSet<string>(StringComparer.Ordinal));
        }

        var visitedClasses = new HashSet<string>(StringComparer.Ordinal);
        var visitedMixins = new HashSet<string>(StringComparer.Ordinal);
        var current = className;
        while (current is not null && visitedClasses.Add(current))
        {
            var metadata = GetClassMetadata(current);
            if (metadata is null)
            {
                return false;
            }

            if (metadata.Methods.Any(method => method.Name == methodName))
            {
                return true;
            }

            // mixin 方法经运行期方法表参与实例分派，编译期同样要算进类的实例方法面。
            foreach (var mixinName in metadata.Mixins)
            {
                if (IsInstanceMethodInMixin(mixinName, methodName, visitedMixins))
                {
                    return true;
                }
            }

            current = metadata.BaseClassName;
        }

        return false;
    }

    private bool IsInstanceMethodInMixin(string mixinName, string methodName, HashSet<string> visited)
    {
        if (!visited.Add(mixinName))
        {
            return false;
        }

        var metadata = _bytecodeFile.Mixins.FirstOrDefault(mixin => mixin.Name == mixinName);
        if (metadata is null)
        {
            return false;
        }

        if (metadata.Methods.Any(method => method.Name == methodName))
        {
            return true;
        }

        return metadata.Mixins.Any(nested => IsInstanceMethodInMixin(nested, methodName, visited));
    }

    /// <summary>
    /// 已声明的类（按声明顺序）。
    /// </summary>
    /// <remarks>
    /// 接口默认方法要在编译期并入实现类，而类可能先于接口声明，
    /// 因此接口编译完需要回查已经声明过、直接实现该接口的类。
    /// </remarks>
    public IReadOnlyList<ClassMetadata> DeclaredClasses => _bytecodeFile.Classes;

    /// <summary>
    /// 收集 mixin（含父 mixin）声明的方法名。
    /// </summary>
    /// <remarks>
    /// 与 IL 后端的合并顺序保持一致：mixin 成员先合并、接口默认方法后合并且跳过同名，
    /// 因此接口默认方法遇到 mixin 已提供的方法名时不应再补进类方法表。
    /// mixin 尚未声明时（后置声明）查不到，按空集合处理。
    /// </remarks>
    public HashSet<string> CollectMixinMethodNames(IEnumerable<string> mixinNames)
    {
        var methodNames = new HashSet<string>(StringComparer.Ordinal);
        var visitedMixins = new HashSet<string>(StringComparer.Ordinal);

        void Collect(string mixinName)
        {
            if (!visitedMixins.Add(mixinName))
            {
                return;
            }

            var mixinMetadata = _bytecodeFile.Mixins.FirstOrDefault(m => m.Name == mixinName);
            if (mixinMetadata == null)
            {
                return;
            }

            foreach (var method in mixinMetadata.Methods)
            {
                methodNames.Add(method.Name);
            }

            foreach (var parentMixin in mixinMetadata.Mixins)
            {
                Collect(parentMixin);
            }
        }

        foreach (var mixinName in mixinNames)
        {
            Collect(mixinName);
        }

        return methodNames;
    }

    // ===== 泛型类和函数管理 =====

    /// <summary>
    /// 注册泛型类定义
    /// </summary>
    public void RegisterGenericClass(string className, TypeTemplate typeTemplate)
    {
        GenericClasses[className] = typeTemplate;
    }

    /// <summary>
    /// 注册泛型函数定义
    /// </summary>
    public void RegisterGenericFunction(string funcName, FuncLangValue funcValue)
    {
        GenericFunctions[funcName] = funcValue;
    }

    /// <summary>
    /// 检查是否是泛型类
    /// </summary>
    public bool IsGenericClass(string name)
    {
        return GenericClasses.ContainsKey(name);
    }

    /// <summary>
    /// 检查是否是泛型函数
    /// </summary>
    public bool IsGenericFunction(string name)
    {
        return GenericFunctions.ContainsKey(name);
    }

    /// <summary>
    /// 判断形参默认值表达式其实是被解析成 lambda 的函数类型注解（形如 <c>(int, string) -> bool</c>）。
    /// </summary>
    /// <remarks>
    /// 解析器对「冒号后不是标识符」的形参走默认值分支，函数类型注解因此落成 lambda 形态的
    /// <see cref="LangId.DefaultValue"/>：无形参/返回注解的同步 lambda、形参名全是类型名、
    /// 函数体只有一个 <c>return &lt;类型名&gt;</c>。把类型名当变量读的 lambda 没有实际意义，
    /// 据此把它与真正的默认值表达式区分开（调用时从不求值）。
    /// </remarks>
    public bool IsFunctionTypeAnnotation(LangExpression expression)
    {
        if (expression is not LambdaExpression { IsAsync: false, Id: null } lambda)
            return false;

        if (lambda.Parameters.Count == 0)
            return false;

        if (lambda.Body.ImportStatements.Count != 0 ||
            lambda.Body.OtherStatements is not [ReturnStatement { Expression: LangId returnType }])
        {
            return false;
        }

        return IsTypeNameIdentifier(returnType) && lambda.Parameters.All(IsFunctionTypeParameter);
    }

    private bool IsFunctionTypeParameter(LangId parameter) =>
        !parameter.IsParams && parameter.DefaultValue is null && IsTypeNameIdentifier(parameter);

    private bool IsTypeNameIdentifier(LangId id) =>
        string.IsNullOrEmpty(id.AssumptionType) && IsTypeName(id.IdName);

    private bool IsTypeName(string name) =>
        name is "int" or "string" or "double" or "bool" or "char" or "long" or "float" or "byte" or "short"
            or "decimal" or "void" or "object" or "dynamic" or "any" or "array" or "list" or "dict" or "function"
        || IsClassName(name)
        // 泛型特化时形参注解里的 T 不是默认值表达式，而是当前映射中的类型参数。
        || CurrentTypeParameterMapping.ContainsKey(name);

    /// <summary>
    /// 计算常量表达式的值（用于默认参数）
    /// </summary>
    private object? EvaluateConstantExpression(LangExpression expr)
    {
        return expr switch
        {
            ScalarLiteralExpression literal => EvaluateConstantExpression(ScalarLiteralRuntimeValueFactory.Create(literal)),
            IntLangValue intVal => intVal.Value,
            DoubleLangValue doubleVal => doubleVal.Value,
            StringLangValue stringVal => stringVal.Value,
            BoolLangValue boolVal => boolVal.Value,
            CharLangValue charVal => charVal.Value,
            NullLangValue => null,
            // 字段/默认参数的集合字面量：递归求值后按 VM 运行期表示构造，
            // 与 NewList / NewArray / NewDict 指令压栈的类型一致。
            ListLiteralExpression list =>
                list.Elements.Select(EvaluateConstantExpression).ToList(),
            ArrayLiteralExpression array =>
                array.Elements.Select(EvaluateConstantExpression).ToArray(),
            DictionaryLiteralExpression dictionary =>
                dictionary.Entries.ToDictionary(
                    entry => EvaluateConstantExpression(entry.Key)!,
                    entry => EvaluateConstantExpression(entry.Value)),
            _ => throw new NotSupportedException($"虚拟机模式不支持非常量默认参数表达式: {expr.GetType().Name}")
        };
    }

    /// <summary>
    /// 尝试在编译期求值；非常量表达式返回 false。
    /// </summary>
    private bool TryEvaluateConstantExpression(LangExpression expr, out object? value)
    {
        try
        {
            value = EvaluateConstantExpression(expr);
            return true;
        }
        catch (NotSupportedException)
        {
            value = null;
            return false;
        }
    }

    /// <summary>
    /// 字段默认值初始化函数的命名约定：<c>&lt;field_default:类名.字段名&gt;</c>。
    /// 虚拟机在实例创建时按该名字查找并调用，让非常量默认值在运行期按语言作用域求值。
    /// </summary>
    public static string FieldDefaultInitializerName(string className, string fieldName) =>
        $"<field_default:{className}.{fieldName}>";

    /// <summary>
    /// 把非常量的字段默认值表达式编译成无参函数，并登记进当前字节码文件。
    /// </summary>
    private void CompileDeferredFieldInitializer(string className, string fieldName, LangExpression initialValue)
    {
        // WHY: 字段默认值在实例创建时于类作用域之外求值，裸名不能解析成 this.字段。
        var oldClass = _currentClass;
        _currentClass = null;
        try
        {
            var body = new BlockStatement([new ReturnStatement(initialValue)], initialValue.Position);
            CompileFunction(FieldDefaultInitializerName(className, fieldName), [], [], [], body,
                declarationPosition: initialValue.Position);
        }
        finally
        {
            _currentClass = oldClass;
        }
    }

    /// <summary>
    /// 局部槽位分配器：同一作用域链上的所有作用域共享一个分配器，
    /// 保证子作用域分配的槽位不会被父作用域后续声明复用，LocalCount 也能覆盖全部槽位。
    /// </summary>
    private sealed class LocalSlotAllocator
    {
        public int Next;
    }

    /// <summary>
    /// 局部作用域
    /// </summary>
    private class Scope
    {
        private readonly Dictionary<string, int> _locals = new();
        private readonly Dictionary<string, string> _localTypes = new();
        private readonly Dictionary<string, string> _nameOfTypeHints = new(StringComparer.Ordinal);
        private readonly HashSet<string> _lockedNames = new(StringComparer.Ordinal);
        private readonly HashSet<string> _readonlyNames = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Stack<BindingShadowState>> _bindingShadows =
            new(StringComparer.Ordinal);
        private readonly LocalSlotAllocator _allocator;
        private readonly Scope? _parent;

        private readonly record struct BindingShadowState(
            bool HadLocal, int Index, bool HadType, string? Type,
            bool HadNameOfHint, string? NameOfHint, bool WasReadonly, bool WasLocked);

        public Scope(Scope? parent)
        {
            _parent = parent;
            _allocator = parent?._allocator ?? new LocalSlotAllocator();
        }

        /// <summary>查找最近绑定所在的作用域（含自身）。（T10）</summary>
        public bool TryGetBindingScope(string name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Scope? bindingScope)
        {
            for (var scope = this; scope is not null; scope = scope._parent)
            {
                if (!scope._locals.ContainsKey(name))
                    continue;
                bindingScope = scope;
                return true;
            }

            bindingScope = null;
            return false;
        }

        /// <summary>在本作用域登记锁定标记。（T10）</summary>
        public void MarkLockedHere(string name) => _lockedNames.Add(name);

        /// <summary>本作用域是否带该名字的锁定标记。（T10）</summary>
        public bool IsLockedHere(string name) => _lockedNames.Contains(name);

        /// <summary>在本作用域登记 `const` 只读标记（随作用域退出一起消失）。</summary>
        public void MarkReadonlyHere(string name) => _readonlyNames.Add(name);

        /// <summary>本作用域是否把该绑定声明为 `const`。</summary>
        public bool IsReadonlyHere(string name) => _readonlyNames.Contains(name);

        public int DeclareLocal(string name, string type = "")
        {
            if (_locals.TryGetValue(name, out var local))
            {
                // 如果变量已存在，更新类型（如果有新类型）
                if (!string.IsNullOrEmpty(type))
                {
                    _localTypes[name] = type;
                }

                return local;
            }

            int index = _allocator.Next++;
            _locals[name] = index;
            if (!string.IsNullOrEmpty(type))
            {
                _localTypes[name] = type;
            }

            return index;
        }

        public bool HasLocal(string name)
        {
            return _locals.ContainsKey(name) || (_parent?.HasLocal(name) ?? false);
        }

        /// <summary>本作用域自身声明的绑定（不含父作用域）。</summary>
        public IEnumerable<(string Name, int Index, string Type, bool IsReadonly, bool IsLocked)> GetOwnBindings()
        {
            foreach (var (name, index) in _locals)
            {
                yield return (name, index, _localTypes.GetValueOrDefault(name, string.Empty),
                    _readonlyNames.Contains(name), _lockedNames.Contains(name));
            }
        }

        /// <summary>在当前作用域重新登记一个已存在的绑定（不分配新槽位）。</summary>
        public void BindExisting(string name, int index, string type, bool isReadonly, bool isLocked)
        {
            _locals[name] = index;
            if (!string.IsNullOrEmpty(type))
                _localTypes[name] = type;
            if (isReadonly)
                _readonlyNames.Add(name);
            if (isLocked)
                _lockedNames.Add(name);
        }

        public int BeginBindingShadow(string name)
        {
            var hadLocal = _locals.TryGetValue(name, out var oldIndex);
            var hadType = _localTypes.TryGetValue(name, out var oldType);
            var hadNameOfHint = _nameOfTypeHints.TryGetValue(name, out var oldNameOfHint);
            var state = new BindingShadowState(
                hadLocal, oldIndex, hadType, oldType,
                hadNameOfHint, oldNameOfHint,
                _readonlyNames.Contains(name), _lockedNames.Contains(name));
            if (!_bindingShadows.TryGetValue(name, out var stack))
            {
                stack = new Stack<BindingShadowState>();
                _bindingShadows[name] = stack;
            }

            stack.Push(state);
            _readonlyNames.Remove(name);
            _lockedNames.Remove(name);
            _nameOfTypeHints.Remove(name);
            var index = _allocator.Next++;
            _locals[name] = index;
            _localTypes.Remove(name);
            return index;
        }

        public void EndBindingShadow(string name)
        {
            if (!_bindingShadows.TryGetValue(name, out var stack) || stack.Count == 0)
            {
                return;
            }

            var state = stack.Pop();
            if (state.HadLocal)
            {
                _locals[name] = state.Index;
            }
            else
            {
                _locals.Remove(name);
            }

            if (state.HadType)
            {
                _localTypes[name] = state.Type!;
            }
            else
            {
                _localTypes.Remove(name);
            }

            if (state.HadNameOfHint)
            {
                _nameOfTypeHints[name] = state.NameOfHint!;
            }
            else
            {
                _nameOfTypeHints.Remove(name);
            }

            if (state.WasReadonly)
            {
                _readonlyNames.Add(name);
            }
            else
            {
                _readonlyNames.Remove(name);
            }

            if (state.WasLocked)
            {
                _lockedNames.Add(name);
            }
            else
            {
                _lockedNames.Remove(name);
            }
        }

        public int GetLocalIndex(string name)
        {
            if (_locals.TryGetValue(name, out int index))
                return index;
            return _parent?.GetLocalIndex(name) ?? -1;
        }

        public string GetLocalType(string name)
        {
            if (_locals.ContainsKey(name))
                return _localTypes.GetValueOrDefault(name, "");
            return _parent?.GetLocalType(name) ?? "";
        }

        /// <summary>只取最近绑定所在作用域登记的类型提示，不向父作用域穿透同名绑定。</summary>
        public string GetBindingNameOfTypeHint(string name)
        {
            if (_locals.ContainsKey(name))
                return _nameOfTypeHints.GetValueOrDefault(name, "");
            return _parent?.GetBindingNameOfTypeHint(name) ?? "";
        }

        public void SetNameOfTypeHint(string name, string? typeName)
        {
            if (string.IsNullOrEmpty(typeName))
                _nameOfTypeHints.Remove(name);
            else
                _nameOfTypeHints[name] = typeName;
        }

        public string GetNameOfTypeHint(string name)
        {
            if (_nameOfTypeHints.TryGetValue(name, out var hint))
                return hint;
            return _parent?.GetNameOfTypeHint(name) ?? "";
        }

        public int LocalCount => _allocator.Next;
    }

    /// <summary>
    /// 检测语句块中是否包含yield语句
    /// </summary>
    public bool ContainsYieldStatement(BlockStatement block)
    {
        return ContainsYieldInStatements(block.OtherStatements);
    }

    /// <summary>
    /// 递归检测语句列表中是否包含yield语句
    /// </summary>
    private bool ContainsYieldInStatements(IEnumerable<OldStatement> statements)
    {
        foreach (var stmt in statements)
        {
            if (stmt is YieldStatement)
                return true;

            // 递归检查子语句（使用索引器遍历）
            for (int i = 0; i < stmt.Count; i++)
            {
                var child = stmt[i];
                if (child != null && ContainsYieldInStatement(child))
                    return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 检测单个语句中是否包含yield
    /// </summary>
    private bool ContainsYieldInStatement(OldStatement stmt)
    {
        if (stmt is YieldStatement)
            return true;

        if (stmt is BlockStatement blockStmt)
            return ContainsYieldStatement(blockStmt);

        // 递归检查子语句
        for (int i = 0; i < stmt.Count; i++)
        {
            var child = stmt[i];
            if (child != null && ContainsYieldInStatement(child))
                return true;
        }

        return false;
    }

    // ===== 接口和 Mixin 支持 =====

    /// <summary>
    /// 声明接口定义
    /// </summary>
    public void DeclareInterface(string interfaceName, List<string> methods, List<string> parentInterfaces)
    {
        var interfaceMetadata = new InterfaceMetadata
        {
            Name = interfaceName,
            Methods = methods,
            ParentInterfaces = parentInterfaces
        };

        _bytecodeFile.Interfaces.Add(interfaceMetadata);
    }

    /// <summary>
    /// 检查是否是接口名称
    /// </summary>
    public bool IsInterfaceName(string name)
    {
        return _bytecodeFile.Interfaces.Any(i => i.Name == name);
    }

    /// <summary>
    /// 获取接口元数据
    /// </summary>
    public InterfaceMetadata? GetInterfaceMetadata(string name)
    {
        return _bytecodeFile.Interfaces.FirstOrDefault(i => i.Name == name);
    }

    /// <summary>
    /// 获取接口的所有方法（包括父接口的方法）
    /// </summary>
    public List<string> GetAllInterfaceMethods(string interfaceName)
    {
        var result = new HashSet<string>();
        var visited = new HashSet<string>();
        CollectInterfaceMethods(interfaceName, result, visited);
        return result.ToList();
    }

    /// <summary>
    /// 递归收集接口的所有方法（包括父接口）
    /// </summary>
    private void CollectInterfaceMethods(string interfaceName, HashSet<string> methods, HashSet<string> visited)
    {
        if (visited.Contains(interfaceName))
            return;
        visited.Add(interfaceName);

        var interfaceMetadata = GetInterfaceMetadata(interfaceName);
        if (interfaceMetadata == null)
            return;

        // 添加当前接口的方法
        foreach (var method in interfaceMetadata.Methods)
        {
            methods.Add(method);
        }

        // 递归收集父接口的方法
        foreach (var parentInterface in interfaceMetadata.ParentInterfaces)
        {
            CollectInterfaceMethods(parentInterface, methods, visited);
        }
    }

    /// <summary>
    /// 把源码里的 `with A, B` 列表转换成「优先级从高到低」的列表（后者优先）。
    /// </summary>
    private static List<string> ToMixinPriorityOrder(List<string>? mixinNames)
    {
        if (mixinNames is not { Count: > 0 })
        {
            return [];
        }

        var ordered = new List<string>(mixinNames.Count);
        for (var i = mixinNames.Count - 1; i >= 0; i--)
        {
            if (!ordered.Contains(mixinNames[i]))
            {
                ordered.Add(mixinNames[i]);
            }
        }

        return ordered;
    }

    private void MergeMixinFieldsIntoClass(ClassMetadata classMetadata, List<string> mixinNames, HashSet<string> visited)
    {
        foreach (var mixinName in mixinNames)
        {
            if (!visited.Add(mixinName))
            {
                continue;
            }

            var mixin = _bytecodeFile.Mixins.FirstOrDefault(m => m.Name == mixinName);
            if (mixin == null)
            {
                continue;
            }

            // 列表本身已按优先级排序：先收本 mixin 的字段，再展开它的父 mixin，
            // 保证「自身 > 后混入 > 先混入 > extends 父 mixin」且同名只登记一次。
            foreach (var field in mixin.Fields)
            {
                if (classMetadata.Fields.All(f => f.Name != field.Name))
                {
                    classMetadata.Fields.Add(field);
                }
            }

            if (mixin.Mixins.Count > 0)
            {
                MergeMixinFieldsIntoClass(classMetadata, mixin.Mixins, visited);
            }
        }
    }

    /// <summary>
    /// 声明 Mixin 定义
    /// </summary>
    public void DeclareMixin(
        string mixinName,
        List<(string methodName, FuncLangValue funcValue)> methods,
        List<(string fieldName, string fieldType, LangExpression? initialValue, AccessModifier accessModifier)>? fields = null,
        List<string>? parentMixins = null)
    {
        var mixinMetadata = new MixinMetadata
        {
            Name = mixinName,
            Methods = [],
            Fields = [],
            Mixins = parentMixins ?? []
        };

        // 处理 Mixin 字段
        if (fields != null)
        {
            foreach (var (fieldName, fieldType, initialValue, accessModifier) in fields)
            {
                var fieldMetadata = new FieldMetadata
                {
                    Name = fieldName,
                    AccessModifier = accessModifier,
                    IsStatic = false,
                    TypeName = string.IsNullOrEmpty(fieldType) ? null : fieldType
                };

                if (initialValue != null)
                {
                    var constantValue = EvaluateConstantExpression(initialValue);
                    if (constantValue == null)
                    {
                        fieldMetadata.IsDefaultNull = true;
                        fieldMetadata.DefaultValueIndex = -1;
                    }
                    else
                    {
                        fieldMetadata.DefaultValueIndex = ConstantPool.AddConstant(constantValue);
                    }
                }
                else
                {
                    fieldMetadata.IsDefaultNull = true;
                    fieldMetadata.DefaultValueIndex = -1;
                }

                mixinMetadata.Fields.Add(fieldMetadata);
            }
        }

        // 编译所有 Mixin 方法
        //
        // Mixin 方法体里直接写字段名（`return "tag:" + tag`）和类方法一样是 `this.tag`：
        // 字段名能不能识别取决于当前类上下文，因此这里临时把 _currentClass 指向
        // 「mixin 自身 + 父 mixin」的字段集合，否则这些名字会退化成全局变量查找。
        var mixinFieldContext = new ClassMetadata { Name = mixinName };
        mixinFieldContext.Fields.AddRange(mixinMetadata.Fields);
        if (mixinMetadata.Mixins.Count > 0)
        {
            MergeMixinFieldsIntoClass(mixinFieldContext, mixinMetadata.Mixins, new HashSet<string>(StringComparer.Ordinal));
        }

        // 静态成员挂在同名「静态外壳」类上（调用方已先行登记）。方法体里的裸名静态字段
        // 必须落到外壳的类级存储，才能与限定名 `MixinName.field` 共享；父 mixin 的静态字段
        // 沿 Mixins 链由 GetStaticFieldOwner 解析到对应外壳。
        mixinFieldContext.Mixins.AddRange(mixinMetadata.Mixins);
        if (GetClassMetadata(mixinName) is { } staticHolder)
        {
            mixinFieldContext.StaticFields.AddRange(staticHolder.StaticFields);
        }

        // 先登记全部方法签名（占位元数据），再编译方法体：mixin 方法体里的裸名调用
        // 与类方法同样按隐式 this 解析。签名先就位后，方法体才能命中写在后面的
        // 同类 mixin 方法；方法体编译完成后回填 Function。
        var methodBodies = new List<(string MethodName, MethodMetadata Method, FuncLangValue Body)>(methods.Count);
        foreach (var (methodName, funcValue) in methods)
        {
            var methodMetadata = new MethodMetadata
            {
                Name = methodName,
                IsStatic = false
            };
            mixinMetadata.Methods.Add(methodMetadata);
            methodBodies.Add((methodName, methodMetadata, funcValue));
        }

        // 方法体里的裸名方法要沿 mixin 自身与父 mixin 的方法表解析，
        // 查找表是 _bytecodeFile.Mixins，因此元数据必须在编译方法体之前入表。
        _bytecodeFile.Mixins.Add(mixinMetadata);

        var previousClass = _currentClass;
        _currentClass = mixinFieldContext;

        try
        {
            foreach (var (methodName, methodMetadata, funcValue) in methodBodies)
            {
                var paramNames = new List<string>();
                var paramTypes = new List<string>();
                if (funcValue.Ids is not null)
                {
                    foreach (var id in funcValue.Ids)
                    {
                        paramNames.Add(id.IdName);
                        paramTypes.Add(id.AssumptionType);
                    }
                }

                var defaultValues = new List<object?>();

                if (funcValue.Ids != null)
                {
                    foreach (var param in funcValue.Ids)
                    {
                        defaultValues.Add(param.DefaultValue != null
                            ? EvaluateConstantExpression(param.DefaultValue)
                            : null);
                    }
                }

                // Mixin 方法需要在参数列表开头添加 this 参数
                // 因为 CallMethod 指令会将对象作为第一个参数传递
                paramNames.Insert(0, "this");
                paramTypes.Insert(0, mixinName); // this 的类型是 mixin 名
                defaultValues.Insert(0, null);

                var mixinMethodDiscards = ComputeDiscardParameters(funcValue.Ids);
                if (mixinMethodDiscards is not null)
                {
                    mixinMethodDiscards.Insert(0, false); // Mixin 方法的 this 参数占首位
                }

                var functionMetadata = CompileFunction(
                    $"{mixinName}.{methodName}",
                    paramNames,
                    paramTypes,
                    defaultValues,
                    funcValue.BlockStatement,
                    discardParameters: mixinMethodDiscards,
                    declarationPosition: funcValue.Position
                );

                methodMetadata.Function = functionMetadata;
            }
        }
        finally
        {
            _currentClass = previousClass;
        }
    }

    /// <summary>
    /// 为 mixin 的静态成员登记一个同名「静态外壳」类。
    /// </summary>
    /// <remarks>
    /// 字节码格式里 mixin 只承载实例字段/方法；`MixinName.count` / `MixinName.method()`
    /// 需要像类一样从类型级存储读取，因此把静态成员放进 <see cref="ClassMetadata"/>，
    /// 让它进入全局类表与静态字段表。外壳只含静态成员，不参与混入展开（展开查 Mixins 表）。
    /// </remarks>
    public void DeclareMixinStaticHolder(
        string mixinName,
        List<(string fieldName, string fieldType, LangExpression initialValue, AccessModifier accessModifier)> staticFields,
        List<(string methodName, FuncLangValue funcValue, AccessModifier accessModifier)> staticMethods)
    {
        if (staticFields.Count == 0 && staticMethods.Count == 0)
        {
            return;
        }

        // 与 mixin 同名的类已经存在时保持既有类（类与 mixin 重名按类处理）。
        if (GetClassMetadata(mixinName) != null)
        {
            return;
        }

        var methods = staticMethods
            .Select(method => (method.methodName, method.funcValue, isStatic: true, method.accessModifier))
            .ToList();

        DeclareClass(
            mixinName,
            new List<(string fieldName, string fieldType, LangExpression? initialValue, AccessModifier accessModifier)>(),
            staticFields,
            methods,
            parentClassName: null);

        if (GetClassMetadata(mixinName) is { } holder)
        {
            holder.IsMixin = true;
        }
    }
}
