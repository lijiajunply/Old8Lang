using System.Diagnostics.CodeAnalysis;
using System.Reflection.Emit;
using Old8Lang.AsyncGeneration;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Execution;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Expression.Value;

/// <summary>Partial implementation split from FuncLangValueIlCompilerExtensions.</summary>
internal static partial class FuncLangValueIlCompilerExtensions
{

    /// <summary>
    /// 在创建闭包前为可共享的外层局部变量/形参准备 <c>object[1]</c> 共享捕获单元（Cell）。
    /// - 已升级的变量直接复用同一 Cell（即使当前闭包位于控制流或 return 内）；
    /// - 来自外层闭包的 Cell 变量直接透传同一 Cell 引用，支持多层嵌套闭包共享写回；
    /// - 仅在函数顶层直线代码（<c>BlockDepth &lt;= 1</c> 且非直接 <c>return</c> 表达式、非异步状态机）
    ///   为尚未共享的新局部变量/形参创建新 Cell，从而同时支持同函数内多个闭包的增量共享，
    ///   并保留无共享场景下的直存显示类优化。
    /// </summary>
    internal static List<CapturedLocalValue> PrepareSharedCaptureCells(
        ILGenerator ilGenerator,
        LocalManager local,
        List<CapturedLocalValue> capturedValues)
    {
        if (capturedValues.Count == 0)
        {
            return capturedValues;
        }

        var canPromoteNewCells =
            local.BlockDepth <= 1 &&
            !local.IsCompilingReturnExpression &&
            local.AsyncStateMachineGenerator is null;

        var resolved = new List<CapturedLocalValue>(capturedValues.Count);
        foreach (var captured in capturedValues)
        {
            if (local.TryGetSharedCapturedLocal(captured.Name, out var existingShared))
            {
                resolved.Add(captured with { Type = existingShared.Type, IsCell = true });
                continue;
            }

            if (local.TryGetCapturedLocal(captured.Name, out var outerCaptured) && outerCaptured.IsCell)
            {
                resolved.Add(captured with { Type = outerCaptured.Type, IsCell = true });
                continue;
            }

            // 异步状态机：被闭包捕获的已提升变量改用状态机字段里的 object[1] 单元，
            // MoveNext 与闭包读写同一份存储，闭包写回才能跨 await 可见。
            if (local.AsyncStateMachineGenerator is AsyncStateMachineGenerator asyncState &&
                asyncState.IsCaptureCellVariable(captured.Name))
            {
                // 形参等尚未经过赋值语句的变量：单元可能还是 null，捕获前先按当前值分配。
                asyncState.EmitEnsureCaptureCellInitialized(ilGenerator, captured.Name);
                local.SharedCapturedLocals[captured.Name] = new SharedCapturedLocal(
                    null, captured.Type, asyncState.GetOrCreateCaptureCellField(captured.Name));
                resolved.Add(captured with { IsCell = true });
                continue;
            }

            if (canPromoteNewCells &&
                captured.Name != "this" &&
                !local.CapturedLocals.ContainsKey(captured.Name) &&
                (local.LocalVar.ContainsKey(captured.Name) || local.ArgumentIndices.ContainsKey(captured.Name)))
            {
                var cellLocal = ilGenerator.DeclareLocal(typeof(object[]));
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
                ilGenerator.Emit(OpCodes.Newarr, typeof(object));
                ilGenerator.Emit(OpCodes.Dup);
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
                EmitLoadCapturedSourceValueAsObject(ilGenerator, local, captured);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
                ilGenerator.Emit(OpCodes.Stloc, cellLocal);

                local.SharedCapturedLocals[captured.Name] = new SharedCapturedLocal(cellLocal, captured.Type);
                resolved.Add(captured with { IsCell = true });
                continue;
            }

            resolved.Add(captured);
        }

        return resolved;
    }

    internal static void EmitCaptureArray(
        ILGenerator ilGenerator,
        LocalManager local,
        IReadOnlyList<CapturedLocalValue> capturedValues)
    {
        ilGenerator.Emit(OpCodes.Ldc_I4, capturedValues.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        for (var i = 0; i < capturedValues.Count; i++)
        {
            var captured = capturedValues[i];
            ilGenerator.Emit(OpCodes.Dup);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);

            if (captured.IsCell)
            {
                if (local.TryGetSharedCapturedLocal(captured.Name, out var shared))
                {
                    local.EmitLoadSharedCaptureCell(ilGenerator, shared);
                }
                else if (local.TryGetCapturedLocal(captured.Name, out var outerCaptured) && outerCaptured.IsCell)
                {
                    local.EmitLoadCapturedCellRef(ilGenerator, outerCaptured);
                }
                else
                {
                    throw new InvalidOperationException($"共享捕获单元 '{captured.Name}' 尚未初始化");
                }
            }
            else
            {
                EmitLoadCapturedSourceValueAsObject(ilGenerator, local, captured);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }
    }

    private static void EmitLoadCapturedSourceValue(
        ILGenerator ilGenerator,
        LocalManager local,
        CapturedLocalValue captured)
    {
        if (captured.Name == "this" && captured.Local is null)
        {
            // 当前类实例方法的 this 位于参数 0；若由嵌套 lambda 创建，
            // 则先从外层闭包槽位取得已捕获的 this。
            if (local.TryGetCapturedLocal("this", out var outerThis))
            {
                local.EmitLoadCapturedLocal(ilGenerator, outerThis);
            }
            else
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
            }
        }
        else if (local.AsyncStateMachineGenerator is { } asyncState &&
                 asyncState.TryLoadVariable(ilGenerator, captured.Name))
        {
            // 当前位于异步状态机 MoveNext 内，变量已提升为状态机字段并由 TryLoadVariable 压栈。
            // 可能被 `del` 时先检查有效性字段，避免把已删除的绑定捕获进闭包。
            asyncState.EmitCheckDeletionValid(ilGenerator, captured.Name);
        }
        else if (local.TryGetSharedCapturedLocal(captured.Name, out var sharedCaptured))
        {
            // 已经升级为共享捕获单元：读取当前值，而不是创建闭包前快照下来的旧局部槽位。
            local.EmitLoadSharedCapturedLocalGuarded(ilGenerator, captured.Name, sharedCaptured);
        }
        else if (captured.Local is not null)
        {
            local.EmitCheckDeletionFlag(ilGenerator, captured.Name);
            ilGenerator.Emit(OpCodes.Ldloc, captured.Local);
        }
        else if (local.ArgumentIndices.TryGetValue(captured.Name, out var capturedArgIndex))
        {
            // 形参没有 LocalBuilder，直接从参数槽位取值做成闭包快照
            local.EmitCheckDeletionFlag(ilGenerator, captured.Name);
            ilGenerator.Emit(OpCodes.Ldarg, capturedArgIndex);
        }
        else if (local.TryGetCapturedLocal(captured.Name, out var outerCaptured))
        {
            // 外层闭包已经捕获过：从外层闭包槽位（直存字段或环境数组）取出，再打包进新闭包。
            local.EmitLoadCapturedLocalGuarded(ilGenerator, captured.Name, outerCaptured);
        }
        else
        {
            throw new InvalidOperationException($"无法捕获变量 '{captured.Name}'");
        }
    }

    /// <summary>
    /// 闭包创建时读取捕获源值并统一装箱为 <see cref="object"/>。
    /// 已删除的绑定以删除标记占位而不是在此抛出：捕获列表覆盖整个词法作用域，
    /// 若在删除后创建「不引用该绑定」的闭包也抛错，删除语义会波及其它闭包。
    /// 闭包体内真正读取该名称时仍由读取守卫抛错。
    /// </summary>
    private static void EmitLoadCapturedSourceValueAsObject(
        ILGenerator ilGenerator,
        LocalManager local,
        CapturedLocalValue captured)
    {
        if (captured.Name == "this" && captured.Local is null)
        {
            EmitLoadCapturedSourceValue(ilGenerator, local, captured);
            EmitBoxOrCastObject(ilGenerator, captured.Type);
            return;
        }

        if (local.AsyncStateMachineGenerator is AsyncStateMachineGenerator asyncState &&
            asyncState.TryLoadVariableSnapshotObject(ilGenerator, captured.Name))
        {
            return;
        }

        if (local.TryGetSharedCapturedLocal(captured.Name, out var sharedCaptured))
        {
            // 共享单元里已删除时为删除标记，直接透传该值。
            local.EmitLoadSharedCaptureCell(ilGenerator, sharedCaptured);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);
            return;
        }

        if (captured.Local is not null)
        {
            if (EmitsDeletedSnapshotBranch(local, captured.Name, out var flag))
            {
                EmitDeletedSnapshotBranch(ilGenerator, flag,
                    () => ilGenerator.Emit(OpCodes.Ldloc, captured.Local), captured.Type);
                return;
            }

            ilGenerator.Emit(OpCodes.Ldloc, captured.Local);
            EmitBoxOrCastObject(ilGenerator, captured.Type);
            return;
        }

        if (local.ArgumentIndices.TryGetValue(captured.Name, out var capturedArgIndex))
        {
            if (EmitsDeletedSnapshotBranch(local, captured.Name, out var argFlag))
            {
                EmitDeletedSnapshotBranch(ilGenerator, argFlag,
                    () => ilGenerator.Emit(OpCodes.Ldarg, capturedArgIndex), captured.Type);
                return;
            }

            ilGenerator.Emit(OpCodes.Ldarg, capturedArgIndex);
            EmitBoxOrCastObject(ilGenerator, captured.Type);
            return;
        }

        if (local.TryGetCapturedLocal(captured.Name, out var outerCaptured))
        {
            // 快照不做删除检查：外层槽位里的删除标记原样带入新闭包。
            local.EmitLoadCapturedLocal(ilGenerator, outerCaptured);
            EmitBoxOrCastObject(ilGenerator, captured.Type);
            return;
        }

        throw new InvalidOperationException($"无法捕获变量 '{captured.Name}'");
    }

    private static bool EmitsDeletedSnapshotBranch(
        LocalManager local,
        string name,
        [NotNullWhen(true)] out LocalBuilder? flag)
    {
        flag = null;
        return local.MayBeDeleted(name) &&
               local.TryGetDeletionValidityFlag(name, out flag);
    }

    private static void EmitDeletedSnapshotBranch(
        ILGenerator ilGenerator,
        LocalBuilder flag,
        Action emitLoadValue,
        Type valueType)
    {
        var loadValue = ilGenerator.DefineLabel();
        var done = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Ldloc, flag);
        ilGenerator.Emit(OpCodes.Brtrue, loadValue);
        DeletedBindingRuntime.EmitLoadSentinel(ilGenerator);
        ilGenerator.Emit(OpCodes.Castclass, typeof(object));
        ilGenerator.Emit(OpCodes.Br, done);
        ilGenerator.MarkLabel(loadValue);
        emitLoadValue();
        EmitBoxOrCastObject(ilGenerator, valueType);
        ilGenerator.MarkLabel(done);
    }

    private static void EmitBoxOrCastObject(ILGenerator ilGenerator, Type type)
    {
        if (type.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, type);
        }
        else if (type != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, typeof(object));
        }
    }

    /// <summary>
    /// 收集当前 IL 作用域需要打包进闭包的局部变量。
    /// </summary>
    internal static List<CapturedLocalValue> GetCapturedLocalValues(LocalManager local)
    {
        var captured = local.LocalVar
            .Select(pair => new CapturedLocalValue(pair.Key, pair.Value, pair.Value.LocalType))
            .ToList();

        // 形参不在 LocalVar 里（走 ArgumentIndices），但闭包同样要能读取它们：
        // 例如 `func makeAdder(n:int) -> function { return (x:int) -> x + n }`。
        // 这里登记成「无 LocalBuilder 的捕获槽位」，由 EmitLambdaClosure 用 ldarg 取值。
        foreach (var (argumentName, _) in local.ArgumentIndices)
        {
            if (captured.Any(value => value.Name == argumentName))
            {
                continue;
            }

            var argumentType = local.LocalVarTypes.TryGetValue(argumentName, out var registered)
                ? registered
                : typeof(object);
            captured.Add(new CapturedLocalValue(argumentName, null, argumentType ?? typeof(object)));
        }

        // 外层闭包已经捕获的变量，嵌套 lambda 也要能继续引用（再打包进新闭包）
        foreach (var (capturedName, capturedLocal) in local.CapturedLocals)
        {
            if (capturedName == "this" || captured.Any(value => value.Name == capturedName))
            {
                continue;
            }

            captured.Add(new CapturedLocalValue(capturedName, null, capturedLocal.Type));
        }

        // 已升级/预建的共享捕获单元即使还没有对应 LocalBuilder（声明提升阶段先于赋值语句），
        // 也必须进入捕获列表，否则闭包体解析不到该名字（R10）。
        foreach (var (sharedName, sharedLocal) in local.SharedCapturedLocals)
        {
            if (sharedName == "this" || captured.Any(value => value.Name == sharedName))
            {
                continue;
            }

            captured.Add(new CapturedLocalValue(sharedName, sharedLocal.CellLocal, sharedLocal.Type));
        }

        // 异步状态机中没有 LocalBuilder 局部变量：已提升的变量也必须进入捕获列表，
        // 否则闭包体解析不到该名称（只读引用直接报「变量未声明」）。
        if (local.AsyncStateMachineGenerator is AsyncStateMachineGenerator asyncHoisted)
        {
            foreach (var (hoistedName, hoistedType) in asyncHoisted.GetHoistedVariables())
            {
                if (hoistedName == "this" || captured.Any(value => value.Name == hoistedName))
                {
                    continue;
                }

                captured.Add(new CapturedLocalValue(hoistedName, null, hoistedType));
            }
        }

        if (local.InClassEnv is not null && captured.All(value => value.Name != "this"))
        {
            // DynamicMethod 不能将尚未完成的 TypeBuilder 用作 castclass 目标；
            // 字段解析仍由 InClassEnv / FieldVar 保留，捕获槽位只需保存 object。
            var thisType = local.InClassEnv is TypeBuilder ? typeof(object) : local.InClassEnv;
            captured.Add(new CapturedLocalValue("this", null, thisType));
        }

        return captured;
    }

    /// <summary>
    /// 一个捕获槽位：局部变量名、对应的 <see cref="LocalBuilder"/>、静态类型及是否经由共享 Cell 引用传递。
    /// </summary>
    internal sealed record CapturedLocalValue(string Name, LocalBuilder? Local, Type Type, bool IsCell = false);

    /// <summary>
    /// 为没有显式 return 的函数体补一段默认返回。
    /// </summary>
    internal static void EmitDefaultReturn(ILGenerator methodIl, Type returnType)
    {
        if (returnType == typeof(void))
        {
            methodIl.Emit(OpCodes.Ret);
            return;
        }

        if (returnType.IsValueType)
        {
            // 根据返回类型生成不同的默认值
            if (returnType == typeof(int))
            {
                methodIl.Emit(OpCodes.Ldc_I4_0);
            }
            else if (returnType == typeof(double))
            {
                methodIl.Emit(OpCodes.Ldc_R8, 0.0);
            }
            else if (returnType == typeof(bool))
            {
                methodIl.Emit(OpCodes.Ldc_I4_0);
            }
            else
            {
                // 对于其他值类型，初始化并加载默认值
                var defaultValueLocal = methodIl.DeclareLocal(returnType);
                methodIl.Emit(OpCodes.Ldloca, defaultValueLocal);
                methodIl.Emit(OpCodes.Initobj, returnType);
                methodIl.Emit(OpCodes.Ldloc, defaultValueLocal);
            }
        }
        else
        {
            // 引用类型返回 null
            methodIl.Emit(OpCodes.Ldnull);
        }

        methodIl.Emit(OpCodes.Ret);
    }
}
