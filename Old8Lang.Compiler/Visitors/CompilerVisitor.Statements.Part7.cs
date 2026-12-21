using System.Reflection.Emit;
using Old8Lang.Syntax;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler;
using Old8Lang.AsyncGeneration;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Concurrency;
using Old8Lang.Execution;
using Old8Lang.ExternProviders;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;
using System.Collections;
using System.Reflection;
using Old8Lang.LangParser;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    /// <summary>
    /// 释放枚举器（仅当它实现 IDisposable，如同步生成器 IlSyncGenerator）。
    /// <paramref name="loadEnumerator"/> 负责发射加载枚举器的指令。
    /// </summary>
    private void EmitDisposeEnumerator(Action loadEnumerator)
    {
        var disposeDoneLabel = ilGenerator.DefineLabel();
        var disposableLocal = ilGenerator.DeclareLocal(typeof(IDisposable));
        loadEnumerator();
        ilGenerator.Emit(OpCodes.Isinst, typeof(IDisposable));
        ilGenerator.Emit(OpCodes.Stloc, disposableLocal);
        ilGenerator.Emit(OpCodes.Ldloc, disposableLocal);
        ilGenerator.Emit(OpCodes.Brfalse, disposeDoneLabel);
        ilGenerator.Emit(OpCodes.Ldloc, disposableLocal);
        ilGenerator.Emit(OpCodes.Callvirt, typeof(IDisposable).GetMethod(nameof(IDisposable.Dispose))!);
        ilGenerator.MarkLabel(disposeDoneLabel);
    }

    /// <summary>
    /// 对象解构把栈顶字段值写入目标绑定：捕获槽按槽位写入、已有局部/字段/形参按原类型还原、
    /// 新变量按 object 声明。逐项赋值，中途失败时已完成的绑定保留。
    /// </summary>
    private void EmitDestructuredObjectFieldStore(string aliasName, SourcePosition position)
    {
        var valueLocal = ilGenerator.DeclareLocal(typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, valueLocal);

        if (local.TryGetSharedCapturedLocal(aliasName, out var sharedCaptured))
        {
            local.EmitLoadSharedCaptureCell(ilGenerator, sharedCaptured);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
            local.EmitMarkDeletionFlagValid(ilGenerator, aliasName);
            return;
        }

        if (local.TryGetCapturedLocal(aliasName, out var captured))
        {
            if (captured.DirectField is { } directField)
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
                ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
                IlTypeCoercion.Emit(ilGenerator, typeof(object), directField.FieldType);
                ilGenerator.Emit(OpCodes.Stfld, directField);
            }
            else
            {
                local.EmitLoadCapturedStoreTarget(ilGenerator, captured);
                ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }

            local.EmitMarkDeletionFlagValid(ilGenerator, aliasName);
            return;
        }

        if (!local.LocalVar.ContainsKey(aliasName) && !local.ArgumentIndices.ContainsKey(aliasName) &&
            local.FieldVar.TryGetValue(aliasName, out var fieldInfo))
        {
            if (!fieldInfo.IsStatic)
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
            }

            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            IlTypeCoercion.Emit(ilGenerator, typeof(object), fieldInfo.FieldType);
            ilGenerator.Emit(fieldInfo.IsStatic ? OpCodes.Stsfld : OpCodes.Stfld, fieldInfo);
            return;
        }

        if (local.ArgumentIndices.TryGetValue(aliasName, out var argIndex))
        {
            var parameterType = local.GetVarType(aliasName) ?? typeof(object);
            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            IlTypeCoercion.Emit(ilGenerator, typeof(object), parameterType);
            if (argIndex <= 255) ilGenerator.Emit(OpCodes.Starg_S, (byte)argIndex);
            else ilGenerator.Emit(OpCodes.Starg, argIndex);
            local.EmitMarkDeletionFlagValid(ilGenerator, aliasName);
            return;
        }

        // 顶层脚本里被其他函数读取的绑定是全局槽：必须走全局写入，
        // 否则后续引用会被判为「未声明」。
        if (!local.LocalVar.ContainsKey(aliasName) && local.Globals is { } globals &&
            (globals.IsSlotScoped(aliasName) || (!local.IsTopLevelScope && globals.IsGlobalScoped(aliasName))))
        {
            var slotName = globals.ResolveSlotName(aliasName);
            globals.Promote(slotName);
            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitStoreGlobal(
                ilGenerator, local, slotName, globals.GetType(slotName), typeof(object));
            return;
        }

        var existingLocal = local.AsyncStateMachineGenerator is null ? local.GetLocalVar(aliasName) : null;
        var targetType = existingLocal?.LocalType ?? local.GetVarType(aliasName);
        if (targetType is not null && targetType != typeof(object) && targetType != typeof(void))
        {
            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            IlTypeCoercion.Emit(ilGenerator, typeof(object), targetType);
            local.StoreVariable(ilGenerator, aliasName, position);
            local.EmitMarkDeletionFlagValid(ilGenerator, aliasName);
            return;
        }

        local.DefineVariable(ilGenerator, aliasName, typeof(object));
        ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
        local.StoreVariable(ilGenerator, aliasName, position);
        local.EmitMarkDeletionFlagValid(ilGenerator, aliasName);
    }

}
