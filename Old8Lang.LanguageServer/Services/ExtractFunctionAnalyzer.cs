using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;
using OmniSharp.Extensions.LanguageServer.Protocol;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

public sealed record ExtractFunctionResult(
    bool IsAllowed,
    string? Reason = null,
    string? FunctionName = null,
    WorkspaceEdit? Edit = null)
{
    public static ExtractFunctionResult Denied(string reason) => new(false, reason);
}

/// <summary>
/// 提取函数的安全门禁：只放行整行完整语句、不读写外部局部、不逃逸控制流且无名称冲突的选区。
/// </summary>
public static class ExtractFunctionAnalyzer
{
    private static readonly HashSet<LangTokenType> ControlFlowEscapeTokens =
    [
        LangTokenType.Return,
        LangTokenType.Break,
        LangTokenType.Continue,
        LangTokenType.Yield,
        LangTokenType.Await,
        LangTokenType.Defer,
        LangTokenType.Throw
    ];

    private static readonly HashSet<LangTokenType> ContextDependentTokens =
    [
        LangTokenType.Func,
        LangTokenType.Async,
        LangTokenType.Class,
        LangTokenType.Interface,
        LangTokenType.Mixin,
        LangTokenType.Enum,
        LangTokenType.Extension,
        LangTokenType.Implements,
        LangTokenType.Import,
        LangTokenType.From,
        LangTokenType.Extern,
        LangTokenType.This,
        LangTokenType.Super,
        LangTokenType.At,
        LangTokenType.Using
    ];

    private static readonly HashSet<LangTokenType> MetadataTokens =
    [
        LangTokenType.DocComment,
        LangTokenType.FileHeaderDirective,
        LangTokenType.PreprocessorDefine,
        LangTokenType.PreprocessorUndef,
        LangTokenType.PreprocessorIf,
        LangTokenType.PreprocessorElif,
        LangTokenType.PreprocessorElse,
        LangTokenType.PreprocessorEndif
    ];

    private static readonly HashSet<string> BuiltInTypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "any", "var", "void", "object", "int", "long", "short", "byte", "sbyte",
        "uint", "ulong", "ushort", "float", "double", "decimal", "bool", "char",
        "string", "number", "list", "array", "dict", "map", "set", "tuple",
        "dynamic", "function", "task", "exception"
    };

    public static ExtractFunctionResult Analyze(
        DocumentParseResult document,
        OmniSharp.Extensions.LanguageServer.Protocol.Models.Range range,
        WorkspaceIndex? workspaceIndex)
    {
        if (document.Ast == null || document.RootScope == null ||
            document.SymbolTable == null || document.Tokens == null)
        {
            return ExtractFunctionResult.Denied("文档存在解析错误，无法证明提取安全。");
        }

        var text = document.Text;
        var rawLines = text.Split('\n');
        var lines = new string[rawLines.Length];
        for (var i = 0; i < rawLines.Length; i++)
        {
            lines[i] = rawLines[i].EndsWith('\r') ? rawLines[i][..^1] : rawLines[i];
        }

        var startLine = range.Start.Line;
        var endLine = range.End.Line;
        var startChar = range.Start.Character;
        var endChar = range.End.Character;

        if (startLine < 0 || endLine < 0 || startLine >= lines.Length || endLine >= lines.Length ||
            startLine > endLine || (startLine == endLine && startChar >= endChar))
        {
            return ExtractFunctionResult.Denied("选区范围无效，无法提取。");
        }

        if (startChar != 0)
        {
            return ExtractFunctionResult.Denied("只能从行首选择完整语句，不能提取半行或语句片段。");
        }

        if (endChar < 0 || endChar > lines[endLine].Length)
        {
            return ExtractFunctionResult.Denied("选区列号越界，无法提取。");
        }

        if (endLine > startLine && endChar == 0)
        {
            // 选区结束在下一行行首：完整包含 startLine..endLine-1
        }
        else if (IsInsideSurrogatePair(lines[endLine], endChar))
        {
            return ExtractFunctionResult.Denied("选区边界切断了代理对字符，无法安全提取。");
        }
        else
        {
            var remainder = lines[endLine][endChar..];
            if (!string.IsNullOrWhiteSpace(remainder))
            {
                return ExtractFunctionResult.Denied("选区未包含完整行内容（可能截断了语句或注释），无法完整保留注释并保证语句完整。");
            }
        }

        var endExclusiveLine = endLine > startLine && endChar == 0
            ? endLine
            : endLine + 1;

        if (endExclusiveLine <= startLine || endExclusiveLine > lines.Length)
        {
            return ExtractFunctionResult.Denied("选区为空，无法提取。");
        }

        var selectedLines = lines[startLine..endExclusiveLine];
        var selectedText = string.Join("\n", selectedLines);
        if (string.IsNullOrWhiteSpace(selectedText))
        {
            return ExtractFunctionResult.Denied("选区不包含可提取的语句。");
        }

        bool LineInSelection(int zeroBasedLine) =>
            zeroBasedLine >= startLine && zeroBasedLine < endExclusiveLine;

        var selectedDocTokens = document.Tokens
            .Where(token => LineInSelection(token.Line - 1))
            .ToList();

        foreach (var token in selectedDocTokens)
        {
            if (MetadataTokens.Contains(token.Type))
            {
                return ExtractFunctionResult.Denied("选区包含文档注释、文件头或预处理指令，无法随选区完整保留。");
            }

            if (token.Type == LangTokenType.RawDslBlock)
            {
                return ExtractFunctionResult.Denied("选区包含原始 DSL 块，无法安全提取。");
            }

            if (ControlFlowEscapeTokens.Contains(token.Type))
            {
                return ExtractFunctionResult.Denied($"选区包含可能逃逸当前作用域的控制流语句（{token.Type}），无法安全提取。");
            }

            if (ContextDependentTokens.Contains(token.Type))
            {
                return ExtractFunctionResult.Denied($"选区依赖当前上下文（{token.Type}），提取为顶层函数后语义无法保持。");
            }
        }

        List<LangToken> selectedTokens;
        AST.Statement.BlockStatement selectedAst;
        try
        {
            selectedTokens = StaticSemanticFrontend.Tokenize(selectedText).Tokens;
            if (!selectedTokens.Any(token => token.Type is not (LangTokenType.EndOfFile or LangTokenType.DocComment)))
            {
                return ExtractFunctionResult.Denied("选区不包含可提取的语句。");
            }

            selectedAst = StaticSemanticFrontend.ParseOrThrow(selectedTokens, [], selectedText, document.Uri, null).Ast!;
        }
        catch (Exception caughtException) when (caughtException is Error.Old8Exception or InvalidOperationException or ArgumentException)
        {
            return ExtractFunctionResult.Denied("选区不是完整语句，无法独立解析（可能包含半条语句或被截断的注释/字符串）。");
        }

        // 验证选区能作为函数体语句解析（顶层声明、return 等会被这里或上面的上下文检查拦截）。
        var probeText = $"func __old8_extract_probe():void {{\n{selectedText}\n}}";
        try
        {
            var probeTokens = StaticSemanticFrontend.Tokenize(probeText).Tokens;
            _ = StaticSemanticFrontend.ParseOrThrow(probeTokens, [], probeText, document.Uri, null);
        }
        catch (Exception caughtException) when (caughtException is Error.Old8Exception or InvalidOperationException or ArgumentException)
        {
            return ExtractFunctionResult.Denied("选区无法作为函数体语句解析（可能依赖当前作用域上下文），无法安全提取。");
        }

        var selectedBuilder = new SymbolTableBuilder(document.Uri, selectedTokens);
        var selectedRoot = selectedBuilder.BuildWithScope(selectedAst);
        var selectedDeclNames = new HashSet<string>(StringComparer.Ordinal);
        var selectedDeclPositions = new HashSet<(int Line, int Column)>();
        foreach (var scope in selectedRoot.EnumerateAllScopes())
        {
            foreach (var declaration in scope.AllDeclarations.Concat(scope.Symbols.Values))
            {
                selectedDeclNames.Add(declaration.Name);
                if (declaration.Location.Uri == document.Uri &&
                    declaration.Location.Line >= 0 &&
                    declaration.Location.Line < selectedLines.Length)
                {
                    selectedDeclPositions.Add((
                        declaration.Location.Line + startLine,
                        declaration.Location.Column));
                }
            }
        }

        bool LocationInsideSelection(SourceLocation? location) =>
            location != null &&
            location.Uri == document.Uri &&
            LineInSelection(location.Line);

        var documentSymbols = new List<SymbolInfo>();
        foreach (var scope in document.RootScope.EnumerateAllScopes())
        {
            documentSymbols.AddRange(scope.AllDeclarations);
            documentSymbols.AddRange(scope.Symbols.Values);
        }

        // 名称冲突：选区内部声明的新名称不能与选区外已有符号重名，否则提取后会产生遮蔽或改绑。
        foreach (var name in selectedDeclNames)
        {
            var conflict = documentSymbols.FirstOrDefault(symbol =>
                symbol.Name == name &&
                !LocationInsideSelection(symbol.Location));
            if (conflict != null)
            {
                return ExtractFunctionResult.Denied($"名称冲突：选区内声明的 '{name}' 与选区外已有符号冲突，无法证明提取安全。");
            }
        }

        // 选区内标识符：只允许引用选区内声明，或调用/引用顶层函数、类、模块等稳定符号。
        for (var i = 0; i < document.Tokens.Count; i++)
        {
            var token = document.Tokens[i];
            var tokenLine = token.Line - 1;
            if (!LineInSelection(tokenLine) || token.Type != LangTokenType.Identifier)
            {
                continue;
            }

            if (selectedDeclPositions.Contains((tokenLine, token.Column)))
            {
                continue;
            }

            if (IsMemberAccess(document.Tokens, i) || IsNamedArgumentKey(document.Tokens, i))
            {
                continue;
            }

            var symbol = SymbolFinder.FindSymbolAtPosition(document, tokenLine, token.Column, workspaceIndex);
            if (symbol == null)
            {
                if (IsCallCallee(document.Tokens, i) ||
                    BuiltInTypeNames.Contains(token.Value))
                {
                    continue;
                }

                return ExtractFunctionResult.Denied($"无法解析的标识符 '{token.Value}'，无法证明提取后绑定不变。");
            }

            if (LocationInsideSelection(symbol.Location))
            {
                continue;
            }

            if (symbol.Kind is SymbolKind.Class or SymbolKind.Enum or SymbolKind.Interface or SymbolKind.Module)
            {
                if (!symbol.IsTopLevel)
                {
                    return ExtractFunctionResult.Denied(
                        $"选区内引用了嵌套作用域符号 '{token.Value}'，提取到顶层后会改变可见性。");
                }

                continue;
            }

            if (symbol.Kind == SymbolKind.Function)
            {
                if (!symbol.IsTopLevel)
                {
                    return ExtractFunctionResult.Denied(
                        $"选区内引用了局部函数 '{token.Value}'，提取到顶层后会改变作用域。");
                }

                continue;
            }

            if (symbol.Kind == SymbolKind.Variable && symbol.Type == "module")
            {
                continue;
            }

            var isWrite = IsWriteTarget(document.Tokens, i);
            return ExtractFunctionResult.Denied(
                $"选区内{(isWrite ? "写入" : "读取")}了外部局部变量/成员 '{token.Value}'，提取后会改变绑定或产生副作用。");
        }

        // 选区外若仍引用选区内声明的名称，提取到函数后作用域会改变，必须拒绝。
        for (var i = 0; i < document.Tokens.Count; i++)
        {
            var token = document.Tokens[i];
            var tokenLine = token.Line - 1;
            if (LineInSelection(tokenLine) ||
                token.Type != LangTokenType.Identifier ||
                !selectedDeclNames.Contains(token.Value))
            {
                continue;
            }

            if (IsMemberAccess(document.Tokens, i))
            {
                continue;
            }

            var symbol = SymbolFinder.FindSymbolAtPosition(document, tokenLine, token.Column, workspaceIndex);
            if (symbol == null || LocationInsideSelection(symbol.Location))
            {
                return ExtractFunctionResult.Denied(
                    $"选区内声明的 '{token.Value}' 在选区外仍被使用，提取为函数后会改变作用域。");
            }
        }

        // 选区本身不能声明函数/类等顶层名称（已在上下文检查拦截），再检查生成函数名冲突。
        var usedNames = new HashSet<string>(documentSymbols.Select(symbol => symbol.Name), StringComparer.Ordinal);
        if (workspaceIndex != null)
        {
            foreach (var file in workspaceIndex.GetFiles())
            {
                foreach (var symbolName in file.Symbols.Keys)
                {
                    usedNames.Add(symbolName);
                }
            }
        }

        var functionName = "extractedFunction";
        for (var suffix = 2; usedNames.Contains(functionName); suffix++)
        {
            functionName = $"extractedFunction{suffix}";
        }

        var eol = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var body = string.Join(eol, selectedLines.Select(line => line.Length == 0 ? "" : "\t" + line));
        var functionText = $"func {functionName}():void {{{eol}{body}{eol}}}{eol}";

        var separator = text.Length == 0
            ? ""
            : text.EndsWith('\n') || text.EndsWith('\r')
                ? eol
                : eol + eol;
        var insertText = separator + functionText;

        var lastIncludedLine = endExclusiveLine - 1;
        var indentLength = 0;
        while (indentLength < lines[startLine].Length &&
               (lines[startLine][indentLength] == ' ' || lines[startLine][indentLength] == '\t'))
        {
            indentLength++;
        }

        var callIndent = lines[startLine][..indentLength];
        var replaceRange = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(
            new Position(startLine, 0),
            new Position(lastIncludedLine, lines[lastIncludedLine].Length));
        var insertPosition = GetEndPosition(text);
        var insertRange = new OmniSharp.Extensions.LanguageServer.Protocol.Models.Range(insertPosition, insertPosition);

        var edits = new List<TextEdit>
        {
            new()
            {
                Range = replaceRange,
                NewText = $"{callIndent}{functionName}()"
            },
            new()
            {
                Range = insertRange,
                NewText = insertText
            }
        };
        edits = [.. edits
            .OrderBy(edit => edit.Range.Start.Line)
            .ThenBy(edit => edit.Range.Start.Character)];

        var documentUri = DocumentUri.From(document.Uri);
        var edit = new WorkspaceEdit
        {
            Changes = new Dictionary<DocumentUri, IEnumerable<TextEdit>>
            {
                [documentUri] = edits
            },
            DocumentChanges = new Container<WorkspaceEditDocumentChange>(
                new WorkspaceEditDocumentChange(new TextDocumentEdit
                {
                    TextDocument = new OptionalVersionedTextDocumentIdentifier
                    {
                        Uri = documentUri,
                        Version = document.DocumentVersion
                    },
                    Edits = new TextEditContainer(edits)
                }))
        };

        return new ExtractFunctionResult(true, null, functionName, edit);
    }

    private static bool IsInsideSurrogatePair(string line, int position)
    {
        if (position <= 0 || position >= line.Length)
        {
            return false;
        }

        return char.IsLowSurrogate(line[position]) && char.IsHighSurrogate(line[position - 1]);
    }

    private static bool IsMemberAccess(List<LangToken> tokens, int index)
        => index > 0 && tokens[index - 1].Type is LangTokenType.Dot or LangTokenType.QuestionDot;

    private static bool IsNamedArgumentKey(List<LangToken> tokens, int index)
    {
        if (index + 1 >= tokens.Count || tokens[index + 1].Type != LangTokenType.Colon || index == 0)
        {
            return false;
        }

        return tokens[index - 1].Type is LangTokenType.LeftParen or LangTokenType.LeftBrace or LangTokenType.Comma;
    }

    private static bool IsCallCallee(List<LangToken> tokens, int index)
        => index + 1 < tokens.Count && tokens[index + 1].Type == LangTokenType.LeftParen;

    private static bool IsWriteTarget(List<LangToken> tokens, int index)
    {
        if (index + 1 >= tokens.Count)
        {
            return false;
        }

        return tokens[index + 1].Type is LangTokenType.Assignment or LangTokenType.PlusPlus or LangTokenType.MinusMinus;
    }

    private static Position GetEndPosition(string text)
    {
        if (text.Length == 0)
        {
            return new Position(0, 0);
        }

        var line = 0;
        var lineStart = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }

                line++;
                lineStart = i + 1;
            }
            else if (text[i] == '\n')
            {
                line++;
                lineStart = i + 1;
            }
        }

        return new Position(line, text.Length - lineStart);
    }
}
