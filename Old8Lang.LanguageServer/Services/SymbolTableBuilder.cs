using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Expression;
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
public partial class SymbolTableBuilder(string uri, List<LangToken>? tokens = null)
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
                    if (BuiltInErrorSupport.IsErrorTypeName(reference.Name) &&
                        classSymbol.BaseClassName is null)
                    {
                        classSymbol.BaseClassName = reference.Name;
                    }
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
            case TypeAliasDeclaration typeAlias:
                VisitTypeAlias(typeAlias, scope);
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
            case AsyncScopeStatement asyncScope:
            {
                var childScope = CreateChildScope(ScopeKind.Block, scope,
                    CreateBlockRange(asyncScope.Block, asyncScope.Position));
                VisitBlockStatement(asyncScope.Block, childScope);
                break;
            }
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
            syntax.Parameters.Where(p => !IsSyntheticParameter(p)).Select(p =>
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
                IsParams = param.IsParams,
                IsSynthetic = IsSyntheticParameter(param)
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
            BaseReferenceNames = [.. syntax.BaseTypeReferences.Select(r => r.Name)],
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

    private SourceLocation CreateBlockRange(BlockStatement block, SourcePosition fallbackStart) =>
        SymbolTableRangeAndDocHelper.CreateBlockRange(uri, block, fallbackStart);

    private SourceLocation CreateDeclarationBlockRange(SourcePosition declStart, BlockStatement block) =>
        SymbolTableRangeAndDocHelper.CreateDeclarationBlockRange(uri, declStart, block);

    private SourceLocation CreateLambdaRange(LambdaExpression lambda) =>
        SymbolTableRangeAndDocHelper.CreateLambdaRange(uri, _tokens, lambda);

    private SourceLocation CreateLocation(SourcePosition primary, int length, SourcePosition fallback = default) =>
        SymbolTableRangeAndDocHelper.CreateLocation(uri, primary, length, fallback);

    private DocCommentInfo? FindDocCommentForMember(string memberName) =>
        SymbolTableRangeAndDocHelper.FindDocCommentForMember(_tokens, _currentClassStartTokenIndex, _currentClassEndTokenIndex, memberName);

    private void FindClassTokenRange(string className) =>
        (_currentClassStartTokenIndex, _currentClassEndTokenIndex) = SymbolTableRangeAndDocHelper.FindClassTokenRange(_tokens, className);

    private SourcePosition ResolveTypeAliasNamePosition(TypeAliasDeclaration alias)
    {
        if (_tokens is not { Count: > 0 } tokens || alias.Position.Line <= 0)
            return alias.Position;
        var keywordIndex = tokens.FindIndex(token =>
            token.Line == alias.Position.Line && token.Column == alias.Position.Column);
        if (keywordIndex < 0) return alias.Position;
        for (var index = keywordIndex + 1; index < tokens.Count; index++)
        {
            var token = tokens[index];
            if (token.Line != alias.Position.Line) break;
            if (token.Type == LangTokenType.Identifier &&
                string.Equals(token.Value, alias.Name, StringComparison.Ordinal))
            {
                return new SourcePosition(token.Line, token.Column, alias.Position.FileName, token.Value);
            }
        }

        return alias.Position;
    }

    private void VisitTypeAlias(TypeAliasDeclaration alias, SymbolScope scope)
    {
        var prefix = alias.IsDistinct ? "distinct" : "type";
        var namePosition = ResolveTypeAliasNamePosition(alias);
        var symbol = new SymbolInfo
        {
            Name = alias.Name,
            Kind = SymbolKind.TypeAlias,
            Type = $"{prefix} {alias.Name} <- {alias.BaseType ?? alias.TargetType}",
            Location = CreateLocation(namePosition, alias.Name.Length, alias.Position),
            HasExplicitTypeAnnotation = true
        };
        scope.Declare(symbol);
    }

    private void VisitNativeStatement(NativeStatement nativeStatement, SymbolScope scope) =>
        SymbolTableExternalDeclarationHelper.VisitNativeStatement(uri, nativeStatement, scope);

    private void VisitExternStatement(ExternStatement externStatement, SymbolScope scope) =>
        SymbolTableExternalDeclarationHelper.VisitExternStatement(uri, externStatement, scope);

    private void VisitImportStatement(ImportStatement importStatement, SymbolScope scope) =>
        SymbolTableExternalDeclarationHelper.VisitImportStatement(uri, importStatement, scope);
}
