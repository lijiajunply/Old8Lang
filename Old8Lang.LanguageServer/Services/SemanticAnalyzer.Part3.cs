using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Syntax;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

public partial class SemanticAnalyzer
{
    private void AnalyzeListComprehension(ListComprehension comp, SymbolScope scope, HashSet<string> activeGenerics)
    {
        AnalyzeExpression(comp.Iterable, scope, activeGenerics);

        var compScope = new SymbolScope
        {
            Kind = ScopeKind.Loop,
            Parent = scope,
            Range = scope.Range
        };

        var iterVar = new SymbolInfo
        {
            Name = comp.Variable.IdName,
            Kind = SymbolKind.Variable,
            Type = "any",
            Location = new SourceLocation
            {
                Uri = document.Uri,
                Line = Math.Max(0, comp.Variable.Position.Line - 1),
                Column = Math.Max(0, comp.Variable.Position.Column),
                EndLine = Math.Max(0, comp.Variable.Position.Line - 1),
                EndColumn = Math.Max(0, comp.Variable.Position.Column + comp.Variable.IdName.Length)
            }
        };
        compScope.Declare(iterVar, recordDuplicateCheck: false);
        _readSymbols.Add(iterVar);

        if (comp.Condition != null)
        {
            AnalyzeExpression(comp.Condition, compScope, activeGenerics);
        }

        if (comp.NestedLoops != null)
        {
            foreach (var nested in comp.NestedLoops)
            {
                AnalyzeListComprehension(nested, compScope, activeGenerics);
            }
        }

        AnalyzeExpression(comp.Expression, compScope, activeGenerics);
    }

    private SymbolInfo? AnalyzeDotOperation(Operation dotOp, SymbolScope scope, HashSet<string> activeGenerics)
    {
        // 分析左侧接收者
        AnalyzeExpression(dotOp.Left, scope, activeGenerics);

        // 提取右侧成员名及调用参数
        string memberName;
        SourcePosition memberPos;
        List<LangExpression>? positionalArgs = null;
        List<NamedArgument>? namedArgs = null;
        var isCall = false;

        switch (dotOp.Right)
        {
            case LangId rightId:
                memberName = rightId.IdName;
                memberPos = rightId.Position.Line > 0 ? rightId.Position : dotOp.Position;
                break;

            case CallExpression rightCall:
                memberName = rightCall.Id.IdName;
                memberPos = rightCall.Id.Position.Line > 0 ? rightCall.Id.Position : rightCall.Position;
                positionalArgs = rightCall.Arguments;
                namedArgs = rightCall.NamedArguments;
                isCall = true;
                break;

            case Instance rightInst:
                memberName = rightInst.Id.IdName;
                memberPos = rightInst.Id.Position.Line > 0 ? rightInst.Id.Position : rightInst.Position;
                positionalArgs = rightInst.Ids;
                namedArgs = rightInst.NamedArgs;
                isCall = true;
                break;

            default:
                AnalyzeExpression(dotOp.Right, scope, activeGenerics);
                return null;
        }

        // 先分析成员调用的实参表达式
        if (positionalArgs != null)
        {
            foreach (var arg in positionalArgs)
            {
                AnalyzeExpression(arg, scope, activeGenerics);
            }
        }

        if (namedArgs != null)
        {
            foreach (var named in namedArgs)
            {
                AnalyzeExpression(named.Value, scope, activeGenerics);
            }
        }

        if (string.IsNullOrEmpty(memberName))
        {
            return null;
        }

        // 1. 若左侧是已导入的本地模块别名（import "./lib.old8" as lib），校验模块成员存在性
        if (dotOp.Left is LangId modId && _importedModules.TryGetValue(modId.IdName, out var moduleSymbols))
        {
            if (moduleSymbols.TryGetValue(memberName, out var exportedSymbol))
            {
                if (isCall && exportedSymbol.Kind == SymbolKind.Function && positionalArgs != null)
                {
                    ValidateCallArguments(exportedSymbol, positionalArgs, namedArgs ?? [], memberPos, scope, activeGenerics);
                }

                return exportedSymbol;
            }

            AddDiagnostic(
                DiagnosticSeverity.Error,
                $"模块 '{modId.IdName}' 不存在成员 '{memberName}'",
                memberPos);
            return null;
        }

        // 若左侧是标准库/内置命名空间，跳过静态成员校验
        if (dotOp.Left is LangId nsId &&
            (BuiltInRuntimeNamespaces.Contains(nsId.IdName) || _knownExternalModules.Contains(nsId.IdName)))
        {
            return null;
        }

        // 2. 推断接收者类型并查找用户定义类型（含继承、Mixin、接口、跨文件类）
        var receiverTypeName = dotOp.Left != null ? InferExpressionType(dotOp.Left, scope) : null;
        if (string.IsNullOrEmpty(receiverTypeName))
        {
            return null;
        }

        var targetType = TypeResolver.ResolveTypeSymbol(receiverTypeName, _combinedSymbols, workspaceIndex, document.Uri);
        if (targetType == null)
        {
            return null;
        }

        var isStaticAccess = dotOp.Left is LangId leftIdent && IsStaticTypeReference(leftIdent, scope);
        var isSuperAccess = dotOp.Left is SuperExpression;

        var found = TypeResolver.FindMember(targetType, memberName, _combinedSymbols, workspaceIndex, document.Uri);
        if (found == null)
        {
            // 允许所有对象上的通用内置方法（如 ToStr / GetType / Equals）
            if (!isStaticAccess && UniversalObjectMethods.Contains(memberName))
            {
                return null;
            }

            AddDiagnostic(
                DiagnosticSeverity.Error,
                $"类型 '{targetType.Name}' 不存在成员 '{memberName}'",
                memberPos);
            return null;
        }

        var (memberSymbol, declaringClass) = found.Value;

        // 校验静态访问 vs 实例成员
        if (isStaticAccess && !memberSymbol.IsStatic && targetType.Kind != SymbolKind.Enum)
        {
            AddDiagnostic(
                DiagnosticSeverity.Error,
                $"不能通过类型 '{targetType.Name}' 静态访问实例成员 '{memberName}'",
                memberPos);
        }

        // 校验访问修饰符（private / protected）
        var enclosingClass = scope.FindEnclosingClass();
        var accessLevel = TypeResolver.GetAccessLevel(
            enclosingClass, declaringClass, _combinedSymbols, workspaceIndex, document.Uri);
        if (isSuperAccess && accessLevel == MemberAccessLevel.Private)
        {
            accessLevel = MemberAccessLevel.Protected;
        }

        if (memberSymbol.AccessModifier == AccessModifier.Private && accessLevel != MemberAccessLevel.Private)
        {
            AddDiagnostic(
                DiagnosticSeverity.Error,
                $"无法访问类型 '{declaringClass.Name}' 的私有成员 '{memberName}'",
                memberPos);
        }
        else if (memberSymbol.AccessModifier == AccessModifier.Protected && accessLevel == MemberAccessLevel.External)
        {
            AddDiagnostic(
                DiagnosticSeverity.Error,
                $"无法访问类型 '{declaringClass.Name}' 的受保护成员 '{memberName}'",
                memberPos);
        }

        // 若是方法调用，校验实参数量与类型
        if (isCall && memberSymbol.Kind == SymbolKind.Method && positionalArgs != null)
        {
            ValidateCallArguments(memberSymbol, positionalArgs, namedArgs ?? [], memberPos, scope, activeGenerics);
        }

        return memberSymbol;
    }

    private void AnalyzeFunctionCallExpression(
        FunctionCallExpression funcCall,
        SymbolScope scope,
        HashSet<string> activeGenerics)
    {
        foreach (var arg in funcCall.Arguments)
        {
            AnalyzeExpression(arg, scope, activeGenerics);
        }

        if (funcCall.FunctionExpression is Operation { Opera: LangTokenType.Dot or LangTokenType.QuestionDot } dotOp)
        {
            var member = AnalyzeDotOperation(dotOp, scope, activeGenerics);
            if (member is { Kind: SymbolKind.Method })
            {
                ValidateCallArguments(member, funcCall.Arguments, [], funcCall.Position, scope, activeGenerics);
            }
            return;
        }

        if (funcCall.FunctionExpression is LangId funcId)
        {
            var resolved = AnalyzeIdentifierRead(funcId, scope);
            if (resolved != null)
            {
                ValidateCallTarget(resolved, funcCall.Arguments, [], funcId.Position, scope, activeGenerics);
            }
            return;
        }

        AnalyzeExpression(funcCall.FunctionExpression, scope, activeGenerics);
    }

    private void AnalyzeDirectCall(
        LangId calleeId,
        List<LangExpression> positionalArgs,
        List<NamedArgument> namedArgs,
        SymbolScope scope,
        HashSet<string> activeGenerics)
    {
        foreach (var arg in positionalArgs)
        {
            AnalyzeExpression(arg, scope, activeGenerics);
        }

        foreach (var named in namedArgs)
        {
            AnalyzeExpression(named.Value, scope, activeGenerics);
        }

        var resolved = AnalyzeIdentifierRead(calleeId, scope);
        if (resolved != null)
        {
            ValidateCallTarget(resolved, positionalArgs, namedArgs, calleeId.Position, scope, activeGenerics);
        }
    }

    private void ValidateCallTarget(
        SymbolInfo target,
        List<LangExpression> positionalArgs,
        List<NamedArgument> namedArgs,
        SourcePosition callPos,
        SymbolScope scope,
        HashSet<string> activeGenerics)
    {
        if (target.Kind is SymbolKind.Function or SymbolKind.Method)
        {
            ValidateCallArguments(target, positionalArgs, namedArgs, callPos, scope, activeGenerics);
            return;
        }

        if (target.Kind == SymbolKind.Class)
        {
            var initFound = TypeResolver.FindMember(target, "init", _combinedSymbols, workspaceIndex, document.Uri);
            if (initFound != null)
            {
                ValidateCallArguments(initFound.Value.Member, positionalArgs, namedArgs, callPos, scope, activeGenerics);
            }
        }
    }

    private void ValidateCallArguments(
        SymbolInfo callee,
        List<LangExpression> positionalArgs,
        List<NamedArgument> namedArgs,
        SourcePosition callPos,
        SymbolScope scope,
        HashSet<string> activeGenerics)
    {
        // 如果存在命名参数、泛型方法参数或同类重载方法，不做过严的位置实参校验，避免误报
        if (namedArgs.Count > 0)
        {
            return;
        }

        // 若该类存在同名重载方法（如多签名 init / 方法重载），跳过单一签名的参数个数校验
        if (callee.Parent != null && callee.DeclaringScope != null &&
            callee.DeclaringScope.AllDeclarations.Count(d => d.Name == callee.Name && d.Kind == callee.Kind) > 1)
        {
            return;
        }

        var parameters = callee.Parameters;
        var hasParams = parameters.Any(p => p.IsParams);
        var minArgs = parameters.Count(p => !p.HasDefaultValue && !p.IsParams);
        var maxArgs = hasParams ? int.MaxValue : parameters.Count;

        if (positionalArgs.Count < minArgs || positionalArgs.Count > maxArgs)
        {
            var expectedDesc = minArgs == maxArgs
                ? $"{minArgs}"
                : hasParams ? $"至少 {minArgs}" : $"{minArgs}..{maxArgs}";
            AddDiagnostic(
                DiagnosticSeverity.Error,
                $"参数数量不匹配: '{callee.Name}' 期望 {expectedDesc} 个参数，实际传入 {positionalArgs.Count} 个",
                callPos);
            return;
        }

        var calleeGenerics = ExtendGenerics(activeGenerics, callee.GenericParameters);
        if (callee.Parent != null)
        {
            calleeGenerics = ExtendGenerics(calleeGenerics, callee.Parent.GenericParameters);
        }

        for (var i = 0; i < positionalArgs.Count && i < parameters.Count; i++)
        {
            var param = parameters[i];
            if (param.IsParams || !param.HasExplicitTypeAnnotation || string.IsNullOrEmpty(param.Type))
            {
                continue;
            }

            var argExpr = positionalArgs[i];
            var argType = InferExpressionType(argExpr, scope);
            if (string.IsNullOrEmpty(argType))
            {
                continue;
            }

            if (!TypeResolver.IsAssignableTo(argType, param.Type, _combinedSymbols, workspaceIndex, document.Uri, calleeGenerics))
            {
                AddDiagnostic(
                    DiagnosticSeverity.Error,
                    $"参数类型不匹配: 参数 '{param.Name}' 期望 '{param.Type}'，实际传入 '{argType}'",
                    argExpr.Position.Line > 0 ? argExpr.Position : callPos);
            }
        }
    }

    private SymbolInfo? AnalyzeIdentifierRead(LangId id, SymbolScope scope)
    {
        var name = id.IdName;
        if (string.IsNullOrWhiteSpace(name) ||
            name is "this" or "super" or "null" or "true" or "false")
        {
            return null;
        }

        // `_` 只能作为弃元，任何读取都是错误
        if (name == "_")
        {
            AddDiagnostic(DiagnosticSeverity.Error, "`_` 是弃元，不能作为值读取", id.Position);
            return null;
        }

        var line = Math.Max(0, id.Position.Line - 1);
        var col = Math.Max(0, id.Position.Column);

        // 1. 沿词法作用域链查找
        var resolved = scope.Resolve(name, line, col);
        if (resolved != null)
        {
            _readSymbols.Add(resolved);
            return resolved;
        }

        // 2. 在类方法内检查继承自父类/Mixin/接口的裸成员
        var enclosingClass = scope.FindEnclosingClass();
        if (enclosingClass != null)
        {
            var inherited = TypeResolver.FindMember(
                enclosingClass, name, _combinedSymbols, workspaceIndex, document.Uri);
            if (inherited != null)
            {
                _readSymbols.Add(inherited.Value.Member);
                return inherited.Value.Member;
            }
        }

        // 3. 已导入的跨文件符号或模块
        if (_importedSymbols.TryGetValue(name, out var importedSymbol))
        {
            return importedSymbol;
        }

        if (_importedModules.ContainsKey(name) || _knownExternalModules.Contains(name))
        {
            return null;
        }

        // 4. 内置函数、内置类型、内置运行时命名空间
        if (_builtInFunctions.Contains(name) ||
            BuiltInTypes.Contains(name) ||
            BuiltInRuntimeNamespaces.Contains(name))
        {
            return null;
        }

        // 5. 与导航/重命名共用的绑定解析（本文件顶层声明、推测候选等）
        if (_bindingResolver != null && _currentIndexedFile != null)
        {
            var binding = _bindingResolver.ResolveAt(_currentIndexedFile, line, col);
            if (binding != null)
            {
                if (binding.IsSpeculative && _reportedSpeculativeNames.Add(name))
                {
                    AddDiagnostic(
                        DiagnosticSeverity.Information,
                        $"未找到显式 import；'{name}' 按同项目唯一同名声明推测（{binding.Symbol.Location.Uri}）。可使用快速修复自动导入以明确绑定。",
                        id.Position,
                        DiagnosticCodes.SpeculativeBinding);
                }

                return binding.Symbol;
            }
        }

        AddDiagnostic(
            DiagnosticSeverity.Error,
            $"未定义的符号 '{name}'",
            id.Position,
            DiagnosticCodes.UndefinedSymbol);

        return null;
    }

    private void CheckUnusedLocalVariables(SymbolScope rootScope)
    {
        foreach (var scope in rootScope.EnumerateAllScopes())
        {
            if (scope.Kind is ScopeKind.Global or ScopeKind.Class)
            {
                continue;
            }

            foreach (var symbol in scope.Symbols.Values)
            {
                if (symbol.Kind != SymbolKind.Variable)
                {
                    continue;
                }

                if (string.IsNullOrEmpty(symbol.Name) || symbol.Name.StartsWith('_'))
                {
                    continue;
                }

                if (!_readSymbols.Contains(symbol))
                {
                    AddDiagnostic(
                        DiagnosticSeverity.Warning,
                        $"未使用的变量 '{symbol.Name}'",
                        new SourcePosition(symbol.Location.Line + 1, symbol.Location.Column));
                }
            }
        }
    }

    private string? InferExpressionType(LangExpression expr, SymbolScope scope)
    {
        // 支持导入模块别名成员调用的返回类型推断（如 lib.createUser()）
        if (expr is Operation { Opera: LangTokenType.Dot, Left: LangId modId } dotOp &&
            _importedModules.TryGetValue(modId.IdName, out var moduleSymbols))
        {
            var memberName = dotOp.Right switch
            {
                LangId id => id.IdName,
                CallExpression call => call.Id.IdName,
                Instance inst => inst.Id.IdName,
                _ => null
            };
            if (memberName != null && moduleSymbols.TryGetValue(memberName, out var exported))
            {
                return exported.Kind == SymbolKind.Function
                    ? TypeResolver.ExtractReturnType(exported.Type)
                    : TypeResolver.NormalizeTypeName(exported.Type);
            }
        }

        return TypeResolver.InferExpressionType(expr, scope, _combinedSymbols, workspaceIndex, document.Uri);
    }

} 
