using Old8Lang.AST;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Execution;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.LangParser;

using Old8Lang.Error.Enhanced;
namespace Old8Lang.AST.Visitor;

partial class TypeInferenceVisitor
{
    /// <summary>
    /// 解析 <c>GenericClass&lt;T&gt;</c> 这类类型引用对应的「静态外壳」类型。
    /// </summary>
    /// <remarks>
    /// 泛型类的静态成员属于未特化的类本身：IL 声明泛型类时会生成只含静态成员的同名类型，
    /// 特化类型不各存一份。因此对 <c>Holder&lt;int&gt;.count</c> 一类访问，
    /// 类型推断要回到外壳类型上查字段/方法，而不是特化类型。
    /// </remarks>
    private static Type? TryResolveGenericStaticShellType(LangExpression? expression, LocalManager local)
    {
        if (expression is GenericInstanceExpression { IsFunctionCall: false } generic &&
            generic.BaseExpression is LangId baseId &&
            local.GenericClasses.ContainsKey(baseId.IdName) &&
            local.ClassVar.TryGetValue(baseId.IdName, out var shell))
        {
            return shell;
        }

        return null;
    }

    public Type VisitSuperExpression(SuperExpression node)
    {
        if (local.InClassEnv?.BaseType is { } baseType && baseType != typeof(object))
        {
            return baseType;
        }

        return typeof(object);
    }

    public Type VisitThisExpression(ThisExpression node)
    {

        if (local.InClassEnv is not null)
        {
            // 返回当前类的类型（可能是 TypeBuilder 或 Type）
            return local.InClassEnv;
        }

        // 如果不在类环境中，返回 object 类型
        return typeof(object);
    
    
    }

    public Type VisitDslExpression(DslExpression node)
    {
        return typeof(Old8Lang.Runtime.Dsl.DslValue);
    }

    public Type? VisitTernaryExpression(TernaryExpression node)
    {

        // 三元表达式的输出类型是两个分支类型的公共类型：
        // int 与 double → double；int 与 string → object。
        // 统一交给 TypeUnifier，保证与多分支 return / match 的合并规则一致。
        var trueType = node.TrueExpression.Accept(this);
        var falseType = node.FalseExpression.Accept(this);

        return TypeUnifier.FindCommonType(trueType, falseType);
    
    
    }

    // ===== Value 节点实现 =====
    // 所有Value节点通过OutputType方法推断类型

    public Type? VisitAnyLangValue(AnyLangValue node)
    {

        return local.ClassVar.GetValueOrDefault(node.ClassId.IdName);
    
    
    }

    public Type VisitArrayLangValue(ArrayLangValue node)
    {

return typeof(object[]);
    
    }

    public Type VisitAsyncGeneratorLangValue(AsyncGeneratorLangValue node)
    {

return typeof(object);
    
    }

    public Type VisitAsyncStreamLangValue(AsyncStreamLangValue node)
    {

        return typeof(AsyncStreamLangValue);
    
    
    }

    public Type VisitAsyncSequenceLangValue(AsyncSequenceLangValue node)
    {
        return typeof(AsyncSequenceLangValue);
    }

    public Type VisitBoolLangValue(BoolLangValue node)
    {

return node.Value.GetType();
    
    }

    public Type VisitCancellationTokenLangValue(CancellationTokenLangValue node)
    {

        return typeof(CancellationToken);
    
    
    }

    public Type VisitCancellationTokenSourceLangValue(CancellationTokenSourceLangValue node)
    {

        return typeof(CancellationTokenSource);
    
    
    }

    public Type VisitCharLangValue(CharLangValue node)
    {

return node.Value.GetType();
    
    }

    public Type VisitClassMemberId(ClassMemberId node)
    {
        return typeof(object);
    }

    public Type VisitDictionaryLangValue(DictionaryLangValue node)
    {

return typeof(Dictionary<object, object>);
    
    }

    public Type VisitDoubleLangValue(DoubleLangValue node)
    {

return node.Value.GetType();
    
    }

    public Type? VisitErrorLangValue(ErrorLangValue node)
    {
        return typeof(object);
    }

    public Type VisitFuncLangValue(FuncLangValue node)
    {

        if (node.IsLambdaExpression)
        {
            return typeof(Delegate);
        }

        var idType = node.Id?.Accept(new TypeInferenceVisitor(local));
        if (idType is not null && idType != typeof(object)) return idType;
        var a = FuncLangValue.GetItemType(node.BlockStatement, local);
        return a;
    
    
    }

    public Type VisitGeneratorLangValue(GeneratorLangValue node)
    {

return typeof(object);
    
    }

    public Type VisitInstance(Instance node)
    {
        if (node.Id.IdName == "TaskCompletionSource" && !local.ClassVar.ContainsKey("TaskCompletionSource"))
            return typeof(TaskCompletionSourceLangValue);
        if (node.Id.IdName == "CancellationTokenSource" && !local.ClassVar.ContainsKey("CancellationTokenSource"))
            return typeof(CancellationTokenSourceLangValue);

        if (LangErrorTypes.IsConstructible(node.Id.IdName) &&
            !LangErrorBridge.IsUserShadowed(local, node.Id.IdName))
            return typeof(object);

        if (CompilerIlSpecialization.TryResolveStandardLibraryFunction(node, local, out var importedFunction, out _))
            return CompilerIlSpecialization.GetStandardLibraryFunctionReturnType(importedFunction);


        // 首先尝试通过全局函数注册器获取返回类型
        var globalFuncReturnType = node.TryGetGlobalFunctionReturnType(local);
        if (globalFuncReturnType is not null)
        {
            return globalFuncReturnType;
        }

        if (local.LocalDelegateReturnTypes.TryGetValue(node.Id.IdName, out var localDelegateReturnType))
        {
            return localDelegateReturnType;
        }

        if (TryGetDeclaredFunctionReturnType(node, out var declaredFunctionReturnType))
        {
            return declaredFunctionReturnType;
        }

        // 局部 lambda/委托遮蔽同名全局或泛型函数时，按动态函数值调用，返回类型未知。
        if (local.LocalDelegateTypes.ContainsKey(node.Id.IdName))
        {
            return typeof(object);
        }

        // 尝试泛型类型推断
        if (local.GenericFunctions.TryGetValue(node.Id.IdName, out var genericFunc))
        {
            // 注意：OutputType 不应该有副作用，也不应该修改 AST
            // 我们只需要推断返回类型
            var inferred = CompilerIlSpecialization.InferTypeArgumentsDetailed(genericFunc, node.Ids, local);

            if (inferred != null)
            {
                // 使用 GenericTypeResolver 解析返回类型；特化方法的签名由
                // GenericMethodSpecializer 决定，这里必须与发射端一致。
                var resolver = new GenericTypeResolver(
                    inferred.Types, local, local.Interpreter, inferred.SourceNames);
                var returnType = CompilerIlSpecialization.ResolveSpecializedReturnType(genericFunc, resolver, local);

                // 发射端在 void 调用点补压 VoidLangValue 单例（语言层 void 是值，不是空栈），
                // 推断若仍报 void，语句丢弃就不会 pop，求值栈残留一个值。
                return returnType == typeof(void) ? typeof(VoidLangValue) : returnType;
            }
        }

        // 类方法体内裸方法名 + 命名实参（Todo 2063）：编译端按 this.method(命名实参) 发射，
        // 返回类型必须同步解析，否则调用点按 object 做转换会生成无效 IL。
        if (node.NamedArgs is { Count: > 0 } && local.InClassEnv is TypeBuilder namedImplicitThisType &&
            local.TryResolveBuildingMethod(namedImplicitThisType, node.Id.IdName, node.Ids.Count,
                [.. node.NamedArgs.Select(argument => argument.Name)], null,
                out var namedImplicitPending, out var namedImplicitCompletedBase))
        {
            var namedImplicitReturnType = namedImplicitPending?.ReturnType ??
                                          namedImplicitCompletedBase?.ReturnType ?? typeof(object);
            return namedImplicitReturnType == typeof(void) ? typeof(VoidLangValue) : namedImplicitReturnType;
        }

        if (node.Ids.Any(argument => argument is SpreadElementExpression))
        {
            Type? spreadReturnType = null;
            foreach (var (key, method) in local.DelegateVar)
            {
                if ((key != node.Id.IdName && !key.StartsWith($"{node.Id.IdName}$", StringComparison.Ordinal)) ||
                    !local.FuncParameters.ContainsKey(key))
                    continue;

                var candidateType = method.ReturnType == typeof(void)
                    ? typeof(VoidLangValue)
                    : method.ReturnType;
                if (spreadReturnType is null)
                {
                    spreadReturnType = candidateType;
                }
                else if (spreadReturnType != candidateType)
                {
                    return typeof(object);
                }
            }

            if (spreadReturnType is not null)
                return spreadReturnType;
        }

        // 命名实参的调用由编译器重建为解释器 Instance 执行（参数按名重排、默认值填充都在运行期完成），
        // 生成的方法返回 object。这里若按位置实参数量推导委托返回类型，调用点会按 int/double
        // 再装箱一次，把已装箱的返回值当成新对象，得到错误数值。
        // 局部委托（lambda 赋值）的返回类型已在上面的 LocalDelegateReturnTypes 分支得到，
        // 走不到这里，因此命名实参调用统一按 object（或已知类类型）推断。
        if (node.NamedArgs is { Count: > 0 })
        {
            return local.ClassVar.GetValueOrDefault(node.Id.IdName) ?? typeof(object);
        }

        // 尝试使用函数名+参数类型查找（支持重载）
        // 先尝试精确匹配参数类型
        var actualParamTypes = node.Ids.Select(id => id.Accept(this)).ToArray();
        var actualParamTypeNames = string.Join("_", actualParamTypes.Select(t => t?.Name ?? "object"));
        var exactDelegateKey = $"{node.Id.IdName}${actualParamTypeNames}";
        var result = local.DelegateVar.GetValueOrDefault(exactDelegateKey);

        // 如果找不到，可能是带默认参数的函数，尝试查找参数数量匹配的方法
        if (result is null)
        {
            // 遍历所有委托变量，查找参数数量匹配的方法
            foreach (var (key, method) in local.DelegateVar)
            {
                if (!key.StartsWith($"{node.Id.IdName}$"))
                    continue;

                // 获取方法参数信息
                var methodParams = method.GetParameters();

                // 检查参数数量是否匹配
                if (methodParams.Length >= node.Ids.Count)
                {
                    // 获取函数的参数列表信息
                    if (local.FuncParameters.TryGetValue(key, out var funcParams))
                    {
                        // 计算必需参数的数量（没有默认值的参数）
                        int requiredParamsCount = funcParams.Count(t => t.DefaultValue is null);

                        // 如果实际参数数量大于等于必需参数数量，则可以匹配
                        if (node.Ids.Count >= requiredParamsCount)
                        {
                            result = method;
                            break;
                        }
                    }
                    else if (methodParams.Length == node.Ids.Count)
                    {
                        // 完全匹配
                        result = method;
                        break;
                    }
                }
            }
        }

        if (result is not null)
        {
            // IL 在 void 函数的调用点补压 VoidLangValue 单例（语言层 void 是值，不是空栈），
            // 表达式类型必须同步为引用类型，比较/赋值/语句丢弃才能按“一次调用留下一个值”处理。
            return result.ReturnType == typeof(void) ? typeof(VoidLangValue) : result.ReturnType;
        }

        // 类方法体内的裸实例方法调用（隐式 this）：编译端按 this.method() 发射，
        // 返回类型必须同步解析，否则调用点按 object 做转换会生成无效 IL。
        if (local.InClassEnv is TypeBuilder implicitThisType)
        {
            var positionalTypes = node.NamedArgs is { Count: > 0 }
                ? null
                : node.Ids.Select(id => id.Accept(this) ?? typeof(object)).ToArray();
            if (local.TryResolveBuildingMethod(implicitThisType, node.Id.IdName, node.Ids.Count,
                    node.NamedArgs is { Count: > 0 } ? node.NamedArgs.Select(argument => argument.Name).ToArray() : null,
                    positionalTypes,
                    out var implicitPending,
                    out var implicitCompletedBase))
            {
                var implicitReturnType = implicitPending?.ReturnType ?? implicitCompletedBase?.ReturnType ?? typeof(object);
                return implicitReturnType == typeof(void) ? typeof(VoidLangValue) : implicitReturnType;
            }
        }

        var classType = local.ClassVar.GetValueOrDefault(node.Id.IdName);
        if (classType is null)
        {
            // 如果找不到类类型，尝试从ClassVar中查找TypeBuilder
            foreach (var kv in local.ClassVar)
            {
                if (kv.Key == node.Id.IdName)
                {
                    classType = kv.Value;
                    break;
                }
            }
        }

        return classType ?? typeof(object);
    
    
    }

    public Type VisitIntLangValue(IntLangValue node)
    {

return node.Value.GetType();
    
    }

    internal bool TryGetDeclaredFunctionReturnType(Instance node, out Type returnType)
    {
        returnType = typeof(object);
        var annotation = local.GetEffectiveLocalAnnotation(node.Id.IdName);
        if (string.IsNullOrWhiteSpace(annotation) &&
            local.Globals is { } globals &&
            globals.IsGlobalScoped(node.Id.IdName))
        {
            annotation = globals.GetScopedAnnotation(node.Id.IdName);
        }

        if (string.IsNullOrWhiteSpace(annotation) &&
            local.LogicalVarTypes.TryGetValue(node.Id.IdName, out var logicalType))
        {
            annotation = logicalType.Name;
        }

        if (string.IsNullOrWhiteSpace(annotation))
        {
            return false;
        }

        if (!TypeChecker.TryGetFunctionReturnType(annotation, node.Ids?.Count, out var returnTypeName) ||
            string.IsNullOrWhiteSpace(returnTypeName))
        {
            return false;
        }

        var resolved = new LangId("__declared_function_return", returnTypeName.Trim()).Accept(this);
        if (resolved is null)
        {
            return false;
        }

        if (resolved == typeof(object) &&
            !string.Equals(returnTypeName.Trim(), "object", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(returnTypeName.Trim(), "any", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        returnType = resolved == typeof(void) ? typeof(VoidLangValue) : resolved;
        return true;
    }

    public Type VisitLangListItem(LangListItem node)
    {

        if (node.IsSafe)
            return typeof(object);

        var listType = node.ListId.Accept(this);

        if (listType == typeof(string))
        {
            return typeof(char); // 字符串索引访问返回 char 类型
        }

        if (listType!.IsArray)
        {
            // 数组索引访问返回数组元素类型
            return listType.GetElementType() ?? typeof(object);
        }

        if (listType.IsGenericType && listType.GetGenericTypeDefinition() == typeof(List<>))
        {
            // List<T>索引访问返回T类型
            return listType.GetGenericArguments()[0];
        }

        if (listType.FullName?.StartsWith("System.ValueTuple") == true)
        {
            // ValueTuple 索引访问
            // 如果索引是非负常量，可以推断出具体的元素类型；负数需要运行期才知道长度
            if (node.Key is ILiteralSyntax { Kind: LiteralKind.Int, LiteralValue: int and >= 0 } intLiteral)
            {
                var index = (int)intLiteral.LiteralValue!;
                var elementType = node.GetValueTupleElementType(listType, index);
                if (elementType != null)
                {
                    return elementType;
                }
            }

            // 如果索引不是常量，返回 object（因为 ITuple 索引器返回 object）
            return typeof(object);
        }

        if (listType == typeof(Dictionary<object, object>))
        {
            // 字典值可以是任意类型
        }

        if (listType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(listType))
        {
            return ResolveOperatorReturnType(listType, "_getitem", local);
        }

        return typeof(object);
    
    
    }

    /// <summary>
    /// 解析自定义类（<see cref="Old8Lang.Runtime.LangObject"/> 子类）上运算符重载方法的精确返回类型。
    /// 供 <see cref="TypeInferenceVisitor"/> 与 IL 发射器共用，确保推断类型与实际压栈类型严格一致。
    /// </summary>
    public static Type ResolveOperatorReturnType(Type? receiverType, string operatorMethodName, LocalManager local)
    {
        if (receiverType is null || receiverType == typeof(Old8Lang.Runtime.LangObject))
        {
            return typeof(object);
        }

        int expectedParamCount = operatorMethodName is "_neg" or "_not" ? 0 : 1;

        if (receiverType is TypeBuilder tb)
        {
            if (local.BuildingClassMethods is not null &&
                local.BuildingClassMethods.TryGetValue(tb, out var pendingMethods))
            {
                var matchedReturnTypes = pendingMethods
                    .Where(m => !m.IsStatic && m.Name == operatorMethodName && m.ParameterTypes.Length == expectedParamCount)
                    .Select(m => m.ReturnType)
                    .Distinct()
                    .ToList();

                if (matchedReturnTypes.Count == 1 && matchedReturnTypes[0] != typeof(void))
                {
                    return matchedReturnTypes[0];
                }
            }

            return typeof(object);
        }

        var methods = receiverType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name == operatorMethodName &&
                        m.DeclaringType != typeof(Old8Lang.Runtime.LangObject) &&
                        m.GetParameters().Length == expectedParamCount)
            .Select(m => m.ReturnType)
            .Distinct()
            .ToList();

        if (methods.Count == 1 && methods[0] != typeof(void))
        {
            return methods[0];
        }

        return typeof(object);
    }

} 
