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
public class AsyncStateMachineGenerator : IAsyncStateMachineGenerator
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

    /// <summary>
    /// 递归扫描语句，登记 await 状态索引与所在区域。
    /// </summary>
    /// <summary>
    /// 递归扫描语句，登记 await 状态索引与所在区域。
    /// </summary>
    /// <param name="unsupportedContext">
    /// 非 null 表示当前位置不会生成可恢复的 IL（catch/finally/defer/yield），
    /// 其中出现 await 直接报编译错误。
    /// </param>
    private void AnalyzeStatement(OldStatement? statement, AwaitRegion region, object? unsupportedContext)
    {
        switch (statement)
        {
            case null:
                return;

            case BlockStatement block:
                for (int i = 0; i < block.Count; i++)
                {
                    AnalyzeStatement(block[i], region, unsupportedContext);
                }

                return;

            case SetStatement { Value: not null } setStmt:
                AnalyzeExpression(setStmt.Value, region, unsupportedContext);
                return;

            case FuncRunStatement { Expression: not null } funcRunStmt:
                AnalyzeExpression(funcRunStmt.Expression, region, unsupportedContext);
                return;

            case ReturnStatement returnStmt:
                if (returnStmt.Expression != null)
                {
                    AnalyzeExpression(returnStmt.Expression, region, unsupportedContext);
                }

                return;

            case ThrowStatement throwStmt:
                if (throwStmt.Expression is not null)
                {
                    AnalyzeExpression(throwStmt.Expression, region, unsupportedContext);
                }

                if (throwStmt.CauseExpression is not null)
                {
                    AnalyzeExpression(throwStmt.CauseExpression, region, unsupportedContext);
                }

                return;

            case YieldStatement yieldStmt:
                if (IsAsyncGenerator)
                {
                    AnalyzeExpression(yieldStmt.YieldExpression, region, unsupportedContext);
                    if (unsupportedContext is not null)
                    {
                        throw new CompilerException(
                            $"IL 模式暂不支持 {unsupportedContext} 中的 yield：该位置无法从 MoveNext 入口恢复",
                            yieldStmt.Position);
                    }

                    var yieldState = GetAwaitNodeStateIndex(yieldStmt);
                    if (!region.DirectAwaitStates.Contains(yieldState))
                    {
                        region.DirectAwaitStates.Add(yieldState);
                    }
                }
                else
                {
                    // 非异步生成器中的 yield 没有 IL 实现，其中的 await 也无从恢复。
                    AnalyzeExpression(yieldStmt.YieldExpression, region,
                        unsupportedContext ?? UnsupportedYield);
                }
                return;

            case DeferStatement deferStmt:
                // defer 只在同步函数体里生成 IL，异步状态机中不生成，其中的 await 无法恢复。
                AnalyzeStatement(deferStmt.Statement, region,
                    unsupportedContext ?? UnsupportedDefer);
                return;

            case IfStatement ifStmt:
                foreach (var child in ifStmt.Children)
                {
                    AnalyzeExpression(child.Condition, region, unsupportedContext);
                    AnalyzeStatement(child.Block, region, unsupportedContext);
                }

                if (ifStmt.ElseBlock != null)
                {
                    AnalyzeStatement(ifStmt.ElseBlock, region, unsupportedContext);
                }

                return;

            case WhileStatement whileStmt:
                AnalyzeExpression(whileStmt.Condition, region, unsupportedContext);
                AnalyzeStatement(whileStmt.Block, region, unsupportedContext);
                return;

            case ForStatement forStmt:
                if (forStmt.Init != null) AnalyzeStatement(forStmt.Init, region, unsupportedContext);
                if (forStmt.Condition != null) AnalyzeExpression(forStmt.Condition, region, unsupportedContext);
                if (forStmt.Operation != null) AnalyzeStatement(forStmt.Operation, region, unsupportedContext);
                AnalyzeStatement(forStmt.Block, region, unsupportedContext);
                return;

            case ForInStatement forInStmt:
                AnalyzeExpression(forInStmt.Expression, region, unsupportedContext);
                {
                    // 同步 for-in 的循环体在编译器里被包进 try/finally（释放枚举器），
                    // 体内 yield/await 都属于该受保护区域，恢复时经区域入口重新派发。
                    var forInRegion = GetOrCreateRegion(forInStmt);
                    region.ChildRegions.Add(forInStmt);
                    AnalyzeStatement(forInStmt.Body, forInRegion, unsupportedContext);
                }

                return;

            case AsyncForInStatement asyncForInStmt:
                AnalyzeExpression(asyncForInStmt.Expression, region, unsupportedContext);
                if (unsupportedContext is not null)
                {
                    throw new CompilerException(
                        $"IL 模式暂不支持 {unsupportedContext} 中的 async for-in：该位置无法从 MoveNext 入口恢复",
                        asyncForInStmt.Position);
                }

                {
                    // 循环体被包在 try/finally（释放枚举器）里，MoveNext 与体内 await 都属于该受保护区域。
                    var asyncForRegion = GetOrCreateRegion(asyncForInStmt);
                    region.ChildRegions.Add(asyncForInStmt);

                    var asyncForState = GetAwaitNodeStateIndex(asyncForInStmt);
                    if (!asyncForRegion.DirectAwaitStates.Contains(asyncForState))
                    {
                        asyncForRegion.DirectAwaitStates.Add(asyncForState);
                    }

                    AnalyzeStatement(asyncForInStmt.Body, asyncForRegion, unsupportedContext);
                    return;
                }

            case SwitchStatement switchStmt:
                AnalyzeExpression(switchStmt.SwitchExpression, region, unsupportedContext);
                foreach (var caseStmt in switchStmt.SwitchCaseList)
                {
                    AnalyzeExpression(caseStmt.Expression, region, unsupportedContext);
                    AnalyzeStatement(caseStmt.BlockStatement, region, unsupportedContext);
                }

                if (switchStmt.DefaultBlockStatement != null)
                {
                    AnalyzeStatement(switchStmt.DefaultBlockStatement, region, unsupportedContext);
                }

                return;

            case SelectStatement selectStmt:
                foreach (var selectCase in selectStmt.Cases)
                {
                    AnalyzeStatement(selectCase.BlockStatement, region, unsupportedContext);
                }

                if (selectStmt.DefaultCase != null)
                {
                    AnalyzeStatement(selectStmt.DefaultCase, region, unsupportedContext);
                }

                return;

            case UsingStatement usingStmt:
                {
                    // using 体被包在 try/finally（Dispose）里，同样是可恢复的受保护区域。
                    var usingRegion = GetOrCreateRegion(usingStmt);
                    region.ChildRegions.Add(usingStmt);
                    AnalyzeExpression(usingStmt.ResourceExpression, region, unsupportedContext);
                    AnalyzeStatement(usingStmt.BlockStatement, usingRegion, unsupportedContext);
                    return;
                }

            case TryStatement tryStmt:
                {
                    // else 的挂起点同样要求「catch 体搬移」布局：else 在 catch 分派之后、
                    // 异常块之外执行，不能再按同步结构把它留在受保护区域内。
                    var hasElseSuspend = tryStmt.ElseBlock is not null && ContainsSuspendPoint(tryStmt.ElseBlock);
                    var hasAsyncCatch = hasElseSuspend ||
                                        tryStmt.CatchClauses.Any(clause => ContainsSuspendPoint(clause.Filter) || ContainsSuspendPoint(clause.Body));
                    var hasAsyncFinally = tryStmt.FinallyBlock is not null &&
                                          (ContainsSuspendPoint(tryStmt.FinallyBlock) || hasAsyncCatch);

                    if (hasAsyncCatch) _asyncCatchTryStatements.Add(tryStmt);
                    if (hasAsyncFinally) _asyncFinallyTryStatements.Add(tryStmt);

                    if (!hasAsyncCatch && !hasAsyncFinally)
                    {
                        // 普通 try/catch/finally：catch/finally 不含挂起点，维持原 CLR 结构。
                        var tryRegion = GetOrCreateRegion(tryStmt);
                        region.ChildRegions.Add(tryStmt);
                        AnalyzeStatement(tryStmt.TryBlock, tryRegion, unsupportedContext);

                        foreach (var clause in tryStmt.CatchClauses)
                        {
                            AnalyzeExpression(clause.Filter, region, unsupportedContext ?? UnsupportedCatchFilter);
                            AnalyzeStatement(clause.Body, region, unsupportedContext);
                        }

                        if (tryStmt.ElseBlock != null)
                        {
                            AnalyzeStatement(tryStmt.ElseBlock, tryRegion, unsupportedContext);
                        }

                        if (tryStmt.FinallyBlock != null)
                        {
                            AnalyzeStatement(tryStmt.FinallyBlock, region, unsupportedContext);
                        }

                        return;
                    }

                    if (hasAsyncFinally)
                    {
                        // 异步 finally：外层 guard try 捕获异常并转交搬移到外部的 finally 体。
                        var guardKey = GetFinallyGuardRegionKey(tryStmt);
                        var guardRegion = GetOrCreateRegion(guardKey);
                        region.ChildRegions.Add(guardKey);

                        if (tryStmt.CatchClauses.Count == 0)
                        {
                            // 无 catch 块：try 体直接位于 guard try 内部。
                            AnalyzeStatement(tryStmt.TryBlock, guardRegion, unsupportedContext);
                        }
                        else
                        {
                            // 有 catch 块：内层 try 位于 guard try 内部。
                            var innerTryRegion = GetOrCreateRegion(tryStmt);
                            guardRegion.ChildRegions.Add(tryStmt);
                            AnalyzeStatement(tryStmt.TryBlock, innerTryRegion, unsupportedContext);

                            foreach (var clause in tryStmt.CatchClauses)
                            {
                                AnalyzeExpression(clause.Filter, guardRegion, unsupportedContext ?? UnsupportedCatchFilter);
                                // 异步 catch 体搬移到内层 EndExceptionBlock 之后、外层 guard try 之内。
                                AnalyzeStatement(clause.Body, guardRegion, unsupportedContext);
                            }

                            if (tryStmt.ElseBlock != null)
                            {
                                // else 位于内层 catch 之外、外层 guard try 之内，可含挂起点。
                                AnalyzeStatement(tryStmt.ElseBlock, guardRegion, unsupportedContext);
                            }
                        }

                        // 异步 finally 体搬移到外层 guard EndExceptionBlock 之后，归属外层 region。
                        if (tryStmt.FinallyBlock != null)
                        {
                            AnalyzeStatement(tryStmt.FinallyBlock, region, unsupportedContext);
                        }

                        return;
                    }

                    // 仅异步 catch（无 finally）：try 在内层受保护块，catch 体搬移到外层 region。
                    {
                        var tryRegion = GetOrCreateRegion(tryStmt);
                        region.ChildRegions.Add(tryStmt);
                        AnalyzeStatement(tryStmt.TryBlock, tryRegion, unsupportedContext);

                        foreach (var clause in tryStmt.CatchClauses)
                        {
                            AnalyzeExpression(clause.Filter, region, unsupportedContext ?? UnsupportedCatchFilter);
                            AnalyzeStatement(clause.Body, region, unsupportedContext);
                        }

                        if (tryStmt.ElseBlock != null)
                        {
                            AnalyzeStatement(tryStmt.ElseBlock, region, unsupportedContext);
                        }

                        return;
                    }
                }

            default:
                // 未显式识别的语句：按 AST 的子项兜底遍历，避免漏掉 await。
                for (int i = 0; i < statement.Count; i++)
                {
                    AnalyzeStatement(statement[i], region, unsupportedContext);
                }

                return;
        }
    }

    private AwaitRegion GetOrCreateRegion(object regionNode)
    {
        if (_regions.TryGetValue(regionNode, out var region)) return region;
        region = new AwaitRegion();
        _regions[regionNode] = region;
        return region;
    }

    /// <summary>
    /// 识别表达式中的 await，并登记到所在区域。
    /// </summary>
    /// <summary>
    /// 识别表达式中的 await，并登记到所在区域。
    /// </summary>
    /// <param name="pendingValues">
    /// 求值该表达式时求值栈上是否已经存在待用值。挂起用 <c>leave</c> 离开受保护区域，
    /// 要求求值栈为空；因此只有栈空位置的 await 才是合法的，其余位置直接报错，
    /// 避免生成损坏的表达式值或无效 IL。
    /// </param>
    private void AnalyzeExpression(LangExpression? expression, AwaitRegion region,
        object? unsupportedContext, bool pendingValues = false)
    {
        if (expression == null) return;

        // 直接检查是否为 await 表达式
        if (expression is AwaitExpression awaitExpr)
        {
            if (unsupportedContext is not null)
            {
                throw new CompilerException(
                    $"IL 模式暂不支持 {unsupportedContext} 中的 await：该位置无法从 MoveNext 入口恢复",
                    awaitExpr.Position);
            }

            if (pendingValues)
            {
                throw new CompilerException(
                    "IL 模式暂不支持表达式内部的 await（挂起时求值栈非空）：请先把 await 的结果赋给变量再参与运算",
                    awaitExpr.Position);
            }

            int stateIndex = GetStateIndex(awaitExpr);
            if (!region.DirectAwaitStates.Contains(stateIndex))
            {
                region.DirectAwaitStates.Add(stateIndex);
            }

            // awaitable 表达式本身在挂起前求值完成；外层若有待用值，会一直存在到挂起。
            AnalyzeExpression(awaitExpr.Expression, region, unsupportedContext, pendingValues: false);
            return;
        }

        // 惰性推导式中的 await 由 AsyncExpressionAwaitLowerer 在分析前提升到栈空位置
        // （临时变量赋值）。若此处仍遇到，说明所在位置无法从 MoveNext 入口恢复，
        // 给出明确错误而不是让代码生成阶段报「分析阶段未登记该节点」。
        if (expression is AST.Expression.Intermediates.LazyComprehension remainingLazy)
        {
            if (AsyncExpressionAwaitLowerer.ContainsAwait(remainingLazy))
            {
                throw new CompilerException(
                    "IL 模式暂不支持该位置的惰性推导式中的 await：请先把 await 结果赋给变量再创建惰性序列",
                    remainingLazy.Position);
            }

            return;
        }

        // 递归检查操作符表达式：左侧先求值，右侧求值时左侧结果已在栈上
        if (expression is Operation op)
        {
            if (op.Left is not null) AnalyzeExpression(op.Left, region, unsupportedContext, pendingValues);
            if (op.Right is not null) AnalyzeExpression(op.Right, region, unsupportedContext, pendingValues: true);
            return;
        }

        // 全局函数 / 方法调用：实参求值前通常会先构造实参数组或加载目标，栈上已有待用值
        if (expression is CallExpression { Arguments: not null } call)
        {
            foreach (var argument in call.Arguments)
            {
                AnalyzeExpression(argument, region, unsupportedContext, pendingValues: true);
            }

            if (call.NamedArguments is not null)
            {
                foreach (var namedArgument in call.NamedArguments)
                {
                    AnalyzeExpression(namedArgument.Value, region, unsupportedContext, pendingValues: true);
                }
            }

            return;
        }

        // 委托 / 函数值调用：被调用表达式先入栈，实参求值时已有待用值
        if (expression is FunctionCallExpression { Arguments: not null } funcCall)
        {
            AnalyzeExpression(funcCall.FunctionExpression, region, unsupportedContext, pendingValues);
            foreach (var param in funcCall.Arguments)
            {
                AnalyzeExpression(param, region, unsupportedContext, pendingValues: true);
            }

            if (funcCall.NamedArguments is not null)
            {
                foreach (var namedArgument in funcCall.NamedArguments)
                {
                    AnalyzeExpression(namedArgument.Value, region, unsupportedContext, pendingValues: true);
                }
            }

            return;
        }

        // 三元表达式：条件被分支指令消耗，两个分支沿用外层的栈状态
        if (expression is TernaryExpression ternary)
        {
            AnalyzeExpression(ternary.Condition, region, unsupportedContext, pendingValues);
            AnalyzeExpression(ternary.TrueExpression, region, unsupportedContext, pendingValues);
            AnalyzeExpression(ternary.FalseExpression, region, unsupportedContext, pendingValues);
            return;
        }

        // match 表达式：被匹配值与各分支结果之间可能留有中间值，按有待用值处理
        if (expression is AST.Expression.Intermediates.MatchExpression match)
        {
            AnalyzeExpression(match.MatchValue, region, unsupportedContext, pendingValues);
            foreach (var matchCase in match.Cases)
            {
                AnalyzeExpression(matchCase.Pattern, region, unsupportedContext, pendingValues: true);
                AnalyzeExpression(matchCase.GuardCondition, region, unsupportedContext, pendingValues: true);
                AnalyzeExpression(matchCase.ResultExpression, region, unsupportedContext, pendingValues: true);
            }

            return;
        }

        // 字符串模板：各插值片段依次拼接，除第一段外都有待用值
        if (expression is AST.Expression.Intermediates.StringTemplateValue template)
        {
            for (int i = 0; i < template.ExpressionList.Count; i++)
            {
                AnalyzeExpression(template.ExpressionList[i], region, unsupportedContext,
                    pendingValues: pendingValues || i > 0);
            }

            return;
        }

        if (expression is NestedIndexExpression nestedIndexSyntax)
        {
            AnalyzeExpression(nestedIndexSyntax.Target, region, unsupportedContext, pendingValues);
            AnalyzeExpression(nestedIndexSyntax.Index, region, unsupportedContext, pendingValues: true);
            return;
        }

        if (expression is NestedSliceExpression nestedSliceSyntax)
        {
            AnalyzeExpression(nestedSliceSyntax.Target, region, unsupportedContext, pendingValues);
            AnalyzeExpression(nestedSliceSyntax.Start, region, unsupportedContext, pendingValues: true);
            if (nestedSliceSyntax.End is not null)
                AnalyzeExpression(nestedSliceSyntax.End, region, unsupportedContext, pendingValues: true);
            if (nestedSliceSyntax.Step is not null)
                AnalyzeExpression(nestedSliceSyntax.Step, region, unsupportedContext, pendingValues: true);
            return;
        }

        if (expression is IndexExpression indexSyntax)
        {
            AnalyzeExpression(indexSyntax.Key, region, unsupportedContext, pendingValues);
            return;
        }

        if (expression is SliceExpression sliceSyntax)
        {
            if (sliceSyntax.Start is not null)
                AnalyzeExpression(sliceSyntax.Start, region, unsupportedContext, pendingValues);
            if (sliceSyntax.End is not null)
                AnalyzeExpression(sliceSyntax.End, region, unsupportedContext, pendingValues: true);
            if (sliceSyntax.Step is not null)
                AnalyzeExpression(sliceSyntax.Step, region, unsupportedContext, pendingValues: true);
            return;
        }

        if (expression is RangeLiteralExpression rangeSyntax)
        {
            if (rangeSyntax.Start is not null)
                AnalyzeExpression(rangeSyntax.Start, region, unsupportedContext, pendingValues);
            if (rangeSyntax.End is not null)
                AnalyzeExpression(rangeSyntax.End, region, unsupportedContext, pendingValues: true);
            if (rangeSyntax.Step is not null)
                AnalyzeExpression(rangeSyntax.Step, region, unsupportedContext, pendingValues: true);
            return;
        }

        if (expression is TupleLiteralExpression tupleSyntax)
        {
            for (int i = 0; i < tupleSyntax.Elements.Count; i++)
            {
                AnalyzeExpression(tupleSyntax.Elements[i], region, unsupportedContext,
                    pendingValues: pendingValues || i > 0);
            }

            return;
        }

        if (expression is DictionaryLiteralExpression dictionarySyntax)
        {
            for (int i = 0; i < dictionarySyntax.Entries.Count; i++)
            {
                var entry = dictionarySyntax.Entries[i];
                AnalyzeExpression(entry.Key, region, unsupportedContext, pendingValues || i > 0);
                AnalyzeExpression(entry.Value, region, unsupportedContext, pendingValues: true);
            }

            return;
        }

        if (expression is ListLiteralExpression listSyntax)
        {
            for (int i = 0; i < listSyntax.Elements.Count; i++)
            {
                AnalyzeExpression(listSyntax.Elements[i], region, unsupportedContext,
                    pendingValues: pendingValues || i > 0);
            }

            return;
        }

        if (expression is ArrayLiteralExpression arraySyntax)
        {
            for (int i = 0; i < arraySyntax.Elements.Count; i++)
            {
                AnalyzeExpression(arraySyntax.Elements[i], region, unsupportedContext,
                    pendingValues: pendingValues || i > 0);
            }

            return;
        }

        if (expression is SpreadElementExpression spreadSyntax)
        {
            AnalyzeExpression(spreadSyntax.Expression, region, unsupportedContext, pendingValues);
            return;
        }

        if (expression is AST.Expression.Value.ListLangValue { Values: not null } listVal)
        {
            for (int i = 0; i < listVal.Values.Count; i++)
            {
                AnalyzeExpression(listVal.Values[i], region, unsupportedContext,
                    pendingValues: pendingValues || i > 0);
            }

            return;
        }

        if (expression is AST.Expression.Value.ArrayLangValue { Values: not null } arrayVal)
        {
            for (int i = 0; i < arrayVal.Values.Count; i++)
            {
                AnalyzeExpression(arrayVal.Values[i], region, unsupportedContext,
                    pendingValues: pendingValues || i > 0);
            }

            return;
        }
    }

    /// <summary>
    /// 在区域入口发射状态派发链：命中某状态就跳到该状态对应的恢复标签或子区域入口。
    /// </summary>
    private void EmitRegionDispatch(ILGenerator il, AwaitRegion region)
    {
        // 子区域：跳到它的首指令（合法），由子区域自己的派发链继续定位。
        foreach (var childRegionNode in region.ChildRegions)
        {
            if (!_regions.TryGetValue(childRegionNode, out var childRegion)) continue;
            foreach (var stateIndex in CollectAwaitStates(childRegion))
            {
                EmitStateCheck(il, stateIndex, GetOrCreateRegionPreEntryLabel(childRegionNode));
            }
        }

        // 本区域直属的 await：直接跳到恢复标签（同一受保护区域内）。
        foreach (var stateIndex in region.DirectAwaitStates)
        {
            EmitStateCheck(il, stateIndex, GetStateLabel(stateIndex));
        }
    }

    private IEnumerable<int> CollectAwaitStates(AwaitRegion region)
    {
        foreach (var stateIndex in region.DirectAwaitStates) yield return stateIndex;

        foreach (var childRegionNode in region.ChildRegions)
        {
            if (!_regions.TryGetValue(childRegionNode, out var childRegion)) continue;
            foreach (var stateIndex in CollectAwaitStates(childRegion)) yield return stateIndex;
        }
    }

    private void EmitStateCheck(ILGenerator il, int stateIndex, Label target)
    {
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, StateField!);
        il.Emit(OpCodes.Ldc_I4, stateIndex);
        il.Emit(OpCodes.Beq, target);
    }

    private Label GetOrCreateRegionEntryLabel(object regionNode)
    {
        if (_regionEntryLabels.TryGetValue(regionNode, out var label)) return label;
        if (MoveNextIl == null) throw new InvalidOperationException("MoveNext ILGenerator not initialized");
        label = MoveNextIl.DefineLabel();
        _regionEntryLabels[regionNode] = label;
        return label;
    }

    private Label GetOrCreateRegionPreEntryLabel(object regionNode)
    {
        if (_regionPreEntryLabels.TryGetValue(regionNode, out var label)) return label;
        if (MoveNextIl == null) throw new InvalidOperationException("MoveNext ILGenerator not initialized");
        label = MoveNextIl.DefineLabel();
        _regionPreEntryLabels[regionNode] = label;
        return label;
    }

    /// <summary>
    /// 标记受保护区域在 <c>BeginExceptionBlock</c> 之前的落点。
    /// </summary>
    public void MarkProtectedRegionPreEntry(ILGenerator il, object regionNode)
    {
        il.MarkLabel(GetOrCreateRegionPreEntryLabel(regionNode));
        // 落点必须位于 try 之外且是可执行指令：没有这条 nop 时，
        // BeginExceptionBlock 不推进偏移，落点会和 try 首指令重合。
        il.Emit(OpCodes.Nop);
    }

    /// <summary>
    /// 进入受保护区域（try 块 / using 块）：标记区域首指令并发射该区域的派发链。
    /// </summary>
    public void EnterProtectedRegion(ILGenerator il, object regionNode)
    {
        il.MarkLabel(GetOrCreateRegionEntryLabel(regionNode));
        if (_regions.TryGetValue(regionNode, out var region))
        {
            EmitRegionDispatch(il, region);
        }
    }

    /// <summary>
    /// 生成异步状态机类
    /// </summary>
    public void GenerateStateMachine(TypeBuilder typeBuilder)
    {
        TypeBuilder = typeBuilder;

        // 首先添加接口实现
        typeBuilder.AddInterfaceImplementation(typeof(IAsyncStateMachine));

        GenerateStateMachineFields(typeBuilder);
        GenerateMoveNextMethod(typeBuilder);
        GenerateSetStateMachineMethod(typeBuilder);
    }

    /// <summary>
    /// 定义提升的变量（作为字段）
    /// </summary>
    public void DefineVariable(string name, Type type)
    {
        if (HasVariableAlias(name))
        {
            return;
        }

        if (VariableFields.ContainsKey(name))
        {
            // 同名变量在块结束后再次声明：字段沿用第一次的类型，但重新进入当前作用域。
            _visibleVariableNames.Add(name);
            return;
        }
        if (TypeBuilder == null) throw new InvalidOperationException("TypeBuilder not initialized");
        
        var field = TypeBuilder.DefineField(name, type, FieldAttributes.Public);
        VariableFields[name] = field;
        _visibleVariableNames.Add(name);

        if (_captureCellNames.Contains(name))
        {
            GetOrCreateCaptureCellField(name);
        }

        if (_mayBeDeleted?.Invoke(name) == true)
        {
            TrackDeletion(name);
        }
    }

    /// <summary>
    /// 当前变量是否改用 <c>object[1]</c> 共享单元存储（被嵌套闭包捕获）。
    /// </summary>
    public bool IsCaptureCellVariable(string name) => _captureCellFields.ContainsKey(name);

    /// <summary>
    /// 取得或创建变量的共享单元字段（<c>object[1]</c>）。
    /// </summary>
    public FieldBuilder GetOrCreateCaptureCellField(string name)
    {
        if (_captureCellFields.TryGetValue(name, out var existing))
        {
            return existing;
        }

        if (TypeBuilder is null)
        {
            throw new InvalidOperationException("TypeBuilder not initialized");
        }

        var field = TypeBuilder.DefineField($"<>c__cell_{name}", typeof(object[]), FieldAttributes.Public);
        _captureCellFields[name] = field;
        return field;
    }

    /// <summary>
    /// 保证共享单元字段已分配：首次使用时从提升字段复制当前默认值/形参值。
    /// </summary>
    public void EmitEnsureCaptureCellInitialized(ILGenerator il, string name)
    {
        if (_captureCellFields.ContainsKey(name) && VariableFields.TryGetValue(name, out var valueField))
        {
            EmitEnsureCaptureCellInitialized(il, name, valueField);
        }
    }

    private void EmitEnsureCaptureCellInitialized(ILGenerator il, string name, FieldBuilder valueField)
    {
        var cellField = _captureCellFields[name];
        var done = il.DefineLabel();

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, cellField);
        il.Emit(OpCodes.Brtrue, done);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Newarr, typeof(object));
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, valueField);
        EmitBoxOrCastObject(il, valueField.FieldType);
        il.Emit(OpCodes.Stelem_Ref);
        il.Emit(OpCodes.Stfld, cellField);

        il.MarkLabel(done);
    }

    /// <summary>
    /// 所有已提升变量的名称与逻辑类型（用于把整个词法作用域打包进闭包）。
    /// </summary>
    public IEnumerable<(string Name, Type Type)> GetHoistedVariables()
    {
        foreach (var (name, field) in VariableFields)
        {
            yield return (name, field.FieldType);
        }
    }

    /// <summary>
    /// 为可能被 `del` 的变量登记有效性字段。
    /// </summary>
    private void TrackDeletion(string name)
    {
        if (!_deletionTracked.Add(name)) return;
        if (TypeBuilder == null) throw new InvalidOperationException("TypeBuilder not initialized");
        _deletionValidFields[name] = TypeBuilder.DefineField(
            $"<>d__valid_{name}", typeof(bool), FieldAttributes.Public);
    }

    public bool IsDeletionTracked(string name) =>
        !HasVariableAlias(name) && _deletionTracked.Contains(name);

    public void EmitCheckDeletionValid(ILGenerator il, string name)
    {
        if (HasVariableAlias(name)) return;
        if (!_deletionValidFields.TryGetValue(name, out var field)) return;

        var validLabel = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        il.Emit(OpCodes.Brtrue, validLabel);
        Old8Lang.Compiler.DeletedBindingRuntime.EmitThrowDeleted(il, name);
        il.MarkLabel(validLabel);
    }

    public void EmitMarkDeletionValid(ILGenerator il, string name)
    {
        if (HasVariableAlias(name)) return;
        if (!_deletionValidFields.TryGetValue(name, out var field)) return;

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Stfld, field);
    }

    public void EmitDeleteVariable(ILGenerator il, string name)
    {
        if (TryGetAliasField(name, out var aliasField))
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Stfld, aliasField);
            return;
        }

        if (!_deletionValidFields.TryGetValue(name, out var validField)) return;
        if (!VariableFields.TryGetValue(name, out var valueField)) return;

        il.Emit(OpCodes.Ldarg_0);
        if (valueField.FieldType.IsValueType)
        {
            il.Emit(OpCodes.Ldflda, valueField);
            il.Emit(OpCodes.Initobj, valueField.FieldType);
        }
        else
        {
            il.Emit(OpCodes.Ldnull);
            il.Emit(OpCodes.Stfld, valueField);
        }

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Stfld, validField);
    }

    /// <summary>
    /// 加载变量（从字段）
    /// </summary>
    public void LoadVariable(ILGenerator il, string name)
    {
        if (TryLoadVariable(il, name)) return;
        throw new Exception($"Variable '{name}' not found in async state machine fields");
    }

    /// <summary>
    /// 尝试从状态机字段加载变量；未提升时返回 false，不发射任何指令。
    /// </summary>
    public bool TryLoadVariable(ILGenerator il, string name)
    {
        if (TryGetAliasField(name, out var aliasField))
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, aliasField);
            EmitUnboxOrCast(il, aliasField.FieldType);
            return true;
        }

        if (IsVariableShadowed(name)) return false;
        if (!_visibleVariableNames.Contains(name)) return false;
        if (!VariableFields.TryGetValue(name, out var field)) return false;

        if (_captureCellFields.TryGetValue(name, out var cellField))
        {
            EmitEnsureCaptureCellInitialized(il, name, field);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, cellField);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelem_Ref);
            EmitUnboxOrCast(il, field.FieldType);
            return true;
        }

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        return true;
    }

    private static void EmitUnboxOrCast(ILGenerator il, Type type)
    {
        if (type.IsValueType)
        {
            il.Emit(OpCodes.Unbox_Any, type);
        }
        else if (type != typeof(object))
        {
            il.Emit(OpCodes.Castclass, type);
        }
    }

    /// <summary>
    /// 捕获快照读取：已删除的绑定压入删除标记而不是抛错，否则删除后
    /// 创建不引用该绑定的闭包也会失败；闭包体内真正读取时仍由守卫抛错。
    /// 恒压入 <see cref="object"/>；未提升为字段时返回 false 且不发射指令。
    /// </summary>
    public bool TryLoadVariableSnapshotObject(ILGenerator il, string name)
    {
        if (TryGetAliasField(name, out var aliasField))
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, aliasField);
            EmitBoxOrCastObject(il, aliasField.FieldType);
            return true;
        }

        if (IsVariableShadowed(name)) return false;
        if (!_visibleVariableNames.Contains(name)) return false;
        if (!VariableFields.TryGetValue(name, out var field)) return false;

        if (_captureCellFields.TryGetValue(name, out var cellField))
        {
            EmitEnsureCaptureCellInitialized(il, name, field);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, cellField);
            il.Emit(OpCodes.Ldc_I4_0);
            il.Emit(OpCodes.Ldelem_Ref);
            return true;
        }

        if (!_deletionValidFields.TryGetValue(name, out var validField))
        {
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldfld, field);
            EmitBoxOrCastObject(il, field.FieldType);
            return true;
        }

        var loadValue = il.DefineLabel();
        var done = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, validField);
        il.Emit(OpCodes.Brtrue, loadValue);
        Old8Lang.Compiler.DeletedBindingRuntime.EmitLoadSentinel(il);
        il.Emit(OpCodes.Castclass, typeof(object));
        il.Emit(OpCodes.Br, done);
        il.MarkLabel(loadValue);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, field);
        EmitBoxOrCastObject(il, field.FieldType);
        il.MarkLabel(done);
        return true;
    }

    private static void EmitBoxOrCastObject(ILGenerator il, Type type)
    {
        if (type.IsValueType)
        {
            il.Emit(OpCodes.Box, type);
        }
        else if (type != typeof(object))
        {
            il.Emit(OpCodes.Castclass, typeof(object));
        }
    }

    public Type? GetVariableType(string name)
    {
        if (TryGetAliasField(name, out var aliasField))
        {
            return aliasField.FieldType;
        }

        return _visibleVariableNames.Contains(name) && VariableFields.TryGetValue(name, out var field)
            ? field.FieldType
            : null;
    }

    /// <summary>
    /// 存储变量（到字段）
    /// </summary>
    public void StoreVariable(ILGenerator il, string name)
    {
        if (TryGetAliasField(name, out var aliasField))
        {
            var aliasTemp = il.DeclareLocal(aliasField.FieldType);
            il.Emit(OpCodes.Stloc, aliasTemp);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc, aliasTemp);
            il.Emit(OpCodes.Stfld, aliasField);
            return;
        }

        if (_visibleVariableNames.Contains(name) && VariableFields.TryGetValue(name, out var field))
        {
            if (_captureCellFields.TryGetValue(name, out var cellField))
            {
                // 闭包与 MoveNext 共享同一单元：写入单元前先装箱为 object。
                var boxedValue = il.DeclareLocal(typeof(object));
                EmitBoxOrCastObject(il, field.FieldType);
                il.Emit(OpCodes.Stloc, boxedValue);
                EmitEnsureCaptureCellInitialized(il, name, field);
                il.Emit(OpCodes.Ldarg_0);
                il.Emit(OpCodes.Ldfld, cellField);
                il.Emit(OpCodes.Ldc_I4_0);
                il.Emit(OpCodes.Ldloc, boxedValue);
                il.Emit(OpCodes.Stelem_Ref);
                return;
            }

            var tempLocal = il.DeclareLocal(field.FieldType);
            il.Emit(OpCodes.Stloc, tempLocal);
            il.Emit(OpCodes.Ldarg_0);
            il.Emit(OpCodes.Ldloc, tempLocal);
            il.Emit(OpCodes.Stfld, field);
        }
        else
        {
            throw new Exception($"Variable '{name}' not found in async state machine fields");
        }
    }

    /// <summary>
    /// 生成状态机字段
    /// </summary>
    private void GenerateStateMachineFields(TypeBuilder typeBuilder)
    {
        StateField = typeBuilder.DefineField("<>1__state", typeof(int), FieldAttributes.Public);
        BuilderField = typeBuilder.DefineField("<>t__builder", typeof(AsyncTaskMethodBuilder<object>), FieldAttributes.Public);
        _returnValueField = typeBuilder.DefineField("<>r__returnValue", typeof(object), FieldAttributes.Public);
        if (IsAsyncGenerator)
        {
            YieldEmitterField = typeBuilder.DefineField("<>y__emitter", typeof(IlAsyncYieldEmitter), FieldAttributes.Public);
        }
    }

    public bool RequiresAsyncCatch(TryStatement tryStmt) => _asyncCatchTryStatements.Contains(tryStmt);

    public bool RequiresAsyncFinally(TryStatement tryStmt) => _asyncFinallyTryStatements.Contains(tryStmt);

    public object GetFinallyGuardRegionKey(TryStatement tryStmt)
    {
        if (_finallyGuardRegionKeys.TryGetValue(tryStmt, out var key)) return key;
        key = new object();
        _finallyGuardRegionKeys[tryStmt] = key;
        return key;
    }

    public void PushAsyncFinallyScope(string reasonFieldName, Label finallyLabel)
    {
        _asyncFinallyStack.Push((reasonFieldName, finallyLabel));
    }

    public void PopAsyncFinallyScope()
    {
        if (_asyncFinallyStack.Count > 0)
        {
            _asyncFinallyStack.Pop();
        }
    }

    public void EmitAsyncFinallyReturnContinuation(ILGenerator il)
    {
        if (_asyncFinallyStack.Count > 0)
        {
            var (outerReasonFieldName, outerFinallyLabel) = _asyncFinallyStack.Peek();
            il.Emit(OpCodes.Ldc_I4_2);
            StoreVariable(il, outerReasonFieldName);
            il.Emit(OpCodes.Leave, outerFinallyLabel);
            return;
        }

        il.Emit(OpCodes.Leave, _completeLabel!.Value);
    }

    private bool ContainsSuspendPoint(OldStatement? statement)
    {
        switch (statement)
        {
            case null:
            case FuncInit:
            case AsyncFuncInit:
            case ClassInit:
                return false;
            case AsyncForInStatement:
                return true;
            case BlockStatement block:
                for (var i = 0; i < block.Count; i++)
                {
                    if (ContainsSuspendPoint(block[i])) return true;
                }
                return false;
            case SetStatement setStmt:
                return ContainsSuspendPoint(setStmt.Value);
            case FuncRunStatement funcRunStmt:
                return ContainsSuspendPoint(funcRunStmt.Expression);
            case ReturnStatement returnStmt:
                return ContainsSuspendPoint(returnStmt.Expression);
            case ThrowStatement throwStmt:
                return (throwStmt.Expression is not null && ContainsSuspendPoint(throwStmt.Expression)) ||
                       (throwStmt.CauseExpression is not null && ContainsSuspendPoint(throwStmt.CauseExpression));
            case YieldStatement yieldStmt:
                return IsAsyncGenerator || ContainsSuspendPoint(yieldStmt.YieldExpression);
            case DeferStatement deferStmt:
                return ContainsSuspendPoint(deferStmt.Statement);
            case IfStatement ifStmt:
                foreach (var child in ifStmt.Children)
                {
                    if (ContainsSuspendPoint(child.Condition) || ContainsSuspendPoint(child.Block)) return true;
                }
                return ContainsSuspendPoint(ifStmt.ElseBlock);
            case WhileStatement whileStmt:
                return ContainsSuspendPoint(whileStmt.Condition) || ContainsSuspendPoint(whileStmt.Block);
            case ForStatement forStmt:
                return ContainsSuspendPoint(forStmt.Init) ||
                       ContainsSuspendPoint(forStmt.Condition) ||
                       ContainsSuspendPoint(forStmt.Operation) ||
                       ContainsSuspendPoint(forStmt.Block);
            case ForInStatement forInStmt:
                return ContainsSuspendPoint(forInStmt.Expression) || ContainsSuspendPoint(forInStmt.Body);
            case SwitchStatement switchStmt:
                if (ContainsSuspendPoint(switchStmt.SwitchExpression)) return true;
                foreach (var c in switchStmt.SwitchCaseList)
                {
                    if (ContainsSuspendPoint(c.Expression) || ContainsSuspendPoint(c.BlockStatement)) return true;
                }
                return ContainsSuspendPoint(switchStmt.DefaultBlockStatement);
            case SelectStatement selectStmt:
                foreach (var c in selectStmt.Cases)
                {
                    if (ContainsSuspendPoint(c.BlockStatement)) return true;
                }
                return ContainsSuspendPoint(selectStmt.DefaultCase);
            case UsingStatement usingStmt:
                return ContainsSuspendPoint(usingStmt.ResourceExpression) || ContainsSuspendPoint(usingStmt.BlockStatement);
            case TryStatement tryStmt:
                if (ContainsSuspendPoint(tryStmt.TryBlock)) return true;
                foreach (var clause in tryStmt.CatchClauses)
                {
                    if (ContainsSuspendPoint(clause.Filter) || ContainsSuspendPoint(clause.Body)) return true;
                }
                return ContainsSuspendPoint(tryStmt.ElseBlock) || ContainsSuspendPoint(tryStmt.FinallyBlock);
            default:
                for (var i = 0; i < statement.Count; i++)
                {
                    if (ContainsSuspendPoint(statement[i])) return true;
                }
                return false;
        }
    }

    private static bool ContainsSuspendPoint(LangExpression? expression)
    {
        switch (expression)
        {
            case null:
                return false;
            case AwaitExpression:
                return true;
            case Operation op:
                return ContainsSuspendPoint(op.Left) || ContainsSuspendPoint(op.Right);
            case CallExpression call:
                return (call.Arguments?.Any(ContainsSuspendPoint) ?? false) ||
                       (call.NamedArguments?.Any(a => ContainsSuspendPoint(a.Value)) ?? false);
            case FunctionCallExpression funcCall:
                return ContainsSuspendPoint(funcCall.FunctionExpression) ||
                       (funcCall.Arguments?.Any(ContainsSuspendPoint) ?? false) ||
                       (funcCall.NamedArguments?.Any(a => ContainsSuspendPoint(a.Value)) ?? false);
            case TernaryExpression ternary:
                return ContainsSuspendPoint(ternary.Condition) ||
                       ContainsSuspendPoint(ternary.TrueExpression) ||
                       ContainsSuspendPoint(ternary.FalseExpression);
            case AST.Expression.Intermediates.MatchExpression match:
                return ContainsSuspendPoint(match.MatchValue) ||
                       match.Cases.Any(c => ContainsSuspendPoint(c.Pattern) ||
                                            ContainsSuspendPoint(c.GuardCondition) ||
                                            ContainsSuspendPoint(c.ResultExpression));
            case AST.Expression.Intermediates.StringTemplateValue template:
                return template.ExpressionList.Any(ContainsSuspendPoint);
            case NestedIndexExpression nestedIndex:
                return ContainsSuspendPoint(nestedIndex.Target) || ContainsSuspendPoint(nestedIndex.Index);
            case NestedSliceExpression nestedSlice:
                return ContainsSuspendPoint(nestedSlice.Target) ||
                       ContainsSuspendPoint(nestedSlice.Start) ||
                       ContainsSuspendPoint(nestedSlice.End) ||
                       ContainsSuspendPoint(nestedSlice.Step);
            case IndexExpression indexExpr:
                return ContainsSuspendPoint(indexExpr.Key);
            case SliceExpression sliceExpr:
                return ContainsSuspendPoint(sliceExpr.Start) ||
                       ContainsSuspendPoint(sliceExpr.End) ||
                       ContainsSuspendPoint(sliceExpr.Step);
            case RangeLiteralExpression rangeExpr:
                return ContainsSuspendPoint(rangeExpr.Start) || ContainsSuspendPoint(rangeExpr.End) ||
                       ContainsSuspendPoint(rangeExpr.Step);
            case TupleLiteralExpression tupleExpr:
                return tupleExpr.Elements.Any(ContainsSuspendPoint);
            case DictionaryLiteralExpression dictExpr:
                return dictExpr.Entries.Any(e => ContainsSuspendPoint(e.Key) || ContainsSuspendPoint(e.Value));
            case ListLiteralExpression listExpr:
                return listExpr.Elements.Any(ContainsSuspendPoint);
            case ArrayLiteralExpression arrayExpr:
                return arrayExpr.Elements.Any(ContainsSuspendPoint);
            case AST.Expression.Value.ListLangValue { Values: not null } listVal:
                return listVal.Values.Any(ContainsSuspendPoint);
            case AST.Expression.Value.ArrayLangValue { Values: not null } arrayVal:
                return arrayVal.Values.Any(ContainsSuspendPoint);
            default:
                return false;
        }
    }

    public void EmitYield(ILGenerator il, YieldStatement yieldStmt, Type valueType)
    {
        if (YieldEmitterField is null)
        {
            throw new InvalidOperationException("当前异步状态机不是异步生成器，无法发射 yield");
        }

        var stateIndex = GetAwaitNodeStateIndex(yieldStmt);

        var tempValue = il.DeclareLocal(typeof(object));
        if (valueType == typeof(void))
        {
            il.Emit(OpCodes.Ldnull);
        }
        else if (valueType.IsValueType)
        {
            il.Emit(OpCodes.Box, valueType);
        }
        il.Emit(OpCodes.Stloc, tempValue);

        // 调用非阻塞 YieldAsync 获取恢复任务，并直接纳入异步状态机挂起/恢复协议。
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, YieldEmitterField);
        il.Emit(OpCodes.Ldloc, tempValue);
        il.Emit(OpCodes.Callvirt, typeof(IlAsyncYieldEmitter).GetMethod(nameof(IlAsyncYieldEmitter.YieldAsync))!);

        var awaiterType = typeof(TaskAwaiter);
        var awaiterLocal = il.DeclareLocal(awaiterType);
        il.Emit(OpCodes.Callvirt, typeof(Task).GetMethod(nameof(Task.GetAwaiter))!);
        il.Emit(OpCodes.Stloc, awaiterLocal);

        var completedLabel = il.DefineLabel();
        il.Emit(OpCodes.Ldloca, awaiterLocal);
        il.Emit(OpCodes.Call, awaiterType.GetProperty(nameof(TaskAwaiter.IsCompleted))!.GetGetMethod()!);
        il.Emit(OpCodes.Brtrue, completedLabel);

        EmitAwaitYield(il, stateIndex, awaiterLocal);
        EmitAwaitResume(il, stateIndex, awaiterLocal);

        il.MarkLabel(completedLabel);
        il.Emit(OpCodes.Ldloca, awaiterLocal);
        il.Emit(OpCodes.Call, awaiterType.GetMethod(nameof(TaskAwaiter.GetResult))!);
    }
    
    /// <summary>
    /// 获取或创建 awaiter 字段
    /// </summary>
    private FieldBuilder GetOrCreateAwaiterField(int stateIndex, Type awaiterType)
    {
        if (TypeBuilder == null) throw new InvalidOperationException("TypeBuilder not initialized");
        
        if (AwaiterFields.TryGetValue(stateIndex, out var field))
        {
            return field;
        }
        
        // 创建新的 awaiter 字段
        field = TypeBuilder.DefineField($"<>u__{stateIndex}", awaiterType, FieldAttributes.Public);
        AwaiterFields[stateIndex] = field;
        return field;
    }

    /// <summary>
    /// 生成MoveNext方法
    /// </summary>
    private void GenerateMoveNextMethod(TypeBuilder typeBuilder)
    {
        var moveNextMethod = typeBuilder.DefineMethod(
            "MoveNext",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.Virtual | MethodAttributes.Final,
            null,
            Type.EmptyTypes);
            
        typeBuilder.AddInterfaceImplementation(typeof(IAsyncStateMachine));
        typeBuilder.DefineMethodOverride(moveNextMethod, typeof(IAsyncStateMachine).GetMethod("MoveNext")!);

        var il = moveNextMethod.GetILGenerator(64 * 1024);
        MoveNextIl = il;
        
        // 定义返回标签
        _retLabel = il.DefineLabel();
        _completeLabel = il.DefineLabel();

        var exceptionLocal = il.DeclareLocal(typeof(Exception));
        var frameActiveLocal = il.DeclareLocal(typeof(bool));
        il.BeginExceptionBlock();

        // 首次进入（状态 -1）登记调用帧；挂起恢复时 ExecutionContext 已带该帧，不再重复入栈。
        // 每次 MoveNext 退出（完成、挂起或异常）在 finally 中出栈一次。
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, StateField!);
        il.Emit(OpCodes.Ldc_I4, StateCompleted);
        il.Emit(OpCodes.Ceq);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Ceq);
        il.Emit(OpCodes.Stloc, frameActiveLocal);

        var skipPushLabel = il.DefineLabel();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, StateField!);
        il.Emit(OpCodes.Ldc_I4_M1);
        il.Emit(OpCodes.Bne_Un, skipPushLabel);
        il.Emit(OpCodes.Ldstr, _functionName);
        il.Emit(OpCodes.Ldc_I4, _functionPosition.Line);
        il.Emit(OpCodes.Ldc_I4, _functionPosition.Column);
        il.Emit(OpCodes.Ldstr, _functionPosition.FileName ?? string.Empty);
        il.Emit(OpCodes.Call, typeof(Old8Lang.Error.Enhanced.LangErrorRuntime)
            .GetMethod(nameof(Old8Lang.Error.Enhanced.LangErrorRuntime.PushAsyncFrame))!);
        il.MarkLabel(skipPushLabel);

        il.BeginExceptionBlock();

        // --- 生成函数体 ---
        // 状态派发放在外层 try 区域内部：直接跳到方法体里的恢复标签，
        // 若恢复标签在用户 try 里则先跳到该 try 的首指令，由其入口派发链接手。
        // 这样任何分支都不会从 try 外部跳进区域中间（JIT 会判为无效 IL）。
        EmitRegionDispatch(il, _rootRegion);

        LocalManager.AsyncStateMachineGenerator = this;
        ExecutionModeDispatcher.GenerateIl(BlockStatement, il, LocalManager);
        
        // --- 完成处理 ---
        // 兜底：若控制流顺序到达函数体末尾（例如条件分支未 return），按返回 null 正常结束。
        EmitReturnInternal(il);

        il.BeginFinallyBlock();
        var skipPopLabel = il.DefineLabel();
        il.Emit(OpCodes.Ldloc, frameActiveLocal);
        il.Emit(OpCodes.Brfalse, skipPopLabel);
        il.Emit(OpCodes.Call, typeof(Old8Lang.Error.Enhanced.LangErrorRuntime)
            .GetMethod(nameof(Old8Lang.Error.Enhanced.LangErrorRuntime.PopAsyncFrame))!);
        il.MarkLabel(skipPopLabel);
        il.EndExceptionBlock();
        
        // --- 异常处理 ---
        il.BeginCatchBlock(typeof(Exception));
        il.Emit(OpCodes.Stloc, exceptionLocal);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4, StateCompleted);
        il.Emit(OpCodes.Stfld, StateField!);

        // 异常退出：用户 try/finally 与 await using 清理已经沿展开路径执行完毕，再运行函数级 defer。
        EmitRunDefers(il);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, BuilderField!);
        il.Emit(OpCodes.Ldloc, exceptionLocal);
        il.Emit(OpCodes.Call, typeof(AsyncTaskMethodBuilder<object>).GetMethod("SetException")!);
        il.Emit(OpCodes.Leave, _retLabel.Value);

        il.EndExceptionBlock();

        // 正常完成 / return：离开受保护区域（finally 已执行完）后再完成任务。
        il.MarkLabel(_completeLabel!.Value);
        // 正常完成/return：块级 using 与 await using 已在离开受保护区域时完成，现在执行函数级 defer。
        EmitRunDefers(il);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, BuilderField!);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, _returnValueField!);
        il.Emit(OpCodes.Call, typeof(AsyncTaskMethodBuilder<object>).GetMethod("SetResult")!);

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4, StateCompleted);
        il.Emit(OpCodes.Stfld, StateField!);

        // 挂起返回与异常处理的出口：只结束 MoveNext，不改任务状态。
        il.MarkLabel(_retLabel.Value);
        il.Emit(OpCodes.Ret);
    }
    
    public int GetStateIndex(AwaitExpression expr) => GetAwaitNodeStateIndex(expr);

    public int GetAwaitNodeStateIndex(object node)
    {
        if (AwaitStateMap.TryGetValue(node, out int index)) return index;

        // 扫描阶段结束后不应再出现新的 await：那说明分析端漏掉了某个表达式节点，
        // 该状态不会出现在任何派发链里，恢复时会从函数体开头重跑（表现为重复求值或挂死）。
        if (_analysisComplete)
        {
            var position = node is IOldLangTree tree ? tree.Position : new SourcePosition();
            throw new CompilerException(
                "await 位于异步状态机无法恢复的表达式位置（分析阶段未登记该节点）",
                position);
        }

        int newIndex = AwaitStateMap.Count;
        AwaitStateMap[node] = newIndex;
        return newIndex;
    }

    
    /// <summary>
    /// 在用户 finally 体之前发射「挂起中不执行用户 finally」的守卫。
    /// </summary>
    /// <remarks>
    /// 负状态（-1 未开始 / -2 已完成）表示这次离开受保护区域是正常完成或异常传播，
    /// 应当执行用户 finally；非负状态表示是在某个 await 处挂起返回，
    /// 此时 CLR 也会因为 <c>leave</c> 触发 finally，必须跳过。
    /// </remarks>
    public void EmitSuspendedFinallyGuard(ILGenerator il, Label skipLabel)
    {
        if (StateField == null) throw new InvalidOperationException("State field not initialized");

        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, StateField);
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Bge, skipLabel);
    }

    public Label GetStateLabel(int stateIndex)
    {
        if (StateLabels.TryGetValue(stateIndex, out Label label)) return label;
        if (MoveNextIl == null) throw new InvalidOperationException("MoveNext ILGenerator not initialized");
        label = MoveNextIl.DefineLabel();
        StateLabels[stateIndex] = label;
        return label;
    }

    public void EmitAwaitYield(ILGenerator il, int stateIndex, LocalBuilder awaiterLocal)
    {
        // 1. 设置状态为 stateIndex
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4, stateIndex);
        il.Emit(OpCodes.Stfld, StateField!);
        
        // 2. 保存 awaiter 到专用字段
        var awaiterField = GetOrCreateAwaiterField(stateIndex, awaiterLocal.LocalType);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, awaiterLocal);
        il.Emit(OpCodes.Stfld, awaiterField);
        
        // 3. 调用 AwaitUnsafeOnCompleted
        // 签名: void AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>(ref TAwaiter awaiter, ref TStateMachine stateMachine)
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, BuilderField!);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, awaiterField);
        il.Emit(OpCodes.Ldarg_0);
        
        var awaitUnsafeOnCompletedMethod = typeof(AsyncTaskMethodBuilder<object>)
            .GetMethod("AwaitUnsafeOnCompleted", BindingFlags.Public | BindingFlags.Instance);
        
        if (awaitUnsafeOnCompletedMethod == null)
            throw new InvalidOperationException("Cannot find AwaitUnsafeOnCompleted method on AsyncTaskMethodBuilder<object>");
        
        // 创建泛型方法：AwaitUnsafeOnCompleted<TAwaiter, TStateMachine>
        var genericMethod = awaitUnsafeOnCompletedMethod.MakeGenericMethod(awaiterLocal.LocalType, TypeBuilder!);
        il.Emit(OpCodes.Call, genericMethod);
            
        // 4. 返回 (挂起)
        il.Emit(OpCodes.Leave, _retLabel!.Value);
    }
    
    public void EmitAwaitResume(ILGenerator il, int stateIndex, LocalBuilder awaiterLocal)
    {
        // 1. 标记恢复标签
        il.MarkLabel(GetStateLabel(stateIndex));
        
        // 2. 从专用字段恢复 awaiter
        var awaiterField = GetOrCreateAwaiterField(stateIndex, awaiterLocal.LocalType);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldfld, awaiterField);
        il.Emit(OpCodes.Stloc, awaiterLocal);
        
        // 3. 重置状态为 -1 (Running)
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldc_I4, StateNotStarted);
        il.Emit(OpCodes.Stfld, StateField!);
    }

    public void EmitReturn(ILGenerator il, Type returnType)
    {
        var tempResult = il.DeclareLocal(typeof(object));
        if (returnType == typeof(void))
        {
            // void 与语言 null 在任务结果是 object 的表示边界上必须可区分：
            // 无返回值 async 的 await 结果用 VoidLangValue 单例承载，
            // 使 ?? 不把 void 当 null 处理（与解释器/VM 一致）。
            il.Emit(OpCodes.Ldsfld, VoidLangValueInstanceField);
        }
        else if (returnType.IsValueType)
        {
            il.Emit(OpCodes.Box, returnType);
        }

        il.Emit(OpCodes.Stloc, tempResult);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldloc, tempResult);
        il.Emit(OpCodes.Stfld, _returnValueField!);

        if (_asyncFinallyStack.Count > 0)
        {
            var (reasonFieldName, finallyLabel) = _asyncFinallyStack.Peek();
            il.Emit(OpCodes.Ldc_I4_2);
            StoreVariable(il, reasonFieldName);
            il.Emit(OpCodes.Leave, finallyLabel);
            return;
        }

        il.Emit(OpCodes.Leave, _completeLabel!.Value);
        HasReturned = true;
    }

    private void EmitReturnInternal(ILGenerator il, LocalBuilder? resultLocal = null)
    {
        il.Emit(OpCodes.Ldarg_0);
        if (resultLocal != null)
        {
            il.Emit(OpCodes.Ldloc, resultLocal);
        }
        else
        {
            // 隐式完成 = 无返回值：与显式裸 return 相同，用 VoidLangValue 哨兵而非 null
            il.Emit(OpCodes.Ldsfld, VoidLangValueInstanceField);
        }

        il.Emit(OpCodes.Stfld, _returnValueField!);

        il.Emit(OpCodes.Leave, _completeLabel!.Value);
        HasReturned = true;
    }

    private void GenerateSetStateMachineMethod(TypeBuilder typeBuilder)
    {
        var setStateMachineMethod = typeBuilder.DefineMethod(
            "SetStateMachine",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.Virtual | MethodAttributes.Final,
            null,
            [typeof(IAsyncStateMachine)]);

        typeBuilder.DefineMethodOverride(setStateMachineMethod, typeof(IAsyncStateMachine).GetMethod("SetStateMachine")!);

        var il = setStateMachineMethod.GetILGenerator(64 * 1024);
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldflda, BuilderField!);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, typeof(AsyncTaskMethodBuilder<object>).GetMethod("SetStateMachine")!);
        il.Emit(OpCodes.Ret);
    }
}
