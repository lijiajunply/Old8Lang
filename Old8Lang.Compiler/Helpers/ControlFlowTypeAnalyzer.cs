using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.TypeSystem;

namespace Old8Lang.Compiler.Helpers;

/// <summary>
/// 控制流分支的变量类型汇合分析。
/// </summary>
/// <remarks>
/// IL 模式下局部变量槽位一旦声明就不能改类型。若 if 的某个分支把变量赋成 int、
/// 另一个分支赋成 double，先编译到的分支会用 int 建槽位，后一个分支只能换一个新槽位，
/// 之前分支写入的值就丢了（读到的还是默认值）。
/// 这里在生成分支之前先按 <see cref="TypeUnifier"/> 求出汇合类型，
/// 预先建立该类型的槽位并记入 <see cref="LocalManager.PrecomputedSlotTypes"/>，
/// 赋值端按这个类型转换后写入，不再中途替换 LocalBuilder。
/// 只对在 ≥2 个分支里都被赋值的变量生效；只在一个分支里赋值的仍保持原有动态行为。
/// </remarks>
internal static class ControlFlowTypeAnalyzer
{
    /// <summary>
    /// 在生成分支代码之前，为跨分支赋值的变量预留统一类型的槽位。
    /// </summary>
    public static void PrecomputeBranchSlots(IEnumerable<OldStatement?> branches, LocalManager local,
        ILGenerator ilGenerator, bool preserveOldValue = false)
    {
        if (!TypeInferenceConfig.Instance.EnableTypeInference)
        {
            return;
        }

        // 没有 else 时，贯穿路径本身就是「另一个分支」，因此单个分支也要分析：
        // 例如 `x <- 1; if c { x <- "s" }` 里 x 在汇合后可能是 1，也可能是 "s"。
        var branchSlots = branches.ToList();
        var branchList = branchSlots.Where(branch => branch is not null).Cast<OldStatement>().ToList();
        // 位置数包含 null（没有 else 的贯穿路径），用于判断旧值是否可能被读到。
        var positionCount = branchSlots.Count;
        if (branchList.Count == 0)
        {
            return;
        }

        // 每个变量在多少个分支被赋值，以及各分支里全部赋值表达式的类型
        var assignedBranches = new Dictionary<string, int>();
        var assignedTypes = new Dictionary<string, List<Type?>>();

        foreach (var branch in branchList)
        {
            var branchTypes = new Dictionary<string, List<Type?>>();
            CollectBranchAssignments(branch, local, branchTypes);

            foreach (var (name, types) in branchTypes)
            {
                assignedBranches[name] = assignedBranches.GetValueOrDefault(name) + 1;
                if (!assignedTypes.TryGetValue(name, out var allTypes))
                {
                    assignedTypes[name] = allTypes = [];
                }

                allTypes.AddRange(types);
            }
        }

        foreach (var (name, branchCount) in assignedBranches)
        {
            // 闭包捕获、参数、字段、全局不归这里的槽位管
            if (local.TryGetCapturedLocal(name, out _) ||
                local.ArgumentIndices.ContainsKey(name) ||
                local.FieldVar.ContainsKey(name) ||
                local.GlobalStaticClasses.ContainsKey(name) ||
                // catch 块里赋值的变量统一走 object 槽位（CatchAssignedVariables 的既有约定）
                local.CatchAssignedVariables.Contains(name) ||
                // 顶层全局变量由 RuntimeGlobals 承载，改成局部槽会吞掉全局写入
                (local.Globals is { } globals &&
                 (globals.IsSlot(name) || (!local.IsTopLevelScope && globals.IsGlobal(name)))))
            {
                continue;
            }

            var existingSlot = local.GetLocalVar(name);

            // 只在单个分支里赋值、且进入分支前没有旧槽位时保持原先的动态行为。
            if (branchCount < 2 && existingSlot is null)
            {
                continue;
            }

            // 旧槽位里的值可能从贯穿路径（没有 else、分支里只赋值一次）读到，必须参与汇合。
            var candidates = assignedTypes[name].ToList();
            if (existingSlot is not null)
            {
                candidates.Add(existingSlot.LocalType);
            }

            var joinedType = TypeUnifier.FindCommonType(candidates);
            if (joinedType == typeof(void))
            {
                continue;
            }

            // 逻辑类型保留 int | string 这类联合信息（物理槽位仍按 joinedType）。
            local.LogicalVarTypes[name] = TypeUnifier.FindLogicalCommonType(
                candidates.Select(ClrTypeLowering.FromClrType));

            if (existingSlot is not null && existingSlot.LocalType == joinedType)
            {
                local.LocalVarTypes[name] = joinedType;
                local.PrecomputedSlotTypes[name] = joinedType;
                continue;
            }

            var slot = ilGenerator.DeclareLocal(joinedType);
            // 所有分支都会赋值时旧值是死值，不需要搬运；否则把旧值转换后搬进新槽位。
            if (existingSlot is not null && (preserveOldValue || branchCount < positionCount))
            {
                if (local.LoopDepth > 0)
                {
                    // 这段代码发在循环体里：搬运只能在首次执行时做一次。
                    // 否则每轮迭代都会用（此时已经不再更新的）旧槽位把新槽位重置回循环前的值，
                    // 循环结束后读到的就是默认值。
                    var migrated = ilGenerator.DeclareLocal(typeof(bool));
                    var skipMigration = ilGenerator.DefineLabel();
                    ilGenerator.Emit(OpCodes.Ldloc, migrated);
                    ilGenerator.Emit(OpCodes.Brtrue, skipMigration);
                    ilGenerator.Emit(OpCodes.Ldloc, existingSlot);
                    IlTypeCoercion.Emit(ilGenerator, existingSlot.LocalType, joinedType);
                    ilGenerator.Emit(OpCodes.Stloc, slot);
                    ilGenerator.Emit(OpCodes.Ldc_I4_1);
                    ilGenerator.Emit(OpCodes.Stloc, migrated);
                    ilGenerator.MarkLabel(skipMigration);
                }
                else
                {
                    ilGenerator.Emit(OpCodes.Ldloc, existingSlot);
                    IlTypeCoercion.Emit(ilGenerator, existingSlot.LocalType, joinedType);
                    ilGenerator.Emit(OpCodes.Stloc, slot);
                }
            }

            if (existingSlot is not null)
            {
                local.RemoveLocalVar(name);
            }

            local.AddLocalVar(name, slot);
            local.LocalVarTypes[name] = joinedType;
            local.PrecomputedSlotTypes[name] = joinedType;
        }
    }

    /// <summary>
    /// 循环体槽位预计算：必须在循环入口之前调用。
    /// </summary>
    /// <remarks>
    /// 循环体里的分支赋值如果直接按 <see cref="PrecomputeBranchSlots"/> 在体内换槽，
    /// 迁移指令会随每轮迭代重放，把累加变量重置回循环前的旧值。循环可能一次都不执行，
    /// 所以旧值必须先搬到新槽位，且迁移只能发生一次。
    /// </remarks>
    public static void PrecomputeLoopBodySlots(OldStatement? body, LocalManager local, ILGenerator ilGenerator)
    {
        if (body is null || local.AsyncStateMachineGenerator is not null)
        {
            return;
        }

        PrecomputeBranchSlots(new[] { (OldStatement?)body }, local, ilGenerator, preserveOldValue: true);
    }

    private static void CollectBranchAssignments(OldStatement statement, LocalManager local,
        Dictionary<string, List<Type?>> types)
    {
        for (var i = 0; i < statement.Count; i++)
        {
            var item = statement[i];
            switch (item)
            {
                case null:
                    continue;
                // 嵌套函数/闭包里的赋值属于它们自己的作用域
                case FuncInit:
                    continue;
                case SetStatement { Id: not null } setStatement:
                {
                    // 同一分支里的多次赋值都参与汇合：第一次写入的值可能被后续语句读到。
                    var assignedType = setStatement.Value.Accept(new TypeInferenceVisitor(local));
                    if (!types.TryGetValue(setStatement.Id.IdName, out var list))
                    {
                        types[setStatement.Id.IdName] = list = [];
                    }

                    list.Add(assignedType);
                    continue;
                }
            }

            if (item.Count > 0)
            {
                CollectBranchAssignments(item, local, types);
            }
        }
    }
}
