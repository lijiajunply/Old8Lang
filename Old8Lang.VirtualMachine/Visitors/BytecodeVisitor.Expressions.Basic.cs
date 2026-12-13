using Old8Lang.AST.Expression;
using Old8Lang.Bytecode.Core;
using Old8Lang.Error;

namespace Old8Lang.AST.Visitor;

/// <summary>
/// BytecodeVisitor - 基础表达式
/// </summary>
public partial class BytecodeVisitor
{
    public Instruction? VisitLangId(LangId node)
    {
        MarkPosition(node);
        string varName = node.IdName;

        // 检查是否是局部变量
        if (_compiler.IsLocalVariable(varName))
        {
            int localIndex = _compiler.GetLocalIndex(varName);
            Emit(OpCode.LoadLocal, localIndex);
            EmitDeletionGuard(varName);
        }
        // 检查是否是类名（优先于实例字段检查）
        else if (_compiler.IsClassName(varName))
        {
            // 这是一个类名，应该作为全局变量加载（类元数据）
            Emit(OpCode.LoadGlobal, varName);
        }
        // 静态字段属于类型本身：先加载类元数据再取字段，不能把首个参数当作 this。
        // 声明类型可能是本类，也可能是声明该静态字段的 mixin 静态外壳（裸名与限定名共享存储）。
        else if (_compiler.IsStaticClassField(varName))
        {
            Emit(OpCode.LoadGlobal, _compiler.GetStaticFieldOwner(varName)!);
            Emit(OpCode.GetField, varName);
        }
        // 检查是否是当前类的字段
        else if (_compiler.IsClassField(varName))
        {
            // 这是一个字段访问：this.field
            // 加载 this（第一个局部变量）
            Emit(OpCode.LoadLocal, 0);

            // 加载字段
            Emit(OpCode.GetField, varName);
        }
        // 静态类本身作为一等值（如 value <- Task / a <- Assert / t <- Thread）：
        // 编译期改写为带前缀的原生调用，运行期产出 VmStaticClassValue。
        else if (!_compiler.IsGlobalVariable(varName) &&
                 (Bytecode.VmStaticClassRegistry.IsStaticClass(varName) ||
                  varName is "TaskCompletionSource" or "CancellationTokenSource"))
        {
            Emit(OpCode.CallNative, new object[] { 0, Bytecode.VmStaticClassRegistry.StaticClassValuePrefix + varName });
        }
        else
        {
            // 全局变量
            Emit(OpCode.LoadGlobal, varName);
            EmitDeletionGuard(varName);
        }

        return null;
    }

    /// <summary>
    /// 变量可能被 `del` 过时，在读取后检测删除标记。
    /// 没有任何 del 的程序不产生额外指令。
    /// </summary>
    private void EmitDeletionGuard(string varName)
    {
        if (_compiler.MayBeDeleted(varName))
        {
            Emit(OpCode.EnsureNotDeleted, varName);
        }
    }
}
