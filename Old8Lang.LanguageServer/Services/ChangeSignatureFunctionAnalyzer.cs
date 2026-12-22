using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>函数签名影响分析辅助：收集目标函数的声明、直接调用、不确定候选与不可写位置。</summary>
internal static class ChangeSignatureFunctionAnalyzer
{
    internal static SignatureFunctionAnalysis AnalyzeFunction(
        SymbolInfo targetFunction,
        IndexedFile targetFile,
        BindingResolver resolver,
        IndexedFile currentFile,
        WorkspaceIndex? workspaceIndex)
    {
        _ = currentFile;
        var declarations = new List<SignatureLocation>();
        var directCalls = new List<SignatureLocation>();
        var uncertain = new List<SignatureLocation>();
        var unwritable = new List<SignatureLocation>();
        var seenEntries = new HashSet<string>(StringComparer.Ordinal);

        void AddEntry(
            List<SignatureLocation> list,
            string uri,
            SourceLocation location,
            string kind,
            string? reason,
            string? snippet,
            int tokenIndex,
            string? name = null,
            string? callTarget = null)
        {
            var key = $"{kind}|{uri}|{location.Line}:{location.Column}";
            if (!seenEntries.Add(key))
            {
                return;
            }

            list.Add(new SignatureLocation(uri, location, kind, reason, snippet, tokenIndex, name, callTarget));
        }

        var targetIdentity = BindingResult.BuildIdentity(targetFunction);
        var targetFileUri = targetFile.Uri;
        var targetName = targetFunction.Name;
        var targetTokens = targetFile.Tokens;
        var functionTokenIndex = ChangeSignatureScopeHelpers.FindTokenIndexByStart(targetTokens, targetFunction.Location.Line, targetFunction.Location.Column);
        var hasPublicModifier = functionTokenIndex >= 0 && ChangeSignatureTokenHelpers.HasPublicModifier(targetTokens, functionTokenIndex);
        var functionScopeRange = ChangeSignatureScopeHelpers.FindFunctionScopeRange(targetFile, targetFunction);
        var hasFunctionScope = functionScopeRange != null;

        // 目标声明。
        var declarationLocation = ChangeSignatureScopeHelpers.CloneLocation(targetFunction.Location);
        AddEntry(
            declarations,
            targetFileUri,
            declarationLocation,
            "declaration",
            null,
            ChangeSignatureScopeHelpers.BuildSnippet(targetFile, targetFunction.Location),
            functionTokenIndex,
            targetName);

        // 索引完整度：配置了根目录时要求完整；未配置根目录时仅已打开文档参与索引。
        var isIndexComplete = true;
        string? indexIncompleteReason = null;
        if (workspaceIndex != null && workspaceIndex.Roots.Count > 0)
        {
            isIndexComplete = workspaceIndex.TryGetIndexCompleteness(out indexIncompleteReason);
        }
        else
        {
            var broken = resolver.Files.FirstOrDefault(file => file.HasError);
            if (broken != null)
            {
                isIndexComplete = false;
                indexIncompleteReason = $"索引中的文件无法完整解析：{broken.Uri}。";
            }
            else if (targetFile.HasError || targetFile.RootScope == null)
            {
                isIndexComplete = false;
                indexIncompleteReason = $"目标文件 '{targetFile.Uri}' 无法完整解析或缺少作用域信息。";
            }
        }

        var isMethod = targetFunction.Kind == SymbolKind.Method;
        var isTopLevel = targetFunction.DeclaringScope == null || targetFunction.DeclaringScope.Kind == ScopeKind.Global;
        var crossFileConsumers = false;
        var isEscaped = false;
        var aliasNames = new HashSet<string>(StringComparer.Ordinal);
        var aliasLocations = new List<(string Uri, int Line, int Column, string Alias, string TokenValue, SourceLocation AssignmentLocation)>();
        var unresolvedSameNameCalls = new List<(string Uri, LangToken Token, int TokenIndex, string FileName)>();

        if (hasPublicModifier)
        {
            AddEntry(
                unwritable,
                targetFileUri,
                declarationLocation,
                "unwritable",
                $"函数 '{targetName}' 使用了 public 修饰符，外部可见，超出受限改写子集。",
                ChangeSignatureScopeHelpers.BuildSnippet(targetFile, targetFunction.Location),
                functionTokenIndex,
                targetName);
        }

        if (isMethod)
        {
            AddEntry(
                unwritable,
                targetFileUri,
                declarationLocation,
                "unwritable",
                $"目标 '{targetName}' 是类/接口方法，可能受继承与动态分派影响，首版只读。",
                ChangeSignatureScopeHelpers.BuildSnippet(targetFile, targetFunction.Location),
                functionTokenIndex,
                targetName);
        }
        else if (!isTopLevel)
        {
            AddEntry(
                unwritable,
                targetFileUri,
                declarationLocation,
                "unwritable",
                $"目标 '{targetName}' 不是顶层函数，作用域外部不可见/不可改写。",
                ChangeSignatureScopeHelpers.BuildSnippet(targetFile, targetFunction.Location),
                functionTokenIndex,
                targetName);
        }

        // 第一遍：按绑定身份扫描全部已索引文件中的函数名出现。
        foreach (var file in resolver.Files)
        {
            var tokens = file.Tokens;
            for (var i = 0; i < tokens.Count; i++)
            {
                var token = tokens[i];
                if (token.Type != LangTokenType.Identifier ||
                    !string.Equals(token.Value, targetName, StringComparison.Ordinal))
                {
                    continue;
                }

                var lspLine = Math.Max(0, token.Line - 1);
                var column = token.Column;
                var isDeclarationToken = string.Equals(file.Uri, targetFileUri, StringComparison.Ordinal) &&
                                         functionTokenIndex >= 0 &&
                                         lspLine == targetFunction.Location.Line &&
                                         column == targetFunction.Location.Column;
                if (isDeclarationToken)
                {
                    continue;
                }

                var binding = resolver.ResolveToken(file, i);
                var isInTargetFile = string.Equals(file.Uri, targetFileUri, StringComparison.Ordinal);
                var previous = i > 0 ? tokens[i - 1] : (LangToken?)null;
                var next = i + 1 < tokens.Count ? tokens[i + 1] : (LangToken?)null;
                var isMemberAccess = previous is { Type: LangTokenType.Dot or LangTokenType.QuestionDot };
                var isKey = ChangeSignatureTokenHelpers.IsNamedArgumentOrDictKey(tokens, i);
                var isCallCallee = next is { Type: LangTokenType.LeftParen };
                var location = ChangeSignatureScopeHelpers.TokenLocation(file.Uri, token);

                if (binding != null && string.Equals(binding.ReferenceIdentity, targetIdentity, StringComparison.Ordinal))
                {
                    if (!isInTargetFile)
                    {
                        crossFileConsumers = true;
                    }

                    if (binding.IsSpeculative)
                    {
                        var reason = binding.Reason ?? "绑定为推测结果，无法确认是否存在动态调用。";
                        AddEntry(
                            uncertain,
                            file.Uri,
                            location,
                            "uncertain",
                            reason,
                            ChangeSignatureScopeHelpers.BuildSnippet(file, location),
                            i,
                            targetName,
                            targetName);
                        continue;
                    }

                    if (isCallCallee)
                    {
                        AddEntry(
                            directCalls,
                            file.Uri,
                            location,
                            "directCall",
                            null,
                            ChangeSignatureScopeHelpers.BuildSnippet(file, location),
                            i,
                            targetName,
                            targetName);

                        if (!isInTargetFile)
                        {
                            AddEntry(
                                unwritable,
                                targetFileUri,
                                declarationLocation,
                                "unwritable",
                                $"函数 '{targetName}' 在其他文件存在调用/消费者，已对外可见，超出受限非导出单文件子集。",
                                ChangeSignatureScopeHelpers.BuildSnippet(targetFile, targetFunction.Location),
                                functionTokenIndex,
                                targetName);
                        }

                        continue;
                    }

                    // 函数名被当作值使用：赋值、传参、返回、容器元素等。
                    isEscaped = true;
                    AddEntry(
                        uncertain,
                        file.Uri,
                        location,
                        "uncertain",
                        $"函数 '{targetName}' 被作为值使用（赋值/传参/返回等），无法穷举后续动态调用点。",
                        ChangeSignatureScopeHelpers.BuildSnippet(file, location),
                        i,
                        targetName);

                    if (previous is { Type: LangTokenType.Assignment })
                    {
                        var alias = ChangeSignatureTokenHelpers.TryFindAssignmentTargetName(tokens, i - 1);
                        if (alias != null)
                        {
                            aliasNames.Add(alias.Value.Name);
                            aliasLocations.Add((file.Uri, token.Line - 1, token.Column, alias.Value.Name, targetName, ChangeSignatureScopeHelpers.TokenLocation(file.Uri, token)));
                        }
                    }

                    continue;
                }

                if (binding != null)
                {
                    // 已证明绑定到其他符号（局部遮蔽、其他同名函数等），不构成目标引用。
                    continue;
                }

                if (isKey)
                {
                    continue;
                }

                if (isMemberAccess)
                {
                    if (isCallCallee)
                    {
                        AddEntry(
                            uncertain,
                            file.Uri,
                            location,
                            "uncertain",
                            $"成员调用 '.{targetName}()' 的接收者类型无法解析，存在动态分派到同名目标的可能。",
                            ChangeSignatureScopeHelpers.BuildSnippet(file, location),
                            i,
                            targetName,
                            targetName);
                    }

                    continue;
                }

                if (isCallCallee)
                {
                    unresolvedSameNameCalls.Add((file.Uri, token, i, file.FilePath ?? file.Uri));
                    AddEntry(
                        uncertain,
                        file.Uri,
                        location,
                        "uncertain",
                        $"调用 '{targetName}(...)' 的绑定无法解析（可能是动态分派），无法确认是否指向目标函数。",
                        ChangeSignatureScopeHelpers.BuildSnippet(file, location),
                        i,
                        targetName,
                        targetName);
                }
                else
                {
                    AddEntry(
                        uncertain,
                        file.Uri,
                        location,
                        "uncertain",
                        $"存在无法解析的同名标识符 '{targetName}'，无法确认是否为函数值逃逸或动态引用。",
                        ChangeSignatureScopeHelpers.BuildSnippet(file, location),
                        i,
                        targetName);
                }
            }
        }

        // 通过从目标函数赋值得到的变量/别名调用：动态候选。
        if (aliasNames.Count > 0)
        {
            foreach (var file in resolver.Files)
            {
                var tokens = file.Tokens;
                for (var i = 0; i < tokens.Count; i++)
                {
                    var token = tokens[i];
                    if (token.Type != LangTokenType.Identifier ||
                        !aliasNames.Contains(token.Value))
                    {
                        continue;
                    }

                    if (i + 1 >= tokens.Count || tokens[i + 1].Type != LangTokenType.LeftParen)
                    {
                        continue;
                    }

                    if (i > 0 && tokens[i - 1].Type == LangTokenType.Func)
                    {
                        continue;
                    }

                    var binding = resolver.ResolveToken(file, i);
                    if (binding != null &&
                        string.Equals(binding.ReferenceIdentity, targetIdentity, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var location = ChangeSignatureScopeHelpers.TokenLocation(file.Uri, token);
                    AddEntry(
                        uncertain,
                        file.Uri,
                        location,
                        "uncertain",
                        $"调用点通过持有函数 '{targetName}' 值的变量/别名 '{token.Value}' 间接调用，无法静态确认目标。",
                        ChangeSignatureScopeHelpers.BuildSnippet(file, location),
                        i,
                        token.Value,
                        targetName);
                }
            }
        }

        // 存在未解析的同名调用且目标函数名已逃逸/未解析时，确保动态候选列表包含每个调用位置（去重已处理）。
        foreach (var unresolved in unresolvedSameNameCalls)
        {
            _ = unresolved;
        }

        return new SignatureFunctionAnalysis(
            targetFunction,
            targetFileUri,
            true,
            false,
            isIndexComplete,
            indexIncompleteReason,
            declarations,
            directCalls,
            uncertain,
            unwritable,
            hasPublicModifier,
            isEscaped,
            crossFileConsumers,
            null,
            hasFunctionScope);
    }
}
