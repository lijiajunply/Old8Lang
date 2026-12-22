using System.Collections;
using System.Reflection.Emit;
using Old8Lang.Compiler.CodeGeneration;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.Linq;

/// <summary>Partial implementation split from LinqExpression.Compiler.</summary>
internal static partial class LinqExpressionRuntimeExtensions
{




    /// <summary>
    /// 静态方法：将值转换为 IEnumerable（用于 Join 子句中的内部数据源）
    /// </summary>
    internal static void ConvertToEnumerableStatic(ILGenerator ilGenerator)
    {
        // 调用辅助方法进行转换
        ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod("ConvertToEnumerable")!);
    }

    private static void EmitUnwrapQueryExpression(LangExpression expression,
        ILGenerator il, LocalManager local)
    {
        var type = expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (type.IsValueType) il.Emit(OpCodes.Box, type);
        il.Emit(OpCodes.Call, typeof(InstanceMethods.Core.IlValueBridge)
            .GetMethod(nameof(InstanceMethods.Core.IlValueBridge.UnwrapDynamic))!);
    }


    /// <summary>
    /// 获取或创建范围变量的局部变量
    /// </summary>
    internal static LocalBuilder GetOrCreateRangeVariable(ILGenerator ilGenerator, LocalManager local, string variableName)
    {
        // 检查是否已经存在
        var existingVar = local.GetLocalVar(variableName);
        if (existingVar != null)
        {
            return existingVar;
        }

        // 创建新的局部变量
        var newLocal = ilGenerator.DeclareLocal(typeof(LangValueType));
        local.LocalVar[variableName] = newLocal;
        return newLocal;
    }

    /// <summary>
    /// 将结果转换为 ListLangValue
    /// </summary>
    internal static void ConvertToListLangValue(ILGenerator ilGenerator)
    {
        // 栈顶是 List<object> 或 IEnumerable
        // 需要转换为 ListLangValue

        // 调用辅助方法
        ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod("ConvertToListLangValue")!);
    }

    /// <summary>
    /// 生成将 object 转换为 LangValueType 的 IL 代码
    /// </summary>
    internal static void GenerateConvertToLangValue(ILGenerator ilGenerator)
    {
        // 调用辅助方法
        ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod("ConvertToLangValue")!);
    }

    /// <summary>
    /// 生成将 LangValueType 转换为 object 的 IL 代码
    /// </summary>
    internal static void GenerateConvertFromLangValue(ILGenerator ilGenerator)
    {
        // 调用辅助方法
        ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod("ConvertFromLangValue")!);
    }

    /// <summary>
    /// 生成判断 LangValueType 是否为真的 IL 代码
    /// </summary>
    internal static void GenerateIsTruthy(ILGenerator ilGenerator, Type conditionType)
    {
        // 条件可能是 LangValueType（语言值比较）也可能是原生 bool（object 静态类型的比较），
        // 值类型必须先装箱；运行期助手统一接受 object?。
        if (conditionType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, conditionType);
        }

        ilGenerator.Emit(OpCodes.Call, typeof(LinqStreamingHelper).GetMethod(nameof(LinqStreamingHelper.IsTruthy))!);
    }
    extension(LinqExpression node)
    {
        /// <summary>
        /// 生成 GroupBy 子句的 IL 代码
        /// </summary>
        internal void GenerateGroupByClauseIL(GroupByClause groupByClause, ILGenerator ilGenerator, LocalManager local)
        {
            // 栈顶是 IEnumerable
            // 创建分组字典
            var groupDictLocal = ilGenerator.DeclareLocal(typeof(Dictionary<object, List<object>>));
            var dictCtor = typeof(Dictionary<object, List<object>>).GetConstructor(Type.EmptyTypes)!;
            ilGenerator.Emit(OpCodes.Newobj, dictCtor);
            ilGenerator.Emit(OpCodes.Stloc, groupDictLocal);

            // 获取枚举器
            var enumeratorLocal = ilGenerator.DeclareLocal(typeof(IEnumerator));
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerable).GetMethod("GetEnumerator")!);
            ilGenerator.Emit(OpCodes.Stloc, enumeratorLocal);

            // 预先声明循环内使用的局部变量
            var currentLocal = ilGenerator.DeclareLocal(typeof(object));
            var keyLocal = ilGenerator.DeclareLocal(typeof(object));
            var elementLocal = ilGenerator.DeclareLocal(typeof(object));
            GetOrCreateRangeVariable(ilGenerator, local, node.FromClause.RangeVariable);

            // 循环标签
            var loopStart = ilGenerator.DefineLabel();
            var loopEnd = ilGenerator.DefineLabel();

            // 开始循环
            ilGenerator.MarkLabel(loopStart);
            ilGenerator.Emit(OpCodes.Ldloc, enumeratorLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetMethod("MoveNext")!);
            ilGenerator.Emit(OpCodes.Brfalse, loopEnd);

            // 获取当前元素
            ilGenerator.Emit(OpCodes.Ldloc, enumeratorLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetProperty("Current")!.GetMethod!);

            // 保存当前元素到局部变量
            ilGenerator.Emit(OpCodes.Stloc, currentLocal);

            // 将当前元素转换为LangValueType并存储到范围变量
            node.EmitBindRow(ilGenerator, local, currentLocal, null);

            // 计算分组键
            groupByClause.KeyExpression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var keyType = groupByClause.KeyExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (keyType.IsValueType) ilGenerator.Emit(OpCodes.Box, keyType);
            ilGenerator.Emit(OpCodes.Call, typeof(InstanceMethods.Core.IlValueBridge)
                .GetMethod(nameof(InstanceMethods.Core.IlValueBridge.UnwrapDynamic))!);
            ilGenerator.Emit(OpCodes.Stloc, keyLocal);

            // 计算分组元素
            groupByClause.ElementExpression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            var elementType = groupByClause.ElementExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
            if (elementType.IsValueType) ilGenerator.Emit(OpCodes.Box, elementType);
            ilGenerator.Emit(OpCodes.Call, typeof(InstanceMethods.Core.IlValueBridge)
                .GetMethod(nameof(InstanceMethods.Core.IlValueBridge.UnwrapDynamic))!);
            ilGenerator.Emit(OpCodes.Stloc, elementLocal);

            // 调用辅助方法添加到分组
            ilGenerator.Emit(OpCodes.Ldloc, groupDictLocal);
            ilGenerator.Emit(OpCodes.Ldloc, keyLocal);
            ilGenerator.Emit(OpCodes.Ldloc, elementLocal);
            ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod("AddToGroup")!);

            // 继续循环
            ilGenerator.Emit(OpCodes.Br, loopStart);

            // 循环结束
            ilGenerator.MarkLabel(loopEnd);

            // 将分组字典转换为列表
            ilGenerator.Emit(OpCodes.Ldloc, groupDictLocal);
            ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod("GroupDictToList")!);
        }

        /// <summary>
        /// 生成 Join 子句的 IL 代码
        /// 支持 Inner Join 和 Group Join
        /// </summary>
        internal void GenerateJoinClauseIL(JoinClause joinClause, ILGenerator ilGenerator, LocalManager local)
        {
            // 栈顶是外部数据源的 IEnumerable
            // 保存外部数据源
            var outerSourceLocal = ilGenerator.DeclareLocal(typeof(List<object>));
            ilGenerator.Emit(OpCodes.Newobj, typeof(List<object>).GetConstructor(Type.EmptyTypes)!);
            ilGenerator.Emit(OpCodes.Stloc, outerSourceLocal);

            // 将外部数据源复制到列表
            var outerEnumeratorLocal = ilGenerator.DeclareLocal(typeof(IEnumerator));
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerable).GetMethod("GetEnumerator")!);
            ilGenerator.Emit(OpCodes.Stloc, outerEnumeratorLocal);

            var copyOuterLoopStart = ilGenerator.DefineLabel();
            var copyOuterLoopEnd = ilGenerator.DefineLabel();

            ilGenerator.MarkLabel(copyOuterLoopStart);
            ilGenerator.Emit(OpCodes.Ldloc, outerEnumeratorLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetMethod("MoveNext")!);
            ilGenerator.Emit(OpCodes.Brfalse, copyOuterLoopEnd);

            ilGenerator.Emit(OpCodes.Ldloc, outerSourceLocal);
            ilGenerator.Emit(OpCodes.Ldloc, outerEnumeratorLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetProperty("Current")!.GetMethod!);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetMethod("Add")!);

            ilGenerator.Emit(OpCodes.Br, copyOuterLoopStart);
            ilGenerator.MarkLabel(copyOuterLoopEnd);

            // 创建结果列表
            var resultLocal = ilGenerator.DeclareLocal(typeof(List<object>));
            ilGenerator.Emit(OpCodes.Newobj, typeof(List<object>).GetConstructor(Type.EmptyTypes)!);
            ilGenerator.Emit(OpCodes.Stloc, resultLocal);

            // 获取或创建范围变量
            _ = GetOrCreateRangeVariable(ilGenerator, local, node.FromClause.RangeVariable);

            // 预先声明循环内使用的局部变量（避免在循环内重复声明）
            var outerIndexLocal = ilGenerator.DeclareLocal(typeof(int));
            var outerItemLocal = ilGenerator.DeclareLocal(typeof(object));
            var outerKeyLocal = ilGenerator.DeclareLocal(typeof(object));
            var innerIndexLocal = ilGenerator.DeclareLocal(typeof(int));
            var innerItemLocal = ilGenerator.DeclareLocal(typeof(object));
            var innerKeyLocal = ilGenerator.DeclareLocal(typeof(object));

            // 外部循环
            var outerLoopStart = ilGenerator.DefineLabel();
            var outerLoopEnd = ilGenerator.DefineLabel();
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
            ilGenerator.Emit(OpCodes.Stloc, outerIndexLocal);

            ilGenerator.MarkLabel(outerLoopStart);
            // 检查外部索引是否小于外部列表长度
            ilGenerator.Emit(OpCodes.Ldloc, outerIndexLocal);
            ilGenerator.Emit(OpCodes.Ldloc, outerSourceLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetProperty("Count")!.GetMethod!);
            ilGenerator.Emit(OpCodes.Bge, outerLoopEnd);

            // 获取外部元素
            ilGenerator.Emit(OpCodes.Ldloc, outerSourceLocal);
            ilGenerator.Emit(OpCodes.Ldloc, outerIndexLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetMethod("get_Item")!);
            ilGenerator.Emit(OpCodes.Stloc, outerItemLocal);

            // 设置外部范围变量
            node.EmitBindRow(ilGenerator, local, outerItemLocal, joinClause);

            // 加载内部数据源
            joinClause.InnerDataSource.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            ConvertToEnumerableStatic(ilGenerator);

            // 将内部数据源复制到列表
            var innerSourceLocal = ilGenerator.DeclareLocal(typeof(List<object>));
            ilGenerator.Emit(OpCodes.Newobj, typeof(List<object>).GetConstructor(Type.EmptyTypes)!);
            ilGenerator.Emit(OpCodes.Stloc, innerSourceLocal);

            var innerEnumeratorLocal = ilGenerator.DeclareLocal(typeof(IEnumerator));
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerable).GetMethod("GetEnumerator")!);
            ilGenerator.Emit(OpCodes.Stloc, innerEnumeratorLocal);

            var copyInnerLoopStart = ilGenerator.DefineLabel();
            var copyInnerLoopEnd = ilGenerator.DefineLabel();

            ilGenerator.MarkLabel(copyInnerLoopStart);
            ilGenerator.Emit(OpCodes.Ldloc, innerEnumeratorLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetMethod("MoveNext")!);
            ilGenerator.Emit(OpCodes.Brfalse, copyInnerLoopEnd);

            ilGenerator.Emit(OpCodes.Ldloc, innerSourceLocal);
            ilGenerator.Emit(OpCodes.Ldloc, innerEnumeratorLocal);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetProperty("Current")!.GetMethod!);
            ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetMethod("Add")!);

            ilGenerator.Emit(OpCodes.Br, copyInnerLoopStart);
            ilGenerator.MarkLabel(copyInnerLoopEnd);

            // 计算外部键
            joinClause.OuterKeyExpression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
            EmitUnwrapQueryExpression(joinClause.OuterKeyExpression, ilGenerator, local);
            ilGenerator.Emit(OpCodes.Stloc, outerKeyLocal);
            var innerRangeVarLocal = BindLinqVariable(ilGenerator, local, joinClause.RangeVariable);

            if (joinClause.IsGroupJoin && joinClause.GroupVariable != null)
            {
                // Group Join: 收集所有匹配的内部元素
                var matchingItemsLocal = ilGenerator.DeclareLocal(typeof(List<object>));
                ilGenerator.Emit(OpCodes.Newobj, typeof(List<object>).GetConstructor(Type.EmptyTypes)!);
                ilGenerator.Emit(OpCodes.Stloc, matchingItemsLocal);

                // 内部循环
                var innerLoopStart = ilGenerator.DefineLabel();
                var innerLoopEnd = ilGenerator.DefineLabel();
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
                ilGenerator.Emit(OpCodes.Stloc, innerIndexLocal);

                ilGenerator.MarkLabel(innerLoopStart);
                ilGenerator.Emit(OpCodes.Ldloc, innerIndexLocal);
                ilGenerator.Emit(OpCodes.Ldloc, innerSourceLocal);
                ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetProperty("Count")!.GetMethod!);
                ilGenerator.Emit(OpCodes.Bge, innerLoopEnd);

                // 获取内部元素
                ilGenerator.Emit(OpCodes.Ldloc, innerSourceLocal);
                ilGenerator.Emit(OpCodes.Ldloc, innerIndexLocal);
                ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetMethod("get_Item")!);
                ilGenerator.Emit(OpCodes.Stloc, innerItemLocal);

                // 设置内部范围变量
                ilGenerator.Emit(OpCodes.Ldloc, innerItemLocal);
                GenerateConvertToLangValue(ilGenerator);
                ilGenerator.Emit(OpCodes.Stloc, innerRangeVarLocal);

                // 计算内部键
                joinClause.InnerKeyExpression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                EmitUnwrapQueryExpression(joinClause.InnerKeyExpression, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Stloc, innerKeyLocal);

                // 比较键
                ilGenerator.Emit(OpCodes.Ldloc, outerKeyLocal);
                ilGenerator.Emit(OpCodes.Ldloc, innerKeyLocal);
                ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod("KeysEqual")!);
                var skipAddLabel = ilGenerator.DefineLabel();
                ilGenerator.Emit(OpCodes.Brfalse, skipAddLabel);

                // 键匹配，添加内部元素到匹配列表
                ilGenerator.Emit(OpCodes.Ldloc, matchingItemsLocal);
                ilGenerator.Emit(OpCodes.Ldloc, innerItemLocal);
                ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetMethod("Add")!);

                ilGenerator.MarkLabel(skipAddLabel);

                // 内部循环递增
                ilGenerator.Emit(OpCodes.Ldloc, innerIndexLocal);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
                ilGenerator.Emit(OpCodes.Add);
                ilGenerator.Emit(OpCodes.Stloc, innerIndexLocal);
                ilGenerator.Emit(OpCodes.Br, innerLoopStart);

                ilGenerator.MarkLabel(innerLoopEnd);

                // 设置分组变量
                var groupVarLocal = BindLinqVariable(ilGenerator, local, joinClause.GroupVariable);
                ilGenerator.Emit(OpCodes.Ldloc, matchingItemsLocal);
                ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod("ConvertToListLangValue")!);
                ilGenerator.Emit(OpCodes.Stloc, groupVarLocal);

                // 每一行保存自己的外部值和分组值，后续子句按当前行恢复。
                ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
                ilGenerator.Emit(OpCodes.Ldloc, outerItemLocal);
                ilGenerator.Emit(OpCodes.Ldstr, node.FromClause.RangeVariable);
                ilGenerator.Emit(OpCodes.Ldstr, joinClause.GroupVariable);
                ilGenerator.Emit(OpCodes.Ldloc, groupVarLocal);
                ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod(nameof(LinqCompilerHelper.AddRowBinding))!);
                ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetMethod("Add")!);
            }
            else
            {
                // Inner Join: 为每个匹配创建结果
                var innerLoopStart = ilGenerator.DefineLabel();
                var innerLoopEnd = ilGenerator.DefineLabel();
                ilGenerator.Emit(OpCodes.Ldc_I4_0);
                ilGenerator.Emit(OpCodes.Stloc, innerIndexLocal);

                ilGenerator.MarkLabel(innerLoopStart);
                ilGenerator.Emit(OpCodes.Ldloc, innerIndexLocal);
                ilGenerator.Emit(OpCodes.Ldloc, innerSourceLocal);
                ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetProperty("Count")!.GetMethod!);
                ilGenerator.Emit(OpCodes.Bge, innerLoopEnd);

                // 获取内部元素
                ilGenerator.Emit(OpCodes.Ldloc, innerSourceLocal);
                ilGenerator.Emit(OpCodes.Ldloc, innerIndexLocal);
                ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetMethod("get_Item")!);
                ilGenerator.Emit(OpCodes.Stloc, innerItemLocal);

                // 设置内部范围变量
                ilGenerator.Emit(OpCodes.Ldloc, innerItemLocal);
                GenerateConvertToLangValue(ilGenerator);
                ilGenerator.Emit(OpCodes.Stloc, innerRangeVarLocal);

                // 计算内部键
                joinClause.InnerKeyExpression.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
                EmitUnwrapQueryExpression(joinClause.InnerKeyExpression, ilGenerator, local);
                ilGenerator.Emit(OpCodes.Stloc, innerKeyLocal);

                // 比较键
                ilGenerator.Emit(OpCodes.Ldloc, outerKeyLocal);
                ilGenerator.Emit(OpCodes.Ldloc, innerKeyLocal);
                ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod("KeysEqual")!);
                var skipAddLabel = ilGenerator.DefineLabel();
                ilGenerator.Emit(OpCodes.Brfalse, skipAddLabel);

                // 键匹配时保存外部行和当前内层值。
                ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
                ilGenerator.Emit(OpCodes.Ldloc, outerItemLocal);
                ilGenerator.Emit(OpCodes.Ldstr, node.FromClause.RangeVariable);
                ilGenerator.Emit(OpCodes.Ldstr, joinClause.RangeVariable);
                ilGenerator.Emit(OpCodes.Ldloc, innerRangeVarLocal);
                ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod(nameof(LinqCompilerHelper.AddRowBinding))!);
                ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetMethod("Add")!);

                ilGenerator.MarkLabel(skipAddLabel);

                // 内部循环递增
                ilGenerator.Emit(OpCodes.Ldloc, innerIndexLocal);
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
                ilGenerator.Emit(OpCodes.Add);
                ilGenerator.Emit(OpCodes.Stloc, innerIndexLocal);
                ilGenerator.Emit(OpCodes.Br, innerLoopStart);

                ilGenerator.MarkLabel(innerLoopEnd);
            }

            // 外部循环递增
            ilGenerator.Emit(OpCodes.Ldloc, outerIndexLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Add);
            ilGenerator.Emit(OpCodes.Stloc, outerIndexLocal);
            ilGenerator.Emit(OpCodes.Br, outerLoopStart);

            ilGenerator.MarkLabel(outerLoopEnd);

            // 加载结果列表到栈上
            ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
        }

        /// <summary>
        /// 生成查询延续（into 子句）的 IL 代码
        /// </summary>
        internal void GenerateContinuationIL(QueryContinuation continuation, ILGenerator ilGenerator, LocalManager local)
        {
            // 栈顶是前一阶段的结果。延续变量代表每个元素，而不是整个结果集合；
            // 用独立查询上下文复用逐行绑定逻辑。
            var continuationNode = new LinqExpression(
                new FromClause(continuation.Variable, node.FromClause.DataSource),
                continuation.BodyClauses, continuation.TerminationClause, continuation.Continuation);

            continuationNode.WithLinqScope(ilGenerator, local, () =>
            {
                foreach (var clause in continuation.BodyClauses)
                    continuationNode.GenerateClauseIL(clause, ilGenerator, local);
                continuationNode.GenerateTerminationClauseIL(continuation.TerminationClause, ilGenerator, local);
                if (continuation.Continuation is not null)
                    continuationNode.GenerateContinuationIL(continuation.Continuation, ilGenerator, local);
            });
        }

        private void EmitBindRow(ILGenerator ilGenerator, LocalManager local,
            LocalBuilder row, LinqClause? stopBefore)
        {
            void Bind(string name, bool primary)
            {
                var slot = GetOrCreateRangeVariable(ilGenerator, local, name);
                ilGenerator.Emit(OpCodes.Ldloc, row);
                ilGenerator.Emit(OpCodes.Ldstr, name);
                ilGenerator.Emit(primary ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                ilGenerator.Emit(OpCodes.Call, typeof(LinqCompilerHelper).GetMethod(nameof(LinqCompilerHelper.GetRowBinding))!);
                ilGenerator.Emit(OpCodes.Stloc, slot);
            }

            Bind(node.FromClause.RangeVariable, true);
            foreach (var clause in node.BodyClauses)
            {
                if (ReferenceEquals(clause, stopBefore)) break;
                if (clause is JoinClause join)
                    Bind(join.IsGroupJoin && join.GroupVariable != null ? join.GroupVariable : join.RangeVariable, false);
                else if (clause is LetClause let)
                    Bind(let.Variable, false);
            }
        }
    }
}
