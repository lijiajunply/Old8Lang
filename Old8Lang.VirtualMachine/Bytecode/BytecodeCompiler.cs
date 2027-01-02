using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Visitor;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Bytecode.Core;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.Dsl;
using Old8Lang.TypeSystem;
using Old8Lang.Execution;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;
using Old8Lang.Semantic;

namespace Old8Lang.Bytecode;

/// <summary>
/// 字节码编译器 - 将AST编译为字节码
/// </summary>
public partial class BytecodeCompiler : IBytecodeCompiler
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

    /// <summary>批处理期间为 true：<c>DeclareClass</c> 只登记方法签名，方法体入队。</summary>
    private bool _deferClassMethodBodies;

    /// <summary>延迟编译的类方法体（含批处理期间并入的接口默认方法）。</summary>
    /// <param name="Owner">方法所属类（编译时作为 <see cref="_currentClass"/>）。</param>
    /// <param name="Method">声明阶段已登记的签名占位，编译后回填 <see cref="MethodMetadata.Function"/>。</param>
    /// <param name="Body">方法体（含形参默认值等声明信息）。</param>
    /// <param name="TypeParameterMapping">声明时刻的泛型类型实参映射，编译方法体时必须复原。</param>
    private sealed record DeferredClassMethodBody(
        ClassMetadata Owner,
        MethodMetadata Method,
        FuncLangValue? Body,
        Dictionary<string, string> TypeParameterMapping,
        AsyncFuncLangValue? AsyncBody = null);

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
    /// 解释器实例，用于类型检查；赋值时同步使用其模块目录。
    /// </summary>
    public ILangInterpreter? Interpreter
    {
        get => field;
        set
        {
            field = value;
            if (value is not null)
            {
                StandardLibraries = value.Manager.StandardLibraries;
                DslPlugins = value.Manager.DslPlugins;
            }
        }
    }

    /// <summary>编译和运行时模块加载共用的入口预定义符号。</summary>
    public IReadOnlySet<string>? ModulePreprocessorSymbols { get; set; }

    internal Old8Lang.LangParser.PreprocessorSymbols CreateModulePreprocessorSymbols() =>
        new(ModulePreprocessorSymbols ?? Interpreter?.ModulePreprocessorSymbols ?? new HashSet<string>());

    /// <summary>
    /// 解析模块源码：优先使用已注册的解释器宿主保留调试事件，否则走无解释器依赖的统一解析入口。
    /// </summary>
    internal Old8Lang.AST.Statement.BlockStatement ParseModuleBlock(string code, string? fileName)
    {
        var symbols = CreateModulePreprocessorSymbols();
        if (RuntimeVisitors.HasInterpreterHost)
            return RuntimeVisitors.CreateInterpreterHost(StandardLibraries).BuildModule(code, fileName, symbols);
        return Old8Lang.Frontend.SourceParser.ParseModule(code, fileName, symbols);
    }

    /// <summary>
    /// 编译字节码时可见的标准库目录。
    /// </summary>
    public StandardLibraryCatalog StandardLibraries { get; set; }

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

    internal bool IsCurrentFunctionGenerator => _currentFunction?.IsGenerator ?? false;

    /// <summary>
    /// 获取当前正在编译的函数是否是异步函数
    /// </summary>
    public bool IsCurrentFunctionAsync => _currentFunction?.IsAsync ?? false;

    public string CurrentFunctionReturnType => _currentFunction?.ReturnType ?? string.Empty;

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
        _bytecodeFile.PreprocessorSymbols = [.. CreateModulePreprocessorSymbols().GetDefinedSymbols().Order(StringComparer.Ordinal)];

        _bytecodeFile.ConstantPool = ConstantPool;
        _functionDeclarationStores.Clear();

        Testing.Coverage.CoverageCollector.Current?.AddSource(ImportResolutionFileName, ast);

        Runtime.Contracts.ContractProgramValidator.ValidateProgram(ast, ImportResolutionFileName);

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
        MarkReboundFunctions();

        if (EnableOptimization)
        {
            Optimization.BytecodeOptimizer.Optimize(_bytecodeFile);
        }

        _bytecodeFile.TypeAliases = [.. Old8Lang.TypeSystem.TypeAliasRuntime.ExportAliases()];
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
            RegisterTypeDefinitions(ast, Interpreter);

            // 虚拟机使用自描述字节码槽位，不依赖 CLR 类型；
            // 类型推断结果没有消费方，这里不再做一次丢弃结果的「空跑」。
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            // 类型检查失败时，输出警告但不中断编译
            Console.WriteLine($"[虚拟机类型检查警告] {ex.Message}");
        }
    }

    /// <summary>
    /// 只注册函数和类定义，不执行其他语句
    /// </summary>
    private void RegisterTypeDefinitions(BlockStatement ast, ILangInterpreter interpreter)
    {
        var manager = interpreter.Manager;
        var pushedPending = manager.PushPendingClassDeclarations(ast);
        // 这里只为类型检查登记函数/类定义，不执行程序；测试装饰器登记等运行期副作用必须屏蔽。
        using var suppressTestRegistration = Old8Lang.Runtime.Testing.TestDecoratorRegistry.SuppressRegistration();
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
                    dependency.ImportedSymbols = [.. specifiers
                        .Select(specifier => new ImportedSymbol(
                            specifier.Name,
                            specifier.Alias == specifier.Name ? null : specifier.Alias))];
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

}
