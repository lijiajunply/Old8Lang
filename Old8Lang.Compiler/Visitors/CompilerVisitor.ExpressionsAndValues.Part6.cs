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

    private Type EmitOperationOutputType(Operation operation)
    {
        var right = operation.Opera is LangTokenType.Dot or LangTokenType.QuestionDot
            ? CallSyntaxAdapter.Normalize(operation.Right)
            : operation.Right;

        if (operation.Opera == LangTokenType.Dot && StandardLibraryILHelper.TryResolve(operation.Left, right, local, out var library, out var libraryCall))
        {
            // 模块桥接的参数错误要指向调用处（接收者表达式），而不是被调原生方法的 0:0。
            var callPosition = operation.Left is { Position.Line: > 0 } receiverPosition
                ? receiverPosition.Position
                : operation.Position;
            if (callPosition.Line > 0)
                libraryCall = new Instance(libraryCall.Id, libraryCall.Ids, libraryCall.NamedArgs,
                    callPosition);
            return StandardLibraryILHelper.EmitCall(library, libraryCall, ilGenerator, local);
        }

        if (operation.Opera == LangTokenType.Dot &&
            StandardLibraryILHelper.TryResolveStaticMember(operation.Left, right, local, out var nativeClass, out var staticMember))
            return StandardLibraryILHelper.EmitStaticMember(nativeClass, staticMember, ilGenerator);

        // 模块链 / 模块别名链 / 选择性导入的原生类静态成员与静态方法：
        // Vector.Vector2.Zero、V.VectorN.Unit(3, 1)、VectorN.Zero(3)
        if (operation.Opera == LangTokenType.Dot &&
            StandardLibraryILHelper.TryResolveNativeClass(operation.Left, local, out var nativeType))
        {
            switch (right)
            {
                case LangId nativeMember:
                    return StandardLibraryILHelper.EmitNativeStaticMember(nativeType, nativeMember.IdName, ilGenerator);
                case Instance nativeCall:
                    return StandardLibraryILHelper.EmitNativeStaticMethod(nativeType, nativeCall, ilGenerator, local);
            }
        }

        if (TryEmitErrorStaticCall(operation, right, out var errorStaticType))
            return errorStaticType;

        var leftType = operation.Left?.Accept(new TypeInferenceVisitor(local));
        // 点成员的右侧是成员名或调用式，不是独立表达式；不要单独推断调用式，
        // 否则带命名实参的 `Take(count: 2)` 会被当成裸全局函数调用而报缺 source。
        var rightType = operation.Opera is LangTokenType.Dot or LangTokenType.QuestionDot &&
                        right is LangId or Instance
            ? null
            : right?.Accept(new TypeInferenceVisitor(local));

        // 如果leftType是TypeBuilder，需要查找对应的已完成的类型
        if (leftType is TypeBuilder typeBuilder && typeBuilder != local.InClassEnv && !typeBuilder.IsCreated())
        {
            // 尝试从local.ClassVar中查找对应的已完成类型
            var typeName = typeBuilder.Name;
            leftType = local.ClassVar.TryGetValue(typeName, out var completedType)
                ? completedType
                : typeof(object); // 如果找不到对应的类型，说明类还在编译中，返回object
        }

        // 如果rightType是TypeBuilder，需要查找对应的已完成的类型
        if (rightType is TypeBuilder rightTypeBuilder && !rightTypeBuilder.IsCreated())
        {
            // 尝试从local.ClassVar中查找对应的已完成类型
            var typeName = rightTypeBuilder.Name;
            rightType = local.ClassVar.TryGetValue(typeName, out var completedType)
                ? completedType
                : typeof(object); // 如果找不到对应的类型，说明类还在编译中，返回object
        }

        // 无正常出口操作数：求值即抛出，运算不产生正常结果。
        if (operation.Left is not null && NoNormalExitType.Is(leftType))
        {
            operation.Left.Accept(new CompilerVisitor(ilGenerator, local));
            return NoNormalExitType.Value;
        }

        if (NoNormalExitType.Is(rightType) && operation.Opera != LangTokenType.NullishCoalescing)
        {
            if (operation.Left is null)
            {
                // 单目运算：右操作数求值即抛出
                operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                return NoNormalExitType.Value;
            }

            if (operation.Opera is LangTokenType.And or LangTokenType.Or)
            {
                // 短路运算：左值决定结果时正常退出，只有求值右操作数的路径抛出。
                return EmitShortCircuitWithThrowingRight(operation);
            }

            // 其余二元运算从左到右求值：先求值并暂存左侧（保留副作用），右侧必然抛出。
            operation.Left.Accept(new CompilerVisitor(ilGenerator, local));
            if (leftType is null)
            {
                ilGenerator.Emit(OpCodes.Pop);
            }
            else
            {
                var leftLocal = ilGenerator.DeclareLocal(leftType);
                ilGenerator.Emit(OpCodes.Stloc, leftLocal);
            }

            operation.Right!.Accept(new CompilerVisitor(ilGenerator, local));
            return NoNormalExitType.Value;
        }

        if (operation.Left is null)
        {
            // 处理单目运算符
            switch (operation.Opera)
            {
                case LangTokenType.Exclamation:
                    if (rightType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(rightType))
                    {
                        operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                        ilGenerator.Emit(OpCodes.Callvirt,
                            typeof(Old8Lang.Runtime.LangObject).GetMethod(nameof(Old8Lang.Runtime.LangObject._not))!);
                        return typeof(bool);
                    }

                    if (rightType == typeof(object))
                    {
                        operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(Old8Lang.Runtime.LangObject).GetMethod(nameof(Old8Lang.Runtime.LangObject.DynamicLogicalNot))!);
                        return typeof(bool);
                    }

                    // 其余布尔表达式取反
                    ConditionIlHelper.EmitBoolOperand(operation.Right, ilGenerator, local);
                    ilGenerator.Emit(OpCodes.Ldc_I4_1); // 加载常量 1
                    ilGenerator.Emit(OpCodes.Xor); // 进行异或运算
                    return typeof(bool);
                case LangTokenType.Minus:
                    if (rightType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(rightType))
                    {
                        operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                        ilGenerator.Emit(OpCodes.Callvirt,
                            typeof(Old8Lang.Runtime.LangObject).GetMethod(nameof(Old8Lang.Runtime.LangObject._neg))!);
                        var negReturnType = TypeInferenceVisitor.ResolveOperatorReturnType(rightType, "_neg", local);
                        if (negReturnType != typeof(object))
                        {
                            ilGenerator.Emit(negReturnType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, negReturnType);
                        }
                        return negReturnType;
                    }

                    if (rightType == typeof(object))
                    {
                        operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(IlDynamicArithmetic).GetMethod(nameof(IlDynamicArithmetic.Negate), [typeof(object)])!);
                        return typeof(object);
                    }

                    operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                    ilGenerator.Emit(OpCodes.Neg);
                    return rightType ?? throw new InvalidOperationError(operation, "右操作数不能为空");

                case LangTokenType.NullIdentityCheck:
                    return NullIdentityCheckILHelper.GenerateNullIdentityCheck(operation.Right, ilGenerator, local, rightType);
                default:
                    throw new InvalidOperationError(operation, $"不支持的一元运算符: {operation.Opera}");
            }
        }

        switch (operation.Opera)
        {
            case LangTokenType.Plus:
                if (leftType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(leftType))
                {
                    return NumericBinaryOpHelper.GenerateAddition(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
                }

                if (leftType == typeof(string) || rightType == typeof(string))
                {
                    // 处理字符串连接：先按语言的显示规则把操作数转成字符串，再拼接。
                    // 直接 string.Concat(object, object) 会走 CLR ToString(),
                    // bool 会输出 True/False、原生集合会输出 System.Collections.Generic.List`1[...]，
                    // 与解释器的 true/false 和 [1, 2] 不一致。
                    operation.Left?.Accept(new CompilerVisitor(ilGenerator, local));
                    EmitConcatOperand(ilGenerator, leftType);

                    operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                    EmitConcatOperand(ilGenerator, rightType);

                    var concatMethod = typeof(string).GetMethod("Concat", [typeof(string), typeof(string)])!;
                    ilGenerator.Emit(OpCodes.Call, concatMethod);
                    return typeof(string);
                }

                // 数组 / 列表的 + 按顺序拼接（解释器与虚拟机同样支持）。
                if (leftType is { IsArray: true } && rightType is { IsArray: true })
                {
                    operation.Left!.Accept(new CompilerVisitor(ilGenerator, local));
                    operation.Right!.Accept(new CompilerVisitor(ilGenerator, local));
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Runtime.LangCollectionOperations).GetMethod(
                            nameof(Old8Lang.Runtime.LangCollectionOperations.ConcatArrays))!);
                    return typeof(object[]);
                }

                static bool IsListType(Type? type) =>
                    type is { IsGenericType: true } && type.GetGenericTypeDefinition() == typeof(List<>);

                if (IsListType(leftType) && IsListType(rightType))
                {
                    operation.Left!.Accept(new CompilerVisitor(ilGenerator, local));
                    operation.Right!.Accept(new CompilerVisitor(ilGenerator, local));
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Runtime.LangCollectionOperations).GetMethod(
                            nameof(Old8Lang.Runtime.LangCollectionOperations.ConcatLists))!);
                    return typeof(List<object>);
                }

                // 处理数值类型加法
                return NumericBinaryOpHelper.GenerateAddition(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Minus:
                return NumericBinaryOpHelper.GenerateSubtraction(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Star:
                return NumericBinaryOpHelper.GenerateMultiplication(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Slash:
                return NumericBinaryOpHelper.GenerateDivision(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Percent:
                return NumericBinaryOpHelper.GenerateModulo(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Caret:
                return NumericBinaryOpHelper.GeneratePower(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.GreaterThan:
                return ComparisonOpHelper.GenerateGreaterThan(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.LessThan:
                return ComparisonOpHelper.GenerateLessThan(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.Equals:
                return ComparisonOpHelper.GenerateEquals(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.NotEquals:
                return ComparisonOpHelper.GenerateNotEquals(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.And:
                return LogicalOpILHelper.GenerateAnd(operation.Left!, operation.Right!, ilGenerator, local);
            case LangTokenType.Or:
                return LogicalOpILHelper.GenerateOr(operation.Left!, operation.Right!, ilGenerator, local);
            case LangTokenType.Xor:
                return LogicalOpILHelper.GenerateXor(operation.Left!, operation.Right!, ilGenerator, local);
            case LangTokenType.LessThanEquals:
                return ComparisonOpHelper.GenerateLessThanEquals(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.GreaterThanEquals:
                return ComparisonOpHelper.GenerateGreaterThanEquals(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.In:
                return InOperatorHelper.GenerateInOperator(operation.Left!, operation.Right!, ilGenerator, local, rightType, operation);
            case LangTokenType.As:
                return TypeCheckILHelper.GenerateAsOperator(operation.Left!, operation.Right!, ilGenerator, local, leftType, operation);
            case LangTokenType.Is:
                return TypeCheckILHelper.GenerateIsOperator(operation.Left!, operation.Right!, ilGenerator, local, leftType);
            case LangTokenType.IsNot:
                return TypeCheckILHelper.GenerateIsNotOperator(operation.Left!, operation.Right!, ilGenerator, local, leftType);
            case LangTokenType.NullishCoalescing:
                return NullishCoalescingILHelper.GenerateNullishCoalescing(operation.Left!, operation.Right!, ilGenerator, local, leftType!, rightType);
            case LangTokenType.Dot:
                return DotOperatorILHelper.GenerateDotOperator(operation.Left, right, ilGenerator, local, leftType, rightType, operation);
            case LangTokenType.QuestionDot:
                return SafeMemberAccessILHelper.GenerateSafeMemberAccess(operation.Left!, right, ilGenerator, local, leftType, rightType, operation);
            default:
                throw new InvalidOperationError(operation, $"不支持的二元运算符: {operation.Opera}");
        }
    }

} 
