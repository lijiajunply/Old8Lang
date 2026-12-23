using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.Semantic;

namespace Old8Lang.Runtime.Contracts;

/// <summary>
/// 规约声明绑定：把 AST 谓词规范化为只读谓词树，并集中校验支持范围、类型与操作集。
/// 三后端、静态分析与导出共用同一绑定模型。
/// </summary>
public static partial class ContractBinder
{
    private sealed record FunctionBinding(BoundFunctionContract? Contract);
    private sealed record ClassBinding(BoundClassContract? Contract);

    private static readonly ConditionalWeakTable<FunctionSyntax, FunctionBinding> FunctionCache = new();
    private static readonly ConditionalWeakTable<ClassSyntax, ClassBinding> ClassCache = new();

    /// <summary>获取已缓存的绑定结果（若此前已绑定）。</summary>
    public static bool TryGetCachedFunction(FunctionSyntax syntax, out BoundFunctionContract? contract)
    {
        if (FunctionCache.TryGetValue(syntax, out var binding))
        {
            contract = binding.Contract;
            return true;
        }

        contract = null;
        return false;
    }

    /// <summary>获取已缓存的类不变量绑定结果。</summary>
    public static bool TryGetCachedClass(ClassSyntax syntax, out BoundClassContract? contract)
    {
        if (ClassCache.TryGetValue(syntax, out var binding))
        {
            contract = binding.Contract;
            return true;
        }

        contract = null;
        return false;
    }

    /// <summary>
    /// 绑定顶层 / 无类上下文的函数规约；无规约子句时返回 null。
    /// </summary>
    public static BoundFunctionContract? GetOrBindFunction(FunctionSyntax syntax)
        => BindFunctionCore(syntax, null, isStaticMethod: false);

    /// <summary>
    /// 绑定类声明：校验并绑定 invariant 子句与全部成员方法上的规约，返回类型不变量契约（无 invariant 时为 null）。
    /// </summary>
    public static BoundClassContract? BindClass(ClassSyntax syntax)
    {
        if (ClassCache.TryGetValue(syntax, out var cached))
        {
            return cached.Contract;
        }

        var model = BuildClassModel(syntax);
        var classContract = BindClassInvariants(model);

        foreach (var (methodSyntax, isStatic) in model.Methods)
        {
            BindFunctionCore(methodSyntax, model, isStatic);
        }

        ClassCache.Add(syntax, new ClassBinding(classContract));
        return classContract;
    }

    private static BoundFunctionContract? BindFunctionCore(
        FunctionSyntax syntax,
        ContractClassModel? classModel,
        bool isStaticMethod)
    {
        if (FunctionCache.TryGetValue(syntax, out var cached))
        {
            return cached.Contract;
        }

        if (syntax.ContractClauses.Count == 0)
        {
            FunctionCache.Add(syntax, new FunctionBinding(null));
            return null;
        }

        var contract = BindFunction(syntax, classModel, isStaticMethod);
        FunctionCache.Add(syntax, new FunctionBinding(contract));
        return contract;
    }

    private static BoundFunctionContract BindFunction(
        FunctionSyntax syntax,
        ContractClassModel? classModel,
        bool isStaticMethod)
    {
        var clausesSyntax = syntax.ContractClauses;
        var firstClausePosition = clausesSyntax[0].Position;

        if (syntax.IsAsync)
        {
            Throw(firstClausePosition, "异步函数暂不支持 requires/ensures 规约");
        }

        if (syntax.IsExpressionBody)
        {
            Throw(firstClausePosition, "表达式体函数暂不支持 requires/ensures 规约，请改用块体 { ... }");
        }

        if (syntax.IsDeclarationOnly)
        {
            Throw(firstClausePosition, "只有签名而无函数体的声明暂不支持 requires/ensures 规约");
        }

        if (syntax.Id is null)
        {
            Throw(firstClausePosition, "匿名函数暂不支持 requires/ensures 规约");
        }

        if (syntax.GenericParameters is { Count: > 0 })
        {
            Throw(firstClausePosition, "泛型函数暂不支持 requires/ensures 规约");
        }

        if (syntax.Decorators is { Count: > 0 })
        {
            Throw(firstClausePosition, "带装饰器的函数暂不支持 requires/ensures 规约");
        }

        if (classModel is not null)
        {
            if (isStaticMethod)
            {
                Throw(firstClausePosition, "静态方法暂不支持 requires/ensures 规约");
            }

            if (classModel.IsGeneric)
            {
                Throw(firstClausePosition, "泛型类的成员方法暂不支持 requires/ensures 规约");
            }

            if (!classModel.IsPlainClass)
            {
                Throw(firstClausePosition,
                    "实例方法规约暂只支持无继承、无 mixin、非泛型的普通类");
            }
        }

        if (ContainsYield(syntax.Body))
        {
            Throw(firstClausePosition, "生成器函数暂不支持 requires/ensures 规约");
        }

        var functionName = syntax.Id.IdName;
        var isConstructor = classModel is not null && functionName == "init";
        var returnAnnotation = syntax.Id.AssumptionType?.Trim() ?? string.Empty;
        var returnKind = ContractScalar.TryParseKind(returnAnnotation);
        var hasResultValue = true;
        if (isConstructor && (string.IsNullOrEmpty(returnAnnotation) ||
                              string.Equals(returnAnnotation, "void", StringComparison.Ordinal)))
        {
            hasResultValue = false;
            returnKind = ContractScalarKind.Bool;
        }
        else if (returnKind is null)
        {
            Throw(syntax.Id.Position,
                $"规约函数必须显式声明 int 或 bool 返回类型（例如 :int），实际为 '{returnAnnotation}'");
        }

        var parameters = new List<ContractParameterInfo>();
        var parameterMap = new Dictionary<string, (int Index, ContractScalarKind Kind)>(StringComparer.Ordinal);
        var hasEnsures = clausesSyntax.Any(c => c.Kind == ContractClauseKind.Ensures);
        var resultSpelling = ContextualKeywordRegistry.GetSpelling(ContextualKeywordType.Result);

        for (var i = 0; i < syntax.Parameters.Count; i++)
        {
            var parameter = syntax.Parameters[i];
            if (parameter.IsParams)
            {
                Throw(parameter.Position, $"规约函数暂不支持可变参数 'params {parameter.IdName}'");
            }

            if (parameter.IdName == "_")
            {
                Throw(parameter.Position, "规约函数暂不支持弃元形参 '_'");
            }

            var parameterKind = ContractScalar.TryParseKind(parameter.AssumptionType);
            if (parameterKind is null)
            {
                Throw(parameter.Position,
                    $"规约函数形参 '{parameter.IdName}' 必须显式标注 int 或 bool 类型，实际为 '{parameter.AssumptionType}'");
            }

            if (parameter.DefaultValue is not null)
            {
                ValidateDefaultValue(parameter.DefaultValue, parameterKind.Value, parameter.Position, parameter.IdName);
            }

            if (hasEnsures &&
                (parameter.ContextualKeyword == ContextualKeywordType.Result || parameter.IdName == resultSpelling))
            {
                Throw(parameter.Position,
                    $"函数包含 ensures 子句时，result 保留为返回值；请重命名形参 '{parameter.IdName}'");
            }

            parameters.Add(new ContractParameterInfo(parameter.IdName, parameterKind.Value, i));
            parameterMap[parameter.IdName] = (i, parameterKind.Value);
        }

        var bindContext = new FunctionBindContext(
            syntax,
            returnKind.Value,
            parameterMap,
            classModel,
            isStaticMethod,
            HasResultValue: hasResultValue);

        var kindCounters = new Dictionary<ContractClauseKind, int>
        {
            [ContractClauseKind.Requires] = 0,
            [ContractClauseKind.Ensures] = 0,
            [ContractClauseKind.Invariant] = 0
        };
        var clauses = new List<BoundContractClause>(clausesSyntax.Count);
        var usedParameters = new SortedSet<int>();
        var oldFieldKinds = new Dictionary<string, ContractScalarKind>(StringComparer.Ordinal);
        var overallIndex = 0;

        var allowFields = classModel is not null && !isStaticMethod;
        foreach (var clauseSyntax in clausesSyntax)
        {
            var allowResult = clauseSyntax.Kind == ContractClauseKind.Ensures && hasResultValue;
            var allowOld = clauseSyntax.Kind == ContractClauseKind.Ensures && classModel is not null &&
                           !isStaticMethod && !isConstructor;
            var bound = BindPredicate(clauseSyntax.Predicate, bindContext, allowResult, allowFields, allowOld);
            if (bound.Kind != ContractScalarKind.Bool)
            {
                Throw(clauseSyntax.Position,
                    $"{clauseSyntax.Kind.ToString().ToLowerInvariant()} 子句谓词必须是 bool 类型，实际为 {bound.Kind}");
            }

            CollectUsedParameters(bound.Predicate, usedParameters);
            if (allowOld)
                CollectOldFields(bound.Predicate, oldFieldKinds, classModel!);
            kindCounters[clauseSyntax.Kind]++;
            overallIndex++;
            clauses.Add(new BoundContractClause
            {
                Kind = clauseSyntax.Kind,
                KindIndex = kindCounters[clauseSyntax.Kind],
                OverallIndex = overallIndex,
                Predicate = bound.Predicate,
                Position = clauseSyntax.Position,
                EndPosition = clauseSyntax.EndPosition,
                Text = clauseSyntax.Text
            });
        }

        var qualifiedName = classModel is null ? functionName : $"{classModel.ClassName}.{functionName}";
        return new BoundFunctionContract
        {
            FunctionName = functionName,
            QualifiedName = qualifiedName,
            ReturnType = hasResultValue ? ContractScalar.KindName(returnKind.Value) : "void",
            ReturnKind = returnKind.Value,
            Parameters = parameters,
            Clauses = clauses,
            UsedParameterIndices = [.. usedParameters],
            OldFieldKinds = oldFieldKinds,
            HasImplicitThis = classModel is not null && !isStaticMethod,
            OwnerClassName = classModel?.ClassName,
            IsConstructor = isConstructor,
            HasResultValue = hasResultValue,
            DeclarationPosition = syntax.Position
        };
    }

    private static void ValidateDefaultValue(
        LangExpression defaultValue,
        ContractScalarKind expectedKind,
        SourcePosition position,
        string parameterName)
    {
        if (!TryReadDefaultLiteral(defaultValue, out var literalKind))
        {
            Throw(position,
                $"规约函数形参 '{parameterName}' 的默认值必须是同类型字面量（允许负整数）");
            return;
        }

        var expectedLiteralKind = expectedKind == ContractScalarKind.Int ? LiteralKind.Int : LiteralKind.Bool;
        if (literalKind != expectedLiteralKind)
        {
            Throw(position,
                $"规约函数形参 '{parameterName}' 的默认值必须是同类型字面量（{ContractScalar.KindName(expectedKind)}）");
        }
    }

    private static bool TryReadDefaultLiteral(LangExpression expression, out LiteralKind kind)
    {
        switch (expression)
        {
            case ScalarLiteralExpression { Kind: LiteralKind.Int, LiteralValue: int }:
                kind = LiteralKind.Int;
                return true;
            case ScalarLiteralExpression { Kind: LiteralKind.Bool, LiteralValue: bool }:
                kind = LiteralKind.Bool;
                return true;
            case Operation
            {
                Left: null,
                Opera: LangTokenType.Minus,
                Right: ScalarLiteralExpression { Kind: LiteralKind.Int, LiteralValue: int value }
            } when value != int.MinValue:
                kind = LiteralKind.Int;
                return true;
            default:
                kind = default;
                return false;
        }
    }

    private static BoundClassContract? BindClassInvariants(ContractClassModel model)
    {
        var syntax = model.Syntax;
        if (syntax.Invariants.Count == 0)
        {
            return null;
        }

        var firstPosition = syntax.Invariants[0].Position;
        if (syntax.IsInterface || syntax.IsMixin || syntax.IsUnion)
        {
            Throw(firstPosition, "invariant 仅支持普通类与 record，接口 / mixin / union 暂不支持");
        }

        if (syntax.IsAbstract)
        {
            Throw(firstPosition, "抽象类暂不支持 invariant 子句");
        }

        if (model.IsGeneric)
        {
            Throw(firstPosition, "泛型类暂不支持 invariant 子句");
        }

        if (model.HasInheritanceOrMixin)
        {
            Throw(firstPosition, "invariant 仅支持无继承、无 mixin 的普通类");
        }

        var context = new FunctionBindContext(Syntax: null, ContractScalarKind.Bool,
            new Dictionary<string, (int, ContractScalarKind)>(StringComparer.Ordinal),
            model, IsStaticMethod: false, InvariantBinding: true);
        var clauses = new List<BoundContractClause>(syntax.Invariants.Count);
        var fieldKinds = new Dictionary<string, ContractScalarKind>(StringComparer.Ordinal);
        var overallIndex = 0;

        foreach (var clauseSyntax in syntax.Invariants)
        {
            var predicate = BindPredicate(clauseSyntax.Predicate, context, allowResult: false, allowFields: true);
            if (predicate.Kind != ContractScalarKind.Bool)
            {
                Throw(clauseSyntax.Position,
                    $"invariant 子句谓词必须是 bool 类型，实际为 {predicate.Kind}");
            }

            CollectUsedFields(predicate.Predicate, fieldKinds, model);
            overallIndex++;
            clauses.Add(new BoundContractClause
            {
                Kind = ContractClauseKind.Invariant,
                KindIndex = overallIndex,
                OverallIndex = overallIndex,
                Predicate = predicate.Predicate,
                Position = clauseSyntax.Position,
                EndPosition = clauseSyntax.EndPosition,
                Text = clauseSyntax.Text
            });
        }

        ValidateInvariantClassMembers(model, firstPosition);

        var contract = new BoundClassContract
        {
            ClassName = syntax.ClassName,
            Invariants = clauses,
            FieldKinds = fieldKinds,
            DeclarationPosition = syntax.Position
        };
        model.InvariantContract = contract;
        return contract;
    }

    private static void ValidateInvariantClassMembers(ContractClassModel model, SourcePosition firstPosition)
    {
        _ = firstPosition;
        foreach (var (methodSyntax, _) in model.Methods)
        {
            if (methodSyntax.IsAsync || ContainsYield(methodSyntax.Body))
            {
                Throw(methodSyntax.Position,
                    $"类型不变量暂不支持异步或生成器方法 '{model.ClassName}.{methodSyntax.Id?.IdName}'");
            }
        }

        foreach (var asyncMethod in model.AsyncMethods)
        {
            Throw(asyncMethod.Position,
                $"类型不变量暂不支持异步或生成器方法 '{model.ClassName}.{asyncMethod.Id?.IdName}'");
        }

        foreach (var (methodSyntax, isStatic) in model.Methods)
        {
            var methodName = methodSyntax.Id?.IdName;
            if (methodName != "init" || isStatic)
            {
                continue;
            }

            ValidateConstructorBody(model, methodSyntax);
        }

        // 禁止通过属性 setter / init 访问器修改受约束字段。
        foreach (var (methodSyntax, isStatic) in model.Methods)
        {
            var methodName = methodSyntax.Id?.IdName;
            if (methodName is null || isStatic)
            {
                continue;
            }

            var isPropertySetter =
                methodName.StartsWith(PropertyRuntime.SetterPrefix, StringComparison.Ordinal) ||
                methodName.StartsWith(PropertyRuntime.InitSetterPrefix, StringComparison.Ordinal);
            if (!isPropertySetter)
            {
                continue;
            }

            foreach (var write in EnumerateFieldWrites(methodSyntax.Body))
            {
                if (model.ProtectedFieldNames.Contains(write))
                {
                    Throw(methodSyntax.Position,
                        $"禁止通过属性访问器 '{methodName}' 修改受类型不变量约束的字段 '{write}'");
                }
            }
        }
    }

    private static void ValidateConstructorBody(ContractClassModel model, FunctionSyntax initSyntax)
    {
        var shadowed = CollectConstructorShadowedNames(initSyntax);
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>();
        stack.Push(initSyntax.Body);

        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!visited.Add(node))
            {
                continue;
            }

            switch (node)
            {
                case LambdaExpression:
                case FuncInit:
                case AsyncFuncInit:
                case ClassInit:
                    Throw(node is IOldLangTree tree ? tree.Position : initSyntax.Position,
                        "类型不变量的构造期（init）不支持声明嵌套函数、lambda 或嵌套类");
                    continue;

                case CallExpression call:
                    if (!IsShadowedConstructorName(call.Id.IdName, call.Position, shadowed) &&
                        model.InstanceMethodNames.Contains(call.Id.IdName))
                    {
                        Throw(call.Position,
                            $"类型不变量的构造期（init）不支持调用实例方法 '{call.Id.IdName}'");
                    }

                    break;

                case FunctionCallExpression functionCall:
                    if (functionCall.FunctionExpression is LangId callee &&
                        !IsShadowedConstructorName(callee.IdName, functionCall.Position, shadowed) &&
                        model.InstanceMethodNames.Contains(callee.IdName))
                    {
                        Throw(functionCall.Position,
                            $"类型不变量的构造期（init）不支持调用实例方法 '{callee.IdName}'");
                    }

                    if (ContainsThisExpression(functionCall.FunctionExpression))
                    {
                        Throw(functionCall.Position,
                            "类型不变量的构造期（init）不支持通过 this 调用方法（可能泄露 this）");
                    }

                    break;

                case ThisExpression thisExpr:
                    Throw(thisExpr.Position,
                        "类型不变量的构造期（init）不支持泄露 this（只能通过 this.field 直接读写本类字段）");
                    break;

                case LangId methodReference when
                    !IsShadowedConstructorName(methodReference.IdName, methodReference.Position, shadowed) &&
                    model.InstanceMethodNames.Contains(methodReference.IdName):
                    Throw(methodReference.Position,
                        $"类型不变量的构造期（init）不支持引用或调用实例方法 '{methodReference.IdName}'");
                    break;

                case Operation
                {
                    Opera: LangTokenType.Dot or LangTokenType.QuestionDot,
                    Left: ThisExpression,
                    Right: LangId member
                } memberAccess:
                {
                    if (model.InstanceMethodNames.Contains(member.IdName) ||
                        model.PropertyNames.Contains(member.IdName))
                    {
                        Throw(memberAccess.Position,
                            $"类型不变量的构造期（init）不支持通过 this 调用实例方法或属性 '{member.IdName}'");
                    }

                    if (!model.Fields.TryGetValue(member.IdName, out var field) || field.IsHidden)
                    {
                        Throw(memberAccess.Position,
                            $"类型不变量的构造期（init）只能访问本类直接声明的字段，不能访问 '{member.IdName}'");
                    }

                    // 允许直接 this.field 读取/赋值：不再递归左操作数 ThisExpression。
                    continue;
                }
            }

            foreach (var child in AstTreeChildEnumerator.GetChildren(node))
            {
                if (child is IOldLangTree)
                {
                    stack.Push(child);
                }
            }
        }
    }

    private sealed record ConstructorShadowedNames(
        HashSet<string> Parameters,
        Dictionary<string, SourcePosition> LocalDeclarations);

    private static ConstructorShadowedNames CollectConstructorShadowedNames(FunctionSyntax initSyntax)
    {
        var parameters = new HashSet<string>(StringComparer.Ordinal);
        foreach (var parameter in initSyntax.Parameters)
        {
            if (!string.IsNullOrEmpty(parameter.IdName) && parameter.IdName != "_")
            {
                parameters.Add(parameter.IdName);
            }
        }

        var declarations = new Dictionary<string, SourcePosition>(StringComparer.Ordinal);
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>();
        stack.Push(initSyntax.Body);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!visited.Add(node))
            {
                continue;
            }

            switch (node)
            {
                case SetStatement { Id: not null } set:
                    RecordLocalDeclaration(declarations, set.Id.IdName,
                        set.Id.Position.Line > 0 ? set.Id.Position : set.Position);
                    break;
                case ForInStatement forIn:
                    foreach (var id in forIn.Ids)
                    {
                        RecordLocalDeclaration(declarations, id.IdName,
                            id.Position.Line > 0 ? id.Position : forIn.Position);
                    }

                    break;
                case AsyncForInStatement asyncForIn:
                    foreach (var id in asyncForIn.Ids)
                    {
                        RecordLocalDeclaration(declarations, id.IdName,
                            id.Position.Line > 0 ? id.Position : asyncForIn.Position);
                    }

                    break;
                case TryStatement tryStatement:
                    foreach (var clause in tryStatement.CatchClauses)
                    {
                        if (clause.Variable is { } variable)
                        {
                            RecordLocalDeclaration(declarations, variable.IdName,
                                variable.Position.Line > 0 ? variable.Position : clause.Position);
                        }
                    }

                    break;
                case LambdaExpression:
                case FuncInit:
                case AsyncFuncInit:
                case ClassInit:
                    continue;
            }

            foreach (var child in AstTreeChildEnumerator.GetChildren(node))
            {
                if (child is IOldLangTree)
                {
                    stack.Push(child);
                }
            }
        }

        return new ConstructorShadowedNames(parameters, declarations);
    }

    private static void RecordLocalDeclaration(Dictionary<string, SourcePosition> declarations,
        string name, SourcePosition position)
    {
        if (string.IsNullOrEmpty(name) || name == "_")
        {
            return;
        }

        if (!declarations.TryGetValue(name, out var existing) ||
            position.Line < existing.Line ||
            (position.Line == existing.Line && position.Column < existing.Column))
        {
            declarations[name] = position;
        }
    }

    private static bool IsShadowedConstructorName(
        string name,
        SourcePosition usePosition,
        ConstructorShadowedNames shadowed)
    {
        if (shadowed.Parameters.Contains(name))
        {
            return true;
        }

        if (!shadowed.LocalDeclarations.TryGetValue(name, out var declaration))
        {
            return false;
        }

        if (usePosition.Line <= 0)
        {
            return false;
        }

        return declaration.Line < usePosition.Line ||
               (declaration.Line == usePosition.Line && declaration.Column <= usePosition.Column);
    }

    private static IEnumerable<string> EnumerateFieldWrites(BlockStatement body)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>();
        stack.Push(body);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!visited.Add(node))
            {
                continue;
            }

            switch (node)
            {
                case SetStatement set:
                    if (set.Id is not null && !string.IsNullOrEmpty(set.Id.IdName))
                    {
                        yield return set.Id.IdName;
                    }

                    if (set.LeftExpression is Operation
                        {
                            Opera: LangTokenType.Dot or LangTokenType.QuestionDot,
                            Left: ThisExpression,
                            Right: LangId field
                        })
                    {
                        yield return field.IdName;
                    }

                    break;
                case LambdaExpression:
                case FuncInit:
                case AsyncFuncInit:
                case ClassInit:
                    continue;
            }

            foreach (var child in AstTreeChildEnumerator.GetChildren(node))
            {
                if (child is IOldLangTree)
                {
                    stack.Push(child);
                }
            }
        }
    }

    private static bool ContainsThisExpression(object root)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!visited.Add(node))
            {
                continue;
            }

            if (node is ThisExpression)
            {
                return true;
            }

            foreach (var child in AstTreeChildEnumerator.GetChildren(node))
            {
                if (child is IOldLangTree)
                {
                    stack.Push(child);
                }
            }
        }

        return false;
    }

    private static bool ContainsYield(BlockStatement body)
    {
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var stack = new Stack<object>();
        stack.Push(body);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            if (!visited.Add(node))
            {
                continue;
            }

            switch (node)
            {
                case YieldStatement:
                    return true;
                case LambdaExpression:
                case FuncInit:
                case AsyncFuncInit:
                case ClassInit:
                    continue;
            }

            foreach (var child in AstTreeChildEnumerator.GetChildren(node))
            {
                if (child is IOldLangTree)
                {
                    stack.Push(child);
                }
            }
        }

        return false;
    }

    private static ContractClassModel BuildClassModel(ClassSyntax syntax)
    {
        var model = new ContractClassModel(syntax)
        {
            IsGeneric = syntax.GenericParameters is { Count: > 0 },
            HasInheritanceOrMixin = syntax.ParentClassName is not null ||
                                   syntax.BaseTypeReferences.Count > 0 ||
                                   syntax.MixinNames.Count > 0 ||
                                   syntax.ImplementsNames.Count > 0
        };

        var statements = syntax.Body.ImportStatements.Concat(syntax.Body.OtherStatements).ToList();
        foreach (var statement in statements)
        {
            switch (statement)
            {
                case ClassFieldSetStatement fieldSet:
                    AddField(model, fieldSet.Id);
                    break;
                case SetStatement { Id: not null } set:
                    AddField(model, set.Id is ClassMemberId memberId
                        ? memberId
                        : new ClassMemberId(set.Id));
                    break;
                case ClassFuncInitStatement method:
                {
                    var isStatic = method.Id.HasModifier(AccessModifierType.Static);
                    var methodName = method.Id.IdName;
                    model.Methods.Add((method.Function, isStatic));
                    if (isStatic)
                    {
                        model.StaticMethodNames.Add(methodName);
                    }
                    else
                    {
                        model.InstanceMethodNames.Add(methodName);
                    }

                    RecordPropertyName(model, methodName);
                    break;
                }
                case FuncInit func when func.Syntax.Id is not null:
                {
                    var methodName = func.Syntax.Id.IdName;
                    model.Methods.Add((func.Syntax, false));
                    model.InstanceMethodNames.Add(methodName);
                    RecordPropertyName(model, methodName);
                    break;
                }
                case AsyncFuncInit asyncFunc:
                    model.AsyncMethods.Add(asyncFunc.Syntax);
                    if (asyncFunc.Syntax.Id is not null)
                    {
                        var methodName = asyncFunc.Syntax.Id.IdName;
                        model.InstanceMethodNames.Add(methodName);
                        RecordPropertyName(model, methodName);
                    }

                    break;
            }
        }

        return model;
    }

    private static void AddField(ContractClassModel model, ClassMemberId memberId)
    {
        var name = memberId.IdName;
        if (string.IsNullOrEmpty(name))
        {
            return;
        }

        var isRecordPrimaryBacking = model.Syntax.IsRecord &&
            model.Syntax.RecordFields.Any(field =>
                string.Equals(PropertyRuntime.BackingFieldName(field.Name), name, StringComparison.Ordinal));
        var hidden = PropertyRuntime.IsHiddenName(name) && !isRecordPrimaryBacking;
        var modifiers = memberId.Modifiers;
        var isPrivate = modifiers.Contains(AccessModifierType.Private);
        var isStatic = modifiers.Contains(AccessModifierType.Static);
        var kind = ContractScalar.TryParseKind(memberId.AssumptionType);
        model.Fields.TryAdd(name, new ContractFieldModel(
            name,
            memberId.AssumptionType ?? string.Empty,
            isPrivate,
            isStatic,
            hidden || !string.IsNullOrEmpty(memberId.AssumptionType) && name.StartsWith(PropertyRuntime.FieldPrefix, StringComparison.Ordinal),
            kind,
            memberId.Position));
    }

    private static void RecordPropertyName(ContractClassModel model, string methodName)
    {
        if (methodName.StartsWith(PropertyRuntime.GetterPrefix, StringComparison.Ordinal))
        {
            model.PropertyNames.Add(methodName[PropertyRuntime.GetterPrefix.Length..]);
        }
        else if (methodName.StartsWith(PropertyRuntime.SetterPrefix, StringComparison.Ordinal))
        {
            model.PropertyNames.Add(methodName[PropertyRuntime.SetterPrefix.Length..]);
        }
        else if (methodName.StartsWith(PropertyRuntime.InitSetterPrefix, StringComparison.Ordinal))
        {
            model.PropertyNames.Add(methodName[PropertyRuntime.InitSetterPrefix.Length..]);
        }
    }

    private static (ContractPredicate Predicate, ContractScalarKind Kind) BindPredicate(
        LangExpression expression,
        FunctionBindContext context,
        bool allowResult,
        bool allowFields,
        bool allowOld = false)
    {
        switch (expression)
        {
            case ScalarLiteralExpression scalar:
                return BindLiteral(scalar);

            case LangId id:
                return BindIdentifier(id, context, allowResult);

            case Operation operation:
                return BindOperation(operation, context, allowResult, allowFields, allowOld);

            case ChainedComparisonExpression chain:
                return BindChainedComparison(chain, context, allowResult, allowFields, allowOld);

            case FunctionCallExpression call:
                if (IsOldCall(call))
                    return BindOldField(call.Arguments, call.Position, context, allowOld, allowFields);
                Throw(call.Position, "规约谓词中不允许函数调用");
                break;

            case CallExpression call:
                if (IsOldCall(call))
                    return BindOldField(call.Arguments, call.Position, context, allowOld, allowFields);
                Throw(call.Position, "规约谓词中不允许函数调用");
                break;

            case IndexExpression index:
                Throw(index.Position, "规约谓词中不允许索引访问");
                break;

            case NestedIndexExpression index:
                Throw(index.Position, "规约谓词中不允许索引访问");
                break;

            case ThisExpression thisExpr:
                Throw(thisExpr.Position, "规约谓词中的 this 只能以 this.field 直接读取私有标量字段");
                break;

            case LambdaExpression lambda:
                Throw(lambda.Position, "规约谓词中不允许 lambda 表达式");
                break;
        }

        var position = expression?.Position ?? default;
        Throw(position,
            $"规约谓词不支持表达式类型 '{expression?.GetType().Name ?? "null"}'；仅允许 int/bool 字面量、形参、result、括号、!、&&、||、同型 ==/!= 与整数大小比较");
        return default;
    }


    private static (ContractPredicate Predicate, ContractScalarKind Kind) BindChainedComparison(
        ChainedComparisonExpression chain,
        FunctionBindContext context,
        bool allowResult,
        bool allowFields,
        bool allowOld = false)
    {
        ContractPredicate? combined = null;
        for (var index = 0; index < chain.Operators.Count; index++)
        {
            var left = BindPredicate(chain.Operands[index], context, allowResult, allowFields, allowOld);
            var right = BindPredicate(chain.Operands[index + 1], context, allowResult, allowFields, allowOld);
            if (left.Kind != ContractScalarKind.Int || right.Kind != ContractScalarKind.Int)
            {
                Throw(chain.OperatorPositions[index],
                    "链式比较仅支持整数大小比较");
            }

            var comparisonOperator = chain.Operators[index] switch
            {
                LangTokenType.LessThan => ContractComparisonOperator.Less,
                LangTokenType.LessThanEquals => ContractComparisonOperator.LessEqual,
                LangTokenType.GreaterThan => ContractComparisonOperator.Greater,
                LangTokenType.GreaterThanEquals => ContractComparisonOperator.GreaterEqual,
                _ => throw new ContractDeclarationError(chain.OperatorPositions[index], "链式比较仅支持有序比较")
            };
            var comparison = new ContractComparisonPredicate(comparisonOperator, left.Predicate, right.Predicate,
                chain.OperatorPositions[index]);
            combined = combined is null
                ? comparison
                : new ContractAndPredicate(combined, comparison, chain.OperatorPositions[index]);
        }

        if (combined is null)
            Throw(chain.Position, "链式比较至少需要一个比较运算符");
        return (combined!, ContractScalarKind.Bool);
    }

    private static (ContractPredicate Predicate, ContractScalarKind Kind) BindLiteral(ScalarLiteralExpression scalar)
    {
        switch (scalar.Kind)
        {
            case LiteralKind.Int when scalar.LiteralValue is int intValue:
                return (new ContractLiteralPredicate(ContractScalar.FromInt(intValue), scalar.Position),
                    ContractScalarKind.Int);
            case LiteralKind.Bool when scalar.LiteralValue is bool boolValue:
                return (new ContractLiteralPredicate(ContractScalar.FromBool(boolValue), scalar.Position),
                    ContractScalarKind.Bool);
            default:
                Throw(scalar.Position,
                    $"规约谓词只允许 int/bool 标量字面量，实际为 {scalar.Kind}");
                return default;
        }
    }

    private static (ContractPredicate Predicate, ContractScalarKind Kind) BindIdentifier(
        LangId id,
        FunctionBindContext context,
        bool allowResult)
    {
        if (id.ContextualKeyword == ContextualKeywordType.Result && allowResult)
        {
            return (new ContractResultPredicate(context.ReturnKind, id.Position), context.ReturnKind);
        }

        if (context.Parameters.TryGetValue(id.IdName, out var parameter))
        {
            return (new ContractParameterPredicate(parameter.Index, id.IdName, parameter.Kind, id.Position),
                parameter.Kind);
        }

        if (id.ContextualKeyword == ContextualKeywordType.Result)
        {
            Throw(id.Position,
                "当前子句不能引用 result；requires 只能引用真实形参，void 函数 / 构造函数没有返回值");
        }

        Throw(id.Position,
            $"规约谓词引用了未绑定名字 '{id.IdName}'；只允许使用函数形参、ensures 中的 result 与本类私有标量字段");
        return default;
    }

    private static (ContractPredicate Predicate, ContractScalarKind Kind) BindOperation(
        Operation operation,
        FunctionBindContext context,
        bool allowResult,
        bool allowFields,
        bool allowOld = false)
    {
        if (operation.Left is null)
        {
            switch (operation.Opera)
            {
                case LangTokenType.Exclamation:
                case LangTokenType.Not:
                {
                    var operand = BindPredicate(operation.Right!, context, allowResult, allowFields, allowOld);
                    if (operand.Kind != ContractScalarKind.Bool)
                    {
                        Throw(operation.Position, "布尔取反的操作数必须是 bool 类型");
                    }

                    return (new ContractNotPredicate(operand.Predicate, operation.Position), ContractScalarKind.Bool);
                }
                case LangTokenType.Minus:
                {
                    if (operation.Right is ScalarLiteralExpression
                        {
                            Kind: LiteralKind.Int,
                            LiteralValue: int intValue
                        } literal && intValue != int.MinValue)
                    {
                        return (new ContractLiteralPredicate(ContractScalar.FromInt(-intValue), literal.Position),
                            ContractScalarKind.Int);
                    }

                    var negated = BindPredicate(operation.Right!, context, allowResult, allowFields, allowOld);
                    if (negated.Kind != ContractScalarKind.Int)
                        Throw(operation.Position, "一元负号只能用于 int 类型操作数");
                    return (new ContractArithmeticPredicate(ContractArithmeticOperator.Negate,
                        negated.Predicate, null, operation.Position), ContractScalarKind.Int);
                }
                default:
                    Throw(operation.Position,
                        $"规约谓词不支持一元操作符 '{operation.Opera}'");
                    return default;
            }
        }

        switch (operation.Opera)
        {
            case LangTokenType.Plus:
            case LangTokenType.Minus:
            case LangTokenType.Star:
            {
                var left = BindPredicate(operation.Left, context, allowResult, allowFields, allowOld);
                var right = BindPredicate(operation.Right!, context, allowResult, allowFields, allowOld);
                if (left.Kind != ContractScalarKind.Int || right.Kind != ContractScalarKind.Int)
                    Throw(operation.Position, "规约算术只支持 int 类型操作数");
                var arithmeticOperator = operation.Opera switch
                {
                    LangTokenType.Plus => ContractArithmeticOperator.Add,
                    LangTokenType.Minus => ContractArithmeticOperator.Subtract,
                    _ => ContractArithmeticOperator.Multiply
                };
                return (new ContractArithmeticPredicate(arithmeticOperator, left.Predicate, right.Predicate,
                    operation.Position), ContractScalarKind.Int);
            }
            case LangTokenType.And:
            case LangTokenType.Or:
            {
                var left = BindPredicate(operation.Left, context, allowResult, allowFields, allowOld);
                var right = BindPredicate(operation.Right!, context, allowResult, allowFields, allowOld);
                if (left.Kind != ContractScalarKind.Bool || right.Kind != ContractScalarKind.Bool)
                {
                    Throw(operation.Position, $"{operation.Opera} 的操作数必须都是 bool 类型");
                }

                ContractPredicate predicate = operation.Opera == LangTokenType.And
                    ? new ContractAndPredicate(left.Predicate, right.Predicate, operation.Position)
                    : new ContractOrPredicate(left.Predicate, right.Predicate, operation.Position);
                return (predicate, ContractScalarKind.Bool);
            }
            case LangTokenType.Equals:
            case LangTokenType.NotEquals:
            {
                var left = BindPredicate(operation.Left, context, allowResult, allowFields, allowOld);
                var right = BindPredicate(operation.Right!, context, allowResult, allowFields, allowOld);
                if (left.Kind != right.Kind)
                {
                    Throw(operation.Position,
                        $"相等比较两侧类型必须相同，实际为 {left.Kind} 与 {right.Kind}");
                }

                if (left.Kind is not (ContractScalarKind.Int or ContractScalarKind.Bool))
                {
                    Throw(operation.Position, "规约谓词只支持 int/bool 的同型相等或不等比较");
                }

                var op = operation.Opera == LangTokenType.Equals
                    ? ContractComparisonOperator.Equal
                    : ContractComparisonOperator.NotEqual;
                return (new ContractComparisonPredicate(op, left.Predicate, right.Predicate, operation.Position),
                    ContractScalarKind.Bool);
            }
            case LangTokenType.GreaterThan:
            case LangTokenType.LessThan:
            case LangTokenType.GreaterThanEquals:
            case LangTokenType.LessThanEquals:
            {
                var left = BindPredicate(operation.Left, context, allowResult, allowFields, allowOld);
                var right = BindPredicate(operation.Right!, context, allowResult, allowFields, allowOld);
                if (left.Kind != ContractScalarKind.Int || right.Kind != ContractScalarKind.Int)
                {
                    Throw(operation.Position, "大小比较只支持 int 类型操作数");
                }

                var op = operation.Opera switch
                {
                    LangTokenType.GreaterThan => ContractComparisonOperator.Greater,
                    LangTokenType.LessThan => ContractComparisonOperator.Less,
                    LangTokenType.GreaterThanEquals => ContractComparisonOperator.GreaterEqual,
                    _ => ContractComparisonOperator.LessEqual
                };
                return (new ContractComparisonPredicate(op, left.Predicate, right.Predicate, operation.Position),
                    ContractScalarKind.Bool);
            }
            case LangTokenType.Dot:
            case LangTokenType.QuestionDot:
            {
                var classModel = context.ClassModel;
                if (!allowFields || classModel is null)
                {
                    Throw(operation.Position, "规约谓词中不允许属性或成员访问");
                }

                if (operation.Left is not ThisExpression)
                {
                    Throw(operation.Position, "规约谓词中的成员访问只允许直接读取本类私有标量字段（this.field）");
                }

                    if (operation.Right is not LangId memberId)
                    {
                        Throw(operation.Position, "规约谓词中的成员访问只允许直接读取本类私有标量字段（this.field）");
                        return default;
                    }

                if (classModel.Syntax.IsRecord)
                {
                    var recordField = classModel.Syntax.RecordFields.FirstOrDefault(field =>
                        string.Equals(field.Name, memberId.IdName, StringComparison.Ordinal));
                    if (recordField is null)
                    {
                        Throw(operation.Position,
                            $"record 不变量只能直接读取主构造字段；'{memberId.IdName}' 不是 record 主字段，不能访问计算属性或方法");
                    }

                    var recordKind = ContractScalar.TryParseKind(recordField.Type);
                    if (recordKind is null)
                    {
                        Throw(operation.Position,
                            $"record 主字段 '{memberId.IdName}' 必须显式标注 int 或 bool 类型才能用于不变量，实际为 '{recordField.Type}'");
                    }

                    var backingName = PropertyRuntime.BackingFieldName(recordField.Name);
                    return (new ContractFieldPredicate(backingName, recordKind.Value, operation.Position), recordKind.Value);
                }

                    var field = ValidateFieldAccess(classModel, memberId.IdName, operation.Position);
                var fieldKind = field.Kind!.Value;
                return (new ContractFieldPredicate(memberId.IdName, fieldKind, operation.Position), fieldKind);
            }
            default:
                Throw(operation.Position,
                    $"规约谓词不支持操作符 '{operation.Opera}'；仅允许 !、&&、||、==、!=、>、<、>=、<=、受限整数算术与 old(this.field)，不支持其它运算");
                return default;
        }
    }

    private static bool IsOldCall(FunctionCallExpression call) =>
        call.FunctionExpression is LangId { ContextualKeyword: ContextualKeywordType.Old };

    private static bool IsOldCall(CallExpression call) =>
        call.Id.ContextualKeyword == ContextualKeywordType.Old;

    private static (ContractPredicate Predicate, ContractScalarKind Kind) BindOldField(
        IReadOnlyList<LangExpression> arguments,
        SourcePosition position,
        FunctionBindContext context,
        bool allowOld,
        bool allowFields)
    {
        if (!allowOld)
        {
            Throw(position, "old(...) 仅在同步实例方法的 ensures 子句中对本类私有非静态字段生效");
        }

        if (arguments.Count != 1)
            Throw(position, "old(...) 必须且只能接收一个本类私有字段（old(this.field)）");

        var operand = arguments[0];
        if (operand is not Operation { Opera: LangTokenType.Dot, Left: ThisExpression, Right: LangId memberId })
        {
            Throw(position, "old(...) 只支持直接读取本类私有非静态 int/bool 字段（old(this.field)）");
            return default;
        }

        if (context.ClassModel is not { } classModel)
        {
            Throw(position, "old(...) 仅在同步实例方法的 ensures 中生效");
            return default;
        }

        var field = ValidateFieldAccess(classModel, memberId.IdName, position);
        var kind = field.Kind!.Value;
        return (new ContractOldFieldPredicate(field.Name, kind, position), kind);
    }

}
