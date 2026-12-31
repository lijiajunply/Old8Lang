using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Runtime;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.TypeSystem;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Visitor;

partial class InterpreterVisitor
{


    /// <summary>
    /// 访问 ForInStatement 节点
    /// </summary>
    public LangValueType VisitForInStatement(ForInStatement node)
    {

        // 检查是否在生成器上下文中
        if (manager.GeneratorContext is not null)
        {
            node.RunWithGeneratorContext(manager);
        }
        else
        {
            node.RunStandard(manager);
        }

        return new VoidLangValue();
    
    }

    /// <summary>
    /// 按当前泛型类型参数映射替换注解中的类型参数（T -> int）。
    /// 非泛型上下文或没有映射时原样返回。
    /// </summary>
    private string? ResolveGenericAnnotation(string? annotation)
    {
        if (string.IsNullOrEmpty(annotation))
            return annotation;

        if (manager.CurrentFunctionTypeArgumentMapping is not { Count: > 0 } mapping)
            return annotation;

        // const 只是只读标记，真正的类型约束在其后，替换时保留前缀
        if (annotation.StartsWith("const ", StringComparison.OrdinalIgnoreCase))
            return "const " + FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(annotation["const".Length..].Trim(), mapping);

        return FuncGenericTypeSyntaxHelper.ReplaceGenericTypeParameters(annotation, mapping);
    }

    /// <summary>
    /// 访问 SetStatement 节点
    /// </summary>
    public LangValueType VisitSetStatement(SetStatement node)
    {
        if (node.Value is ResultPropagationExpression propagation)
        {
            if (node.Id is { } targetId)
            {
                var baseDepth = manager.CurrentFunctionScopeBaseDepth;
                var localExists = baseDepth >= 0 && manager.Scopes.Count > baseDepth &&
                                  manager.Scopes.Skip(baseDepth).Any(scope => scope.ContainsKey(targetId.IdName));
                var outerExists = baseDepth >= 0
                    ? manager.Scopes.Take(baseDepth).Any(scope => scope.ContainsKey(targetId.IdName))
                    : manager.Scopes.Any(scope => scope.ContainsKey(targetId.IdName));
                if (outerExists && !localExists)
                {
                    throw new Old8Lang.Error.TypeError(propagation.Position, "单个局部变量", targetId.IdName,
                        "Result 后缀传播只能写入当前函数的局部变量，不能写入全局、导入或外层变量");
                }
            }
            var resultTemplate = manager.ResolveTypeTemplate("Result");
            var targetResultBuiltin = resultTemplate is not null
                ? string.Equals(resultTemplate.Position.FileName, Old8Lang.Execution.ResultPrelude.FileName,
                    StringComparison.Ordinal)
                : manager.TryGetPendingClassSyntax("Result", out var resultSyntax) &&
                  resultSyntax is not null &&
                  string.Equals(resultSyntax.Position.FileName, Old8Lang.Execution.ResultPrelude.FileName,
                      StringComparison.Ordinal);
            var lowered = Old8Lang.Execution.ResultPropagationLowering.Lower(
                node, propagation, manager.CurrentFunctionReturnType, node.Position, targetResultBuiltin);
            foreach (var statement in lowered)
            {
                statement.Accept(this);
                if (manager.IsReturn)
                    break;
            }
            return new VoidLangValue();
        }

        var result = node.Value.Accept(this);

        // 带剩余捕获的数组解构：[head, ..tail] <- 来源
        if (node.DestructuringPattern is { } destructuring)
            return ExecuteRestDestructuring(node, destructuring, result);

        // 弃元赋值：`_` 永远只是弃元，只求值、不创建也不覆盖任何绑定。
        if (node.Id is { IdName: "_" })
        {
            return new VoidLangValue();
        }

        var tuplePattern = node.LeftExpression switch
        {
            TupleLiteralExpression syntax => syntax.Elements,
            TupleLangValue legacy => legacy.Elements,
            _ => null
        };
        if (tuplePattern is not null)
        {
            // 先按模式递归取齐并校验所有元素，再统一写回：长度不足时目标保持原值。
            var pending = new List<(LangId Id, LangValueType Value)>();
            void Collect(IReadOnlyList<LangExpression> pattern, LangValueType value)
            {
                var staged = RestDestructuringRuntime.StageTupleFixed(value, pattern.Count, node);
                for (var i = 0; i < pattern.Count; i++)
                {
                    switch (pattern[i])
                    {
                        case LangId id:
                            if (id.IdName == "_")
                            {
                                break; // 弃元：跳过绑定，元素访问仍执行
                            }

                            pending.Add((id, (LangValueType)staged[i]!));
                            break;
                        case TupleLiteralExpression nested:
                            Collect(nested.Elements, (LangValueType)staged[i]!);
                            break;
                        case TupleLangValue nested:
                            Collect(nested.Elements, (LangValueType)staged[i]!);
                            break;
                        default:
                            throw new InvalidOperationError(node, "元组解构赋值只支持变量名和嵌套元组");
                    }
                }
            }

            Collect(tuplePattern, result);
            foreach (var (id, value) in pending)
            {
                manager.Set(new LangId(id.IdName, id.AssumptionType, position: node.Position), value);
            }

            return new VoidLangValue();
        }

        // 检查是否为首次赋值
        if (node.Id is not null)
        {
            var isInitialAssignment = !manager.IsDefined(node.Id.IdName);

            // 泛型特化后函数体内局部变量注解里的类型参数要换成实际类型（T -> int），否则会拿未替换的注解校验实际值
            var declaredType = ResolveGenericAnnotation(node.Id.AssumptionType);

            // 如果有类型注解，进行类型检查
            if (!string.IsNullOrEmpty(declaredType))
            {
                // 注解为 dict 的空字面量 `{}` 按空字典解释（与 IL 的静态判定一致）。
                result = TypeChecker.CoerceEmptyCollectionLiteral(declaredType, node.Value, result);
                result = TypeChecker.ValidateVariableAssignment(declaredType, result, node, node.Id.IdName, isInitialAssignment);
            }
            else if (!isInitialAssignment)
            {
                // 没有类型注解但是修改已存在的变量，检查是否为 const 变量
                if (TypeChecker.IsConstVariable(node.Id.IdName))
                {
                    throw new TypeError(node, "any", TypeChecker.GetLangValueType(result),
                        $"不能修改 const 变量 '{node.Id.IdName}'");
                }
            }
        }

        // 处理嵌套索引访问赋值：array[0][0] <- value
        if (LiteralCollectionRuntimeFactory.TryCreateNestedIndex(node.LeftExpression, out var nestedIndexAccess))
        {
            // 运行基础表达式，获取容器对象
            var baseResult = nestedIndexAccess.BaseExpression.Accept(this);

            // 获取嵌套索引值
            var nestedIndexValue = nestedIndexAccess.NestedIndex.Accept(this);

            // 检查基础结果是否支持索引访问
            if (baseResult is ILangList baseCollection)
            {
                baseCollection.Set(nestedIndexValue, result);
                return new VoidLangValue();
            }

            throw new InvalidOperationError(node, $"不支持的嵌套索引赋值类型: {baseResult.GetType().Name}");
        }

        // 处理成员访问赋值：node.name <- value, person.name <- value
        if (node.LeftExpression is Operation operation)
        {
            // 处理数组解构赋值：[a, b] <- [1, 2]
            if (operation is { Left: LangId { IdName: "array_destruct" }, Opera: LangTokenType.LeftBracket })
            {
                // 从字符串中解析解构的标识符列表
                var identifiersStr = operation.Right?.ToString() ??
                                     throw new InvalidOperationError(node, "数组解构赋值需要有效的标识符列表");

                // 解析标识符列表字符串，格式："a,b,null"
                var identStrs = identifiersStr.Split(',');

                // 先把元素全部取齐再写回：长度不足时抛语言错误，任何目标都保持原值。
                var staged = RestDestructuringRuntime.StageArrayFixed(result, identStrs.Length, node);

                for (var i = 0; i < identStrs.Length; i++)
                {
                    var identStr = identStrs[i].Trim();
                    // "null" 是空槽/弃元占位，跳过绑定
                    if (identStr is "null" or "" or "_") continue;
                    manager.Set(new LangId(identStr, position: node.Position), (LangValueType)staged[i]!);
                }

                return new VoidLangValue();
            }

            // 处理对象解构赋值：{name, age} <- person
            if (operation is { Left: LangId { IdName: "object_destruct" }, Opera: LangTokenType.LeftBrace })
            {
                // 从字符串中解析解构的属性列表
                var propertiesStr = operation.Right?.ToString() ??
                                    throw new InvalidOperationError(node, "对象解构赋值需要有效的属性列表");

                // 解析属性列表字符串，格式："name,age,id:userId"
                var propStrs = propertiesStr.Split(',');

                if (result is AnyLangValue { Metadata.IsRecord: true } recordValue)
                {
                    var stagedRecordTargets = new List<(string Name, LangValueType Value)>();
                    foreach (var propStr in propStrs)
                    {
                        var propStrTrimmed = propStr.Trim();
                        var parts = propStrTrimmed.Split(':');
                        var propName = parts[0].Trim();
                        var aliasName = parts.Length > 1 ? parts[1].Trim() : propName;
                        if (!RecordRuntime.TryGetRecordField(recordValue, propName, out var recordFieldValue))
                            throw new NameError(node, propName);
                        if (aliasName != "_")
                            stagedRecordTargets.Add((aliasName, (LangValueType)recordFieldValue!));
                    }

                    foreach (var (aliasName, recordFieldValue) in stagedRecordTargets)
                        manager.Set(new LangId(aliasName, position: node.Position), recordFieldValue);
                    return new VoidLangValue();
                }

                // 获取右侧对象值
                if (result is not AnyLangValue objectValue)
                {
                    throw new TypeError(node, "对象解构赋值右侧必须是对象类型");
                }

                // 执行解构赋值
                foreach (var propStr in propStrs)
                {
                    var propStrTrimmed = propStr.Trim();
                    if (propStrTrimmed.Contains(":"))
                    {
                        // 处理带别名的对象解构：name: newName
                        var parts = propStrTrimmed.Split(':');
                        var propName = parts[0].Trim();
                        var aliasName = parts[1].Trim();

                        // 获取属性值
                        if (objectValue.InstanceData.TryGetValue(propName, out var propValue))
                        {
                            // 弃元：显式别名目标为 `_` 时跳过绑定
                            if (aliasName == "_") continue;
                            // 执行赋值
                            manager.Set(new LangId(aliasName, position: node.Position), propValue);
                        }
                        else
                        {
                            throw new NameError(node, propName);
                        }
                    }
                    else
                    {
                        // 处理基本对象解构：name
                        var propName = propStrTrimmed;

                        // 获取属性值
                        if (objectValue.InstanceData.TryGetValue(propName, out var propValue))
                        {
                            // 执行赋值
                            manager.Set(new LangId(propName, position: node.Position), propValue);
                        }
                        else
                        {
                            throw new NameError(node, propName);
                        }
                    }
                }

                return new VoidLangValue();
            }

            // 检查是否是 DOT 操作（成员访问或嵌套索引）
            if (operation.Opera == LangTokenType.Dot)
            {
                // 首先检查是否是嵌套索引赋值：matrix[0][1] <- value
                // 左侧应该是LangListItem（第一层索引），右侧应该是索引表达式
                if (operation.Right is { } finalIndex && LiteralCollectionRuntimeFactory.TryCreateIndex(operation.Left, out var outerListItem))
                {
                    // 获取外层索引的值：matrix[0] 返回内层数组
                    var outerCollectionValue = manager.GetValue(outerListItem.ListId);
                    var outerIndexValue = outerListItem.Key.Accept(this);

                    if (outerCollectionValue is ArrayLangValue outerArray)
                    {
                        // 获取内层数组
                        var innerArray = outerArray.Get(outerIndexValue as IntLangValue ??
                                                        throw new TypeError(node, "IntLangValue",
                                                            outerIndexValue.GetType().Name));

                        // 检查内层数组是否是ILangList类型
                        if (innerArray is ILangList innerListCollection)
                        {
                            // 获取最终索引
                            var finalIndexValue = finalIndex.Accept(this);

                            // 设置内层数组的元素
                            innerListCollection.Set(finalIndexValue, result);
                            return new VoidLangValue();
                        }
                    }
                    else if (outerCollectionValue is ListLangValue outerList)
                    {
                        // 获取内层数组
                        var innerArray = outerList.Get(outerIndexValue as IntLangValue ??
                                                       throw new TypeError(node, "IntLangValue",
                                                           outerIndexValue.GetType().Name));

                        // 检查内层数组是否是ILangList类型
                        if (innerArray is ILangList innerListCollection)
                        {
                            // 获取最终索引
                            var finalIndexValue = finalIndex.Accept(this);

                            // 设置内层数组的元素
                            innerListCollection.Set(finalIndexValue, result);
                            return new VoidLangValue();
                        }
                    }
                }

                // 处理 ClassName.staticField <- value 形式的静态字段赋值
                if (operation is { Left: LangId className, Right: LangId staticMemberName })
                {
                    // 获取类类型
                    if (manager.GetAny(className) is TypeTemplate classType)
                    {
                        // 设置静态字段值
                        classType.SetStaticMember(staticMemberName.IdName, result, manager);
                        return new VoidLangValue();
                    }
                }

                // 处理泛型类体内 Counter<T>.count <- value 形式的静态字段赋值：
                // 静态存储由原始模板与全部特化共享，按类原名解析即可。
                if (operation is
                    {
                        Left: GenericInstanceExpression
                        {
                            BaseExpression: LangId genericClassName,
                            CallArguments: null
                        },
                        Right: LangId genericMemberName
                    })
                {
                    if (manager.GetAny(genericClassName) is TypeTemplate genericClassType)
                    {
                        genericClassType.SetStaticMember(genericMemberName.IdName, result, manager);
                        return new VoidLangValue();
                    }
                }

                // 处理 node.member <- value 形式的赋值
                if (operation is { Left: LangId { IdName: "this" }, Right: LangId memberName })
                {
                    // 查找当前实例 - 支持 V1 和 V2
                    var thisValue = manager.GetValue(new LangId("this"));

                    if (thisValue is AnyLangValue anyValue)
                    {
                        // V2 架构：直接使用 SetField
                        anyValue.SetField(memberName.IdName, result, manager, node.Position);
                        return new VoidLangValue();
                    }

                    // 如果没有找到，可能是在init方法中，此时需要检查manager.IsFunc标志
                    if (manager.IsFunc)
                    {
                        // 在init方法中，当前实例应该是manager中的 node
                        if (thisValue is AnyLangValue anyValueInit)
                        {
                            // V2 架构
                            anyValueInit.SetField(memberName.IdName, result, manager, node.Position);
                            return new VoidLangValue();
                        }

                        throw new NameError(node, "this");
                    }
                }
                // 处理普通对象成员访问：person.name <- value
                else if (operation is { Left: { } leftExpr, Right: LangId memberNameObj })
                {
                    // 获取左侧对象的值
                    var leftValue = leftExpr.Accept(this);
                    if (leftValue is AnyLangValue anyObjV2)
                    {
                        anyObjV2.SetField(memberNameObj.IdName, result, manager, node.Position);
                        return new VoidLangValue();
                    }
                    // 宿主对象成员写入：可写属性/字段赋值，只读或未知成员报 ATTRIBUTE_ERROR（CMD-100）。
                    if (leftValue is NativeAnyLangValue nativeAnyValue)
                    {
                        if (nativeAnyValue.TrySetMember(memberNameObj.IdName, result, memberNameObj.Position))
                            return new VoidLangValue();
                        throw new AttributeError(memberNameObj.Position, memberNameObj.IdName,
                            nativeAnyValue.ClassName);
                    }
                    // super.field <- value：与 super.field 读取同口径，先判父类存在（批次 47）。
                    if (leftValue is SuperProxy superProxy)
                    {
                        superProxy.SetParentMember(memberNameObj.IdName, result, manager);
                        return new VoidLangValue();
                    }
                    if (leftValue is DistinctValueLangValue distinctValueObj)
                    {
                        throw new InvalidOperationError(distinctValueObj,
                            $"强类型别名 '{distinctValueObj.TypeName}' 的 'Value' 为只读成员，不能写入");
                    }
                    // null 接收者的成员写入必须是错误；静默成功会掩盖空引用（R08）。
                    if (leftValue is NullLangValue)
                    {
                        throw new NullReferenceError(node, memberNameObj.IdName);
                    }
                    // 错误对象的成员只读：赋值一律按语言 ATTRIBUTE_ERROR 拒绝，
                    // 与 VM/IL 的成员写入口径一致；Data 字典内容仍可正常修改。
                    if (leftValue is ErrorLangValue errorValueObj)
                    {
                        throw new AttributeError(memberNameObj.Position, memberNameObj.IdName,
                            errorValueObj.Body.TypeName);
                    }
                    // 处理内置类型（ThreadLangValue 等）的属性设置
                    else if (leftValue is ThreadLangValue threadValue)
                    {
                        switch (memberNameObj.IdName)
                        {
                            case "IsBackground":
                                if (result is BoolLangValue boolValue)
                                {
                                    threadValue.IsBackground = boolValue.Value;
                                    return new VoidLangValue();
                                }

                                throw new TypeError(node, "bool", result.TypeToString());
                            case "Name":
                                if (result is StringLangValue stringValue)
                                {
                                    threadValue.Name = stringValue.Value;
                                    return new VoidLangValue();
                                }

                                throw new TypeError(node, "string", result.TypeToString());
                            case "Priority":
                                if (result is IntLangValue intValue)
                                {
                                    threadValue.Priority = intValue.Value;
                                    return new VoidLangValue();
                                }

                                throw new TypeError(node, "int", result.TypeToString());
                            default:
                                throw new AttributeError(leftValue, memberNameObj.IdName, "Thread");
                        }
                    }
                }
            }
        }
        // 处理切片赋值：array[start:end] <- values
        else if (node.LeftExpression is SliceExpression or SliceLangValue)
        {
            var sliceValue = node.LeftExpression is SliceExpression syntax
                ? LiteralCollectionRuntimeFactory.CreateSlice(syntax)
                : (SliceLangValue)node.LeftExpression;
            return ApplySliceAssignment(node, sliceValue.Id.Accept(this), sliceValue.Start, sliceValue.End,
                sliceValue.Step, result);
        }
        // 处理嵌套切片赋值：matrix[0][start:end] <- values
        else if (node.LeftExpression is NestedSliceExpression nestedSlice)
        {
            return ApplySliceAssignment(node, nestedSlice.Target.Accept(this), nestedSlice.Start, nestedSlice.End,
                nestedSlice.Step, result);
        }
        // 处理索引访问赋值：array[index] <- value, list[index] <- value, dict[key] <- value
        else if (LiteralCollectionRuntimeFactory.TryCreateIndex(node.LeftExpression, out var listItem))
        {
            // 获取集合对象
            var collectionValue = manager.GetValue(listItem.ListId);

            // 元组不可变：与 IL（编译期）/VM（运行期）统一为 TYPE_ERROR。
            if (collectionValue is TupleLangValue)
            {
                throw new TypeError(node, "无法对类型 Tuple 执行索引赋值");
            }

            // 获取索引或键
            var indexValue = listItem.Key.Accept(this);

            // 检查是否是 AnyLangValue（类实例）且定义了 _setitem 方法
            if (collectionValue is AnyLangValue anyValue)
            {
                var setitemMethods = anyValue.Metadata.MethodTable.LookupMethod("_setitem");
                if (setitemMethods is not null && setitemMethods.Count > 0)
                {
                    // 创建一个 Instance 表达式来调用 _setitem 方法
                    var setitemCall = new Instance(
                        new LangId("_setitem"),
                        [indexValue, result],
                        [],
                        node.Position
                    );

                    // 通过 Dot 操作调用方法
                    anyValue.Dot(setitemCall, manager);
                    return new VoidLangValue();
                }

                throw new InvalidOperationError(node, $"类型 '{anyValue.ClassId.IdName}' 不支持索引赋值（未定义 _setitem 方法）");
            }

            // 检查集合是否是ILangList类型，如果是则调用其Set方法
            if (collectionValue is ILangList listCollection)
            {
                listCollection.Set(indexValue, result);
                return new VoidLangValue();
            }
        }

        // 处理普通变量赋值：name <- value
        if (node.Id is not null && !string.IsNullOrEmpty(node.Id.IdName))
        {
            // 方法体内按名直写字段：先按字段注解校验再写入执行作用域，
            // 否则错误要等到方法结束同步字段时才抛出，包住该赋值的 try/catch 捕获不到（G1）。
            // 只有当该名字最近的绑定恰好落在字段克隆帧时才校验：
            // 方法形参、内层 lambda/嵌套函数的形参或局部遮蔽字段时跳过。
            var isLocalDeclaration = node.IsLocalDeclaration ||
                (!string.IsNullOrEmpty(node.Id.AssumptionType) && manager.CurrentFunctionScopeBaseDepth >= 0);
            if (!isLocalDeclaration)
            {
                result = ValidateDirectFieldWriteIfNeeded(node.Id, result, node.Position);
            }

            if (isLocalDeclaration)
                manager.SetLocalDeclaration(node.Id, result);
            else
                manager.Set(node.Id, result);
        }
    
    
        return new VoidLangValue();
    }

} 
