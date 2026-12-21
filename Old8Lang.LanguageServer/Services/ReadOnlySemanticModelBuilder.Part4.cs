using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;
using Old8Lang.TypeSystem;
using OmniSharp.Extensions.LanguageServer.Protocol.Models;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>Partial implementation split from ReadOnlySemanticModelBuilder.</summary>
public static partial class ReadOnlySemanticModelBuilder
{
private sealed partial class SidecarState
{

        private SidecarResolution? ResolveModuleAliasMember(int tokenIndex)
        {
            if (tokenIndex < 2 ||
                _tokens[tokenIndex - 1].Type is not (LangTokenType.Dot or LangTokenType.QuestionDot))
            {
                return null;
            }

            var receiverIndex = tokenIndex - 2;
            var receiverToken = _tokens[receiverIndex];
            if (receiverToken.Type != LangTokenType.Identifier)
            {
                return null;
            }

            var receiver = ResolveToken(receiverIndex);
            if (receiver.Source != SemanticBindingSource.ModuleAlias)
            {
                return null;
            }

            var import = receiver.Import ?? file.Imports.LastOrDefault(candidate =>
                !string.IsNullOrEmpty(candidate.ModuleAlias) &&
                string.Equals(candidate.ModuleAlias, receiverToken.Value, StringComparison.Ordinal));
            if (import == null)
            {
                return null;
            }

            var target = resolver.ResolveImport(file, import);
            if (target.TargetFile == null ||
                !target.TargetFile.Symbols.TryGetValue(_tokens[tokenIndex].Value, out var export) ||
                export == null)
            {
                return null;
            }

            return Bound(
                export,
                SemanticBindingSource.ModuleAliasMember,
                import: import,
                reason: $"模块 '{import.ModuleName}' 的导出。");
        }

        private SidecarResolution? ResolveImportedMember(int tokenIndex)
        {
            if (tokenIndex < 2 ||
                _tokens[tokenIndex - 1].Type is not (LangTokenType.Dot or LangTokenType.QuestionDot))
            {
                return null;
            }

            var receiverIndex = tokenIndex - 2;
            if (_tokens[receiverIndex].Type != LangTokenType.Identifier)
            {
                return null;
            }

            var receiver = ResolveToken(receiverIndex);
            if (receiver.Symbol == null || !TypeResolver.IsTypeDeclaration(receiver.Symbol))
            {
                return null;
            }

            var found = TypeResolver.FindMember(
                receiver.Symbol,
                _tokens[tokenIndex].Value,
                file.Symbols,
                workspaceIndex,
                file.Uri);
            if (found == null)
            {
                return null;
            }

            return Bound(found.Value.Member, SemanticBindingSource.Member);
        }

        private SidecarResolution Bound(
            SymbolInfo symbol,
            SemanticBindingSource source,
            ModuleImportInfo? import = null,
            string? referenceIdentity = null,
            bool isSpeculative = false,
            string? reason = null,
            SemanticUnknownReason unknownReason = SemanticUnknownReason.None,
            string? diagnosticCode = null)
        {
            var identity = BindingResult.BuildIdentity(symbol);
            return new SidecarResolution
            {
                Symbol = symbol,
                Source = source,
                SymbolIdentity = identity,
                ReferenceIdentity = referenceIdentity ?? identity,
                IsSpeculative = isSpeculative,
                Import = import,
                Reason = reason,
                UnknownReason = unknownReason,
                DiagnosticCode = diagnosticCode
            };
        }

        private static SidecarResolution NonReference()
        {
            return new SidecarResolution
            {
                Source = SemanticBindingSource.None,
                IsNonReference = true
            };
        }

        private static SidecarResolution Unresolved(
            SemanticUnknownReason reason,
            string message,
            string? diagnosticCode)
        {
            return new SidecarResolution
            {
                Source = SemanticBindingSource.None,
                Reason = message,
                UnknownReason = reason,
                DiagnosticCode = diagnosticCode
            };
        }

        private SymbolInfo? ResolveCallTarget(SymbolInfo symbol, SemanticBindingSource source)
        {
            var isMember = source is SemanticBindingSource.Member or SemanticBindingSource.ModuleAliasMember;
            if (isMember)
            {
                return symbol.Kind is SymbolKind.Function or SymbolKind.Method ? symbol : null;
            }

            return symbol.Kind is SymbolKind.Function or SymbolKind.Method or SymbolKind.Class
                ? symbol
                : null;
        }

        private bool IsCallToken(int tokenIndex)
        {
            if (tokenIndex + 1 >= _tokens.Count ||
                _tokens[tokenIndex + 1].Type != LangTokenType.LeftParen)
            {
                return false;
            }

            if (CallResolutionService.IsDeclarationParen(_tokens, tokenIndex))
            {
                return false;
            }

            var token = _tokens[tokenIndex];
            return !IsDeclarationAt(file, token.Value, Math.Max(0, token.Line - 1), token.Column);
        }

        private IReadOnlyList<CallArgumentInfo> GetCallArguments(int tokenIndex)
        {
            var openIndex = tokenIndex + 1;
            var closeIndex = CallResolutionService.FindMatchingParen(_tokens, openIndex);
            return CallResolutionService.SplitArguments(_tokens, openIndex, closeIndex);
        }

        private SemanticCallCandidate BuildSymbolCandidate(
            SymbolInfo symbol,
            bool isMember,
            IReadOnlyList<CallArgumentInfo> arguments,
            SemanticCandidateStatus semanticCandidateStatus,
            SemanticUnknownReason unknownReason,
            string reason)
        {
            var parameters = symbol.Parameters;
            var (mapping, uncertain) = CallResolutionService.MapArguments(arguments, parameters);
            var finalReason = uncertain
                ? string.IsNullOrEmpty(reason)
                    ? "实参到形参映射不确定"
                    : $"{reason}；实参到形参映射不确定"
                : reason;
            return new SemanticCallCandidate(
                symbol.Name,
                BindingResult.BuildIdentity(symbol),
                ToSpan(symbol.Location, symbol.Name.Length),
                symbol.Kind.ToString(),
                GetReturnTypeName(symbol),
                parameters.Count,
                parameters.Count(parameter => !parameter.HasDefaultValue && !parameter.IsParams),
                isMember,
                semanticCandidateStatus,
                unknownReason,
                finalReason,
                mapping);
        }

        private SemanticCallCandidate BuildClassCandidate(
            SymbolInfo classSymbol,
            IReadOnlyList<CallArgumentInfo> arguments)
        {
            var init = TypeResolver.FindMember(
                classSymbol,
                "init",
                file.Symbols,
                workspaceIndex,
                file.Uri);
            var parameters = init?.Member.Parameters ?? [];
            var (mapping, uncertain) = CallResolutionService.MapArguments(arguments, parameters);
            var reason = init == null ? "类构造调用（默认空构造）" : "类构造调用（init 签名）";
            if (uncertain)
            {
                reason += "；实参到形参映射不确定";
            }

            return new SemanticCallCandidate(
                classSymbol.Name,
                BindingResult.BuildIdentity(classSymbol),
                ToSpan(classSymbol.Location, classSymbol.Name.Length),
                "Class",
                classSymbol.Name,
                parameters.Count,
                parameters.Count(parameter => !parameter.HasDefaultValue && !parameter.IsParams),
                false,
                SemanticCandidateStatus.Selected,
                SemanticUnknownReason.None,
                reason,
                mapping);
        }

        private void AddSameProjectRejectedCandidates(
            List<SemanticCallCandidate> candidates,
            string name,
            string? selectedReferenceIdentity,
            bool isMemberCall,
            IReadOnlyList<CallArgumentInfo> arguments)
        {
            if (isMemberCall)
            {
                return;
            }

            var exports = resolver.GetExportCandidates(file, name);
            foreach (var entries in exports.Values)
            {
                foreach (var (_, symbol) in entries)
                {
                    if (symbol == null)
                    {
                        continue;
                    }

                    var identity = BindingResult.BuildIdentity(symbol);
                    if (selectedReferenceIdentity != null &&
                        string.Equals(identity, selectedReferenceIdentity, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (candidates.Any(candidate =>
                            string.Equals(candidate.Identity, identity, StringComparison.Ordinal) &&
                            candidate.Status != SemanticCandidateStatus.Rejected))
                    {
                        continue;
                    }

                    candidates.Add(BuildSymbolCandidate(
                        symbol,
                        false,
                        arguments,
                        SemanticCandidateStatus.Rejected,
                        SemanticUnknownReason.None,
                        "同项目同名声明，但当前文件未显式 import 或被当前绑定遮蔽"));
                }
            }
        }

        private SemanticTypeEvidence BuildTypeEvidence(
            SymbolInfo symbol,
            SemanticBindingSource source,
            SemanticTypeInferenceSnapshot inferenceSnapshot)
        {
            var declaredAt = ToSpan(symbol.Location, symbol.Name.Length);
            if (source == SemanticBindingSource.ModuleAlias)
            {
                return new SemanticTypeEvidence(
                    "module",
                    TypeEvidenceKind.Declaration,
                    SemanticNullability.NonNull,
                    $"模块别名指向模块 '{symbol.Type}'",
                    SemanticUnknownReason.None,
                    declaredAt);
            }

            if (TypeResolver.IsTypeDeclaration(symbol))
            {
                return new SemanticTypeEvidence(
                    symbol.Name,
                    TypeEvidenceKind.Declaration,
                    SemanticNullability.NonNull,
                    $"类型声明 '{symbol.Name}'",
                    SemanticUnknownReason.None,
                    declaredAt);
            }

            if (symbol.Kind is SymbolKind.Function or SymbolKind.Method)
            {
                if (!symbol.HasExplicitTypeAnnotation &&
                    (!inferenceSnapshot.Enabled || !inferenceSnapshot.InferReturnTypesFromBody))
                {
                    return SemanticTypeEvidence.Unknown(
                        SemanticUnknownReason.TypeInferenceDisabled,
                        "函数返回类型未显式注解，且类型推断或返回类型推断已关闭。",
                        declaredAt);
                }

                var rawReturn = TypeResolver.ExtractRawReturnType(symbol.Type)?.Trim();
                if (string.IsNullOrWhiteSpace(rawReturn))
                {
                    rawReturn = symbol.Type?.Trim();
                }

                return FromRawType(
                    rawReturn,
                    symbol,
                    inferenceSnapshot,
                    declaredAt,
                    "函数返回类型来自显式类型注解",
                    "函数返回类型由声明签名或函数体推断");
            }

            if (!symbol.HasExplicitTypeAnnotation)
            {
                if (!inferenceSnapshot.Enabled)
                {
                    return SemanticTypeEvidence.Unknown(
                        SemanticUnknownReason.TypeInferenceDisabled,
                        "声明没有显式类型注解，且类型推断已禁用。",
                        declaredAt);
                }

                if (symbol.Kind == SymbolKind.Parameter && !inferenceSnapshot.InferParameterTypesFromCalls)
                {
                    return SemanticTypeEvidence.Unknown(
                        SemanticUnknownReason.TypeInferenceDisabled,
                        "参数没有显式类型注解，且调用点参数推断已关闭。",
                        declaredAt);
                }
            }

            var rawType = symbol.Type?.Trim();
            if (rawType != null && rawType.StartsWith("static ", StringComparison.Ordinal))
            {
                rawType = rawType.Substring("static ".Length).Trim();
            }

            return FromRawType(
                rawType,
                symbol,
                inferenceSnapshot,
                declaredAt,
                "声明类型来自显式类型注解",
                "声明类型由初始化或赋值推断");
        }

        private static SemanticTypeEvidence FromRawType(
            string? rawType,
            SymbolInfo symbol,
            SemanticTypeInferenceSnapshot inferenceSnapshot,
            SemanticSourceSpan declaredAt,
            string explicitReason,
            string inferredReason)
        {
            if (string.IsNullOrWhiteSpace(rawType))
            {
                return SemanticTypeEvidence.Unknown(
                    SemanticUnknownReason.MissingTypeAnnotation,
                    "声明缺少显式类型注解，且没有可用的推断结果。",
                    declaredAt);
            }

            if (TypeResolver.IsDynamicType(rawType))
            {
                var message = symbol.HasExplicitTypeAnnotation
                    ? $"显式类型为动态类型 '{rawType}'，静态类型证据不足。"
                    : $"推断结果为动态类型 '{rawType}'，静态类型证据不足。";
                if (!symbol.HasExplicitTypeAnnotation && !inferenceSnapshot.FallbackToDynamic)
                {
                    message += " 动态类型回退已关闭。";
                }

                return new SemanticTypeEvidence(
                    rawType,
                    TypeEvidenceKind.Unknown,
                    SemanticNullability.Unknown,
                    message,
                    SemanticUnknownReason.DynamicType,
                    declaredAt);
            }

            var kind = symbol.HasExplicitTypeAnnotation
                ? TypeEvidenceKind.ExplicitAnnotation
                : TypeEvidenceKind.Inferred;
            var reason = symbol.HasExplicitTypeAnnotation ? explicitReason : inferredReason;
            return new SemanticTypeEvidence(
                rawType,
                kind,
                InferNullability(rawType),
                $"{reason}：'{rawType}'",
                SemanticUnknownReason.None,
                declaredAt);
        }

        private static SemanticNullability InferNullability(string rawType)
        {
            var trimmed = rawType.Trim();
            if (trimmed.StartsWith("static ", StringComparison.Ordinal))
            {
                trimmed = trimmed.Substring("static ".Length).Trim();
            }

            if (TypeResolver.IsDynamicType(trimmed))
            {
                return SemanticNullability.Unknown;
            }

            if (string.Equals(trimmed, "null", StringComparison.OrdinalIgnoreCase))
            {
                return SemanticNullability.Nullable;
            }

            if (trimmed.EndsWith("?", StringComparison.Ordinal))
            {
                return SemanticNullability.Nullable;
            }

            if (trimmed.Split('|').Any(part =>
                    string.Equals(part.Trim(), "null", StringComparison.OrdinalIgnoreCase)))
            {
                return SemanticNullability.Nullable;
            }

            return SemanticNullability.NonNull;
        }

        private static string? GetReturnTypeName(SymbolInfo symbol)
        {
            if (symbol.Kind == SymbolKind.Class)
            {
                return symbol.Name;
            }

            if (symbol.Kind is SymbolKind.Function or SymbolKind.Method)
            {
                var raw = TypeResolver.ExtractRawReturnType(symbol.Type)?.Trim();
                if (string.IsNullOrEmpty(raw))
                {
                    raw = symbol.Type?.Trim();
                }

                return raw;
            }

            return symbol.Type?.Trim();
        }

        private static void AddRelated(
            List<SemanticSourceSpan> related,
            SourceLocation location,
            int fallbackLength,
            SemanticSourceSpan occurrenceLocation)
        {
            if (string.Equals(location.Uri, occurrenceLocation.Uri, StringComparison.Ordinal) &&
                location.Line == occurrenceLocation.Line &&
                location.Column == occurrenceLocation.Column)
            {
                return;
            }

            related.Add(ToSpan(location, fallbackLength));
        }

        private static IReadOnlyList<SemanticSourceSpan> SortAndDeduplicate(
            IEnumerable<SemanticSourceSpan> spans)
        {
            var result = new List<SemanticSourceSpan>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var span in spans)
            {
                var key = $"{span.Uri}|{span.Line}:{span.Column}:{span.EndLine}:{span.EndColumn}";
                if (seen.Add(key))
                {
                    result.Add(span);
                }
            }

            result.Sort((left, right) =>
            {
                var uriCompare = string.CompareOrdinal(left.Uri, right.Uri);
                if (uriCompare != 0)
                {
                    return uriCompare;
                }

                var lineCompare = left.Line.CompareTo(right.Line);
                return lineCompare != 0
                    ? lineCompare
                    : left.Column.CompareTo(right.Column);
            });
            return result;
        }
}
}
