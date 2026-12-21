using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Error;
using Old8Lang.Execution;

namespace Old8Lang.AsyncGeneration;

/// <summary>
/// 异步状态机生成器
/// 负责为异步函数生成状态机代码
/// </summary>
public partial class AsyncStateMachineGenerator : IAsyncStateMachineGenerator
{
    private readonly ILGenerator IlGenerator;
    private readonly LocalManager LocalManager;
    private readonly BlockStatement BlockStatement;
    private readonly string _functionName;
    private readonly SourcePosition _functionPosition;

    // 状态机字段
    public FieldBuilder? StateField { get; private set; }
    public FieldBuilder? BuilderField { get; private set; }
    public FieldBuilder? YieldEmitterField { get; private set; }

    // defer 动作栈必须随状态机跨 await 保留；在首次注册时分配，退出函数时统一执行。
    private FieldBuilder? _deferredStackField;

    public FieldBuilder GetOrCreateDeferredStackField()
    {
        if (_deferredStackField is not null) return _deferredStackField;
        if (TypeBuilder is null) throw new InvalidOperationException("TypeBuilder not initialized");
        _deferredStackField = TypeBuilder.DefineField("<>defer__stack", typeof(DeferredStack), FieldAttributes.Public);
        return _deferredStackField;
    }

    /// <summary>在 MoveNext 中确保状态机 defer 栈已初始化，并把栈引用留在求值栈顶。</summary>
    public void EmitEnsureDeferredStack(ILGenerator il)
    {
        var field = GetOrCreateDeferredStackField();
        var stackLocal = il.DeclareLocal(typeof(DeferredStack));
        var ready = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Stloc, stackLocal);
        il.Emit(OpCodes.Ldloc, stackLocal);
        il.Emit(OpCodes.Brtrue, ready);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Newobj, typeof(DeferredStack).GetConstructor(Type.EmptyTypes)!);
        il.Emit(OpCodes.Stfld, field);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Stloc, stackLocal);
        il.MarkLabel(ready);
        il.Emit(OpCodes.Ldloc, stackLocal);
    }

    /// <summary>在任务最终完成/异常退出时按 LIFO 执行全部 defer；挂起退出不调用。</summary>
    public void EmitRunDefers(ILGenerator il)
    {
        if (_deferredStackField is null) return;
        var skip = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, _deferredStackField);
        il.Emit(OpCodes.Brfalse, skip);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, _deferredStackField);
        il.Emit(OpCodes.Callvirt, typeof(DeferredStack).GetMethod(nameof(DeferredStack.RunAll))!);
        il.MarkLabel(skip);
    }

    /// <summary>当前状态机是否为异步生成器（含 yield）。</summary>
    public bool IsAsyncGenerator { get; }
    
    // 每个 await 表达式对应一个专用的 awaiter 字段
    private readonly Dictionary<int, FieldBuilder> AwaiterFields = [];

    // 被嵌套闭包捕获的局部变量改用 object[1] 共享单元存储：
    // MoveNext 与闭包读写同一个单元，闭包写回在 await 前后都可见。
    private readonly HashSet<string> _captureCellNames;
    private readonly Dictionary<string, FieldBuilder> _captureCellFields = [];

    // 状态常量
    private const int StateNotStarted = -1;
    private const int StateCompleted = -2;

    // void 任务结果的表示边界哨兵（无返回值 async 的 await 结果为 void，而不是语言 null）
    private static readonly FieldInfo VoidLangValueInstanceField =
        typeof(VoidLangValue).GetField(nameof(VoidLangValue.Instance))!;

    // 变量提升字段映射
    public Dictionary<string, FieldBuilder> VariableFields { get; } = new Dictionary<string, FieldBuilder>();
    public TypeBuilder? TypeBuilder { get; set; }

    // match 分支绑定遮蔽同名提升变量期间，暂时让名字解析落到分支绑定槽位。
    private readonly Dictionary<string, int> _shadowedVariableNames = new(StringComparer.Ordinal);

    // catch 绑定别名：可见名 → 隐藏字段名栈，处理体与过滤器期间读写落到隐藏字段，外层字段保持不动。
    private readonly Dictionary<string, List<string>> _variableAliases = new(StringComparer.Ordinal);

    public bool HasVariableAlias(string name) =>
        _variableAliases.TryGetValue(name, out var aliases) && aliases.Count > 0;

    public void BeginVariableAlias(string name, string fieldName)
    {
        if (!_variableAliases.TryGetValue(name, out var aliases))
        {
            aliases = [];
            _variableAliases[name] = aliases;
        }

        aliases.Add(fieldName);
    }

    public void EndVariableAlias(string name)
    {
        if (!_variableAliases.TryGetValue(name, out var aliases)) return;
        aliases.RemoveAt(aliases.Count - 1);
        if (aliases.Count == 0)
        {
            _variableAliases.Remove(name);
        }
    }

    private bool TryGetAliasField(string name, out FieldBuilder field)
    {
        if (_variableAliases.TryGetValue(name, out var aliases) &&
            aliases.Count > 0 &&
            VariableFields.TryGetValue(aliases[^1], out var aliasField))
        {
            field = aliasField;
            return true;
        }

        field = null!;
        return false;
    }

    // 当前词法作用域里可见的提升字段名：块体内首次赋值的变量在块结束后必须不可见，
    // 与解释器/VM 的块作用域一致（字段本身保留，只是退出块后不再参与名字解析）。
    private readonly HashSet<string> _visibleVariableNames = new(StringComparer.Ordinal);

    /// <summary>快照当前可见的提升变量名。</summary>
    public HashSet<string> SnapshotVisibleVariables() => new(_visibleVariableNames, StringComparer.Ordinal);

    /// <summary>恢复到快照的可见集合，返回因退出块作用域而不可见的变量名。</summary>
    public IReadOnlyList<string> RestoreVisibleVariables(HashSet<string> snapshot)
    {
        List<string>? hidden = null;
        foreach (var name in VariableFields.Keys)
        {
            if (snapshot.Contains(name)) continue;
            // 编译器合成的 await 临时变量不属于用户块作用域：它们在分支块内赋值、
            // 在块外被 ?? / ?. 的短路展开读取，不能随块退出隐藏。
            if (name.StartsWith(AsyncExpressionAwaitLowerer.TempVariablePrefix, StringComparison.Ordinal)) continue;
            if (_visibleVariableNames.Remove(name))
            {
                (hidden ??= []).Add(name);
            }
        }

        return (IReadOnlyList<string>?)hidden ?? [];
    }

    /// <summary>分支绑定遮蔽窗口内，同名提升字段不得参与名字解析。</summary>
    public bool IsVariableShadowed(string name) =>
        _shadowedVariableNames.ContainsKey(name) || HasVariableAlias(name);

    public void BeginShadowVariables(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            _shadowedVariableNames.TryGetValue(name, out var depth);
            _shadowedVariableNames[name] = depth + 1;
        }
    }

    public void EndShadowVariables(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (!_shadowedVariableNames.TryGetValue(name, out var depth)) continue;
            if (depth <= 1) _shadowedVariableNames.Remove(name);
            else _shadowedVariableNames[name] = depth - 1;
        }
    }

    // 可能被 `del` 的变量：每个名称配一个 bool 有效性字段，跨挂起点保存「已删除」状态。
    private readonly HashSet<string> _deletionTracked = [];
    private readonly Dictionary<string, FieldBuilder> _deletionValidFields = [];
    private readonly Func<string, bool>? _mayBeDeleted;

    /// <summary>已登记删除跟踪的变量名（用于在状态机启动处初始化有效性字段）。</summary>
    public IEnumerable<string> DeletionTrackedNames => _deletionTracked;

    public FieldBuilder? GetDeletionValidField(string name) =>
        _deletionValidFields.TryGetValue(name, out var field) ? field : null;

    // 挂起点节点（AwaitExpression / AsyncForInStatement）到状态索引的映射
    private readonly Dictionary<object, int> AwaitStateMap = new(ReferenceEqualityComparer.Instance);
    
    // 状态索引到标签的映射
    private readonly Dictionary<int, Label> StateLabels = [];

    /// <summary>
    /// await 所在的受保护区域。
    /// </summary>
    /// <remarks>
    /// 恢复标签可能落在受保护区域内部，而 CLR 只允许从区域外部跳到区域的**首指令**。
    /// 因此每个含 await 的受保护区域（try 块、using 块）都需要自己的入口标签与派发链：
    /// 外层派发跳到内层区域入口，内层派发再跳到本区域的恢复标签。
    /// catch / finally / defer 等位置不会生成可恢复的 IL，区内的 await 直接报错。
    /// </remarks>
    private sealed class AwaitRegion
    {
        public List<int> DirectAwaitStates { get; } = [];
        public List<object> ChildRegions { get; } = [];
    }

    /// <summary>
    /// await 不允许出现的位置描述；null 表示允许。
    /// </summary>
    private static readonly object UnsupportedCatchFilter = "catch 过滤器";
    private static readonly object UnsupportedDefer = "defer 块";
    private static readonly object UnsupportedYield = "yield 表达式";

    private readonly AwaitRegion _rootRegion = new();
    private readonly Dictionary<object, AwaitRegion> _regions = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Label> _regionEntryLabels = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<object, Label> _regionPreEntryLabels = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TryStatement> _asyncCatchTryStatements = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<TryStatement> _asyncFinallyTryStatements = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<TryStatement, object> _finallyGuardRegionKeys = new(ReferenceEqualityComparer.Instance);
    private readonly Stack<(string ReasonFieldName, Label FinallyLabel)> _asyncFinallyStack = new();
    private readonly bool _analysisComplete;

    // 当前正在生成的 MoveNext ILGenerator
    private ILGenerator? MoveNextIl;
    
    // 返回标签（用于退出 try 块）
    private Label? _retLabel;

    // 完成标签：return 与隐式完成都先离开受保护区域，最后在这里统一 SetResult。
    private Label? _completeLabel;

    // return 的值存状态机字段：即使在异步 finally 中挂起再恢复，返回值也不会丢失。
    private FieldBuilder? _returnValueField;

    // 是否已经执行了 return 语句（避免重复的 leave 指令）
    private bool HasReturned { get; set; }

    /// <summary>
    /// 构造函数
    /// </summary>
    /// <param name="ilGenerator">IL生成器</param>
    /// <param name="localManager">局部变量管理器</param>
    /// <param name="blockStatement">异步函数体</param>
    public AsyncStateMachineGenerator(
        ILGenerator ilGenerator,
        LocalManager localManager,
        BlockStatement blockStatement,
        bool isAsyncGenerator = false,
        Func<string, bool>? mayBeDeleted = null,
        string? functionName = null,
        SourcePosition functionPosition = default)
    {
        IlGenerator = ilGenerator;
        LocalManager = localManager;
        IsAsyncGenerator = isAsyncGenerator;
        _mayBeDeleted = mayBeDeleted;
        _functionName = functionName ?? "anonymous async";
        _functionPosition = functionPosition;
        BlockStatement = new AsyncExpressionAwaitLowerer(isAsyncGenerator).LowerBlock(blockStatement);

        // 初始化：识别 await 位置，并按所在受保护区域分组
        AnalyzeStatement(BlockStatement, _rootRegion, unsupportedContext: null);
        _analysisComplete = true;

        // 预扫描嵌套闭包需要的本层绑定：这些变量必须从第一处读写起就走共享单元，
        // 否则闭包创建之后编译的读写与之前编译的读写会落到两份存储上。
        _captureCellNames = ComputeCaptureCellNames(BlockStatement);
    }

    /// <summary>
    /// 计算需要改为共享单元存储的本层变量：嵌套闭包引用或写回、且由本层声明/赋值的名字。
    /// </summary>
    private HashSet<string> ComputeCaptureCellNames(BlockStatement blockStatement)
    {
        var analyzer = new ClosureCaptureAnalyzer();
        analyzer.AnalyzeCaptures(blockStatement, [.. LocalManager.LocalVar.Keys]);

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in analyzer.NamesNeededByNestedClosures)
        {
            if (analyzer.AssignedVariables.Contains(name) ||
                LocalManager.LocalVar.ContainsKey(name) ||
                LocalManager.ArgumentIndices.ContainsKey(name))
            {
                names.Add(name);
            }
        }

        return names;
    }
}

