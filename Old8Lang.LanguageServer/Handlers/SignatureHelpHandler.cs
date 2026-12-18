using OmniSharp.Extensions.LanguageServer.Protocol.Client.Capabilities;
using OmniSharp.Extensions.LanguageServer.Protocol.Document;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.LanguageServer.Services;

namespace Old8Lang.LanguageServer.Handlers;

/// <summary>
/// 签名帮助处理器 - 使用共享调用解析结果提供函数参数提示。
/// </summary>
public class SignatureHelpHandler(DocumentManager documentManager, WorkspaceIndex? workspaceIndex = null)
    : ISignatureHelpHandler
{
    public SignatureHelpRegistrationOptions GetRegistrationOptions(
        SignatureHelpCapability capability,
        ClientCapabilities clientCapabilities)
    {
        return new SignatureHelpRegistrationOptions
        {
            DocumentSelector = TextDocumentSelector.ForLanguage("old8lang"),
            TriggerCharacters = new[] { "(", "," },
            RetriggerCharacters = new[] { "," }
        };
    }

    public Task<SignatureHelp?> Handle(SignatureHelpParams request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var uri = request.TextDocument.Uri.ToString();
        var document = documentManager.GetDocument(uri);

        if (document?.Tokens == null || document.SymbolTable == null)
        {
            return Task.FromResult<SignatureHelp?>(null);
        }

        var effectiveWorkspace = workspaceIndex ?? documentManager.WorkspaceIndex;
        var resolution = CallResolutionService.ResolveAt(document, request.Position, effectiveWorkspace);
        if (resolution == null)
        {
            return Task.FromResult<SignatureHelp?>(null);
        }

        if (resolution.Target != null)
        {
            var signature = BuildSignatureInformation(resolution.Target, resolution.TargetDisplayName);
            return Task.FromResult<SignatureHelp?>(new SignatureHelp
            {
                Signatures = new Container<SignatureInformation>(signature),
                ActiveSignature = 0,
                ActiveParameter = resolution.ActiveParameterIndex
            });
        }

        // 本地同名符号遮蔽了可调用目标时，不按函数名回落到全局函数。
        if (!resolution.ShadowedNonCallable && !resolution.IsMemberCall)
        {
            var globalSignatures = GetGlobalFunctionSignatures(resolution.FunctionName);
            if (globalSignatures.Count > 0)
            {
                return Task.FromResult<SignatureHelp?>(new SignatureHelp
                {
                    Signatures = new Container<SignatureInformation>(globalSignatures),
                    ActiveSignature = 0,
                    ActiveParameter = Math.Max(0, resolution.ActiveArgumentIndex)
                });
            }
        }

        return Task.FromResult<SignatureHelp?>(null);
    }

    private static SignatureInformation BuildSignatureInformation(Models.SymbolInfo functionSymbol, string? displayName = null)
    {
        var parameters = new List<ParameterInformation>();
        var signatureLabel = $"{displayName ?? functionSymbol.Name}(";
        var paramSymbols = functionSymbol.Parameters;

        for (int i = 0; i < paramSymbols.Count; i++)
        {
            var param = paramSymbols[i];
            var paramLabel = !string.IsNullOrEmpty(param.Type)
                ? $"{param.Name}:{param.Type}"
                : param.Name;
            if (param.IsParams)
            {
                paramLabel = "..." + paramLabel;
            }
            if (param.HasDefaultValue)
            {
                paramLabel += " = ...";
            }

            if (i > 0)
            {
                signatureLabel += ", ";
            }

            signatureLabel += paramLabel;
            parameters.Add(new ParameterInformation
            {
                Label = paramLabel,
                Documentation = param.Documentation
            });
        }

        signatureLabel += ")";

        var returnType = ExtractReturnTypeFromSignature(functionSymbol.Type);
        if (!string.IsNullOrEmpty(returnType))
        {
            signatureLabel += $":{returnType}";
        }

        return new SignatureInformation
        {
            Label = signatureLabel,
            Documentation = functionSymbol.Documentation,
            Parameters = new Container<ParameterInformation>(parameters)
        };
    }

    private static string? ExtractReturnTypeFromSignature(string? signature)
    {
        if (string.IsNullOrEmpty(signature))
            return null;

        var arrowIndex = signature.IndexOf(" -> ", StringComparison.Ordinal);
        if (arrowIndex >= 0) return signature[(arrowIndex + 4)..].Trim();

        var rightParen = signature.LastIndexOf(')');
        if (rightParen >= 0 && rightParen + 1 < signature.Length && signature[rightParen + 1] == ':')
        {
            return signature[(rightParen + 2)..].Trim();
        }

        return null;
    }

    private List<SignatureInformation> GetGlobalFunctionSignatures(string functionName)
    {
        GlobalFunctionInitializer.EnsureInitialized();
        var signatures = new List<SignatureInformation>();
        var overloadGroup = GlobalFunctionRegistry.Instance.GetOverloadGroup(functionName);
        if (overloadGroup == null)
            return signatures;

        foreach (var info in overloadGroup.GetAllSignatures())
        {
            var parameters = info.Parameters.Select(p => new ParameterInformation
            {
                Label = p.Label,
                Documentation = p.Documentation
            }).ToList();

            signatures.Add(new SignatureInformation
            {
                Label = info.Signature,
                Documentation = info.Documentation,
                Parameters = new Container<ParameterInformation>(parameters)
            });
        }

        return signatures;
    }
}
