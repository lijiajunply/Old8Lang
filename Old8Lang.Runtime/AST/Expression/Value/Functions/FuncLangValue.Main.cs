using System.Reflection;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.Contracts;
using Old8Lang.TypeSystem;

// ReSharper disable CheckNamespace
namespace Old8Lang.AST.Expression.Value;

/// <summary>
/// 函数 ，作为一种变量存在
/// </summary>
public partial class FuncLangValue : ImportInfo
{
    public readonly LangId? Id;
    public readonly BlockStatement BlockStatement = new([]);

    public readonly List<LangId>? Ids;

    public readonly MethodInfo? Method;

    internal readonly FuncLangValue? _func;

    // 闭包环境：捕获的作用域，用于支持闭包变量访问
    internal VariateManager? CapturedScope { get; init; }

    /// <summary>
    /// 闭包被创建时所在的外层变量管理器（仅在 lambda 求值时记录）。
    /// </summary>
    /// <remarks>
    /// 如果外层帧在闭包调用时仍然存活，就直接在外层管理器上执行函数体，
    /// 这样闭包内对局部变量的赋值会写回外层（与具名嵌套函数一致）；
    /// 外层帧已退出时才退回到 <see cref="CapturedScope"/> 这份快照。
    /// </remarks>
    internal VariateManager? CapturedHomeManager { get; init; }

    /// <summary>
    /// 闭包创建时外层管理器的作用域令牌（用于判断外层帧是否仍然存活）。
    /// </summary>
    internal object[]? CapturedHomeTokens { get; init; }

    /// <summary>
    /// 闭包创建时所在的托管线程 ID。
    /// </summary>
    /// <remarks>
    /// 外层管理器不是线程安全的：如果闭包在另一个线程（如 spawn）上调用，
    /// 必须退回自己捕获的独立作用域快照，不能直接写回外层帧。
    /// </remarks>
    internal int CapturedHomeThreadId { get; init; }

    /// <summary>
    /// 共享捕获环境句柄：外层帧退出（或跨线程调用）时，闭包写回与同帧惰性推导式读取
    /// 使用同一组作用域字典，保证“函数返回后共享闭包写回”与惰性消费保持一致。
    /// </summary>
    internal FrameCaptureHandle? CapturedFrame { get; init; }

    /// <summary>
    /// 顶层具名函数的定义环境（仅解释器登记顶层函数时记录）。
    /// </summary>
    /// <remarks>
    /// 函数体按词法作用域执行：只从该环境的全局帧派生新作用域，调用者的局部帧不可见。
    /// 方法（以实例/静态分派调用）与闭包（<see cref="CapturedScope"/> 非空）不设置此属性。
    /// </remarks>
    internal VariateManager? DeclaringManager { get; init; }

    /// <summary>
    /// 获取捕获的作用域（用于装饰器等场景）
    /// </summary>
    internal VariateManager? GetCapturedScope() => CapturedScope;

    // 函数类型：区分普通方法和Lambda表达式
    internal bool IsLambda { get; init; }

    /// <summary>
    /// 函数形参中的 `_` 一律是弃元：不建立绑定、不可读取（具名函数与 Lambda 相同）。
    /// </summary>
    internal bool UsesDiscardLambdaParameters =>
        Ids is { Count: >= 1 } && Ids.Any(id => id.IdName == "_");

    /// <summary>
    /// 指定位置的参数是否为弃元参数。
    /// </summary>
    internal bool IsDiscardLambdaParameter(int index) =>
        UsesDiscardLambdaParameters && Ids![index].IdName == "_";

    /// <summary>
    /// 指定名称是否为弃元参数（生成器按名称绑定参数时使用）。
    /// </summary>
    internal bool IsDiscardLambdaParameterName(string name) =>
        UsesDiscardLambdaParameters && name == "_";

    /// <summary>
    /// 是否为匿名函数（lambda 或无名函数字面量），即需要作为「函数值」传递的函数。
    /// </summary>
    public bool IsLambdaExpression => IsLambda || Id is null;

    // 默认参数值缓存：缓存常量表达式的默认值，避免重复求值
    internal Dictionary<int, LangValueType>? CachedDefaultValues { get; set; }

    /// <summary>
    /// 泛型参数列表
    /// 例如: func map&lt;T, U>(...) 中的 [T, U]
    /// </summary>
    public readonly List<GenericParameter>? GenericParameters;

    /// <summary>
    /// 是否为泛型函数
    /// </summary>
    public bool IsGeneric => GenericParameters is { Count: > 0 };

    /// <summary>
    /// 当前实例的类型参数映射（用于泛型实例化）
    /// 例如: map&lt;int, string> 时为 {"T": int, "U": string}
    /// </summary>
    public Dictionary<string, ITypeInfo>? TypeArgumentMapping { get; set; }

    /// <summary>
    /// 形参/变量绑定写入的运行时函数签名（如 function&lt;int, int&gt;）。
    /// 绑定通过浅克隆闭包写入，避免同一闭包在不同泛型调用间互相污染。
    /// </summary>
    internal string? DeclaredFunctionType { get; init; }

    /// <summary>
    /// 返回带声明函数签名的闭包副本；捕获环境与函数体共享，不修改原闭包。
    /// </summary>
    internal FuncLangValue WithDeclaredFunctionType(string functionType)
    {
        if (string.IsNullOrWhiteSpace(functionType) ||
            string.Equals(DeclaredFunctionType, functionType.Trim(), StringComparison.Ordinal))
        {
            return this;
        }

        var cloned = new FuncLangValue(
            Id,
            Ids is null ? [] : new List<LangId>(Ids),
            BlockStatement,
            GenericParameters,
            Position,
            IsLambda)
        {
            DeclaredFunctionType = functionType.Trim(),
            TypeArgumentMapping = TypeArgumentMapping,
            CapturedScope = CapturedScope,
            CapturedHomeManager = CapturedHomeManager,
            CapturedHomeTokens = CapturedHomeTokens,
            CapturedHomeThreadId = CapturedHomeThreadId,
            CapturedFrame = CapturedFrame,
            DeclaringManager = DeclaringManager,
            StaticDeclaringClassName = StaticDeclaringClassName,
            CachedDefaultValues = CachedDefaultValues,
            DocComment = DocComment,
            Decorators = Decorators,
            IsDeclarationOnly = IsDeclarationOnly,
            Contract = Contract,
            OwnerContract = OwnerContract,
            ContractSyntax = ContractSyntax
        };
        cloned._decoratedFunc = _decoratedFunc;
        cloned._decoratorsApplied = _decoratorsApplied;
        return cloned;
    }

    /// <summary>
    /// 文档注释内容
    /// 存储通过 /// 语法编写的函数文档注释（结构化）
    /// </summary>
    public DocCommentInfo? DocComment { get; set; }

    /// <summary>
    /// 装饰器列表
    /// 存储应用于此函数的装饰器（从上到下的顺序）
    /// </summary>
    public List<FunctionDecorator>? Decorators { get; set; }

    /// <summary>
    /// 应用装饰器后的函数（延迟应用）
    /// 在函数第一次被调用时应用装饰器，并缓存结果
    /// </summary>
    internal FuncLangValue? _decoratedFunc;

    /// <summary>
    /// 装饰器是否已经应用
    /// </summary>
    internal bool _decoratorsApplied;

    /// <summary>
    /// 是否为接口中只有签名、没有实现体的方法声明（继承到实现类后不可调用）。
    /// </summary>
    public bool IsDeclarationOnly { get; init; }

    /// <summary>已绑定的函数规约（requires/ensures）；无规约时为 null。</summary>
    public BoundFunctionContract? Contract { get; set; }

    /// <summary>所属类的类型不变量契约（仅带不变量类的实例方法）。</summary>
    public BoundClassContract? OwnerContract { get; set; }

    /// <summary>声明来源语法节点，供延迟绑定与诊断位置使用。</summary>
    public FunctionSyntax? ContractSyntax { get; set; }

    /// <summary>
    /// 确保契约已绑定（用于直接编译 / 调用的兜底路径）。
    /// </summary>
    internal void EnsureContractsBound()
    {
        if (ContractSyntax is { } syntax && Contract is null && syntax.ContractClauses.Count > 0)
        {
            Contract = ContractBinder.GetOrBindFunction(syntax);
        }
    }

    /// <summary>
    /// 静态方法的声明类名（类体 <c>static func</c> 所在的类）。
    /// </summary>
    /// <remarks>
    /// 静态方法执行帧按「声明类 → 父类」注入静态成员，而不是按接收者/调用者类。
    /// 子类静态方法里裸名调用继承来的父类静态方法时，父类方法体因此能看到父类自己的
    /// 静态字段；<c>null</c> 表示非类静态方法。
    /// </remarks>
    public string? StaticDeclaringClassName { get; internal set; }

    public FuncLangValue(
        LangId? id,
        List<LangId> ids,
        BlockStatement blockStatement,
        List<GenericParameter>? genericParameters = null,
        SourcePosition position = default,
        bool isLambda = false) :
        base(position)
    {
        Id = id;
        Ids = ids;
        BlockStatement = blockStatement;
        GenericParameters = genericParameters;
        IsLambda = isLambda;
    }

    public FuncLangValue(string idName, MethodInfo methodInfo, FuncLangValue? func = null,
        SourcePosition position = default) : base(position)
    {
        Id = new LangId(idName);
        Method = methodInfo;
        _func = func;
        IsLambda = false; // 原生方法不是Lambda表达式
        GenericParameters = null; // 原生方法暂不支持泛型
    }

    /// <summary>
    /// 检查函数是否是生成器函数（包含yield语句）
    /// </summary>
}
