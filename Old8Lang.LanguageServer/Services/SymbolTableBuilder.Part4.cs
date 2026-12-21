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

public partial class SymbolTableBuilder
{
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
