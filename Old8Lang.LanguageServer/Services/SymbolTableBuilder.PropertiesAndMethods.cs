using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LangParser;

namespace Old8Lang.LanguageServer.Services;

public partial class SymbolTableBuilder
{
    private void RegisterVisiblePropertyFromGetter(
        SymbolInfo classSymbol,
        SymbolScope classScope,
        ClassMemberId getterMemberId,
        FuncLangValue getter,
        bool isStatic,
        HashSet<string> requiredMarkers,
        Dictionary<string, RecordFieldSyntax> recordFields)
    {
        var propertyName = getterMemberId.IdName[PropertyRuntime.GetterPrefix.Length..];
        if (string.IsNullOrEmpty(propertyName) || classSymbol.Members.ContainsKey(propertyName))
        {
            return;
        }

        recordFields.TryGetValue(propertyName, out var recordField);
        var isRecordField = recordField != null;
        var declaredType = !string.IsNullOrWhiteSpace(getterMemberId.AssumptionType)
            ? getterMemberId.AssumptionType
            : !string.IsNullOrWhiteSpace(getter.Id?.AssumptionType)
                ? getter.Id!.AssumptionType
                : null;
        var hasExplicit = !string.IsNullOrWhiteSpace(declaredType);
        var propertyType = declaredType ?? InferGetterType(getter, classScope) ?? "var";

        var accessModifier = AccessModifier.Public;
        if (getterMemberId.HasModifier(AccessModifierType.Private))
            accessModifier = AccessModifier.Private;
        else if (getterMemberId.HasModifier(AccessModifierType.Protected))
            accessModifier = AccessModifier.Protected;

        var position = recordField?.Position ?? getterMemberId.Position;
        if (position.Line == 0 && getter.Position.Line > 0)
        {
            position = getter.Position;
        }

        var property = new SymbolInfo
        {
            Name = propertyName,
            Kind = SymbolKind.Property,
            Type = $"{(isStatic ? "static " : "")}{propertyType}",
            Location = CreateLocation(position, propertyName.Length, getter.Position),
            Parent = classSymbol,
            AccessModifier = accessModifier,
            IsStatic = isStatic,
            HasExplicitTypeAnnotation = hasExplicit,
            IsRecordField = isRecordField,
            IsRequired = requiredMarkers.Contains(propertyName) ||
                         (isRecordField && recordField!.DefaultValue == null),
            Documentation = FormatMemberDocumentation(propertyName)
        };
        classSymbol.Members[propertyName] = property;
        classScope.Declare(property);

        // 计算属性 getter 可能包含用户表达式（含嵌套 lambda），仍为其建立方法作用域
        if (getter.BlockStatement != null)
        {
            var getterScope = CreateChildScope(
                ScopeKind.Method,
                classScope,
                CreateDeclarationBlockRange(getter.Position, getter.BlockStatement),
                ownerSymbol: property);
            VisitBlockStatement(getter.BlockStatement, getterScope);
        }
    }

    private static string? InferGetterType(FuncLangValue getter, SymbolScope classScope)
    {
        if (getter.BlockStatement == null)
        {
            return null;
        }

        foreach (var statement in getter.BlockStatement.OtherStatements.Concat(getter.BlockStatement.ImportStatements))
        {
            if (statement is ReturnStatement { Expression: not null } returnStatement)
            {
                var inferred = TypeResolver.InferExpressionType(returnStatement.Expression, classScope, classScope.Symbols);
                if (!string.IsNullOrEmpty(inferred) && inferred != "null")
                {
                    return inferred;
                }
            }
        }

        return null;
    }

    private string? FormatMemberDocumentation(string memberName)
    {
        var docComment = FindDocCommentForMember(memberName);
        return docComment != null ? FormatDocComment(docComment) : null;
    }

    private void RegisterMethod(
        SymbolInfo classSymbol,
        SymbolScope classScope,
        ClassMemberId memberId,
        FuncLangValue funcValue,
        bool isStatic)
    {
        var methodSymbol = CreateMethodSymbol(memberId, funcValue, isStatic);
        methodSymbol.Parent = classSymbol;
        classSymbol.Members[memberId.IdName] = methodSymbol;
        classScope.Declare(methodSymbol);

        if (funcValue.BlockStatement == null)
        {
            return;
        }

        var methodScope = CreateChildScope(
            ScopeKind.Method,
            classScope,
            CreateDeclarationBlockRange(funcValue.Position, funcValue.BlockStatement),
            ownerSymbol: methodSymbol);

        foreach (var paramSymbol in methodSymbol.Parameters)
        {
            methodScope.Declare(paramSymbol);
        }

        VisitBlockStatement(funcValue.BlockStatement, methodScope);
    }

    /// <summary>
    /// 创建方法符号信息
    /// </summary>
    private SymbolInfo CreateMethodSymbol(ClassMemberId memberId, FuncLangValue funcValue, bool isStatic)
    {
        var methodName = memberId.IdName;
        var methodNamePos = funcValue.Id?.Position.Line > 0 ? funcValue.Id.Position : memberId.Position;
        var location = CreateLocation(methodNamePos, methodName.Length, funcValue.Position);

        var paramList = funcValue.Ids != null
            ? string.Join(", ",
                funcValue.Ids.Where(p => !IsSyntheticParameter(p)).Select(p =>
                    $"{p.IdName}{(string.IsNullOrEmpty(p.AssumptionType) ? "" : ":" + p.AssumptionType)}"))
            : "";
        var returnType = string.IsNullOrEmpty(funcValue.Id?.AssumptionType) ? "void" : funcValue.Id!.AssumptionType;
        var staticKeyword = isStatic ? "static " : "";
        var methodSignature = $"{staticKeyword}func {methodName}({paramList}):{returnType}";

        string? documentation = null;
        if (funcValue.DocComment != null)
        {
            documentation = FormatDocComment(funcValue.DocComment);
        }
        else
        {
            var docComment = FindDocCommentForMember(methodName);
            if (docComment != null)
            {
                documentation = FormatDocComment(docComment);
            }
        }

        var accessModifier = AccessModifier.Public;
        if (memberId.HasModifier(AccessModifierType.Private))
            accessModifier = AccessModifier.Private;
        else if (memberId.HasModifier(AccessModifierType.Protected))
            accessModifier = AccessModifier.Protected;

        var methodSymbol = new SymbolInfo
        {
            Name = methodName,
            Kind = SymbolKind.Method,
            Type = methodSignature,
            Location = location,
            Documentation = documentation,
            AccessModifier = accessModifier,
            IsStatic = isStatic,
            HasExplicitTypeAnnotation = !string.IsNullOrEmpty(funcValue.Id?.AssumptionType),
            GenericParameters = funcValue.GenericParameters?.Select(g => g.Name).ToList() ?? []
        };

        if (funcValue.Ids != null)
        {
            foreach (var param in funcValue.Ids)
            {
                if (param.IdName == "_") continue; // `_` 形参是弃元，不进入普通符号表
                var paramLocation = CreateLocation(param.Position, param.IdName.Length, funcValue.Position);

                var paramSymbol = new SymbolInfo
                {
                    Name = param.IdName,
                    Kind = SymbolKind.Parameter,
                    Type = string.IsNullOrEmpty(param.AssumptionType) ? "var" : param.AssumptionType,
                    Location = paramLocation,
                    Parent = methodSymbol,
                    HasExplicitTypeAnnotation = !string.IsNullOrEmpty(param.AssumptionType),
                    HasDefaultValue = param.DefaultValue != null,
                    IsParams = param.IsParams,
                    IsSynthetic = IsSyntheticParameter(param)
                };

                methodSymbol.Parameters.Add(paramSymbol);
            }
        }

        return methodSymbol;
    }

    /// <summary>
    /// 创建属性符号信息（支持无显式注解时从初始化表达式推断类型）
    /// </summary>
    private SymbolInfo CreatePropertySymbol(
        ClassMemberId memberId,
        LangExpression memberExpr,
        bool isStatic,
        SymbolScope classScope)
    {
        var propertyName = memberId.IdName;
        var location = CreateLocation(memberId.Position, propertyName.Length, memberExpr.Position);

        var hasExplicit = !string.IsNullOrEmpty(memberId.AssumptionType);
        var propertyType = hasExplicit ? memberId.AssumptionType : null;

        if (string.IsNullOrEmpty(propertyType))
        {
            var inferred = TypeResolver.InferExpressionType(memberExpr, classScope, RootScope?.Symbols);
            if (!string.IsNullOrEmpty(inferred) && inferred != "null")
            {
                propertyType = inferred;
            }
        }

        propertyType ??= "var";
        var staticKeyword = isStatic ? "static " : "";

        var accessModifier = AccessModifier.Public;
        if (memberId.HasModifier(AccessModifierType.Private))
            accessModifier = AccessModifier.Private;
        else if (memberId.HasModifier(AccessModifierType.Protected))
            accessModifier = AccessModifier.Protected;

        string? documentation = null;
        var docComment = FindDocCommentForMember(propertyName);
        if (docComment != null)
        {
            documentation = FormatDocComment(docComment);
        }

        return new SymbolInfo
        {
            Name = propertyName,
            Kind = SymbolKind.Property,
            Type = $"{staticKeyword}{propertyType}",
            Location = location,
            Documentation = documentation,
            AccessModifier = accessModifier,
            IsStatic = isStatic,
            HasExplicitTypeAnnotation = hasExplicit
        };
    }

    /// <summary>
    /// 访问枚举声明
    /// </summary>
    private void VisitEnum(EnumInit enumInit, SymbolScope scope)
    {
        var enumName = enumInit.EnumName;
        var location = CreateLocation(enumInit.NamePosition, enumName.Length, enumInit.Position);

        var enumSymbol = new SymbolInfo
        {
            Name = enumName,
            Kind = SymbolKind.Enum,
            Type = $"enum {enumName}",
            Location = location
        };

        foreach (var (memberName, _) in enumInit.Members)
        {
            var memberSymbol = new SymbolInfo
            {
                Name = memberName,
                Kind = SymbolKind.EnumMember,
                Type = enumName,
                Location = location,
                Parent = enumSymbol,
                IsStatic = true,
                AccessModifier = AccessModifier.Public
            };
            enumSymbol.Members[memberName] = memberSymbol;
        }

        scope.Declare(enumSymbol);
    }

    /// <summary>
    /// 访问变量赋值/声明语句
    /// </summary>
    private void VisitVariable(SetStatement setStatement, SymbolScope scope)
    {
        VisitExpressionForNestedScopes(setStatement.Value, scope);

        if (setStatement.Id == null && setStatement.DestructuringPattern is { } destructuring)
        {
            DeclareDestructuringBindings(destructuring, setStatement, scope);
            return;
        }

        if (setStatement.Id == null && setStatement.LeftExpression is { } leftExpression &&
            TryDeclareExpressionDestructuringBindings(leftExpression, setStatement, scope))
        {
            return;
        }

        if (setStatement.Id == null || string.IsNullOrEmpty(setStatement.Id.IdName))
        {
            return;
        }

        var varName = setStatement.Id.IdName;
        var hasExplicitType = !string.IsNullOrEmpty(setStatement.Id.AssumptionType);

        // 若未带新类型注解且当前函数作用域链内已存在该变量/参数，视为重新赋值而非重新声明
        if (!hasExplicitType)
        {
            var existing = scope.ResolveInCurrentFunction(varName);
            if (existing != null)
            {
                // 如果原变量类型尚未定型（any/var），可借此次赋值补充推断类型
                if (TypeResolver.IsDynamicType(existing.Type) && setStatement.Value != null)
                {
                    var refined = TypeResolver.InferExpressionType(setStatement.Value, scope, RootScope?.Symbols);
                    if (!string.IsNullOrEmpty(refined) && refined != "null")
                    {
                        existing.Type = refined;
                    }
                }
                return;
            }
        }

        // `_` 永远只是弃元：只求值、不进入普通符号表
        if (varName == "_")
        {
            return;
        }

        var location = CreateLocation(setStatement.Id.Position, varName.Length, setStatement.Position);

        var varType = hasExplicitType ? setStatement.Id.AssumptionType : null;
        if (string.IsNullOrEmpty(varType) && setStatement.Value != null)
        {
            varType = TypeResolver.InferExpressionType(setStatement.Value, scope, RootScope?.Symbols);
        }

        varType ??= "any";

        var varSymbol = new SymbolInfo
        {
            Name = varName,
            Kind = SymbolKind.Variable,
            Type = varType,
            Location = location,
            HasExplicitTypeAnnotation = hasExplicitType
        };

        // 显式类型注解在同一作用域重复声明时记入重复检查；无注解的顶层重赋上面已过滤
        scope.Declare(varSymbol, recordDuplicateCheck: hasExplicitType);
    }

    /// <summary>
    /// 数组剩余解构 <c>[a, ..tail] &lt;- value</c> 会把非弃元目标引入当前作用域。
    /// </summary>
    private void DeclareDestructuringBindings(
        ArrayDestructuringPattern pattern,
        SetStatement statement,
        SymbolScope scope)
    {
        foreach (var target in pattern.Targets)
        {
            DeclareDestructuredName(target.Name, target.Position, statement, scope);
        }

        DeclareDestructuredName(pattern.Rest.Name, pattern.Rest.Position, statement, scope);
    }

    private void DeclareDestructuredName(
        string name,
        SourcePosition position,
        SetStatement statement,
        SymbolScope scope)
    {
        if (string.IsNullOrEmpty(name) || name == "_")
        {
            return;
        }

        if (scope.ResolveInCurrentFunction(name) != null)
        {
            return;
        }

        scope.Declare(new SymbolInfo
        {
            Name = name,
            Kind = SymbolKind.Variable,
            Type = "any",
            Location = CreateLocation(position, name.Length, statement.Position)
        }, recordDuplicateCheck: false);
    }

    private void VisitIfStatement(IfStatement ifStatement, SymbolScope scope)
    {
        foreach (var child in ifStatement.Children)
        {
            if (child.Block is { } childBlock)
            {
                var branchStart = child.Condition.Position.Line > 0 ? child.Condition.Position : child.Position;
                var blockScope = CreateChildScope(ScopeKind.Block, scope,
                    CreateDeclarationBlockRange(branchStart, childBlock));
                DeclareIfPatternBindings(child.Condition, blockScope);
                VisitExpressionForNestedScopes(child.Condition, blockScope);
                VisitBlockStatement(childBlock, blockScope);
            }
            else
            {
                VisitExpressionForNestedScopes(child.Condition, scope);
                VisitStatement(child.Block, scope);
            }
        }

        if (ifStatement.ElseBlock != null)
        {
            var elseScope = CreateChildScope(ScopeKind.Block, scope, CreateBlockRange(ifStatement.ElseBlock, ifStatement.Position));
            VisitBlockStatement(ifStatement.ElseBlock, elseScope);
        }
    }

    private void DeclareIfPatternBindings(LangExpression? expression, SymbolScope scope)
    {
        switch (expression)
        {
            case PatternConditionExpression pattern:
                if (pattern.Structure is not null)
                {
                    DeclareIfStructuralBindings(pattern.Structure, scope);
                }
                else if (!string.IsNullOrEmpty(pattern.BindingName) && pattern.BindingName != "_" &&
                         !string.IsNullOrEmpty(pattern.TypeName))
                {
                    DeclareIfTypeBinding(pattern, pattern.BindingName, pattern.TypeName, scope);
                }
                DeclareIfPatternBindings(pattern.MatchedValue, scope);
                break;
            case Operation operation:
                DeclareIfPatternBindings(operation.Left, scope);
                DeclareIfPatternBindings(operation.Right, scope);
                break;
        }
    }

    private void DeclareIfStructuralBindings(StructuralPattern? pattern, SymbolScope scope)
    {
        switch (pattern)
        {
            case StructuralBindingPattern binding
                when !string.IsNullOrEmpty(binding.Name) && binding.Name != "_":
                DeclareIfPatternBinding(binding.Name, "any", binding.Position, scope);
                break;
            case StructuralObjectPattern objectPattern:
                foreach (var field in objectPattern.Fields)
                    DeclareIfStructuralBindings(field.Target, scope);
                break;
            case StructuralListPattern listPattern:
                foreach (var element in listPattern.Elements)
                    DeclareIfStructuralBindings(element, scope);
                if (listPattern.Rest is { IsDiscard: false, Name: { Length: > 0 } restName })
                    DeclareIfPatternBinding(restName, "any", listPattern.Rest.Position, scope);
                break;
            case StructuralTuplePattern tuplePattern:
                foreach (var element in tuplePattern.Elements)
                    DeclareIfStructuralBindings(element, scope);
                break;
            case StructuralUnionPattern unionPattern:
                foreach (var payload in unionPattern.PayloadPatterns)
                    DeclareIfStructuralBindings(payload, scope);
                break;
            case StructuralTypePattern typePattern
                when !string.IsNullOrEmpty(typePattern.BindingName) && typePattern.BindingName != "_":
                DeclareIfPatternBinding(typePattern.BindingName, typePattern.TypeName,
                    typePattern.Position, scope);
                break;
            case StructuralOrPattern orPattern:
                foreach (var alternative in orPattern.Alternatives)
                    DeclareIfStructuralBindings(alternative, scope);
                break;
        }
    }

    private void DeclareIfTypeBinding(PatternConditionExpression pattern, string name, string typeName, SymbolScope scope)
    {
        var position = FindIfBindingPosition(pattern, name);
        DeclareIfPatternBinding(name, typeName, position, scope);
    }

    private SourcePosition FindIfBindingPosition(PatternConditionExpression pattern, string name)
    {
        if (_tokens != null)
        {
            foreach (var token in _tokens)
            {
                if (token.Type == LangTokenType.Identifier && token.Value == name &&
                    token.Line == pattern.Position.Line && token.Column >= pattern.Position.Column)
                    return new SourcePosition(token.Line, token.Column);
            }
        }
        return pattern.Position;
    }

    private void DeclareIfPatternBinding(string name, string typeName, SourcePosition position, SymbolScope scope)
    {
        if (string.IsNullOrEmpty(name) || name == "_" || scope.Symbols.ContainsKey(name))
            return;
        scope.Declare(new SymbolInfo
        {
            Name = name,
            Kind = SymbolKind.Variable,
            Type = string.IsNullOrEmpty(typeName) ? "any" : typeName,
            Location = CreateLocation(position, name.Length, position)
        }, recordDuplicateCheck: false);
    }

} 
