using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler;
using Old8Lang.Execution;
using Old8Lang.Runtime;
using Old8Lang.Semantic;

namespace Old8Lang.Compiler.Helpers;

/// <summary>
/// 预扫描函数体内的嵌套块，找出在闭包创建点可见的局部绑定，
/// 让这些绑定在声明所属生命周期就分配共享单元，而不是在嵌套块里创建闭包时才按值快照。
/// </summary>
internal sealed class CaptureCellPlan
{
    /// <summary>被闭包看到的局部声明语句（按 AST 声明身份标记）。</summary>
    public HashSet<SetStatement> CapturedAssignments { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>被闭包看到的形参名（在函数入口分配共享单元）。</summary>
    public HashSet<string> CapturedParameters { get; } = new(StringComparer.Ordinal);

    /// <summary>被闭包看到的循环变量（按 LangId 声明身份标记）。</summary>
    public HashSet<LangId> CapturedLoopVariables { get; } = new(ReferenceEqualityComparer.Instance);

    public bool HasAny =>
        CapturedAssignments.Count > 0 || CapturedParameters.Count > 0 || CapturedLoopVariables.Count > 0;
}

internal static class CaptureCellPlanner
{
    private sealed class Binding(string name, Action markCaptured)
    {
        public string Name { get; } = name;
        public Action MarkCaptured { get; } = markCaptured;
    }

    private sealed class Scope(Scope? parent)
    {
        private readonly Dictionary<string, Binding> _bindings = new(StringComparer.Ordinal);

        public Binding? Find(string name)
        {
            for (var scope = this; scope is not null; scope = scope.Parent)
            {
                if (scope._bindings.TryGetValue(name, out var binding))
                    return binding;
            }

            return null;
        }

        public Binding Bind(string name, Binding binding)
        {
            _bindings[name] = binding;
            return binding;
        }

        public void MarkVisible()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var scope = this; scope is not null; scope = scope.Parent)
            {
                foreach (var (name, binding) in scope._bindings)
                {
                    // 内层同名绑定遮蔽外层：闭包只看到最近一层声明，不能把外层也提升。
                    if (seen.Add(name))
                        binding.MarkCaptured();
                }
            }
        }

        public Scope? Parent { get; } = parent;
    }

    public static CaptureCellPlan Build(BlockStatement body, LocalManager local)
    {
        var plan = new CaptureCellPlan();
        var parameterScope = new Scope(null);

        var parameterNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in local.ArgumentIndices.Keys)
            parameterNames.Add(name);
        foreach (var name in local.LocalVar.Keys)
            parameterNames.Add(name);
        foreach (var name in local.LocalVarTypes.Keys)
        {
            if (!local.LocalVar.ContainsKey(name) && !local.ArgumentIndices.ContainsKey(name))
                continue;
            parameterNames.Add(name);
        }

        foreach (var name in parameterNames)
        {
            if (string.IsNullOrEmpty(name) || name == "this") continue;
            var capturedName = name;
            parameterScope.Bind(capturedName, new Binding(capturedName,
                () => plan.CapturedParameters.Add(capturedName)));
        }

        // 当前函数体内层lambda等已经捕获的外层绑定由父作用域拥有共享单元，
        // 这里必须视作已存在绑定：赋值是写回外层，不能再次当作本地声明新建空单元。
        foreach (var name in local.CapturedLocals.Keys)
        {
            if (string.IsNullOrEmpty(name) || name == "this") continue;
            parameterScope.Bind(name, new Binding(name, () => { }));
        }
        foreach (var name in local.SharedCapturedLocals.Keys)
        {
            if (string.IsNullOrEmpty(name) || name == "this") continue;
            parameterScope.Bind(name, new Binding(name, () => { }));
        }

        var rootScope = new Scope(parameterScope);
        PlanBlock(body, rootScope, plan);
        return plan;
    }

    /// <summary>在函数入口为被闭包捕获的形参分配共享单元并写入当前实参值。</summary>
    public static void EmitParameterCells(ILGenerator ilGenerator, LocalManager local, CaptureCellPlan plan)
    {
        if (plan.CapturedParameters.Count == 0)
            return;

        foreach (var name in plan.CapturedParameters)
        {
            if (local.TryGetSharedCapturedLocal(name, out _))
                continue;

            var type = local.LocalVarTypes.TryGetValue(name, out var known)
                ? known
                : local.GetVarType(name) ?? typeof(object);

            var cellLocal = ilGenerator.DeclareLocal(typeof(object[]));
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Newarr, typeof(object));
            ilGenerator.Emit(OpCodes.Stloc, cellLocal);

            ilGenerator.Emit(OpCodes.Ldloc, cellLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            if (local.LocalVar.TryGetValue(name, out var localVar))
            {
                ilGenerator.Emit(OpCodes.Ldloc, localVar);
                if (localVar.LocalType.IsValueType)
                    ilGenerator.Emit(OpCodes.Box, localVar.LocalType);
            }
            else if (local.ArgumentIndices.TryGetValue(name, out var argIndex))
            {
                ilGenerator.Emit(OpCodes.Ldarg, argIndex);
                if (type.IsValueType)
                    ilGenerator.Emit(OpCodes.Box, type);
            }
            else
            {
                ilGenerator.Emit(OpCodes.Ldnull);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
            local.SharedCapturedLocals[name] = new SharedCapturedLocal(cellLocal, type);
        }
    }

    public static bool IsCapturedLoopVariable(LocalManager local, LangId id) =>
        local.CapturePlan is CaptureCellPlan plan && plan.CapturedLoopVariables.Contains(id);

    /// <summary>
    /// 为被闭包捕获的循环变量在本轮绑定点创建新的共享单元（每次运行时进入循环体执行一次）。
    /// </summary>
    public static bool EmitLoopVariableCell(
        ILGenerator ilGenerator,
        LocalManager local,
        LangId id,
        LocalBuilder valueLocal,
        Type type)
    {
        if (!IsCapturedLoopVariable(local, id))
            return false;

        var cellLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4_1);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, cellLocal);
        ilGenerator.Emit(OpCodes.Ldloc, cellLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4_0);
        ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
        if (valueLocal.LocalType.IsValueType)
            ilGenerator.Emit(OpCodes.Box, valueLocal.LocalType);
        ilGenerator.Emit(OpCodes.Stelem_Ref);
        local.SharedCapturedLocals[id.IdName] = new SharedCapturedLocal(cellLocal, type);
        local.LocalVarTypes[id.IdName] = type;
        return true;
    }

    /// <summary>
    /// 为 C 风格 for 的循环变量在下一轮迭代前建立新的共享单元，并复制当前值：
    /// 当前轮闭包保留本轮绑定，更新表达式与下一轮读写使用新单元。
    /// </summary>
    public static bool EmitFreshLoopVariableCell(ILGenerator ilGenerator, LocalManager local, LangId id)
    {
        if (!IsCapturedLoopVariable(local, id) ||
            !local.TryGetSharedCapturedLocal(id.IdName, out var shared) ||
            shared.CellLocal is null)
        {
            return false;
        }

        // 复用同一个局部槽位承载当前单元：条件/循环体已按槽位发射，运行期换入新数组即可
        // 让下一轮看到新绑定，而之前创建的闭包仍持有旧数组。
        var newCell = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4_1);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, newCell);
        ilGenerator.Emit(OpCodes.Ldloc, newCell);
        ilGenerator.Emit(OpCodes.Ldc_I4_0);
        ilGenerator.Emit(OpCodes.Ldloc, shared.CellLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4_0);
        ilGenerator.Emit(OpCodes.Ldelem_Ref);
        ilGenerator.Emit(OpCodes.Stelem_Ref);
        ilGenerator.Emit(OpCodes.Ldloc, newCell);
        ilGenerator.Emit(OpCodes.Stloc, shared.CellLocal);
        return true;
    }

    /// <summary>在局部声明点按声明身份创建共享单元；返回是否已存在或已创建。</summary>
    public static bool PrepareDeclarationCell(
        ILGenerator ilGenerator,
        LocalManager local,
        SetStatement node,
        string? annotation)
    {
        if (local.CapturePlan is not CaptureCellPlan plan ||
            !plan.CapturedAssignments.Contains(node) ||
            node.Id is not { } id ||
            string.IsNullOrEmpty(id.IdName) ||
            id.IdName == "_")
        {
            return false;
        }

        if (local.TryGetSharedCapturedLocal(id.IdName, out _))
            return true;

        var valueType = node.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (valueType == typeof(void))
            valueType = typeof(object);
        valueType = IlReturnTypeHelper.ResolveStorage(valueType, annotation);

        var cellLocal = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Ldc_I4_1);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, cellLocal);
        local.SharedCapturedLocals[id.IdName] = new SharedCapturedLocal(cellLocal, valueType);
        // 槽位类型同步给类型推断，后续成员访问/运算发按共享单元的静态类型发射。
        local.LocalVarTypes[id.IdName] = valueType;
        return true;
    }

    private static void PlanBlock(BlockStatement block, Scope scope, CaptureCellPlan plan)
    {
        foreach (var statement in block.OtherStatements)
            PlanStatement(statement, scope, plan);
    }

    private static void PlanScopedStatement(OldStatement? statement, Scope parentScope, CaptureCellPlan plan)
    {
        if (statement is null) return;
        if (statement is BlockStatement block)
        {
            PlanBlock(block, new Scope(parentScope), plan);
            return;
        }

        PlanStatement(statement, new Scope(parentScope), plan);
    }

    private static void PlanStatement(OldStatement? statement, Scope scope, CaptureCellPlan plan)
    {
        switch (statement)
        {
            case null:
                return;

            case BlockStatement block:
                PlanBlock(block, new Scope(scope), plan);
                return;

            case SetStatement set:
                PlanSetStatement(set, scope, plan);
                return;

            case IfStatement ifStatement:
                foreach (var child in ifStatement.Children)
                {
                    ScanExpression(child.Condition, scope);
                    PlanBlock(child.Block, new Scope(scope), plan);
                }

                if (ifStatement.ElseBlock is not null)
                    PlanBlock(ifStatement.ElseBlock, new Scope(scope), plan);
                return;

            case WhileStatement whileStatement:
                ScanExpression(whileStatement.Condition, scope);
                PlanScopedStatement(whileStatement.Block, scope, plan);
                return;

            case ForStatement forStatement:
                ScanExpression(forStatement.Init.Value, scope);
                var forScope = new Scope(scope);
                AddLoopBinding(forStatement.Init.Id, forScope, plan);
                ScanExpression(forStatement.Condition, forScope);
                PlanStatement(forStatement.Operation, forScope, plan);
                PlanBlock(forStatement.Block, forScope, plan);
                return;

            case ForInStatement forInStatement:
                ScanExpression(forInStatement.Expression, scope);
                var forInScope = new Scope(scope);
                foreach (var id in forInStatement.Ids)
                    AddLoopBinding(id, forInScope, plan);
                PlanScopedStatement(forInStatement.Body, forInScope, plan);
                return;

            case AsyncForInStatement asyncForInStatement:
                ScanExpression(asyncForInStatement.Expression, scope);
                var asyncForInScope = new Scope(scope);
                foreach (var id in asyncForInStatement.Ids)
                    AddLoopBinding(id, asyncForInScope, plan);
                PlanScopedStatement(asyncForInStatement.Body, asyncForInScope, plan);
                return;

            case TryStatement tryStatement:
                PlanBlock(tryStatement.TryBlock, scope, plan);
                foreach (var clause in tryStatement.CatchClauses)
                {
                    if (clause.Filter is not null)
                        ScanExpression(clause.Filter, scope);
                    if (clause.BoundName is { Length: > 0 } boundName)
                    {
                        var catchScope = new Scope(scope);
                        // catch 绑定目前沿用 snapshot 语义；处理体内可写的外部局部由外层声明身份跟踪。
                        catchScope.Bind(boundName, new Binding(boundName, () => { }));
                        if (clause.Body is not null)
                            PlanBlock(clause.Body, catchScope, plan);
                    }
                    else if (clause.Body is not null)
                    {
                        PlanBlock(clause.Body, scope, plan);
                    }
                }

                if (tryStatement.ElseBlock is not null)
                    PlanBlock(tryStatement.ElseBlock, new Scope(scope), plan);
                if (tryStatement.FinallyBlock is not null)
                    PlanBlock(tryStatement.FinallyBlock, new Scope(scope), plan);
                return;

            case SwitchStatement switchStatement:
                ScanExpression(switchStatement.SwitchExpression, scope);
                foreach (var caseStatement in switchStatement.SwitchCaseList)
                {
                    ScanExpression(caseStatement.Expression, scope);
                    PlanBlock(caseStatement.BlockStatement, new Scope(scope), plan);
                }

                if (switchStatement.DefaultBlockStatement is not null)
                    PlanBlock(switchStatement.DefaultBlockStatement, new Scope(scope), plan);
                return;

            case FuncInit or AsyncFuncInit or ClassInit or ImportStatement or ExtensionDeclaration
                or NativeStatement or ExternStatement or EnumInit:
                // 具名嵌套函数/类方法体在自身编译上下文里分析；这里只登记可见绑定确实被闭包使用。
                if (statement is FuncInit or AsyncFuncInit)
                    scope.MarkVisible();
                return;

            case ReturnStatement returnStatement:
                ScanExpression(returnStatement.Expression, scope);
                return;

            default:
                ScanStatementExpressions(statement, scope, plan);
                return;
        }
    }

    private static void PlanSetStatement(SetStatement set, Scope scope, CaptureCellPlan plan)
    {
        if (set.Id is { } id && !string.IsNullOrEmpty(id.IdName))
        {
            ScanExpression(set.Value, scope);
            if (id.IdName != "_" && scope.Find(id.IdName) is null)
            {
                var capturedSet = set;
                scope.Bind(id.IdName, new Binding(id.IdName, () => plan.CapturedAssignments.Add(capturedSet)));
            }

            return;
        }

        if (set.LeftExpression is not null)
            ScanExpression(set.LeftExpression, scope);
        ScanExpression(set.Value, scope);

        foreach (var target in EnumerateSetTargetIds(set))
        {
            if (string.IsNullOrEmpty(target.IdName) || target.IdName == "_")
                continue;
            if (scope.Find(target.IdName) is null)
            {
                // 解构目标暂不提升，仍保持快照语义。
                scope.Bind(target.IdName, new Binding(target.IdName, () => { }));
            }
        }
    }

    private static IEnumerable<LangId> EnumerateSetTargetIds(SetStatement set)
    {
        var pattern = set.LeftExpression switch
        {
            TupleLiteralExpression tuple => tuple.Elements,
            _ => null
        };
        if (pattern is null)
            yield break;

        foreach (var element in pattern)
        {
            if (element is LangId id)
                yield return id;
        }
    }

    private static void AddLoopBinding(LangId? id, Scope scope, CaptureCellPlan plan)
    {
        if (id is null || string.IsNullOrEmpty(id.IdName) || id.IdName == "_")
            return;

        var capturedId = id;
        scope.Bind(id.IdName, new Binding(id.IdName, () => plan.CapturedLoopVariables.Add(capturedId)));
    }

    private static void ScanStatementExpressions(OldStatement statement, Scope scope, CaptureCellPlan plan)
    {
        var children = new List<object>();
        AstTreeChildEnumerator.AppendChildren(statement, children, null);
        foreach (var child in children)
        {
            switch (child)
            {
                case OldStatement nestedStatement:
                    PlanStatement(nestedStatement, scope, plan);
                    break;
                default:
                    ScanExpression(child, scope);
                    break;
            }
        }
    }

    private static void ScanExpression(object? node, Scope scope)
    {
        if (node is null or string)
            return;

        if (IsClosureNode(node))
        {
            scope.MarkVisible();
            return;
        }

        if (node is OldStatement)
        {
            return;
        }

        var children = new List<object>();
        AstTreeChildEnumerator.AppendChildren(node, children, null);
        foreach (var child in children)
            ScanExpression(child, scope);
    }

    private static bool IsClosureNode(object node) =>
        node is LambdaExpression or FuncLangValue or AsyncFuncLangValue;
}
