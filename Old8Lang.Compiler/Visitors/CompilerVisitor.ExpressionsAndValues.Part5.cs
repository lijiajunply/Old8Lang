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
    public object? VisitListComprehension(ListComprehension node)
    {
        // 立即求值并收集为 List<object>（与列表字面量一致：动态列表异构、统一装箱）。
        var listType = typeof(List<object>);
        var listConstructor = listType.GetConstructor(Type.EmptyTypes)!;
        ilGenerator.Emit(OpCodes.Newobj, listConstructor);
        var resultLocal = ilGenerator.DeclareLocal(listType);
        ilGenerator.Emit(OpCodes.Stloc, resultLocal);

        EmitComprehensionLevel(node, resultLocal);

        // 推导式整体的值就是收集到的列表
        ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
        return null;
    }

    /// <summary>
    /// 列表推导式一层 for 子句的 IL：内联枚举循环 + 条件筛选 + 递归嵌套来源。
    /// 不包 try/finally：推导式可能作为调用实参在非空求值栈上展开，
    /// 而受保护区域入口要求空栈；解释器与 VM 的推导式同样不在投影异常时释放枚举器。
    /// </summary>
    private void EmitComprehensionLevel(ListComprehension level, LocalBuilder resultLocal)
    {
        var iterableType = level.Iterable.Accept(new TypeInferenceVisitor(local));
        var enumerator = ilGenerator.DeclareLocal(typeof(IEnumerator));

        level.Iterable.Accept(this);
        ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerable).GetMethod(nameof(IEnumerable.GetEnumerator))!);
        ilGenerator.Emit(OpCodes.Stloc, enumerator);

        var loopStart = ilGenerator.DefineLabel();
        var loopEnd = ilGenerator.DefineLabel();
        var continueLabel = ilGenerator.DefineLabel();

        ilGenerator.MarkLabel(loopStart);
        ilGenerator.Emit(OpCodes.Ldloc, enumerator);
        ilGenerator.Emit(OpCodes.Callvirt, typeof(IEnumerator).GetMethod(nameof(IEnumerator.MoveNext))!);
        ilGenerator.Emit(OpCodes.Brfalse, loopEnd);

        ilGenerator.Emit(OpCodes.Ldloc, enumerator);
        ilGenerator.Emit(OpCodes.Callvirt,
            typeof(IEnumerator).GetProperty(nameof(IEnumerator.Current))!.GetGetMethod()!);
        EmitComprehensionElementConversion(iterableType);

        var variableName = level.Variable.IdName;
        if (variableName == "_")
        {
            ilGenerator.Emit(OpCodes.Pop);
        }
        else
        {
            EmitDestructuredStore(variableName, typeof(object));
        }

        if (level.Condition is not null)
        {
            level.Condition.Accept(this);
            ilGenerator.Emit(OpCodes.Brfalse, continueLabel);
        }

        if (level.NestedLoops is { Count: > 0 })
        {
            foreach (var nested in level.NestedLoops)
            {
                EmitComprehensionLevel(nested, resultLocal);
            }
        }
        else
        {
            ilGenerator.Emit(OpCodes.Ldloc, resultLocal);
            level.Expression.Accept(this);
            var expressionType = level.Expression.Accept(new TypeInferenceVisitor(local));
            if (expressionType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, expressionType);
            }

            ilGenerator.Emit(OpCodes.Callvirt, typeof(List<object>).GetMethod(nameof(List<object>.Add))!);
        }

        ilGenerator.MarkLabel(continueLabel);
        ilGenerator.Emit(OpCodes.Br, loopStart);

        ilGenerator.MarkLabel(loopEnd);
    }

    /// <summary>
    /// 推导式来源元素适配（int 数组/泛型集合经非泛型 Current 装箱后的拆箱回装箱）。
    /// </summary>
    private void EmitComprehensionElementConversion(Type? sourceType)
    {
        if (sourceType is null) return;

        if (sourceType.IsArray && sourceType.GetElementType() == typeof(int))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
            ilGenerator.Emit(OpCodes.Box, typeof(int));
        }
        else if (sourceType.IsGenericType && sourceType.GetGenericArguments().Length > 0 &&
                 sourceType.GetGenericArguments()[0] == typeof(int))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
            ilGenerator.Emit(OpCodes.Box, typeof(int));
        }
        else if (sourceType == typeof(string))
        {
            // string 的非泛型枚举 Current 得到装箱 char；转成单字符 string 以对齐解释器语义
            ilGenerator.Emit(OpCodes.Callvirt, typeof(object).GetMethod(nameof(ToString))!);
        }
    }

    /// <summary>
    /// 访问惰性推导式节点（IL）：外层来源立即求值，其余回调编译为原生闭包委托。
    /// </summary>
    public object? VisitLazyComprehension(LazyComprehension node)
    {
        var loops = node.Flatten();

        // 1. 外层来源立即求值并暂存
        node.Iterable.Accept(this);
        var outerLocal = ilGenerator.DeclareLocal(typeof(object));
        ilGenerator.Emit(OpCodes.Stloc, outerLocal);

        // 2. 每层来源提供者（第 0 层不使用）
        var providersLocal = EmitCallableArray(loops.Count);
        for (var i = 1; i < loops.Count; i++)
        {
            ilGenerator.Emit(OpCodes.Ldloc, providersLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            EmitLazyCallback(loops[i].Iterable, loops, i);
            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        // 3. 每层筛选条件
        var conditionsLocal = EmitCallableArray(loops.Count);
        for (var i = 0; i < loops.Count; i++)
        {
            ilGenerator.Emit(OpCodes.Ldloc, conditionsLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, i);
            if (loops[i].Condition is not null)
            {
                EmitLazyCallback(loops[i].Condition!, loops, i + 1);
            }
            else
            {
                ilGenerator.Emit(OpCodes.Ldnull);
            }

            ilGenerator.Emit(OpCodes.Stelem_Ref);
        }

        // 4. 调用 Runtime 工厂；投影最后入栈。
        // 工厂有两个可选参数（调用钩子与来源枚举钩子），IL 调用必须显式压入全部参数：
        // IL 后端使用默认委托调用与默认来源规则，二者都传 null。
        ilGenerator.Emit(OpCodes.Ldloc, outerLocal);
        ilGenerator.Emit(OpCodes.Ldloc, providersLocal);
        ilGenerator.Emit(OpCodes.Ldloc, conditionsLocal);
        EmitLazyCallback(node.Expression, loops, loops.Count);
        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Ldnull);
        ilGenerator.Emit(OpCodes.Call,
            typeof(NativeLazySequenceRuntime).GetMethod(nameof(NativeLazySequenceRuntime.CreateComprehension))!);

        return null;
    }

    /// <summary>
    /// 访问 LazySequenceLangValue 节点（IL 不会把语言值序列当作编译期节点）。
    /// </summary>
    public object? VisitLazySequenceLangValue(LazySequenceLangValue node) =>
        throw new InvalidOperationError(node,
            "IL 模式不支持在编译期使用惰性序列语言值");

    private LocalBuilder EmitCallableArray(int count)
    {
        ilGenerator.Emit(OpCodes.Ldc_I4, count);
        ilGenerator.Emit(OpCodes.Newarr, typeof(object));
        var local = ilGenerator.DeclareLocal(typeof(object[]));
        ilGenerator.Emit(OpCodes.Stloc, local);
        return local;
    }

    /// <summary>
    /// 把表达式编译成带 <paramref name="parameterCount"/> 个循环形参的 lambda 闭包。
    /// 形参依次对应最外层到当前层的循环变量。
    /// </summary>
    private void EmitLazyCallback(
        LangExpression expression,
        List<LazyComprehension> loops,
        int parameterCount)
    {
        var parameters = new List<LangId>(parameterCount);
        for (var i = 0; i < parameterCount; i++)
        {
            parameters.Add(new LangId(loops[i].Variable.IdName));
        }

        var body = new BlockStatement([new ReturnStatement(expression, expression.Position)]);
        var lambda = new LambdaExpression(null, parameters, body, false, expression.Position);
        lambda.Accept(this);
    }

    public object? VisitListLangValue(ListLangValue node)
    {
        if (node.Value.Any(expr => expr is SpreadElementExpression))
            return EmitSpreadCollection(node.Value, asArray: false);

        // IL 模式下统一用 List<object> 表示列表字面量。
        // 之前会按元素推断出 List<int> / List<string>，但 `list` 参数的静态类型是 List<object>，
        // 把 List<int> 传给 List<object> 形参后，索引器/Add 等 callvirt 会按错误的泛型实例解析，
        // 运行期直接 AccessViolation。动态语言的列表本身就是异构的，统一装箱更安全。
        var itemType = typeof(object);

        var listType = typeof(List<>).MakeGenericType(itemType);
        // 创建泛型List实例
        var listConstructor = listType.GetConstructor(Type.EmptyTypes)!;
        ilGenerator.Emit(OpCodes.Newobj, listConstructor);

        // 如果没有元素需要添加，直接返回List实例
        if (node.Value.Count == 0)
        {
            return null;
        }

        // 否则，将List实例存储到局部变量
        var l = ilGenerator.DeclareLocal(listType);
        ilGenerator.Emit(OpCodes.Stloc, l);

        // 向List中添加元素
        var addMethod = listType.GetMethod("Add", [itemType])!;
        foreach (var expr in node.Value)
        {
            ilGenerator.Emit(OpCodes.Ldloc, l);
            expr.Accept(this);
            var t = expr.Accept(new TypeInferenceVisitor(local));
            if (t != itemType)
            {
                ilGenerator.Emit(OpCodes.Box, t!);
            }

            ilGenerator.Emit(OpCodes.Callvirt, addMethod); // 调用Add方法
        }

        // 将填充好的List实例加载到堆栈
        ilGenerator.Emit(OpCodes.Ldloc, l);
    
    
        return null;
    }

    public object? VisitMethodOverloadList(MethodOverloadList node)
    {
        // MethodOverloadList 是方法重载列表，不需要生成 IL 代码
        // 避免循环调用 LoadIlValue -> Accept -> VisitMethodOverloadList -> LoadIlValue
        // 方法重载列表通常在函数调用时解析，而不是直接加载
        return null;
    }

    public object? VisitNestedIndexAccess(NestedIndexAccess node)
    {
        if (node.IsSafe)
        {
            EmitSafeNestedIndex(node);
            return null;
        }

        EmitNestedIndexCore(node);
        return null;
    }

    private Type EmitNestedIndexCore(NestedIndexAccess node)
    {

        // 根据基础表达式的输出类型选择适当的索引访问方法
        var baseType = node.BaseExpression.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);

        // 特殊处理 ValueTuple 的常量索引访问
        if (baseType.FullName?.StartsWith("System.ValueTuple") == true && node.NestedIndex is ILiteralSyntax { Kind: LiteralKind.Int, LiteralValue: int indexValue })
        {
            var index = indexValue;

            // 只加载基础表达式的结果，不加载索引值
            node.BaseExpression.Accept(this);

            var tupleLength = Old8Lang.Runtime.IlSupport.IlIndexHelper.GetValueTupleLength(baseType);
            var normalized = index < 0 ? index + tupleLength : index;
            if (normalized >= 0 && normalized < tupleLength)
            {
                // 使用递归方法加载字段（支持超过 7 个元素）
                node.LoadValueTupleField(ilGenerator, baseType, normalized);
                return node.GetValueTupleElementType(baseType, normalized) ?? typeof(object);
            }
            else
            {
                // 常量下标越界：改为运行期抛可捕获的 INDEX_ERROR
                ilGenerator.Emit(OpCodes.Box, baseType);
                ilGenerator.Emit(OpCodes.Ldc_I4, index);
                ilGenerator.Emit(OpCodes.Call,
                    typeof(Old8Lang.Runtime.IlSupport.IlIndexHelper).GetMethod(
                        nameof(Old8Lang.Runtime.IlSupport.IlIndexHelper.GetTupleItem))!);
                return typeof(object);
            }
        }

        // 对于其他情况，先加载基础表达式的结果和索引值
        node.BaseExpression.Accept(this);
        node.NestedIndex.Accept(this);

        if (baseType == typeof(string))
        {
            // 字符串索引访问
            var getCharMethod = typeof(string).GetMethod("get_Chars", [typeof(int)])!;
            ilGenerator.Emit(OpCodes.Callvirt, getCharMethod);
            return typeof(char);
        }
        else if (baseType.IsArray)
        {
            // 数组索引访问
            var elementType = baseType.GetElementType()!;
            if (elementType.IsValueType)
            {
                ilGenerator.Emit(OpCodes.Ldelem, elementType);
            }
            else
            {
                ilGenerator.Emit(OpCodes.Ldelem_Ref);
            }
            return elementType;
        }
        else if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(List<>))
        {
            // List<T> 索引访问
            var getItemMethod = baseType.GetMethod("get_Item", [typeof(int)])!;
            ilGenerator.Emit(OpCodes.Callvirt, getItemMethod);
            return baseType.GetGenericArguments()[0];
        }
        else if (baseType.IsGenericType && baseType.GetGenericTypeDefinition() == typeof(Dictionary<,>))
        {
            // Dictionary<TKey, TValue> 索引访问
            var keyType = baseType.GetGenericArguments()[0];
            var getItemMethod = baseType.GetMethod("get_Item", [keyType])!;
            ilGenerator.Emit(OpCodes.Callvirt, getItemMethod);
            return baseType.GetGenericArguments()[1];
        }
        else if (baseType.FullName?.StartsWith("System.ValueTuple") == true)
        {
            // ValueTuple 索引访问（非常量索引）
            // 使用 ITuple 索引器
            var indexType = node.NestedIndex.Accept(new TypeInferenceVisitor(local));
            if (indexType == typeof(object))
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, typeof(int));
            }

            var indexLocal = ilGenerator.DeclareLocal(typeof(int));
            ilGenerator.Emit(OpCodes.Stloc, indexLocal.LocalIndex);

            // Box Tuple
            ilGenerator.Emit(OpCodes.Box, baseType);

            // Load Index
            ilGenerator.Emit(OpCodes.Ldloc, indexLocal.LocalIndex);

            var indexer = typeof(System.Runtime.CompilerServices.ITuple).GetProperty("Item")!;
            ilGenerator.Emit(OpCodes.Callvirt, indexer.GetGetMethod()!);
            return typeof(object);
        }
        else if (baseType == typeof(object))
        {
            // 动态索引访问
            // 调用 DotOperatorILHelper.GenerateDynamicIndexAccess
            // 该方法假设栈上有 [Left] [Right]，并生成动态分发代码
            // 我们的栈上正好有 BaseIndex 和 NestedIndex 的值

            var indexType = node.NestedIndex.Accept(new TypeInferenceVisitor(local));

            if (indexType != null)
            {
                Old8Lang.AST.Expression.OperationHelpers.DotOperatorILHelper.GenerateDynamicIndexAccess(
                    ilGenerator,
                    indexType
                );
            }
            return typeof(object);
        }
        else
        {
            throw new InvalidOperationError(node, "不支持的嵌套索引访问类型: " + baseType.Name);
        }
    }

    public object? VisitNestedSliceAccess(NestedSliceAccess node)
    {

        // 首先加载基础表达式的结果
        node.BaseExpression.Accept(this);

        // 如果基础表达式不是object类型，需要装箱
        var baseType = node.BaseExpression.Accept(new TypeInferenceVisitor(local));
        if (baseType is not null && baseType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, baseType);
        }

        // 加载切片参数 - start
        node.SliceStart.Accept(this);
        var startType = node.SliceStart.Accept(new TypeInferenceVisitor(local));
        // 转换为int
        if (startType is not null && startType != typeof(int))
        {
            TypeConversion.GenerateTypeConversionIl(ilGenerator, startType, typeof(int), node.SliceStart);
        }

        // 处理结束索引（可能为null）
        if (node.SliceEnd is not null)
        {
            node.SliceEnd.Accept(this);
            var endType = node.SliceEnd.Accept(new TypeInferenceVisitor(local));
            // 转换为int
            if (endType is not null && endType != typeof(int))
            {
                TypeConversion.GenerateTypeConversionIl(ilGenerator, endType, typeof(int), node.SliceEnd);
            }
        }
        else
        {
            // 省略结束索引：占位 0，由运行时按步长方向补默认值（反向切片为 -1）
            ilGenerator.Emit(OpCodes.Ldc_I4_0);
        }

        // 处理步长（可能为null）
        if (node.SliceStep is not null)
        {
            node.SliceStep.Accept(this);
            var stepType = node.SliceStep.Accept(new TypeInferenceVisitor(local));
            // 转换为int
            if (stepType is not null && stepType != typeof(int))
            {
                TypeConversion.GenerateTypeConversionIl(ilGenerator, stepType, typeof(int), node.SliceStep);
            }
        }
        else
        {
            // 如果没有指定步长，默认为1
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
        }

        ilGenerator.Emit(OpCodes.Ldc_I4_1);
        ilGenerator.Emit(node.SliceEnd is not null ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);

        // 调用CollectionHelper.Slice方法
        var sliceMethod = typeof(CollectionHelper).GetMethod(
            nameof(CollectionHelper.Slice),
            [typeof(object), typeof(int), typeof(int), typeof(int), typeof(bool), typeof(bool)]);

        if (sliceMethod is null)
        {
            throw new InvalidOperationError(node, "无法找到CollectionHelper.Slice方法");
        }

        ilGenerator.Emit(OpCodes.Call, sliceMethod);

        return null;
    
    }

    public object? VisitRangeLangValue(RangeLangValue node)
    {
        var inference = new TypeInferenceVisitor(local);
        var endpointType = node.Start?.Accept(inference);
        var endType = node.End?.Accept(inference);
        if ((endpointType != typeof(int) && endpointType != typeof(char)) || endpointType != endType)
            throw new TypeError(node, "范围端点必须同为整数或同为字符");

        var stepType = node.Step?.Accept(inference) ?? typeof(object);
        if (node.Step is not null && stepType != typeof(int) && stepType != typeof(object))
            throw new TypeError(node, "范围步长必须是整数");

        node.Start!.Accept(this);
        node.End!.Accept(this);
        if (node.Step is not null)
        {
            node.Step.Accept(this);
            if (stepType == typeof(object))
                ilGenerator.Emit(OpCodes.Call, typeof(RangeLangValue).GetMethod(nameof(RangeLangValue.RequireRangeStep))!);
        }
        else
        {
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
        }

        ilGenerator.Emit(node.IncludeStart ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
        ilGenerator.Emit(node.IncludeEnd ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);

        var methodName = endpointType == typeof(char)
            ? nameof(RangeLangValue.CreateCharacterRangeArray)
            : nameof(RangeLangValue.CreateSteppedRangeArray);
        ilGenerator.Emit(OpCodes.Call, typeof(RangeLangValue).GetMethod(methodName)!);
        return null;
    }

} 
