using Old8Lang.InstanceMethods.Core;
using System.Reflection.Emit;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;
using Old8Lang.Runtime;
using System.Reflection;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from CompilerVisitor.SetValueToIl.</summary>
public partial class CompilerVisitor
{

    /// <summary>
    /// 把求值栈顶的委托写入 <paramref name="idName"/> 对应的共享捕获单元、外层捕获槽或当前局部槽位。
    /// </summary>
    private void EmitAssignDelegateToLocalSlot(string idName)
    {
        if (local.TryGetSharedCapturedLocal(idName, out var sharedCaptured))
        {
            // 委托调用按局部槽类型选择调用路径，须与共享环境中的新绑定一致。
            UpdateSharedCapturedSlotType(idName, sharedCaptured, typeof(Delegate));
            var assignedDelegate = ilGenerator.DeclareLocal(typeof(Delegate));
            ilGenerator.Emit(OpCodes.Stloc, assignedDelegate);
            local.EmitLoadSharedCaptureCell(ilGenerator, sharedCaptured);
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            ilGenerator.Emit(OpCodes.Ldloc, assignedDelegate);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }
        else if (local.TryGetCapturedLocal(idName, out var captured))
        {
            // RHS 按旧绑定求值一次，再写回原捕获槽；新建同名局部会被捕获读取遮蔽。
            var assignedDelegate = ilGenerator.DeclareLocal(typeof(Delegate));
            ilGenerator.Emit(OpCodes.Stloc, assignedDelegate);
            if (captured.DirectField is { } directField)
            {
                ilGenerator.Emit(OpCodes.Ldarg_0);
                ilGenerator.Emit(OpCodes.Ldloc, assignedDelegate);
                if (directField.FieldType != typeof(object) && directField.FieldType != typeof(Delegate))
                {
                    ilGenerator.Emit(OpCodes.Castclass, directField.FieldType);
                }
                ilGenerator.Emit(OpCodes.Stfld, directField);
            }
            else
            {
                local.EmitLoadCapturedStoreTarget(ilGenerator, captured);
                ilGenerator.Emit(OpCodes.Ldloc, assignedDelegate);
                ilGenerator.Emit(OpCodes.Stelem_Ref);
            }
        }
        else
        {
            var lambdaLocal = local.GetOrCreateLocalVar(ilGenerator, idName, typeof(Delegate));
            ilGenerator.Emit(OpCodes.Stloc, lambdaLocal);
            local.EmitMarkDeletionFlagValid(ilGenerator, idName);
        }
    }
}
