using System.Collections;
using System.Reflection.Emit;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Statement;

/// <summary>
/// ForInStatement 的执行/编译辅助实现（阶段 2 从语法节点迁出）。
/// </summary>
internal static class ForInStatementCompilerExtensions
{
    extension(ForInStatement node)
    {
        /// <summary>
        /// 生成字典类型的IL代码，使用更简单可靠的方式
        /// </summary>
        internal void GenerateDictionaryIl(ILGenerator ilGenerator, LocalManager local)
        {
            // 保存字典到局部变量
            node.Expression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var dictLocal = ilGenerator.DeclareLocal(typeof(Dictionary<object, object>));
            ilGenerator.Emit(OpCodes.Stloc, dictLocal);

            // 获取字典的Keys集合
            var keysProperty = typeof(Dictionary<object, object>).GetProperty("Keys")!;
            var keysGetMethod = keysProperty.GetGetMethod()!;

            // 获取Keys集合的IEnumerable接口
            var enumerableType = typeof(IEnumerable);
            ilGenerator.Emit(OpCodes.Ldloc, dictLocal);
            ilGenerator.Emit(OpCodes.Callvirt, keysGetMethod);

            // 获取Keys集合的枚举器
            var keysEnumerator = ilGenerator.DeclareLocal(typeof(IEnumerator));
            var keysGetEnumeratorMethod = enumerableType.GetMethod("GetEnumerator")!;
            ilGenerator.Emit(OpCodes.Callvirt, keysGetEnumeratorMethod);
            ilGenerator.Emit(OpCodes.Stloc, keysEnumerator);

            // 在循环外部声明键和值的局部变量
            var keyLocal = ilGenerator.DeclareLocal(typeof(object));
            LocalBuilder? valueLocal = null;
            if (node.Ids.Count > 1)
            {
                valueLocal = ilGenerator.DeclareLocal(typeof(object));
            }

            // 定义循环标签
            var loopStart = ilGenerator.DefineLabel();
            var loopEnd = ilGenerator.DefineLabel();
            var continueLabel = ilGenerator.DefineLabel();

            // 保存当前的break和continue标签
            var oldBreakLabel = local.BreakLabel;
            var oldContinueLabel = local.ContinueLabel;

            // 设置当前循环的break和continue标签
            local.BreakLabel = loopEnd;
            local.ContinueLabel = continueLabel;

            // 循环开始
            ilGenerator.MarkLabel(loopStart);

            // 调用MoveNext
            var moveNextMethod = typeof(IEnumerator).GetMethod("MoveNext")!;
            ilGenerator.Emit(OpCodes.Ldloc, keysEnumerator);
            ilGenerator.Emit(OpCodes.Callvirt, moveNextMethod);
            ilGenerator.Emit(OpCodes.Brfalse, loopEnd);

            // 获取当前键
            var currentProperty = typeof(IEnumerator).GetProperty("Current")!;
            var getCurrentMethod = currentProperty.GetGetMethod()!;
            ilGenerator.Emit(OpCodes.Ldloc, keysEnumerator);
            ilGenerator.Emit(OpCodes.Callvirt, getCurrentMethod);
            ilGenerator.Emit(OpCodes.Stloc, keyLocal);

            // 获取字典的索引器方法（单标识符要取键对应的值组装二元素元组）
            var itemProperty = typeof(Dictionary<object, object>).GetProperty("Item")!;
            var getItemMethod = itemProperty.GetGetMethod()!;

            if (node.Ids.Count > 1)
            {
                // 多标识符（键值对遍历）：第一个标识符绑定键
                if (node.Ids[0].IdName != "_")
                {
                    if (local.AsyncStateMachineGenerator != null)
                    {
                        local.DefineVariable(ilGenerator, node.Ids[0].IdName, typeof(object));
                        ilGenerator.Emit(OpCodes.Ldloc, keyLocal);
                        local.StoreVariable(ilGenerator, node.Ids[0].IdName, node.Position);
                    }
                    else
                    {
                        local.AddLocalVar(node.Ids[0].IdName, keyLocal);
                        local.EmitMarkDeletionFlagValid(ilGenerator, node.Ids[0].IdName);
                    }
                }

                // 加载字典和键，调用索引器获取值
                ilGenerator.Emit(OpCodes.Ldloc, dictLocal);
                ilGenerator.Emit(OpCodes.Ldloc, keyLocal);
                ilGenerator.Emit(OpCodes.Callvirt, getItemMethod);

                // 保存值到局部变量
                ilGenerator.Emit(OpCodes.Stloc, valueLocal!);

                // 将值添加到局部变量管理器；`_` 是弃元，不建立循环变量绑定。
                if (node.Ids[1].IdName != "_")
                {
                    if (local.AsyncStateMachineGenerator != null)
                    {
                        local.DefineVariable(ilGenerator, node.Ids[1].IdName, typeof(object));
                        ilGenerator.Emit(OpCodes.Ldloc, valueLocal!);
                        local.StoreVariable(ilGenerator, node.Ids[1].IdName, node.Position);
                    }
                    else
                    {
                        local.AddLocalVar(node.Ids[1].IdName, valueLocal!);
                        local.EmitMarkDeletionFlagValid(ilGenerator, node.Ids[1].IdName);
                    }
                }
            }
            else
            {
                // 单标识符：与解释器/VM 一致，循环变量是二元素键值对元组（[0] 键、[1] 值）。
                // 解释器产出 TupleLangValue，IL 侧用原生 ValueTuple<object, object> 承载。
                var pairLocal = ilGenerator.DeclareLocal(typeof(object));
                if (node.Ids[0].IdName != "_")
                {
                    var pairValueLocal = ilGenerator.DeclareLocal(typeof(object));
                    ilGenerator.Emit(OpCodes.Ldloc, dictLocal);
                    ilGenerator.Emit(OpCodes.Ldloc, keyLocal);
                    ilGenerator.Emit(OpCodes.Callvirt, getItemMethod);
                    ilGenerator.Emit(OpCodes.Stloc, pairValueLocal);

                    var pairType = typeof(ValueTuple<object, object>);
                    ilGenerator.Emit(OpCodes.Ldloc, keyLocal);
                    ilGenerator.Emit(OpCodes.Ldloc, pairValueLocal);
                    ilGenerator.Emit(OpCodes.Newobj,
                        pairType.GetConstructor([typeof(object), typeof(object)])!);
                    ilGenerator.Emit(OpCodes.Box, pairType);
                    ilGenerator.Emit(OpCodes.Stloc, pairLocal);

                    if (local.AsyncStateMachineGenerator != null)
                    {
                        local.DefineVariable(ilGenerator, node.Ids[0].IdName, typeof(object));
                        ilGenerator.Emit(OpCodes.Ldloc, pairLocal);
                        local.StoreVariable(ilGenerator, node.Ids[0].IdName, node.Position);
                    }
                    else
                    {
                        local.AddLocalVar(node.Ids[0].IdName, pairLocal);
                        local.EmitMarkDeletionFlagValid(ilGenerator, node.Ids[0].IdName);
                    }
                }
            }

            // 生成循环体
            node.Body.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));

            // 继续标签
            ilGenerator.MarkLabel(continueLabel);

            // 跳回循环开始
            ilGenerator.Emit(OpCodes.Br, loopStart);

            // 循环结束
            ilGenerator.MarkLabel(loopEnd);

            // 恢复之前的break和continue标签
            local.BreakLabel = oldBreakLabel;
            local.ContinueLabel = oldContinueLabel;
        }
    }
}
