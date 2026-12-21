using System.Collections;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Runtime;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.LangParser;
using Old8Lang.Runtime.IlSupport;

namespace Old8Lang.AST.Visitor;
partial class CompilerVisitor
{
    public object? VisitSliceLangValue(SliceLangValue node)
    {

        // 加载集合（id）
        node.Id.Accept(this);

        // 值类型集合（如 ValueTuple）传给 CollectionHelper.Slice(object, ...) 前必须装箱
        var targetType = node.Id.Accept(new TypeInferenceVisitor(local));
        if (targetType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, targetType);
        }

        // 加载起始索引
        if (node.Start is not null)
        {
            node.Start.Accept(this);
            var startType = node.Start.Accept(new TypeInferenceVisitor(local));
            if (startType is not null && startType != typeof(int))
            {
                TypeConversion.GenerateTypeConversionIl(ilGenerator, startType, typeof(int), node.Start);
            }
        }
        else
        {
            // 省略起始索引：占位 0，由运行时按步长方向补默认值（反向切片为 length-1）
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
        }

        // 加载结束索引
        if (node.End is not null)
        {
            node.End.Accept(this);
            var endType = node.End.Accept(new TypeInferenceVisitor(local));
            if (endType is not null && endType != typeof(int))
            {
                TypeConversion.GenerateTypeConversionIl(ilGenerator, endType, typeof(int), node.End);
            }
        }
        else
        {
            // 省略结束索引：占位 0，由运行时按步长方向补默认值（反向切片为 -1）
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
        }

        // 加载步长
        if (node.Step is not null)
        {
            node.Step.Accept(this);
            var stepType = node.Step.Accept(new TypeInferenceVisitor(local));
            if (stepType is not null && stepType != typeof(int))
            {
                TypeConversion.GenerateTypeConversionIl(ilGenerator, stepType, typeof(int), node.Step);
            }
        }
        else
        {
            // 默认步长为 1
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
        }

        ilGenerator.Emit(node.Start is not null ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        ilGenerator.Emit(node.End is not null ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);

        // 调用 CollectionHelper.Slice 方法
        var sliceMethod = typeof(CollectionHelper).GetMethod(
            nameof(CollectionHelper.Slice),
            [typeof(object), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool)]);

        if (sliceMethod is null)
        {
            throw new InvalidOperationError(node, "无法找到CollectionHelper.Slice方法");
        }

        ilGenerator.Emit(OpCodes.Call, sliceMethod);

        // Slice 返回 object，但类型推断保持集合静态类型；按推断类型补 castclass
        // 使切片结果可用于强类型全局/字段/实参，同时满足 ECMA-335 栈类型校验。
        if (targetType is not null && !targetType.IsValueType && targetType != typeof(object))
        {
            ilGenerator.Emit(OpCodes.Castclass, targetType);
        }

        return null;
    
    }

    public object? VisitStringTemplateValue(StringTemplateValue node)
    {

        // 对于字符串模板，我们将所有部分转换为字符串，然后使用string.Concat方法连接
        // 我们将使用string.Concat(object[])方法，这样可以处理不同类型的参数

        // 首先创建一个数组，大小为List的长度
        ilGenerator.Emit(OpCodes.Ldc_I4, node.ExpressionList.Count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));

        // 遍历所有字符串片段和表达式，将它们添加到数组中
        for (int i = 0; i < node.ExpressionList.Count; i++)
        {
            var item = node.ExpressionList[i];

            // 复制数组引用到栈顶
            ilGenerator.Emit(OpCodes.Dup);

            // 加载索引i
            ilGenerator.Emit(OpCodes.Ldc_I4, i);

            // 加载当前项的值
            item.Accept(this);

            // 将值转换为object类型（如果需要）
            var itemType = item.Accept(new TypeInferenceVisitor(local));
            if (itemType is { IsValueType: true })
            {
                // 值类型需要装箱
                ilGenerator.Emit(OpCodes.Box, itemType);
            }
            // 引用类型不需要转换，直接可以作为object

            // 非字符串按语言显示规则转换：string.Concat 会把 null 变成空串，
            // 而语言口径是 "null"；同时统一 bool/list 等显示形式。
            var formatSpec = i < node.FormatSpecs.Count ? node.FormatSpecs[i] : null;
            if (formatSpec is { HasFormatting: true })
            {
                if (formatSpec.Format is not null)
                    ilGenerator.Emit(OpCodes.Ldstr, formatSpec.Format);
                else
                    ilGenerator.Emit(OpCodes.Ldnull);
                ilGenerator.Emit(OpCodes.Ldc_I4, formatSpec.Alignment ?? int.MinValue);
                ilGenerator.Emit(OpCodes.Ldc_I4, formatSpec.Position.Line);
                ilGenerator.Emit(OpCodes.Ldc_I4, formatSpec.Position.Column);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Runtime.CommonTextRuntime).GetMethod(
                        nameof(Old8Lang.Runtime.CommonTextRuntime.FormatTemplatePart))!);
            }
            else if (itemType != typeof(string))
            {
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Runtime.VMValueFormatter).GetMethod(
                        nameof(Old8Lang.Runtime.VMValueFormatter.ToDisplayString))!);
            }

            // 将值存储到数组的第i个位置
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        // 调用string.Concat(object[])方法将所有部分连接起来
        var concatMethod = typeof(string).GetMethod("Concat", [typeof(object[])])!;
        ilGenerator.Emit(OpCodes.Call, concatMethod);

        return null;
    
    }

    public object? VisitSuperProxy(SuperProxy node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    private object? EmitStaticTypeToken(Type type)
    {
        ilGenerator.Emit(OpCodes.Ldtoken, type);
        ilGenerator.Emit(OpCodes.Call, typeof(Type).GetMethod("GetTypeFromHandle")!);
        return null;
    }

    public object? VisitTaskClassLangValue(TaskClassLangValue node) => EmitStaticTypeToken(typeof(Task));

    public object? VisitTaskCompletionSourceLangValue(TaskCompletionSourceLangValue node)
    {

        throw new NotImplementedError(
            node.Position,
            "IL 模式暂不支持 TaskCompletionSource 类型"
        );

    
    }

    public object? VisitTaskFactoryClassLangValue(TaskFactoryClassLangValue node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitTaskFactoryStaticMethodWrapper(TaskFactoryStaticMethodWrapper node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitTaskLangValue(TaskLangValue node)
    {

        // 加载 node 指针
        ilGenerator.Emit(OpCodes.Ldarg_0);
        // 调用 GetValue() 方法获取底层 Task 对象
        ilGenerator.Emit(OpCodes.Call, GetType().GetMethod("GetValue")!);
        // 将 Task<LangValueType> 转换为 Task<object>
        ilGenerator.Emit(OpCodes.Castclass, typeof(Task<object>));

        return null;
    
    }

    public object? VisitDateTimeLangValue(DateTimeLangValue node) => null;
    public object? VisitTimeSpanLangValue(TimeSpanLangValue node) => null;
    public object? VisitDateTimeClassLangValue(DateTimeClassLangValue node) => null;
    public object? VisitTimeSpanClassLangValue(TimeSpanClassLangValue node) => null;

    public object? VisitTaskSchedulerClassLangValue(TaskSchedulerClassLangValue node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitTaskSchedulerLangValue(TaskSchedulerLangValue node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitTaskStaticMethodWrapper(TaskStaticMethodWrapper node) => EmitStaticTypeToken(typeof(Task));

    public object? VisitThreadClassLangValue(ThreadClassLangValue node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitThreadLangValue(ThreadLangValue node)
    {

        // 加载当前线程对象到 IL 栈
        ilGenerator.Emit(OpCodes.Ldarg_0);

        return null;
    
    }

    public object? VisitThreadStaticMethodWrapper(ThreadStaticMethodWrapper node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    public object? VisitTupleLangValue(TupleLangValue node)
    {

        // 获取所有元素的类型
        var types = node.Elements.Select(e => e.Accept(new TypeInferenceVisitor(local)) ?? typeof(object)).ToArray();

        // 递归生成创建代码
        node.EmitValueTupleCreation(ilGenerator, local, node.Elements, types);
        var fieldNames = node.GetFieldNames();
        if (fieldNames is not null)
        {
            var tupleType = node.GetValueTupleTypeForCompiler(types);
            ilGenerator.Emit(OpCodes.Box, tupleType);
            ilGenerator.Emit(OpCodes.Ldstr, string.Join(",", fieldNames.Select(n => n ?? string.Empty)));
            ilGenerator.Emit(OpCodes.Call, typeof(Old8Lang.Execution.NamedTupleRuntime).GetMethod(nameof(Old8Lang.Execution.NamedTupleRuntime.WithNames))!);
        }

        return null;
    
    }

    public object? VisitTypeLangValue(TypeLangValue node)
    {

        // 在 IL 模式下，创建 TypeLangValue 对象
        ilGenerator.Emit(OpCodes.Ldstr, node.Value ?? "");
        ilGenerator.Emit(OpCodes.Newobj, typeof(TypeLangValue).GetConstructor([typeof(string)])!);

        return null;
    
    }

    public object? VisitGenericInstanceExpression(GenericInstanceExpression node)
    {

        // IL 模式下的IL生成
        // 处理泛型类实例化和泛型函数调用

        // 获取基础表达式名称
        if (node.BaseExpression is not LangId identifier)
        {
            throw new InvalidOperationError(node, "IL 模式下泛型表达式必须使用简单的标识符");
        }

        var name = identifier.IdName;

        // 尝试判断是泛型类还是泛型函数
        bool isGenericClass = local.GenericClasses.ContainsKey(name);
        bool isGenericFunction = local.GenericFunctions.ContainsKey(name);

        if (isGenericClass)
        {
            // 处理泛型类实例化
            node.HandleGenericClassInstantiation(ilGenerator, local, name);
            if (node.IsFunctionCall)
            {
                var instanceType = node.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                if (instanceType == typeof(void) || NoNormalExitType.Is(instanceType))
                {
                    instanceType = typeof(object);
                }
                var genericInstanceLocal = ilGenerator.DeclareLocal(instanceType);
                ilGenerator.Emit(OpCodes.Stloc, genericInstanceLocal);
                if (node.Initializers is { Count: > 0 })
                {
                    foreach (var member in node.Initializers)
                    {
                        ilGenerator.Emit(OpCodes.Ldloc, genericInstanceLocal);
                        ilGenerator.Emit(OpCodes.Ldstr, member.Name);
                        member.Value.Accept(this);
                        var memberValueType = member.Value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
                        if (memberValueType.IsValueType)
                            ilGenerator.Emit(OpCodes.Box, memberValueType);
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(Old8Lang.Execution.ObjectInitializerRuntime).GetMethod(
                                nameof(Old8Lang.Execution.ObjectInitializerRuntime.SetMemberGuarded))!);
                    }
                }
                ilGenerator.Emit(OpCodes.Ldloc, genericInstanceLocal);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Execution.ObjectInitializerRuntime).GetMethod(
                        nameof(Old8Lang.Execution.ObjectInitializerRuntime.ValidateRequired))!);
                ilGenerator.Emit(OpCodes.Pop);
                ilGenerator.Emit(OpCodes.Ldloc, genericInstanceLocal);
            }
        }
        else if (isGenericFunction)
        {
            if (node.CallArguments is not null &&
                (CallSpreadRuntime.HasSpread(node.CallArguments) || node.NamedArgs is { Count: > 0 }))
            {
                var genericFunc = local.GenericFunctions[name];
                var typeMapping = node.CreateTypeMapping(genericFunc.GenericParameters, local);
                EmitGenericSpreadCall(node.CallArguments, node.NamedArgs, node.Position, name, typeMapping);
            }
            else
            {
                // 处理泛型函数调用
                node.HandleGenericFunctionCall(ilGenerator, local, name);
            }
        }
        else
        {
            throw new InvalidOperationError(node, $"找不到泛型类或泛型函数定义：{name}");
        }

        return null;
    
    }

    public object? VisitLinqExpression(LinqExpression node)
    {

        if (node.CanGenerateStreamingQuery())
        {
            node.GenerateStreamingQuery(ilGenerator, local);
            return null;
        }
        // 在 IL 模式下，LINQ 查询需要生成 IL 代码来执行查询逻辑
        // 由于 IL 模式下无法直接访问 VariateManager（生成的方法是无参数的 Action），
        // 我们需要通过 LocalManager.Interpreter.Manager 来访问

        // 检查是否有 Interpreter
        if (local.Interpreter?.Manager == null)
        {
            throw new NotSupportedException("LINQ 查询在 IL 模式下需要 Interpreter 支持");
        }

        // 将 LINQ 查询转换为手动的循环和过滤逻辑
        node.GenerateLinqMethodCalls(ilGenerator, local);
    
    
        return null;
    }

    public object? VisitAssertClassLangValue(AssertClassLangValue node) => EmitStaticTypeToken(typeof(AssertHelper));

    public object? VisitAssertStaticMethodWrapper(AssertStaticMethodWrapper node) => EmitStaticTypeToken(typeof(AssertHelper));

    public object? VisitMockLibClassLangValue(MockLibClassLangValue node) => EmitStaticTypeToken(typeof(MockLibClassLangValue));

    public object? VisitMockObjectLangValue(MockObjectLangValue node) => EmitStaticTypeToken(typeof(MockLibClassLangValue));

    public object? VisitMockLibStaticMethodWrapper(MockLibStaticMethodWrapper node) => EmitStaticTypeToken(typeof(MockLibClassLangValue));

    public object? VisitTestRunnerClassLangValue(TestRunnerClassLangValue node) => EmitStaticTypeToken(typeof(TestRunnerClassLangValue));

    public object? VisitTestRunnerStaticMethodWrapper(TestRunnerStaticMethodWrapper node) => EmitStaticTypeToken(typeof(TestRunnerClassLangValue));

    public object? VisitLockedVariableLangValue(LockedVariableLangValue node)
    {
        // 该节点没有 IL 实现，与旧实现一致地不生成代码
        return null;
    }

    /// <summary>
    /// 把字符串拼接的操作数转换成语言显示文本（string 保持不变）。
    /// </summary>
    private static void EmitConcatOperand(ILGenerator ilGenerator, Type? operandType)
    {
        if (operandType == typeof(string))
        {
            // 动态成员分派路径编译期按语言签名推断为 string，但运行期调用桥返回 object；
            // 显式 castclass 让栈上类型与 string.Concat(string, string) 的形参一致，
            // 避免生成不可校验的 IL（ECMA-335 要求引用类型精确可赋值）。
            ilGenerator.Emit(OpCodes.Castclass, typeof(string));
            return;
        }

        if (operandType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, operandType);
        }

        ilGenerator.Emit(OpCodes.Call,
            typeof(Old8Lang.Runtime.VMValueFormatter).GetMethod(
                nameof(Old8Lang.Runtime.VMValueFormatter.ToDisplayString))!);
    }
}
 
