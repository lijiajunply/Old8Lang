using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Bytecode.Core;
using Old8Lang.Compiler;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.TypeSystem;
using Old8Lang.Semantic;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from BytecodeVisitor.Statements.Basic.</summary>
public partial class BytecodeVisitor
{

    private void EmitStagedTuplePattern(IReadOnlyList<LangExpression> pattern, string tempName)
    {
        Emit(OpCode.LoadConst, _compiler.AddConstant(pattern.Count));
        Emit(OpCode.CallNative, new object[] { 2, "__tuple_destructure_fixed" });

        int stagedLocal = _compiler.AllocateLocal(tempName);
        Emit(OpCode.StoreLocal, stagedLocal);

        EmitValidateNestedTupleBranches(pattern, stagedLocal);

        for (int i = 0; i < pattern.Count; i++)
        {
            Emit(OpCode.LoadLocal, stagedLocal);
            Emit(OpCode.LoadConst, _compiler.AddConstant(i));
            Emit(OpCode.GetIndex);

            switch (pattern[i])
            {
                case LangId id:
                    // `_` 位置：弃元，只取出元素后丢弃
                    if (id.IdName == "_")
                    {
                        Emit(OpCode.Pop);
                        break;
                    }

                    EmitBindingWriteBack(id.IdName);
                    break;

                case TupleLiteralExpression nested:
                    EmitStagedTuplePattern(nested.Elements, "<temp_nested_destruct>");
                    break;

                case TupleLangValue nested:
                    EmitStagedTuplePattern(nested.Elements, "<temp_nested_destruct>");
                    break;

                default:
                    _compiler.FreeLocal(stagedLocal);
                    throw new NotSupportedException("元组解构赋值只支持变量名和嵌套元组");
            }
        }

        _compiler.FreeLocal(stagedLocal);
    }

    /// <summary>
    /// 写回之前的嵌套预校验：对整棵嵌套元组模式逐层调用共享长度校验，但不写任何目标。
    /// 任一层元素不足都会在第一次写入前抛出同样的错误。
    /// </summary>
    private void EmitValidateNestedTupleBranches(IReadOnlyList<LangExpression> pattern, int stagedLocal)
    {
        for (int i = 0; i < pattern.Count; i++)
        {
            var nested = pattern[i] switch
            {
                TupleLiteralExpression nestedPattern => nestedPattern.Elements,
                TupleLangValue nestedPattern => (IReadOnlyList<LangExpression>)nestedPattern.Elements,
                _ => null
            };
            if (nested is null) continue;

            Emit(OpCode.LoadLocal, stagedLocal);
            Emit(OpCode.LoadConst, _compiler.AddConstant(i));
            Emit(OpCode.GetIndex);
            Emit(OpCode.LoadConst, _compiler.AddConstant(nested.Count));
            Emit(OpCode.CallNative, new object[] { 2, "__tuple_destructure_fixed" });
            int nestedStaged = _compiler.AllocateLocal("<temp_validate_nested_tuple>");
            Emit(OpCode.StoreLocal, nestedStaged);
            EmitValidateNestedTupleBranches(nested, nestedStaged);
            _compiler.FreeLocal(nestedStaged);
        }
    }

    /// <summary>
    /// 生成数组剩余解构 <c>[head, ..tail] &lt;- 来源</c> 的字节码：
    /// 来源只求值一次，经共享运行时校验长度并暂存定长元素与独立尾部列表，再逐个写回目标。
    /// </summary>
    private void EmitRestDestructuring(SetStatement node, ArrayDestructuringPattern pattern)
    {
        node.Value.Accept(this);
        Emit(OpCode.LoadConst, _compiler.AddConstant(pattern.Targets.Count));
        Emit(OpCode.LoadConst, _compiler.AddConstant(!pattern.Rest.IsDiscard));
        Emit(OpCode.CallNative, new object[] { 3, "__rest_destructure" });

        int stagedLocal = _compiler.AllocateLocal("<temp_rest_destruct>");
        Emit(OpCode.StoreLocal, stagedLocal);

        for (int index = 0; index < pattern.Targets.Count; index++)
        {
            var target = pattern.Targets[index];
            if (target.IsDiscard) continue;

            Emit(OpCode.LoadLocal, stagedLocal);
            Emit(OpCode.LoadConst, _compiler.AddConstant(index));
            Emit(OpCode.GetIndex);
            EmitBindingWriteBack(target.Name);
        }

        if (!pattern.Rest.IsDiscard)
        {
            Emit(OpCode.LoadLocal, stagedLocal);
            Emit(OpCode.LoadConst, _compiler.AddConstant(pattern.Targets.Count));
            Emit(OpCode.GetIndex);
            EmitBindingWriteBack(pattern.Rest.Name);
        }

        _compiler.FreeLocal(stagedLocal);
    }

    /// <summary>
    /// 把栈顶值写回一个已绑定/待绑定的名字：先做与普通赋值一致的只读与注解守卫，
    /// 再按目标变量的实际存储位置发写回指令（局部槽 → 闭包捕获的共享单元 → 全局表 →
    /// 主函数顶层新全局 → 其余作用域新局部）。
    /// 栈约定：进入时栈顶是待写入值，退出时该值已被消费。
    /// </summary>
    /// <remarks>
    /// 解构（<c>[head, ..tail] &lt;- 来源</c>）与 select 接收分支（<c>case v from ch</c>）
    /// 都走这条统一路径。此前 select 只认局部槽，命中全局/捕获变量时会新开一个局部槽，
    /// 结果值留在函数里出不去。
    /// </remarks>
    private void EmitBindingWriteBack(string name)
    {
        if (_compiler.IsReadonlyName(name))
        {
            // 与普通赋值一致：先移除待写入值再抛结构化 TypeError，避免残留栈值。
            Emit(OpCode.Pop);
            var readonlyMsg = $"不能修改 const 变量 '{name}'（只读变量不可重新赋值）";
            Emit(OpCode.ThrowError, new object[] { "type", readonlyMsg });
            return;
        }

        // 已绑定变量沿用其声明注解：解构/接收写入与普通赋值一样受既有类型约束。
        EmitBindingTypeCheck(name);

        if (_compiler.IsLocalVariable(name))
        {
            Emit(OpCode.StoreLocal, _compiler.GetLocalIndex(name));
        }
        else if (_compiler.IsCapturedVariable(name))
        {
            Emit(OpCode.StoreGlobal, name);
        }
        else if (_compiler.IsGlobalVariable(name))
        {
            Emit(OpCode.StoreGlobal, name);
        }
        else if (_compiler.IsClassField(name))
        {
            // SetField 期望栈顶为 value、其下为对象
            EmitBareFieldStoreTarget(name);
        }
        else if (_compiler.IsInMainFunctionTopLevel())
        {
            _compiler.DeclareGlobalVariable(name);
            Emit(OpCode.StoreGlobal, name);
        }
        else
        {
            Emit(OpCode.StoreLocal, _compiler.DeclareLocalVariable(name));
        }
    }

    /// <summary>
    /// 裸名读取当前类（含父类链）的字段。
    /// </summary>
    /// <remarks>
    /// 实例字段走 <c>this.field</c>；静态字段走声明类的类级存储
    /// （<c>LoadGlobal 声明类</c> + <c>GetField</c>），不复制字段。
    /// 在实例方法体内若子类用同名声明的实例字段遮蔽父类静态字段，实例字段优先。
    /// 静态方法体没有 <c>this</c>，静态字段必须按类级路径访问。
    /// </remarks>
    private void EmitBareFieldLoad(string name)
    {
        var staticOwner = _compiler.GetStaticFieldOwner(name);
        var prefersInstanceField = _compiler.IsInstanceFieldInClassChain(name) &&
                                   _compiler.IsCompilingClassMethodBody;

        if (staticOwner is not null && !prefersInstanceField)
        {
            Emit(OpCode.LoadGlobal, staticOwner);
        }
        else
        {
            // 实例字段：加载 this（实例方法的第一个局部变量）
            Emit(OpCode.LoadLocal, 0);
        }

        Emit(OpCode.GetField, name);
    }

    /// <summary>
    /// 裸名写入当前类（含父类链）的字段；进入时栈顶是待写入值，退出时值已写入字段。
    /// </summary>
    private void EmitBareFieldStoreTarget(string name)
    {
        var staticOwner = _compiler.GetStaticFieldOwner(name);
        var prefersInstanceField = _compiler.IsInstanceFieldInClassChain(name) &&
                                   _compiler.IsCompilingClassMethodBody;

        if (staticOwner is not null && !prefersInstanceField)
        {
            Emit(OpCode.LoadGlobal, staticOwner);
        }
        else
        {
            Emit(OpCode.LoadLocal, 0);
        }

        // SetField 期望栈布局（从栈顶到栈底）：value, object
        Emit(OpCode.Swap);
        Emit(OpCode.SetField, name);
    }

    /// <summary>
    /// 写回目标若已带类型注解（局部/捕获/全局），在写回前做与普通赋值一致的检查；
    /// 注解可能已被运行期 del 清除，此时按无注解处理。
    /// 栈要求：进入时栈顶为待写入值，退出时该值仍在栈顶。
    /// </summary>
    private void EmitBindingTypeCheck(string name)
    {
        string? typeToCheck = null;
        if (_compiler.IsLocalVariable(name))
        {
            typeToCheck = _compiler.GetLocalType(name);
        }
        else if (_compiler.IsCapturedVariable(name))
        {
            typeToCheck = _compiler.GetCapturedVariableType(name);
        }
        else if (_compiler.IsGlobalVariable(name))
        {
            typeToCheck = _compiler.GetGlobalVariableType(name);
        }

        if (DeletionAnalysis.IsConstAnnotation(typeToCheck))
            typeToCheck = typeToCheck!["const".Length..].Trim();

        if (string.IsNullOrEmpty(typeToCheck)) return;

        var clearedOperand = _compiler.IsLocalVariable(name)
            ? (object)_compiler.GetLocalIndex(name)
            : name;
        Emit(OpCode.LoadAnnotationCleared, clearedOperand);
        int skipClearedJump = GetCurrentPosition();
        Emit(OpCode.JumpIfTrue, -1);

        // AssertType 不匹配时先弹出栈顶值再抛结构化 TypeError（同普通赋值守卫），
        // 匹配时原值留在栈上供后续 Store 消费。
        Emit(OpCode.AssertType, new object[] { typeToCheck, name });

        PatchJump(skipClearedJump, GetCurrentPosition());
    }
}
