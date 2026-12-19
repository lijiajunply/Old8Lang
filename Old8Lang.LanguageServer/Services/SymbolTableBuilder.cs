using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.LanguageServer.Models;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.LanguageServer.Services;

/// <summary>
/// 符号表构建器 - 遍历 AST 构建带词法作用域链的符号表。
/// 顶层 <see cref="Build"/> 仅返回全局作用域符号，局部符号全部挂载在 <see cref="RootScope"/> 的子作用域树中。
/// </summary>
public class SymbolTableBuilder(string uri, List<LangToken>? tokens = null)
{
    private readonly List<LangToken>? _tokens = tokens;

    // 当前正在处理的类的 token 范围（用于在类内查找字段文档注释）
    private int _currentClassStartTokenIndex = -1;
    private int _currentClassEndTokenIndex = -1;

    // 冒号继承类延迟解析列表（待同文档所有声明进入作用域后按实际符号种类分类，不猜测未知符号）
    private readonly List<(SymbolInfo Symbol, ClassSyntax Syntax, SymbolScope Scope)> _pendingColonInheritanceClasses = [];

    /// <summary>构建完成后的全局词法作用域根结点</summary>
    public SymbolScope? RootScope { get; private set; }

    /// <summary>顶层脚本作用域中的直接调用点列表（供 Call Hierarchy 使用）</summary>
    public List<CallSite> TopLevelCalls { get; } = [];

    /// <summary>
    /// 构建符号表与词法作用域树，返回顶层全局符号字典（保持向后兼容）。
    /// </summary>
    public Dictionary<string, SymbolInfo> Build(BlockStatement ast) => BuildWithScope(ast).Symbols;

    /// <summary>
    /// 构建并返回词法作用域树根结点（包含全局符号表与所有嵌套子作用域）。
    /// </summary>
    public SymbolScope BuildWithScope(BlockStatement ast)
    {
        var globalRange = new SourceLocation
        {
            Uri = uri,
            Line = 0,
            Column = 0,
            EndLine = int.MaxValue,
            EndColumn = int.MaxValue
        };

        RootScope = new SymbolScope
        {
            Kind = ScopeKind.Global,
            Parent = null,
            Range = globalRange
        };

        _pendingColonInheritanceClasses.Clear();
        VisitBlockStatement(ast, RootScope);
        ResolvePendingColonInheritance();
        return RootScope;
    }

    private void ResolvePendingColonInheritance()
    {
        foreach (var (classSymbol, syntax, scope) in _pendingColonInheritanceClasses)
        {
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var reference in syntax.BaseTypeReferences)
            {
                if (!seenNames.Add(reference.Name))
                {
                    continue;
                }

                var targetSymbol = scope.Resolve(reference.Name);
                if (targetSymbol is null)
                {
                    // 静态未知符号保留未解析状态，不按命名惯例或首项位置猜测种类
                    continue;
                }

                var refLocation = CreateLocation(reference.Position, reference.Name.Length, syntax.Position);
                targetSymbol.References.Add(refLocation);

                if (targetSymbol.IsInterface)
                {
                    classSymbol.InterfaceNames.Add(reference.Name);
                }
                else if (targetSymbol.IsMixin)
                {
                    classSymbol.MixinNames.Add(reference.Name);
                }
                else if (targetSymbol.Kind == SymbolKind.Class && classSymbol.BaseClassName is null)
                {
                    classSymbol.BaseClassName = reference.Name;
                }
            }
        }
    }

    /// <summary>
    /// 访问块语句（在指定作用域中处理声明与语句）
    /// </summary>
    private void VisitBlockStatement(BlockStatement block, SymbolScope scope)
    {
        // 先注册函数、类、导入等声明，确保同作用域内支持前向引用与类型解析
        foreach (var statement in block.ImportStatements)
        {
            VisitStatement(statement, scope);
        }

        foreach (var statement in block.OtherStatements)
        {
            VisitStatement(statement, scope);
        }
    }

    /// <summary>
    /// 访问单个语句
    /// </summary>
    private void VisitStatement(IOldLangTree statement, SymbolScope scope)
    {
        switch (statement)
        {
            case FuncInit funcInit:
                VisitFunction(funcInit, scope);
                break;
            case AsyncFuncInit asyncFuncInit:
                VisitAsyncFunction(asyncFuncInit, scope);
                break;
            case ClassInit classInit:
                VisitClass(classInit, scope);
                break;
            case EnumInit enumInit:
                VisitEnum(enumInit, scope);
                break;
            case SetStatement setStatement:
                VisitVariable(setStatement, scope);
                break;
            case NativeStatement nativeStatement:
                VisitNativeStatement(nativeStatement, scope);
                break;
            case ExternStatement externStatement:
                VisitExternStatement(externStatement, scope);
                break;
            case ImportStatement importStatement:
                VisitImportStatement(importStatement, scope);
                break;
            case IfStatement ifStatement:
                VisitIfStatement(ifStatement, scope);
                break;
            case WhileStatement whileStatement:
                VisitWhileStatement(whileStatement, scope);
                break;
            case ForStatement forStatement:
                VisitForStatement(forStatement, scope);
                break;
            case ForInStatement forInStatement:
                VisitForInStatement(forInStatement, scope);
                break;
            case AsyncForInStatement asyncForInStatement:
                VisitAsyncForInStatement(asyncForInStatement, scope);
                break;
            case TryStatement tryStatement:
                VisitTryStatement(tryStatement, scope);
                break;
            case UsingStatement usingStatement:
                VisitUsingStatement(usingStatement, scope);
                break;
            case SwitchStatement switchStatement:
                VisitSwitchStatement(switchStatement, scope);
                break;
            case SelectStatement selectStatement:
                VisitSelectStatement(selectStatement, scope);
                break;
            case DeferStatement deferStatement:
                VisitStatement(deferStatement.Statement, scope);
                break;
            case BlockStatement nestedBlock:
            {
                var childScope = CreateChildScope(ScopeKind.Block, scope, CreateBlockRange(nestedBlock, nestedBlock.Position));
                VisitBlockStatement(nestedBlock, childScope);
                break;
            }
            case ReturnStatement returnStatement:
                VisitExpressionForNestedScopes(returnStatement.Expression, scope);
                break;
            case FuncRunStatement funcRunStatement:
                VisitExpressionForNestedScopes(funcRunStatement.Expression, scope);
                break;
        }
    }

    /// <summary>
    /// 访问函数声明
    /// </summary>
    private void VisitFunction(FuncInit funcInit, SymbolScope parentScope)
    {
        DeclareFunction(funcInit.Syntax, funcInit.Position, isAsync: false, parentScope);
    }

    /// <summary>
    /// 访问异步函数声明
    /// </summary>
    private void VisitAsyncFunction(AsyncFuncInit asyncFuncInit, SymbolScope parentScope)
    {
        DeclareFunction(asyncFuncInit.Syntax, asyncFuncInit.Position, isAsync: true, parentScope);
    }

    /// <summary>
    /// 注册函数或异步函数符号，并在其独立词法作用域内注册参数、遍历函数体。
    /// </summary>
    private void DeclareFunction(FunctionSyntax syntax, SourcePosition declarationPosition, bool isAsync,
        SymbolScope parentScope)
    {
        if (syntax.Id == null) return; // 跳过 Lambda

        var funcName = syntax.Id.IdName;
        var location = CreateLocation(syntax.Id.Position, funcName.Length, declarationPosition);

        var paramList = string.Join(", ",
            syntax.Parameters.Select(p =>
                $"{p.IdName}{(string.IsNullOrEmpty(p.AssumptionType) ? "" : ":" + p.AssumptionType)}"));
        var returnType = string.IsNullOrEmpty(syntax.Id.AssumptionType) ? "void" : syntax.Id.AssumptionType;
        var funcSignature = $"{(isAsync ? "async " : "")}func {funcName}({paramList}):{returnType}";

        var documentation = syntax.DocComment != null ? FormatDocComment(syntax.DocComment) : null;

        var funcSymbol = new SymbolInfo
        {
            Name = funcName,
            Kind = SymbolKind.Function,
            Type = funcSignature,
            Location = location,
            Documentation = documentation,
            HasExplicitTypeAnnotation = !string.IsNullOrEmpty(syntax.Id.AssumptionType),
            GenericParameters = syntax.GenericParameters?.Select(g => g.Name).ToList() ?? []
        };

        parentScope.Declare(funcSymbol);

        // 函数体使用独立词法作用域（涵盖声明行到右花括号，保证参数和函数体均落入该作用域）
        var funcScope = CreateChildScope(
            ScopeKind.Function,
            parentScope,
            CreateDeclarationBlockRange(declarationPosition, syntax.Body),
            ownerSymbol: funcSymbol);

        foreach (var param in syntax.Parameters)
        {
            if (param.IdName == "_") continue; // `_` 形参是弃元，不进入普通符号表
            var paramLocation = CreateLocation(param.Position, param.IdName.Length, declarationPosition);
            var paramSymbol = new SymbolInfo
            {
                Name = param.IdName,
                Kind = SymbolKind.Parameter,
                Type = string.IsNullOrEmpty(param.AssumptionType) ? "var" : param.AssumptionType,
                Location = paramLocation,
                Parent = funcSymbol,
                HasExplicitTypeAnnotation = !string.IsNullOrEmpty(param.AssumptionType),
                HasDefaultValue = param.DefaultValue != null,
                IsParams = param.IsParams
            };

            funcSymbol.Parameters.Add(paramSymbol);
            funcScope.Declare(paramSymbol);
        }

        VisitBlockStatement(syntax.Body, funcScope);
    }

    /// <summary>
    /// 访问类 / 接口 / Mixin 声明
    /// </summary>
    private void VisitClass(ClassInit classInit, SymbolScope parentScope)
    {
        var syntax = classInit.Syntax;
        var typeTemplate = classInit.GetTypeTemplate();
        var className = syntax.ClassName;
        var location = CreateLocation(syntax.NamePosition, className.Length, classInit.Position);

        FindClassTokenRange(className);

        var documentation = syntax.DocComment != null ? FormatDocComment(syntax.DocComment) : null;
        var prefix = syntax.IsUnion ? "union"
            : syntax.IsInterface ? "interface"
            : syntax.IsMixin ? "mixin"
            : syntax.IsRecord ? "record"
            : "class";

        var classSymbol = new SymbolInfo
        {
            Name = className,
            Kind = syntax.IsInterface ? SymbolKind.Interface : SymbolKind.Class,
            Type = $"{prefix} {className}",
            Location = location,
            Documentation = documentation,
            BaseClassName = syntax.ParentClassName,
            InterfaceNames = [.. syntax.ImplementsNames],
            MixinNames = [.. syntax.MixinNames],
            IsInterface = syntax.IsInterface,
            IsAbstract = syntax.IsAbstract,
            IsMixin = syntax.IsMixin,
            IsRecord = syntax.IsRecord,
            IsUnion = syntax.IsUnion,
            GenericParameters = syntax.GenericParameters?.Select(g => g.Name).ToList() ?? []
        };

        parentScope.Declare(classSymbol);

        if (syntax.IsUnion)
        {
            foreach (var tag in syntax.UnionTags)
            {
                var tagLocation = CreateLocation(tag.Position, tag.Name.Length, tag.Position);
                classSymbol.Members[tag.Name] = new SymbolInfo
                {
                    Name = tag.Name,
                    Kind = SymbolKind.Property,
                    Type = tag.Fields.Count > 0
                        ? $"{className}.{tag.Name}({string.Join(", ", tag.Fields.Select(f => $"{f.Name}:{f.Type}"))})"
                        : $"{className}.{tag.Name}",
                    Location = tagLocation,
                    Parent = classSymbol,
                    IsStatic = true,
                    AccessModifier = AccessModifier.Public,
                    Documentation = FormatMemberDocumentation(tag.Name)
                };
            }
        }

        if (syntax.UsesColonInheritance)
        {
            _pendingColonInheritanceClasses.Add((classSymbol, syntax, parentScope));
        }

        var classScope = CreateChildScope(
            ScopeKind.Class,
            parentScope,
            CreateDeclarationBlockRange(classInit.Position, syntax.Body),
            ownerSymbol: classSymbol);

        VisitClassMembers(classSymbol, typeTemplate, classScope, syntax);

        _currentClassStartTokenIndex = -1;
        _currentClassEndTokenIndex = -1;
    }

    /// <summary>
    /// 访问类的成员（方法和属性）并为其方法建立独立方法作用域
    /// </summary>
    private void VisitClassMembers(
        SymbolInfo classSymbol,
        TypeTemplate typeTemplate,
        SymbolScope classScope,
        ClassSyntax syntax)
    {
        var requiredMarkers = CollectRequiredMarkers(syntax);
        var recordFields = syntax.IsRecord
            ? syntax.RecordFields.ToDictionary(field => field.Name, StringComparer.Ordinal)
            : new Dictionary<string, RecordFieldSyntax>(StringComparer.Ordinal);
        var hiddenGetterNames = new HashSet<string>(StringComparer.Ordinal);

        // 第一遍：先注册所有字段和属性，以便方法体内部引用字段时即可获取准确类型
        foreach (var (memberId, memberExpr) in typeTemplate.Variates)
        {
            if (memberId.IdName.StartsWith(UnionRuntimeSyntax.TagFieldName, StringComparison.Ordinal) ||
                memberId.IdName.StartsWith("__union_", StringComparison.Ordinal))
            {
                continue;
            }

            if (IsVisibleValueMember(memberId, memberExpr))
            {
                var prop = CreatePropertySymbol(memberId, memberExpr, isStatic: false, classScope);
                if (requiredMarkers.Contains(memberId.IdName))
                {
                    prop.IsRequired = true;
                }

                prop.Parent = classSymbol;
                classSymbol.Members[memberId.IdName] = prop;
                classScope.Declare(prop);
            }
            else if (memberExpr is FuncLangValue getter && IsHiddenGetter(memberId))
            {
                hiddenGetterNames.Add(memberId.IdName);
                RegisterVisiblePropertyFromGetter(
                    classSymbol, classScope, memberId, getter, isStatic: false,
                    requiredMarkers, recordFields);
            }
        }

        foreach (var (memberId, memberExpr) in typeTemplate.StaticVariates)
        {
            if (IsVisibleValueMember(memberId, memberExpr))
            {
                var prop = CreatePropertySymbol(memberId, memberExpr, isStatic: true, classScope);
                if (requiredMarkers.Contains(memberId.IdName))
                {
                    prop.IsRequired = true;
                }

                prop.Parent = classSymbol;
                classSymbol.Members[memberId.IdName] = prop;
                classScope.Declare(prop);
            }
            else if (memberExpr is FuncLangValue getter && IsHiddenGetter(memberId))
            {
                hiddenGetterNames.Add(memberId.IdName);
                RegisterVisiblePropertyFromGetter(
                    classSymbol, classScope, memberId, getter, isStatic: true,
                    requiredMarkers, recordFields);
            }
        }

        // 第二遍：注册实例方法与静态方法并遍历方法体作用域
        foreach (var (memberId, memberExpr) in typeTemplate.Variates)
        {
            if (hiddenGetterNames.Contains(memberId.IdName) || PropertyRuntime.IsHiddenName(memberId.IdName))
            {
                continue;
            }

            if (memberExpr is FuncLangValue funcValue)
            {
                RegisterMethod(classSymbol, classScope, memberId, funcValue, isStatic: false);
            }
            else if (memberExpr is MethodOverloadList overloads && overloads.Overloads.Count > 0)
            {
                foreach (var overload in overloads.Overloads)
                {
                    RegisterMethod(classSymbol, classScope, memberId, overload, isStatic: false);
                }
            }
        }

        foreach (var (memberId, memberExpr) in typeTemplate.StaticVariates)
        {
            if (hiddenGetterNames.Contains(memberId.IdName) || PropertyRuntime.IsHiddenName(memberId.IdName))
            {
                continue;
            }

            if (memberExpr is FuncLangValue funcValue)
            {
                RegisterMethod(classSymbol, classScope, memberId, funcValue, isStatic: true);
            }
            else if (memberExpr is MethodOverloadList overloads && overloads.Overloads.Count > 0)
            {
                foreach (var overload in overloads.Overloads)
                {
                    RegisterMethod(classSymbol, classScope, memberId, overload, isStatic: true);
                }
            }
        }

        // record 主字段若没有生成 getter（异常或旧语法路径），也要在符号表中可见
        foreach (var field in recordFields.Values)
        {
            if (classSymbol.Members.ContainsKey(field.Name))
            {
                continue;
            }

            var property = new SymbolInfo
            {
                Name = field.Name,
                Kind = SymbolKind.Property,
                Type = string.IsNullOrWhiteSpace(field.Type) ? "var" : field.Type,
                Location = CreateLocation(field.Position, field.Name.Length, field.Position),
                Parent = classSymbol,
                AccessModifier = AccessModifier.Public,
                HasExplicitTypeAnnotation = !string.IsNullOrWhiteSpace(field.Type),
                IsRecordField = true,
                IsRequired = field.DefaultValue == null,
                Documentation = FormatMemberDocumentation(field.Name)
            };
            classSymbol.Members[field.Name] = property;
            classScope.Declare(property);
        }
    }

    private static bool IsVisibleValueMember(ClassMemberId memberId, LangExpression memberExpr)
    {
        return memberExpr is not FuncLangValue
            and not MethodOverloadList
            and not TypeTemplate
            && !PropertyRuntime.IsHiddenName(memberId.IdName);
    }

    private static bool IsHiddenGetter(ClassMemberId memberId) =>
        memberId.IdName.StartsWith(PropertyRuntime.GetterPrefix, StringComparison.Ordinal);

    private static HashSet<string> CollectRequiredMarkers(ClassSyntax syntax)
    {
        var required = new HashSet<string>(StringComparer.Ordinal);
        foreach (var statement in syntax.Body.OtherStatements.Concat(syntax.Body.ImportStatements))
        {
            if (statement is not ClassFieldSetStatement field ||
                !field.Id.IdName.StartsWith(PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal))
            {
                continue;
            }

            if (field.Value is ScalarLiteralExpression scalar &&
                scalar.LiteralValue is bool value && value)
            {
                required.Add(field.Id.IdName[PropertyRuntime.RequiredMarkerPrefix.Length..]);
            }
        }

        return required;
    }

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
                funcValue.Ids.Select(p =>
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
                    IsParams = param.IsParams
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
            if (child.Block is BlockStatement childBlock)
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

    private void VisitWhileStatement(WhileStatement whileStatement, SymbolScope scope)
    {
        VisitExpressionForNestedScopes(whileStatement.Condition, scope);
        if (whileStatement.Block is BlockStatement whileBlock)
        {
            var blockScope = CreateChildScope(ScopeKind.Block, scope, CreateBlockRange(whileBlock, whileStatement.Position));
            VisitBlockStatement(whileBlock, blockScope);
        }
        else
        {
            VisitStatement(whileStatement.Block, scope);
        }
    }

    private void VisitForStatement(ForStatement forStatement, SymbolScope scope)
    {
        var loopScope = CreateChildScope(ScopeKind.Loop, scope, CreateDeclarationBlockRange(forStatement.Position, forStatement.Block));

        // C 风格 for 循环初始化变量始终在循环作用域内独立声明（遮蔽外层同名变量）；
        // `_` 是弃元，不进入符号表。
        if (forStatement.Init?.Id != null && !string.IsNullOrEmpty(forStatement.Init.Id.IdName) &&
            forStatement.Init.Id.IdName != "_")
        {
            var id = forStatement.Init.Id;
            var hasExplicit = !string.IsNullOrEmpty(id.AssumptionType);
            var varType = hasExplicit
                ? id.AssumptionType
                : TypeResolver.InferExpressionType(forStatement.Init.Value, scope, RootScope?.Symbols) ?? "any";

            loopScope.Declare(new SymbolInfo
            {
                Name = id.IdName,
                Kind = SymbolKind.Variable,
                Type = varType,
                Location = CreateLocation(id.Position, id.IdName.Length, forStatement.Init.Position),
                HasExplicitTypeAnnotation = hasExplicit
            });
        }

        VisitExpressionForNestedScopes(forStatement.Condition, loopScope);
        VisitBlockStatement(forStatement.Block, loopScope);
    }

    private void VisitForInStatement(ForInStatement forInStatement, SymbolScope scope)
    {
        VisitExpressionForNestedScopes(forInStatement.Expression, scope);

        var bodyBlock = forInStatement.Body as BlockStatement;
        var range = bodyBlock != null
            ? CreateDeclarationBlockRange(forInStatement.Position, bodyBlock)
            : CreateLocation(forInStatement.Position, 3);
        var loopScope = CreateChildScope(ScopeKind.Loop, scope, range);

        foreach (var id in forInStatement.Ids)
        {
            if (string.IsNullOrEmpty(id.IdName) || id.IdName == "_") continue;
            loopScope.Declare(new SymbolInfo
            {
                Name = id.IdName,
                Kind = SymbolKind.Variable,
                Type = string.IsNullOrEmpty(id.AssumptionType) ? "any" : id.AssumptionType,
                Location = CreateLocation(id.Position, id.IdName.Length, forInStatement.Position),
                HasExplicitTypeAnnotation = !string.IsNullOrEmpty(id.AssumptionType)
            });
        }

        if (bodyBlock != null)
        {
            VisitBlockStatement(bodyBlock, loopScope);
        }
        else
        {
            VisitStatement(forInStatement.Body, loopScope);
        }
    }

    private void VisitAsyncForInStatement(AsyncForInStatement asyncForInStatement, SymbolScope scope)
    {
        VisitExpressionForNestedScopes(asyncForInStatement.Expression, scope);

        var bodyBlock = asyncForInStatement.Body as BlockStatement;
        var range = bodyBlock != null
            ? CreateDeclarationBlockRange(asyncForInStatement.Position, bodyBlock)
            : CreateLocation(asyncForInStatement.Position, 5);
        var loopScope = CreateChildScope(ScopeKind.Loop, scope, range);

        foreach (var id in asyncForInStatement.Ids)
        {
            if (string.IsNullOrEmpty(id.IdName) || id.IdName == "_") continue;
            loopScope.Declare(new SymbolInfo
            {
                Name = id.IdName,
                Kind = SymbolKind.Variable,
                Type = string.IsNullOrEmpty(id.AssumptionType) ? "any" : id.AssumptionType,
                Location = CreateLocation(id.Position, id.IdName.Length, asyncForInStatement.Position),
                HasExplicitTypeAnnotation = !string.IsNullOrEmpty(id.AssumptionType)
            });
        }

        if (bodyBlock != null)
        {
            VisitBlockStatement(bodyBlock, loopScope);
        }
        else
        {
            VisitStatement(asyncForInStatement.Body, loopScope);
        }
    }

    private void VisitTryStatement(TryStatement tryStatement, SymbolScope scope)
    {
        var tryScopeRange = CreateBlockRange(tryStatement.TryBlock, tryStatement.Position);
        if (tryStatement.ElseBlock != null)
        {
            // else 是 tryScope 的子作用域，父范围必须延伸覆盖它，否则按位置查找作用域时无法进入 else。
            var elseRange = CreateBlockRange(tryStatement.ElseBlock, tryStatement.Position);
            tryScopeRange = new SourceLocation
            {
                Uri = tryScopeRange.Uri,
                Line = tryScopeRange.Line,
                Column = tryScopeRange.Column,
                EndLine = elseRange.EndLine,
                EndColumn = elseRange.EndColumn
            };
        }

        var tryScope = CreateChildScope(ScopeKind.Block, scope, tryScopeRange);
        VisitBlockStatement(tryStatement.TryBlock, tryScope);

        foreach (var clause in tryStatement.CatchClauses)
        {
            var exceptionVar = clause.Variable;
            var catchBlock = clause.Body;
            var startPos = exceptionVar is { Position.Line: > 0 } ? exceptionVar.Position : catchBlock.Position;
            var catchScope = CreateChildScope(ScopeKind.Catch, scope, CreateDeclarationBlockRange(startPos, catchBlock));

            if (clause.BindingKind == CatchBindingKind.Named && exceptionVar != null && !string.IsNullOrEmpty(exceptionVar.IdName))
            {
                var exceptionType = clause.Types.Count == 0
                    ? null
                    : string.Join(" | ", clause.Types.Select(type => type.Name));
                catchScope.Declare(new SymbolInfo
                {
                    Name = exceptionVar.IdName,
                    Kind = SymbolKind.Variable,
                    Type = string.IsNullOrEmpty(exceptionType) ? "Exception" : exceptionType,
                    Location = CreateLocation(exceptionVar.Position, exceptionVar.IdName.Length, catchBlock.Position),
                    HasExplicitTypeAnnotation = !string.IsNullOrEmpty(exceptionType)
                });
            }

            VisitExpressionForNestedScopes(clause.Filter, catchScope);
            VisitBlockStatement(catchBlock, catchScope);
        }

        if (tryStatement.ElseBlock != null)
        {
            // else 是成功分支，可读取 try 内已建立的局部；未确定赋值由共享语义分析诊断。
            var elseScope = CreateChildScope(ScopeKind.Block, tryScope,
                CreateBlockRange(tryStatement.ElseBlock, tryStatement.Position));
            VisitBlockStatement(tryStatement.ElseBlock, elseScope);
        }

        if (tryStatement.FinallyBlock != null)
        {
            var finallyScope = CreateChildScope(ScopeKind.Block, scope, CreateBlockRange(tryStatement.FinallyBlock, tryStatement.Position));
            VisitBlockStatement(tryStatement.FinallyBlock, finallyScope);
        }
    }

    private void VisitUsingStatement(UsingStatement usingStatement, SymbolScope scope)
    {
        VisitExpressionForNestedScopes(usingStatement.ResourceExpression, scope);
        var usingScope = CreateChildScope(
            ScopeKind.Using,
            scope,
            CreateDeclarationBlockRange(usingStatement.Position, usingStatement.BlockStatement));

        if (!string.IsNullOrEmpty(usingStatement.VariableName))
        {
            var resourceType = TypeResolver.InferExpressionType(usingStatement.ResourceExpression, scope, RootScope?.Symbols) ?? "any";
            usingScope.Declare(new SymbolInfo
            {
                Name = usingStatement.VariableName,
                Kind = SymbolKind.Variable,
                Type = resourceType,
                Location = CreateLocation(usingStatement.VariablePosition, usingStatement.VariableName.Length, usingStatement.Position)
            });
        }

        VisitBlockStatement(usingStatement.BlockStatement, usingScope);
    }

    private void VisitSwitchStatement(SwitchStatement switchStatement, SymbolScope scope)
    {
        VisitExpressionForNestedScopes(switchStatement.SwitchExpression, scope);

        foreach (var caseStmt in switchStatement.SwitchCaseList)
        {
            VisitExpressionForNestedScopes(caseStmt.Expression, scope);
            var caseScope = CreateChildScope(ScopeKind.Block, scope, CreateBlockRange(caseStmt.BlockStatement, caseStmt.Position));
            VisitBlockStatement(caseStmt.BlockStatement, caseScope);
        }

        if (switchStatement.DefaultBlockStatement != null)
        {
            var defaultScope = CreateChildScope(ScopeKind.Block, scope, CreateBlockRange(switchStatement.DefaultBlockStatement, switchStatement.Position));
            VisitBlockStatement(switchStatement.DefaultBlockStatement, defaultScope);
        }
    }

    private void VisitSelectStatement(SelectStatement selectStatement, SymbolScope scope)
    {
        foreach (var selectCase in selectStatement.Cases)
        {
            VisitExpressionForNestedScopes(selectCase.ChannelExpression, scope);
            VisitExpressionForNestedScopes(selectCase.SendValueExpression, scope);

            var caseScope = CreateChildScope(ScopeKind.Block, scope, CreateDeclarationBlockRange(selectCase.Position, selectCase.BlockStatement));
            if (!string.IsNullOrEmpty(selectCase.VariableName))
            {
                caseScope.Declare(new SymbolInfo
                {
                    Name = selectCase.VariableName,
                    Kind = SymbolKind.Variable,
                    Type = "any",
                    Location = CreateLocation(selectCase.Position, selectCase.VariableName.Length)
                });
            }

            VisitBlockStatement(selectCase.BlockStatement, caseScope);
        }

        if (selectStatement.DefaultCase != null)
        {
            var defaultScope = CreateChildScope(ScopeKind.Block, scope, CreateBlockRange(selectStatement.DefaultCase, selectStatement.Position));
            VisitBlockStatement(selectStatement.DefaultCase, defaultScope);
        }
    }

    /// <summary>
    /// 在表达式中递归发现 Lambda 表达式并建立对应的词法作用域。
    /// </summary>
    private void VisitExpressionForNestedScopes(LangExpression? expr, SymbolScope scope)
    {
        if (expr == null) return;

        switch (expr)
        {
            case LambdaExpression lambda:
            {
                var lambdaScope = CreateChildScope(
                    ScopeKind.Lambda,
                    scope,
                    CreateLambdaRange(lambda));

                foreach (var param in lambda.Parameters)
                {
                    // `_` 形参一律是弃元，不进入普通符号表
                    if (param.IdName == "_")
                    {
                        continue;
                    }

                    lambdaScope.Declare(new SymbolInfo
                    {
                        Name = param.IdName,
                        Kind = SymbolKind.Parameter,
                        Type = string.IsNullOrEmpty(param.AssumptionType) ? "var" : param.AssumptionType,
                        Location = CreateLocation(param.Position, param.IdName.Length, lambda.Position),
                        HasExplicitTypeAnnotation = !string.IsNullOrEmpty(param.AssumptionType),
                        HasDefaultValue = param.DefaultValue != null,
                        IsParams = param.IsParams
                    });
                }

                VisitBlockStatement(lambda.Body, lambdaScope);
                break;
            }
            case Operation op:
                if (op.Opera is LangTokenType.Dot or LangTokenType.QuestionDot)
                {
                    VisitExpressionForNestedScopes(op.Left, scope);

                    var receiverName = ExtractReceiverName(op.Left);
                    if (op.Right is CallExpression memberCall)
                    {
                        RecordCallSite(scope, memberCall.Id.IdName, memberCall.Id.Position, memberCall.Position, receiverName, isMemberCall: true);
                        foreach (var arg in memberCall.Arguments) VisitExpressionForNestedScopes(arg, scope);
                        foreach (var named in memberCall.NamedArguments) VisitExpressionForNestedScopes(named.Value, scope);
                    }
                    else if (op.Right is Instance memberInst)
                    {
                        RecordCallSite(scope, memberInst.Id.IdName, memberInst.Id.Position, memberInst.Position, receiverName, isMemberCall: true);
                        foreach (var arg in memberInst.Ids) VisitExpressionForNestedScopes(arg, scope);
                        foreach (var named in memberInst.NamedArgs) VisitExpressionForNestedScopes(named.Value, scope);
                    }
                    else
                    {
                        VisitExpressionForNestedScopes(op.Right, scope);
                    }
                }
                else
                {
                    VisitExpressionForNestedScopes(op.Left, scope);
                    VisitExpressionForNestedScopes(op.Right, scope);
                }
                break;
            case CallExpression call:
                RecordCallSite(scope, call.Id.IdName, call.Id.Position, call.Position, receiverName: null, isMemberCall: false);
                foreach (var arg in call.Arguments) VisitExpressionForNestedScopes(arg, scope);
                foreach (var named in call.NamedArguments) VisitExpressionForNestedScopes(named.Value, scope);
                break;
            case Instance inst:
                RecordCallSite(scope, inst.Id.IdName, inst.Id.Position, inst.Position, receiverName: null, isMemberCall: false);
                foreach (var arg in inst.Ids) VisitExpressionForNestedScopes(arg, scope);
                foreach (var named in inst.NamedArgs) VisitExpressionForNestedScopes(named.Value, scope);
                break;
            case FunctionCallExpression funcCall:
                if (funcCall.FunctionExpression is LangId fnId)
                {
                    RecordCallSite(scope, fnId.IdName, fnId.Position, funcCall.Position, receiverName: null, isMemberCall: false);
                }
                else
                {
                    VisitExpressionForNestedScopes(funcCall.FunctionExpression, scope);
                }
                foreach (var arg in funcCall.Arguments) VisitExpressionForNestedScopes(arg, scope);
                break;
            case TernaryExpression ternary:
                VisitExpressionForNestedScopes(ternary.Condition, scope);
                VisitExpressionForNestedScopes(ternary.TrueExpression, scope);
                VisitExpressionForNestedScopes(ternary.FalseExpression, scope);
                break;
            case AwaitExpression awaitExpr:
                VisitExpressionForNestedScopes(awaitExpr.Expression, scope);
                break;
            case ListLiteralExpression listLit:
                foreach (var el in listLit.Elements) VisitExpressionForNestedScopes(el, scope);
                break;
            case ArrayLiteralExpression arrLit:
                foreach (var el in arrLit.Elements) VisitExpressionForNestedScopes(el, scope);
                break;
            case SpreadElementExpression spread:
                VisitExpressionForNestedScopes(spread.Expression, scope);
                break;
            case TupleLiteralExpression tupleLit:
                foreach (var el in tupleLit.Elements) VisitExpressionForNestedScopes(el, scope);
                break;
        }
    }

    private void RecordCallSite(
        SymbolScope scope,
        string symbolName,
        SourcePosition idPosition,
        SourcePosition fallbackPosition,
        string? receiverName,
        bool isMemberCall)
    {
        if (string.IsNullOrEmpty(symbolName))
        {
            return;
        }

        var callSite = new CallSite
        {
            SymbolName = symbolName,
            Location = CreateLocation(idPosition, symbolName.Length, fallbackPosition),
            ReceiverName = receiverName,
            IsMemberCall = isMemberCall
        };

        var owner = FindEnclosingCallableOwner(scope);
        if (owner != null)
        {
            owner.Calls.Add(callSite);
        }
        else
        {
            TopLevelCalls.Add(callSite);
        }
    }

    private static SymbolInfo? FindEnclosingCallableOwner(SymbolScope scope)
    {
        var current = scope;
        while (current != null)
        {
            if (current.Kind is ScopeKind.Function or ScopeKind.Method && current.OwnerSymbol != null)
            {
                return current.OwnerSymbol;
            }

            current = current.Parent;
        }

        return null;
    }

    private static string? ExtractReceiverName(LangExpression? receiver)
    {
        return receiver switch
        {
            LangId id => id.IdName,
            ThisExpression => "this",
            SuperExpression => "super",
            _ => null
        };
    }

    /// <summary>
    /// 格式化文档注释为 Markdown
    /// </summary>
    private static string FormatDocComment(DocCommentInfo docComment)
    {
        var lines = new List<string>();

        if (!string.IsNullOrEmpty(docComment.Summary))
        {
            lines.Add(docComment.Summary);
            lines.Add("");
        }

        if (docComment.Parameters.Count > 0)
        {
            lines.Add("**参数:**");
            foreach (var param in docComment.Parameters)
            {
                var paramLine = $"- `{param.Name}`";
                if (!string.IsNullOrEmpty(param.Type))
                {
                    paramLine += $" *({param.Type})*";
                }

                if (!string.IsNullOrEmpty(param.Description))
                {
                    paramLine += $": {param.Description}";
                }

                lines.Add(paramLine);
            }

            lines.Add("");
        }

        if (docComment.Returns != null)
        {
            var returnLine = "**返回:**";
            if (!string.IsNullOrEmpty(docComment.Returns.Type))
            {
                returnLine += $" *{docComment.Returns.Type}*";
            }

            if (!string.IsNullOrEmpty(docComment.Returns.Description))
            {
                returnLine += $" - {docComment.Returns.Description}";
            }

            lines.Add(returnLine);
            lines.Add("");
        }

        if (docComment.Throws.Count > 0)
        {
            lines.Add("**异常:**");
            foreach (var throwInfo in docComment.Throws)
            {
                var throwLine = $"- `{throwInfo.Type}`";
                if (!string.IsNullOrEmpty(throwInfo.Description))
                {
                    throwLine += $": {throwInfo.Description}";
                }

                lines.Add(throwLine);
            }

            lines.Add("");
        }

        if (docComment.Examples.Count > 0)
        {
            lines.Add("**示例:**");
            foreach (var example in docComment.Examples)
            {
                lines.Add("```old8lang");
                lines.Add(example);
                lines.Add("```");
            }
        }

        return string.Join("\n", lines);
    }

    private SymbolScope CreateChildScope(
        ScopeKind kind,
        SymbolScope parent,
        SourceLocation range,
        SymbolInfo? ownerSymbol = null)
    {
        var child = new SymbolScope
        {
            Kind = kind,
            Parent = parent,
            Range = range,
            OwnerSymbol = ownerSymbol
        };
        parent.Children.Add(child);
        return child;
    }

    private SourceLocation CreateBlockRange(BlockStatement block, SourcePosition fallbackStart)
    {
        var start = block.Position.Line > 0 ? block.Position : fallbackStart;
        var end = block.EndPosition.Line > 0 ? block.EndPosition : ComputeFallbackEndPosition(block, start);

        var startLine = Math.Max(0, start.Line - 1);
        var startCol = Math.Max(0, start.Column);
        var endLine = Math.Max(startLine, end.Line - 1);
        var endCol = end.Line > 0 ? Math.Max(0, end.Column) + 1 : int.MaxValue;

        if (endLine == startLine && endCol < startCol)
        {
            endCol = int.MaxValue;
        }

        return new SourceLocation
        {
            Uri = uri,
            Line = startLine,
            Column = startCol,
            EndLine = endLine,
            EndColumn = endCol
        };
    }

    private SourceLocation CreateDeclarationBlockRange(SourcePosition declStart, BlockStatement block)
    {
        var start = declStart.Line > 0 ? declStart : block.Position;
        var end = block.EndPosition.Line > 0 ? block.EndPosition : ComputeFallbackEndPosition(block, start);

        var startLine = Math.Max(0, start.Line - 1);
        var startCol = Math.Max(0, start.Column);
        var endLine = Math.Max(startLine, end.Line - 1);
        var endCol = end.Line > 0 ? Math.Max(0, end.Column) + 1 : int.MaxValue;

        if (endLine == startLine && endCol < startCol)
        {
            endCol = int.MaxValue;
        }

        return new SourceLocation
        {
            Uri = uri,
            Line = startLine,
            Column = startCol,
            EndLine = endLine,
            EndColumn = endCol
        };
    }

    private SourceLocation CreateLambdaRange(LambdaExpression lambda)
    {
        if (lambda.Body.EndPosition.Line > 0 || _tokens == null || lambda.Position.Line <= 0)
        {
            return CreateDeclarationBlockRange(lambda.Position, lambda.Body);
        }

        var startTokenIndex = -1;
        for (var i = 0; i < _tokens.Count; i++)
        {
            var token = _tokens[i];
            if (token.Line == lambda.Position.Line && token.Column == lambda.Position.Column)
            {
                startTokenIndex = i;
                break;
            }
        }

        if (startTokenIndex < 0)
        {
            return CreateDeclarationBlockRange(lambda.Position, lambda.Body);
        }

        var arrowIndex = -1;
        for (var i = startTokenIndex + 1; i < _tokens.Count; i++)
        {
            var token = _tokens[i];
            if (token.Type == LangTokenType.Arrow)
            {
                arrowIndex = i;
                break;
            }

            if (token.Line > lambda.Position.Line + 1)
            {
                break;
            }
        }

        if (arrowIndex < 0)
        {
            return CreateDeclarationBlockRange(lambda.Position, lambda.Body);
        }

        var lastToken = _tokens[arrowIndex];
        var depth = 0;
        for (var i = arrowIndex + 1; i < _tokens.Count; i++)
        {
            var token = _tokens[i];
            if (depth == 0 && token.Type is LangTokenType.Comma or LangTokenType.RightParen
                or LangTokenType.RightBracket or LangTokenType.RightBrace or LangTokenType.Semicolon)
            {
                break;
            }

            if (depth == 0 && token.Line > lastToken.Line)
            {
                break;
            }

            lastToken = token;
            switch (token.Type)
            {
                case LangTokenType.LeftParen or LangTokenType.LeftBracket or LangTokenType.LeftBrace:
                    depth++;
                    break;
                case LangTokenType.RightParen or LangTokenType.RightBracket or LangTokenType.RightBrace:
                    depth--;
                    break;
            }
        }

        var end = new SourcePosition(
            lastToken.Line,
            lastToken.Column + Math.Max(0, lastToken.Value.Length),
            tokenValue: lastToken.Value);
        var startLine = Math.Max(0, lambda.Position.Line - 1);
        var startCol = Math.Max(0, lambda.Position.Column);
        var endLine = Math.Max(startLine, end.Line - 1);
        var endCol = Math.Max(0, end.Column) + 1;

        if (endLine == startLine && endCol < startCol)
        {
            endCol = int.MaxValue;
        }

        return new SourceLocation
        {
            Uri = uri,
            Line = startLine,
            Column = startCol,
            EndLine = endLine,
            EndColumn = endCol
        };
    }

    private static SourcePosition ComputeFallbackEndPosition(BlockStatement block, SourcePosition fallbackStart)
    {
        var maxPos = fallbackStart;
        foreach (var stmt in block.ImportStatements.Concat(block.OtherStatements))
        {
            if (stmt.Position.Line > maxPos.Line ||
                (stmt.Position.Line == maxPos.Line && stmt.Position.Column > maxPos.Column))
            {
                maxPos = stmt.Position;
            }
        }

        return maxPos;
    }

    /// <summary>
    /// 根据 AST 的 SourcePosition 构建 0-based LSP SourceLocation。
    /// </summary>
    private SourceLocation CreateLocation(SourcePosition primary, int length, SourcePosition fallback = default)
    {
        var pos = primary.Line > 0 ? primary : fallback;
        var line = Math.Max(0, pos.Line - 1);
        var column = Math.Max(0, pos.Column);

        return new SourceLocation
        {
            Uri = uri,
            Line = line,
            Column = column,
            EndLine = line,
            EndColumn = column + Math.Max(0, length)
        };
    }

    /// <summary>
    /// 从 tokens 中查找成员的文档注释（类字段 AST 暂未挂 DocCommentInfo）
    /// </summary>
    private DocCommentInfo? FindDocCommentForMember(string memberName)
    {
        if (_tokens == null) return null;

        int startIndex = _currentClassStartTokenIndex >= 0 ? _currentClassStartTokenIndex : 0;
        int endIndex = _currentClassEndTokenIndex >= 0 ? _currentClassEndTokenIndex : _tokens.Count;

        for (int i = startIndex; i < endIndex; i++)
        {
            var token = _tokens[i];
            if (token.Type == LangTokenType.Identifier && token.Value == memberName)
            {
                bool isMemberDefinition = false;
                if (i + 1 < endIndex)
                {
                    var nextToken = _tokens[i + 1];
                    if (nextToken.Type is LangTokenType.Colon or LangTokenType.Assignment or LangTokenType.LeftParen)
                    {
                        isMemberDefinition = true;
                    }
                }

                if (!isMemberDefinition) continue;

                var docCommentTokens = new List<LangToken>();
                var searchIndex = i - 1;
                while (searchIndex >= startIndex)
                {
                    var prevToken = _tokens[searchIndex];
                    if (prevToken.Type is LangTokenType.Public or LangTokenType.Private or LangTokenType.Protected
                        or LangTokenType.Static or LangTokenType.Func)
                    {
                        searchIndex--;
                        continue;
                    }

                    if (prevToken.Type == LangTokenType.DocComment)
                    {
                        docCommentTokens.Insert(0, prevToken);
                        searchIndex--;
                        continue;
                    }

                    break;
                }

                if (docCommentTokens.Count > 0)
                {
                    var rawComment = string.Join("\n", docCommentTokens.Select(t => t.Value));
                    return DocCommentParser.Parse(rawComment);
                }

                return null;
            }
        }

        return null;
    }

    /// <summary>
    /// 查找类的 token 范围（仅供成员文档注释收集使用）
    /// </summary>
    private void FindClassTokenRange(string className)
    {
        if (_tokens == null)
        {
            _currentClassStartTokenIndex = -1;
            _currentClassEndTokenIndex = -1;
            return;
        }

        for (int i = 0; i < _tokens.Count - 1; i++)
        {
            if (_tokens[i].Type is LangTokenType.Class or LangTokenType.Interface or LangTokenType.Mixin &&
                _tokens[i + 1].Type == LangTokenType.Identifier &&
                _tokens[i + 1].Value == className)
            {
                _currentClassStartTokenIndex = i;

                int braceCount = 0;
                bool foundLeftBrace = false;
                for (int j = i + 2; j < _tokens.Count; j++)
                {
                    if (_tokens[j].Type == LangTokenType.LeftBrace)
                    {
                        braceCount++;
                        foundLeftBrace = true;
                    }
                    else if (_tokens[j].Type == LangTokenType.RightBrace)
                    {
                        braceCount--;
                        if (foundLeftBrace && braceCount == 0)
                        {
                            _currentClassEndTokenIndex = j + 1;
                            return;
                        }
                    }
                }

                _currentClassEndTokenIndex = _tokens.Count;
                return;
            }
        }

        _currentClassStartTokenIndex = -1;
        _currentClassEndTokenIndex = -1;
    }

    /// <summary>
    /// 访问 native 函数声明
    /// </summary>
    private void VisitNativeStatement(NativeStatement nativeStatement, SymbolScope scope)
    {
        var methodName = nativeStatement.MethodName;
        var nativeName = nativeStatement.NativeName;
        var funcSyntax = nativeStatement.Function;
        var className = nativeStatement.ClassName;

        if (!string.IsNullOrEmpty(methodName))
        {
            var functionName = !string.IsNullOrEmpty(nativeName) ? nativeName : methodName;

            string funcSignature;
            if (funcSyntax?.Id != null)
            {
                var paramList = funcSyntax.Parameters.Count > 0
                    ? string.Join(", ",
                        funcSyntax.Parameters.Select(p =>
                            $"{p.IdName}{(string.IsNullOrEmpty(p.AssumptionType) ? "" : ":" + p.AssumptionType)}"))
                    : "";
                var returnType = string.IsNullOrEmpty(funcSyntax.Id.AssumptionType) ? "void" : funcSyntax.Id.AssumptionType;
                funcSignature = $"native func {functionName}({paramList}):{returnType}";
            }
            else
            {
                funcSignature = $"native func {functionName}(...)";
            }

            var location = CreateLocation(nativeStatement.NamePosition, functionName.Length, nativeStatement.Position);

            scope.Declare(new SymbolInfo
            {
                Name = functionName,
                Kind = SymbolKind.Function,
                Type = funcSignature,
                Location = location,
                Documentation = $"Native function from {className}"
            });
        }
        else if (!string.IsNullOrEmpty(nativeStatement.ClassAlias) || !string.IsNullOrEmpty(nativeStatement.ClassName))
        {
            var name = !string.IsNullOrEmpty(nativeStatement.ClassAlias)
                ? nativeStatement.ClassAlias
                : nativeStatement.ClassName;
            var location = CreateLocation(nativeStatement.NamePosition, name.Length, nativeStatement.Position);
            scope.Declare(new SymbolInfo
            {
                Name = name,
                Kind = SymbolKind.Class,
                Type = $"native class {nativeStatement.ClassName}",
                Location = location,
                Documentation = $"Native class from {nativeStatement.DllName}"
            });
        }
    }

    /// <summary>
    /// 访问 extern 语句
    /// </summary>
    private void VisitExternStatement(ExternStatement externStatement, SymbolScope scope)
    {
        foreach (var func in externStatement.Functions)
        {
            var functionName = func.Alias ?? func.FunctionName;

            string funcSignature;
            var paramSymbols = new List<SymbolInfo>();
            if (func.FunctionSignature != null)
            {
                var funcSyntax = func.FunctionSignature.Syntax;
                var paramList = funcSyntax.Parameters.Count > 0
                    ? string.Join(", ",
                        funcSyntax.Parameters.Select(p =>
                            $"{p.IdName}{(string.IsNullOrEmpty(p.AssumptionType) ? "" : ":" + p.AssumptionType)}"))
                    : "";
                var returnType = string.IsNullOrEmpty(funcSyntax.Id?.AssumptionType) ? "void" : funcSyntax.Id!.AssumptionType;
                funcSignature = $"extern func {functionName}({paramList}):{returnType}";

                foreach (var p in funcSyntax.Parameters)
                {
                    paramSymbols.Add(new SymbolInfo
                    {
                        Name = p.IdName,
                        Kind = SymbolKind.Parameter,
                        Type = string.IsNullOrEmpty(p.AssumptionType) ? "var" : p.AssumptionType,
                        Location = CreateLocation(p.Position, p.IdName.Length, externStatement.Position),
                        HasExplicitTypeAnnotation = !string.IsNullOrEmpty(p.AssumptionType),
                        HasDefaultValue = p.DefaultValue != null,
                        IsParams = p.IsParams
                    });
                }
            }
            else
            {
                funcSignature = $"extern func {functionName}(...)";
            }

            var location = CreateLocation(func.NamePosition, functionName.Length, externStatement.Position);

            var symbol = new SymbolInfo
            {
                Name = functionName,
                Kind = SymbolKind.Function,
                Type = funcSignature,
                Location = location,
                Documentation = "External function",
                Parameters = paramSymbols
            };
            foreach (var p in paramSymbols) p.Parent = symbol;

            scope.Declare(symbol);
        }
    }

    /// <summary>
    /// 访问 import 语句
    /// </summary>
    private void VisitImportStatement(ImportStatement importStatement, SymbolScope scope)
    {
        var moduleAlias = importStatement.GetModuleAlias();
        var importString = importStatement.GetImportString();
        var moduleName = importString.Trim('"');

        if (!string.IsNullOrEmpty(moduleAlias))
        {
            var location = CreateLocation(importStatement.ModuleAliasPosition, moduleAlias.Length, importStatement.Position);

            scope.Declare(new SymbolInfo
            {
                Name = moduleAlias,
                Kind = SymbolKind.Variable,
                Type = "module",
                ModuleName = moduleName,
                Location = location,
                Documentation = $"Imported module: {importString}"
            });
            return;
        }

        // 与运行时一致：不带别名的标准库导入会把模块名本身绑定到当前作用域，
        // 例如 import "Net" 后可通过 Net.WebApiServer() 访问模块导出。
        if (importStatement.IsSelective ||
            importStatement.IsDynamicImport ||
            importStatement.GetFromClause() ||
            importStatement.IsLazy ||
            Old8Lang.ModuleSystem.StandardLibrary.StandardLibraryRegistry.GetLibraryInfo(moduleName) is null)
        {
            return;
        }

        var implicitModuleName = Path.GetFileNameWithoutExtension(moduleName);
        if (string.IsNullOrEmpty(implicitModuleName) || !IsValidModuleBindingName(implicitModuleName))
        {
            return;
        }

        var implicitLocation = CreateLocation(
            importStatement.ModuleNamePosition,
            moduleName.Length,
            importStatement.Position);
        scope.Declare(new SymbolInfo
        {
            Name = implicitModuleName,
            Kind = SymbolKind.Variable,
            Type = "module",
            ModuleName = moduleName,
            Location = implicitLocation,
            Documentation = $"Imported module: {importString}"
        });
    }

    private static bool IsValidModuleBindingName(string name)
    {
        if (string.IsNullOrEmpty(name) || !(char.IsLetter(name[0]) || name[0] == '_'))
        {
            return false;
        }

        return name.All(character => char.IsLetterOrDigit(character) || character == '_');
    }
}
