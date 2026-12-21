using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.AsyncGeneration;
using Old8Lang.Interpreter;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.Compiler.CodeGeneration;

public partial class LocalManager
{
    /// <summary>
    /// 正在内联导入模块体。模块内定义按解释器语义允许「后定义覆盖先定义」，
    /// 普通同文件重名仍走 TryAdd 首定义保留，由静态检查报重名错误。
    /// </summary>
    public bool IsImportingModule { get; set; }

    /// <summary>
    /// 每个文件模块首次内联时导出的符号快照（按模块绝对路径）。
    /// 重复导入命中缓存时模块体不再发射，选择性别名只能从这个快照取该模块自己的定义，
    /// 否则会拿到被后续模块覆盖后的同名符号。
    /// </summary>
    public Dictionary<string, FileModuleExports> FileModuleExports { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 模块别名到该模块自身导出快照的映射（<c>import "mod" as m</c>）。
    /// 模块体内联后同名符号会被后导入的模块覆盖，成员访问必须按别名查到自己的快照，
    /// 才能区分两个模块导出的同名函数/变量。
    /// </summary>
    public Dictionary<string, FileModuleExports> ModuleAliasExports { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 同一块内已登记、尚未生成类型的类声明（类名 → 声明节点）。
    /// 顶层语句按源码顺序编译，子类写在父类之前时父类还不在 <see cref="ClassVar"/> 里；
    /// 这里先登记全部类声明，<c>VisitClassInit</c> 解析父链时再按需物化父类。
    /// </summary>
    public Dictionary<string, OldStatement> PendingClassDeclarations { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// 正在生成的类声明节点（含按前向声明物化的父类）。用于发现 A extends B、B extends A 的循环继承，
    /// 避免物化父类时无限递归导致栈溢出。
    /// </summary>
    /// <remarks>
    /// 按节点引用而不是类名判定：泛型类带静态成员时还会生成同名的「静态外壳」声明，
    /// 按类名会把外壳的重入误判成循环继承，导致外壳被撤销登记。
    /// </remarks>
    public HashSet<OldStatement> MaterializingClasses { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// 当前正在构建的类的构造函数（如果存在）
    /// </summary>
    public ConstructorBuilder? CurrentConstructorBuilder { get; set; }

    /// <summary>
    /// 当前正在构建的类的init方法（如果存在）
    /// </summary>
    public MethodBuilder? CurrentInitMethodBuilder { get; set; }

    /// <summary>
    /// 当前所在的类环境类型
    /// </summary>
    public Type? InClassEnv { get; init; }
    
    /// <summary>
    /// 当前源代码文件路径
    /// </summary>
    public string FilePath { get; set; } = "";
    
    /// <summary>
    /// 关联的解释器实例
    /// </summary>
    public ILangInterpreter? Interpreter { get; init; }
    
    /// <summary>
    /// 动态程序集
    /// </summary>
    public AssemblyBuilder? DynamicAssembly { get; set; }
    
    /// <summary>
    /// 动态模块
    /// </summary>
    public ModuleBuilder? DynamicModule { get; set; }

    /// <summary>
    /// 当前内存编译会话对象（由 Compiler 后端注入），统一拥有本次编译的可回收程序集与会话槽位。
    /// </summary>
    internal object? CompilationSession { get; init; }

    /// <summary>
    /// 当前编译会话的延迟动态模块提供器，供 Runtime 与 Compiler 共享同一可回收程序集。
    /// </summary>
    internal Func<ModuleBuilder>? SessionModuleProvider { get; init; }

    /// <summary>
    /// 获取当前编译单元的动态模块：持久化模式直接复用已配置的模块，
    /// 内存模式优先复用所属编译会话的可回收模块。
    /// </summary>
    [MemberNotNull(nameof(DynamicModule))]
    internal ModuleBuilder EnsureDynamicModule()
    {
        if (DynamicModule is not null)
        {
            return DynamicModule;
        }

        if (SessionModuleProvider is not null)
        {
            var module = SessionModuleProvider();
            DynamicModule = module;
            DynamicAssembly ??= module.Assembly as AssemblyBuilder;
            return module;
        }

        var assemblyName = new AssemblyName("Old8LangDynamicAssembly");
        DynamicAssembly = AssemblyBuilder.DefineDynamicAssembly(assemblyName, AssemblyBuilderAccess.RunAndCollect);
        DynamicModule = DynamicAssembly.DefineDynamicModule("Old8LangDynamicModule");
        return DynamicModule;
    }

    /// <summary>
    /// 反向目标类型推断栈：当 Lambda 作为已知委托类型的实参或右值编译时，
    /// 由外层压入期望的参数 CLR 类型数组，供无注解 Lambda 参数继承。
    /// </summary>
    public Stack<Type[]?> ExpectedLambdaParamTypes { get; } = new();

    /// <summary>
    /// 与 <see cref="ExpectedLambdaParamTypes"/> 同步压入的源类型参数信息（如 list&lt;User&gt;）。
    /// IL 的 CLR 类型会擦除集合元素类型，Lambda 形参需保留调用点推断出的源类型做后续泛型推断。
    /// </summary>
    public Stack<IReadOnlyList<ITypeInfo?>?> ExpectedLambdaParamTypeInfos { get; } = new();

    /// <summary>
    /// 是否处于持久化 CLI DLL 编译模式（PersistedAssemblyBuilder）。
    /// 启用时，顶层函数、全局变量、闭包与状态机均发射到持久程序集，脱离内存 DynamicMethod / RuntimeGlobals。
    /// </summary>
    public bool IsPersistedAssemblyMode { get; set; }

    /// <summary>
    /// 持久化模式下的顶层程序静态类 TypeBuilder（承载顶层函数、入口方法与全局静态字段）。
    /// </summary>
    public TypeBuilder? PersistedTypeBuilder { get; set; }

    /// <summary>
    /// 持久化模式下的顶层跨函数全局变量静态字段映射（变量名 → static FieldBuilder）。
    /// </summary>
    public Dictionary<string, FieldBuilder> PersistedGlobalFields { get; set; } = new();

    /// <summary>
    /// 持久化模式下的已定义顶层静态方法映射（DelegateVar 键 → static MethodBuilder）。
    /// </summary>
    public Dictionary<string, MethodBuilder> PersistedStaticMethods { get; set; } = new();

    /// <summary>
    /// 当前编译单元已编译的全部动态/静态方法列表（供 --disasm-all 与诊断统计使用）。
    /// </summary>
    public List<MethodInfo> CompiledMethods { get; set; } = [];

    /// <summary>
    /// 异步状态机生成器
    /// </summary>
    public IAsyncStateMachineGenerator? AsyncStateMachineGenerator { get; set; }

    /// <summary>
    /// IL 代码生成缓存
    /// </summary>
    private ILGenerationCache? _ilGenerationCache;

    /// <summary>
    /// 获取 IL 生成缓存（延迟初始化）
    /// </summary>
    public ILGenerationCache ILCache
    {
        get
        {
            _ilGenerationCache ??= new ILGenerationCache();
            return _ilGenerationCache;
        }
    }

    /// <summary>
    /// break语句的目标标签
    /// </summary>
    public Label? BreakLabel { get; set; }
    
    /// <summary>
    /// continue语句的目标标签
    /// </summary>
    public Label? ContinueLabel { get; set; }

    /// <summary>
    /// 标记是否在finally块中生成IL代码
    /// </summary>
    public bool IsInFinallyBlock { get; set; }

    /// <summary>
    /// 语言 finally 的完成状态上下文（T19）：CLR finally 处理器内不能直接 ret/leave
    /// 出处理器，语言 return/break/continue 改写完成标志并跳到 finally 体末尾，
    /// 由合法的 endfinally 与外层出口统一派发。
    /// </summary>
    public sealed class FinallyCompletionContext
    {
        /// <summary>return 完成标志（非 0 表示 finally 体内执行了 return）。</summary>
        public required LocalBuilder ReturnFlag { get; init; }

        /// <summary>循环控制完成标志：0 无、2 break、3 continue。</summary>
        public required LocalBuilder LoopKind { get; init; }

        /// <summary>finally 体内控制转移的结束标签。</summary>
        public required Label EndLabel { get; init; }

        /// <summary>进入 finally 体时的外层 break 目标；与之相等说明 break 要跳出处理器。</summary>
        public Label? OuterBreakTarget { get; init; }

        /// <summary>进入 finally 体时的外层 continue 目标。</summary>
        public Label? OuterContinueTarget { get; init; }
    }

    /// <summary>
    /// 当前正在生成的 CLR finally 处理器上下文栈（最内层在栈顶）。
    /// </summary>
    public Stack<FinallyCompletionContext> FinallyCompletionStack { get; } = new();

    /// <summary>
    /// finally 处理器内嵌套 try 构造的结束标签栈（最内层在栈顶）：
    /// 处理器里的 return/break/continue 若要离开内层 try，必须先 leave 到该构造的
    /// 结束标签，再由构造后的续传检查继续向 finally 末尾传递，不能直接跨区域 br。
    /// </summary>
    public Stack<Label> FinallyExitLabels { get; } = new();

    /// <summary>
    /// 当前是否正在生成受保护区域（try 块或 catch 块）内的代码。
    /// </summary>
    /// <remarks>
    /// 从 try/catch 内部跳出必须用 <c>leave</c> 而不是 <c>br</c>：
    /// <c>br</c> 不允许跨越受保护区域边界，会生成无法验证的 IL。
    /// </remarks>
    public bool IsInProtectedRegion { get; set; }

    /// <summary>
    /// 函数返回值的局部变量（用于defer支持）
    /// </summary>
    /// <remarks>
    /// 当函数使用defer时，return语句会将返回值存储到这个局部变量
    /// 而不是直接返回，以便在finally块中执行defer
    /// </remarks>
    public LocalBuilder? ReturnValueLocal { get; set; }

    /// <summary>
    /// 当前函数或方法声明的语言层返回类型注解（如 <c>int?</c>），
    /// 用于在 CLR 返回类型被擦除为 <c>object</c> 时保留运行期返回校验。
    /// </summary>
    public string? ReturnTypeAnnotation { get; set; }

    /// <summary>
    /// 函数结束标签（用于defer支持）
    /// </summary>
    /// <remarks>
    /// 当函数使用defer时，return语句会跳转到这个标签
    /// 而不是直接ret，以便在finally块中执行defer
    /// </remarks>
    public Label? ReturnLabel { get; set; }

    /// <summary>
    /// 本次调用的延迟动作栈局部变量（仅在函数体内出现 defer 时分配）。
    /// </summary>
    /// <remarks>
    /// 与解释模式一致：defer 属于函数作用域，注册发生在语句执行处（循环内每轮各注册一次），
    /// 执行发生在函数出口（含异常展开），按 LIFO 顺序。
    /// </remarks>
    public LocalBuilder? DeferredStackLocal { get; set; }

    /// <summary>
    /// 确保延迟动作栈局部变量已分配并在运行期完成初始化（幂等，可在分支/循环内重复发射）。
    /// </summary>
    public void EmitEnsureDeferredStack(ILGenerator ilGenerator)
    {
        DeferredStackLocal ??= ilGenerator.DeclareLocal(typeof(DeferredStack));

        var alreadyInitialized = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Ldloc, DeferredStackLocal);
        ilGenerator.Emit(OpCodes.Brtrue, alreadyInitialized);
        ilGenerator.Emit(OpCodes.Newobj, typeof(DeferredStack).GetConstructor(Type.EmptyTypes)!);
        ilGenerator.Emit(OpCodes.Stloc, DeferredStackLocal);
        ilGenerator.MarkLabel(alreadyInitialized);
    }

    /// <summary>
    /// 在函数出口（finally）执行全部 defer（按后进先出顺序）。
    /// </summary>
    /// <param name="ilGenerator">IL指令生成器</param>
    public void GenerateDeferIL(ILGenerator ilGenerator)
    {
        if (DeferredStackLocal is null)
        {
            return;
        }

        var noDefers = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Ldloc, DeferredStackLocal);
        ilGenerator.Emit(OpCodes.Brfalse, noDefers);
        ilGenerator.Emit(OpCodes.Ldloc, DeferredStackLocal);
        ilGenerator.Emit(OpCodes.Callvirt, typeof(DeferredStack).GetMethod(nameof(DeferredStack.RunAll))!);
        ilGenerator.MarkLabel(noDefers);
    }

    /// <summary>
    /// 是否启用严格类型检查
    /// </summary>
    /// <remarks>
    /// 当设置为 false (默认值) 时，编译器允许变量类型改变（动态类型行为）。
    /// 当设置为 true 时，编译器强制要求变量类型在整个生命周期内保持不变（静态类型行为）。
    /// </remarks>
    public bool StrictTypeChecking { get; set; } = false;

    /// <summary>
    /// 记录调试信息
    /// </summary>
    /// <param name="message">调试信息内容</param>
    /// <param name="position">源代码位置</param>
    public void LogDebug(string message, SourcePosition position)
    {
        Console.WriteLine($"[DEBUG] {FilePath}:{position.Line}:{position.Column} - {message}");
    }

    /// <summary>
    /// 报告编译错误
    /// </summary>
    /// <param name="message">错误信息</param>
    /// <param name="position">源代码位置</param>
    /// <exception cref="CompilerException">编译异常</exception>
    public void ReportError(string message, SourcePosition position)
    {
        // 构建详细的错误信息
        var errorBuilder = new StringBuilder();
        
        // 错误位置信息
        errorBuilder.AppendLine($"错误位置: {FilePath}:{position.Line}:{position.Column}");
        errorBuilder.AppendLine(new string('-', 60));
        
        // 错误详情
        errorBuilder.AppendLine($"错误信息: {message}");
        errorBuilder.AppendLine(new string('-', 60));
        
        // 通用 IL 模式提示
        errorBuilder.AppendLine("IL 模式下的类型检查规则：");
        errorBuilder.AppendLine("1. 所有函数必须显式声明返回类型");
        errorBuilder.AppendLine("2. 所有函数参数必须有类型注解或默认值");
        errorBuilder.AppendLine("3. 变量赋值必须保持类型一致");
        errorBuilder.AppendLine("4. 函数调用的参数类型必须与声明匹配");
        errorBuilder.AppendLine("5. 支持的类型：int, double, string, bool, char, void, list<T>, array<T>, dictionary<K,V>");
        errorBuilder.AppendLine(new string('-', 60));
        
        // 通用修复建议
        errorBuilder.AppendLine("通用修复建议：");
        errorBuilder.AppendLine("- 确保所有变量声明都有类型注解");
        errorBuilder.AppendLine("- 检查赋值语句的类型一致性");
        errorBuilder.AppendLine("- 验证函数调用的参数类型");
        errorBuilder.AppendLine("- 确保函数返回类型与return语句匹配");
        errorBuilder.AppendLine(new string('-', 60));
        
        var errorMessage = errorBuilder.ToString();
        throw new CompilerException(errorMessage, position);
    }

    /// <summary>
    /// 验证类型兼容性
    /// </summary>
    /// <param name="expected">预期类型</param>
    /// <param name="actual">实际类型</param>
    /// <param name="position">源代码位置</param>
    /// <returns>如果类型兼容返回true，否则报告错误</returns>
    public bool ValidateType(Type? expected, Type? actual, SourcePosition position)
    {
        if (expected is null || actual is null)
        {
            ReportError("类型无效: 预期类型或实际类型为null", position);
            return false;
        }

        // 类型完全匹配
        if (expected == actual)
            return true;

        // 如果不是严格类型检查模式，允许任何类型改变（动态类型行为）
        if (!StrictTypeChecking)
            return true;

        // 严格模式下进行详细的类型兼容性检查

        // 可赋值类型检查
        if (expected.IsAssignableFrom(actual))
            return true;

        // 基本类型转换检查
        if (IsBasicTypeConversionAllowed(expected, actual))
            return true;

        // 集合类型兼容性检查
        if (IsCollectionTypeCompatible(expected, actual))
            return true;

        ReportError($"类型不兼容: 预期 {expected.Name}, 实际 {actual.Name}", position);
        return false;
    }

    /// <summary>
    /// 检查基本类型转换是否允许
    /// </summary>
    /// <param name="expected">预期类型</param>
    /// <param name="actual">实际类型</param>
    /// <returns>如果基本类型转换允许返回true，否则返回false</returns>
    private bool IsBasicTypeConversionAllowed(Type expected, Type actual)
    {
        // 允许int到double的转换
        if (expected == typeof(double) && actual == typeof(int))
            return true;
        // 允许char到int的转换
        if (expected == typeof(int) && actual == typeof(char))
            return true;
        // 允许char到double的转换
        if (expected == typeof(double) && actual == typeof(char))
            return true;
        // 允许bool到其他类型的转换
        if (actual == typeof(bool) && (expected == typeof(int) || expected == typeof(double)))
            return true;
        return false;
    }

    /// <summary>
    /// 检查集合类型是否兼容
    /// </summary>
    /// <param name="expected">预期类型</param>
    /// <param name="actual">实际类型</param>
    /// <returns>如果集合类型兼容返回true，否则返回false</returns>
    private bool IsCollectionTypeCompatible(Type expected, Type actual)
    {
        // 检查是否为泛型集合
        if (!expected.IsGenericType || !actual.IsGenericType)
            return false;

        // 检查集合类型是否相同（如List<>和List<>）
        if (expected.GetGenericTypeDefinition() != actual.GetGenericTypeDefinition())
            return false;

        // 检查泛型参数是否兼容
        var expectedArgs = expected.GetGenericArguments();
        var actualArgs = actual.GetGenericArguments();

        if (expectedArgs.Length != actualArgs.Length)
            return false;

        // 检查每个泛型参数是否兼容
        for (int i = 0; i < expectedArgs.Length; i++)
        {
            if (expectedArgs[i] != actualArgs[i] && !expectedArgs[i].IsAssignableFrom(actualArgs[i]))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 验证变量是否有类型注解
    /// </summary>
    /// <param name="varName">变量名</param>
    /// <param name="position">源代码位置</param>
    /// <returns>如果变量有类型注解返回true，否则报告错误</returns>
    public bool ValidateVarHasTypeAnnotation(string varName, SourcePosition position)
    {
        if (!LocalVarTypes.ContainsKey(varName))
        {
            ReportError($"变量 '{varName}' 缺少类型注解（IL 模式要求所有变量必须显式声明类型）", position);
            return false;
        }
        return true;
    }

    /// <summary>
    /// 获取变量类型
    /// </summary>
    /// <param name="varName">变量名</param>
    /// <param name="position">源代码位置</param>
    /// <returns>变量类型，如果变量不存在则报告错误</returns>
    public Type GetVarType(string varName, SourcePosition position)
    {
        if (LocalVarTypes.TryGetValue(varName, out var type))
            return type;
        
        ReportError($"变量 '{varName}' 未声明或缺少类型注解", position);
        return typeof(object); // 不会执行到这里，因为前面已经抛出异常
    }

    /// <summary>
    /// 验证赋值类型兼容性
    /// </summary>
    /// <param name="varName">变量名</param>
    /// <param name="valueType">值类型</param>
    /// <param name="position">源代码位置</param>
    /// <returns>如果赋值类型兼容返回true，否则报告错误</returns>
    public bool ValidateAssignmentType(string varName, Type valueType, SourcePosition position)
    {
        var varType = GetVarType(varName, position);
        return ValidateType(varType, valueType, position);
    }

    /// <summary>
    /// 创建一个新的LocalManager实例，复制当前实例的FilePath和Interpreter属性
    /// </summary>
    /// <returns>新的LocalManager实例</returns>
    public LocalManager New()
    {
        return new LocalManager()
        {
            FilePath = FilePath,
            Interpreter = Interpreter,
            Globals = Globals,
            CompilationSession = CompilationSession,
            SessionModuleProvider = SessionModuleProvider
        };
    }

} 
