using Old8Lang.LangParser;
using Old8Lang.LanguageServer.Models;
using Old8Lang.Semantic;
using SymbolInfo = Old8Lang.LanguageServer.Models.SymbolInfo;
using SymbolKind = Old8Lang.LanguageServer.Models.SymbolKind;

namespace Old8Lang.LanguageServer.Services;

/// <summary>侧车语义解析的成员绑定辅助：模块/成员解析、调用候选、类型证据与位置去重。</summary>
internal static class SidecarMemberBindingHelpers
{
    internal static SidecarResolution? ResolveModuleAliasMember(this SidecarState state, int tokenIndex)
		{
			if (tokenIndex >= 2)
			{
				LangTokenType type = state.Tokens[tokenIndex - 1].Type;
				if (type is LangTokenType.Dot or LangTokenType.QuestionDot)
				{
					int num = tokenIndex - 2;
					LangToken receiverToken = state.Tokens[num];
					if (receiverToken.Type != LangTokenType.Identifier)
					{
						return null;
					}
					SidecarResolution sidecarResolution = state.ResolveToken(num);
					if (sidecarResolution.Source != SemanticBindingSource.ModuleAlias)
					{
						return null;
					}
					ModuleImportInfo? moduleImportInfo = sidecarResolution.Import ?? state.File.Imports.LastOrDefault(candidate => !string.IsNullOrEmpty(candidate.ModuleAlias) && string.Equals(candidate.ModuleAlias, receiverToken.Value, StringComparison.Ordinal));
					if (moduleImportInfo == null)
					{
						return null;
					}
					ImportTargetResolution importTargetResolution = state.Resolver.ResolveImport(state.File, moduleImportInfo);
					if (importTargetResolution.TargetFile == null || !importTargetResolution.TargetFile.Symbols.TryGetValue(state.Tokens[tokenIndex].Value, out SymbolInfo? value) || value == null)
					{
						return null;
					}
					return state.Bound(value, SemanticBindingSource.ModuleAliasMember, moduleImportInfo, null, isSpeculative: false, "模块 '" + moduleImportInfo.ModuleName + "' 的导出。");
				}
			}
			return null;
		}

    internal static SidecarResolution? ResolveImportedMember(this SidecarState state, int tokenIndex)
		{
			if (tokenIndex >= 2)
			{
				LangTokenType type = state.Tokens[tokenIndex - 1].Type;
				if (type is LangTokenType.Dot or LangTokenType.QuestionDot)
				{
					int num = tokenIndex - 2;
					if (state.Tokens[num].Type != LangTokenType.Identifier)
					{
						return null;
					}
					SidecarResolution sidecarResolution = state.ResolveToken(num);
					if (sidecarResolution.Symbol == null || !TypeResolver.IsTypeDeclaration(sidecarResolution.Symbol))
					{
						return null;
					}
					(SymbolInfo, SymbolInfo)? tuple = TypeResolver.FindMember(sidecarResolution.Symbol, state.Tokens[tokenIndex].Value, state.File.Symbols, state.WorkspaceIndex, state.File.Uri);
					if (!tuple.HasValue)
					{
						return null;
					}
					return state.Bound(tuple.Value.Item1, SemanticBindingSource.Member);
				}
			}
			return null;
		}

    internal static SidecarResolution Bound(this SidecarState state, SymbolInfo symbol, SemanticBindingSource source, ModuleImportInfo? import = null, string? referenceIdentity = null, bool isSpeculative = false, string? reason = null, SemanticUnknownReason unknownReason = SemanticUnknownReason.None, string? diagnosticCode = null)
		{
			string text = BindingResult.BuildIdentity(symbol);
			return new SidecarResolution
			{
				Symbol = symbol,
				Source = source,
				SymbolIdentity = text,
				ReferenceIdentity = (referenceIdentity ?? text),
				IsSpeculative = isSpeculative,
				Import = import,
				Reason = reason,
				UnknownReason = unknownReason,
				DiagnosticCode = diagnosticCode
			};
		}

    internal static SidecarResolution NonReference(this SidecarState state)
		{
			return new SidecarResolution
			{
				Source = SemanticBindingSource.None,
				IsNonReference = true
			};
		}

    internal static SidecarResolution Unresolved(this SidecarState state, SemanticUnknownReason reason, string message, string? diagnosticCode)
		{
			return new SidecarResolution
			{
				Source = SemanticBindingSource.None,
				Reason = message,
				UnknownReason = reason,
				DiagnosticCode = diagnosticCode
			};
		}

    internal static SymbolInfo? ResolveCallTarget(this SidecarState state, SymbolInfo symbol, SemanticBindingSource source)
		{
			SymbolKind kind;
			if (source is SemanticBindingSource.ModuleAliasMember or SemanticBindingSource.Member)
			{
				kind = symbol.Kind;
				return kind is SymbolKind.Function or SymbolKind.Method ? symbol : null;
			}
			kind = symbol.Kind;
			return kind is SymbolKind.Function or SymbolKind.Class or SymbolKind.Method ? symbol : null;
		}

    internal static bool IsCallToken(this SidecarState state, int tokenIndex)
		{
			if (tokenIndex + 1 >= state.Tokens.Count || state.Tokens[tokenIndex + 1].Type != LangTokenType.LeftParen)
			{
				return false;
			}
			if (CallResolutionService.IsDeclarationParen(state.Tokens, tokenIndex))
			{
				return false;
			}
			LangToken langToken = state.Tokens[tokenIndex];
			return !ReadOnlySemanticModelBuilder.IsDeclarationAt(state.File, langToken.Value, Math.Max(0, langToken.Line - 1), langToken.Column);
		}

    internal static IReadOnlyList<CallArgumentInfo> GetCallArguments(this SidecarState state, int tokenIndex)
		{
			int openIndex = tokenIndex + 1;
			int closeIndex = CallResolutionService.FindMatchingParen(state.Tokens, openIndex);
			return CallResolutionService.SplitArguments(state.Tokens, openIndex, closeIndex);
		}

    internal static SemanticCallCandidate BuildSymbolCandidate(this SidecarState state, SymbolInfo symbol, bool isMember, IReadOnlyList<CallArgumentInfo> arguments, SemanticCandidateStatus semanticCandidateStatus, SemanticUnknownReason unknownReason, string reason)
		{
			List<SymbolInfo> parameters = symbol.Parameters;
			(List<int?> Mapping, bool Uncertain) tuple = CallResolutionService.MapArguments(arguments, parameters);
			List<int?> item = tuple.Mapping;
			string reason2;
			if (tuple.Uncertain)
			{
				reason2 = (string.IsNullOrEmpty(reason) ? "实参到形参映射不确定" : (reason + "；实参到形参映射不确定"));
			}
			else
			{
				reason2 = reason;
			}
			return new SemanticCallCandidate(symbol.Name, BindingResult.BuildIdentity(symbol), SemanticModelBuilderHelpers.ToSpan(symbol.Location, symbol.Name.Length), symbol.Kind.ToString(), state.GetReturnTypeName(symbol), parameters.Count, Enumerable.Count(parameters, parameter => !parameter.HasDefaultValue && !parameter.IsParams), isMember, semanticCandidateStatus, unknownReason, reason2, item);
		}

    internal static SemanticCallCandidate BuildClassCandidate(this SidecarState state, SymbolInfo classSymbol, IReadOnlyList<CallArgumentInfo> arguments)
		{
			(SymbolInfo, SymbolInfo)? tuple = TypeResolver.FindMember(classSymbol, "init", state.File.Symbols, state.WorkspaceIndex, state.File.Uri);
			List<SymbolInfo> list = tuple?.Item1.Parameters ?? new List<SymbolInfo>();
			(List<int?> Mapping, bool Uncertain) tuple2 = CallResolutionService.MapArguments(arguments, list);
			List<int?> item = tuple2.Mapping;
			bool item2 = tuple2.Uncertain;
			string text = ((!tuple.HasValue) ? "类构造调用（默认空构造）" : "类构造调用（init 签名）");
			if (item2)
			{
				text += "；实参到形参映射不确定";
			}
			return new SemanticCallCandidate(classSymbol.Name, BindingResult.BuildIdentity(classSymbol), SemanticModelBuilderHelpers.ToSpan(classSymbol.Location, classSymbol.Name.Length), "Class", classSymbol.Name, list.Count, Enumerable.Count(list, parameter => !parameter.HasDefaultValue && !parameter.IsParams), IsMember: false, SemanticCandidateStatus.Selected, SemanticUnknownReason.None, text, item);
		}

    internal static void AddSameProjectRejectedCandidates(this SidecarState state, List<SemanticCallCandidate> candidates, string name, string? selectedReferenceIdentity, bool isMemberCall, IReadOnlyList<CallArgumentInfo> arguments)
		{
			if (isMemberCall)
			{
				return;
			}
			Dictionary<string, List<(IndexedFile, SymbolInfo)>> exportCandidates = state.Resolver.GetExportCandidates(state.File, name);
			foreach (List<(IndexedFile, SymbolInfo)> value in exportCandidates.Values)
			{
				foreach (var item2 in value)
				{
					SymbolInfo item = item2.Item2;
					if (item != null)
					{
						string identity = BindingResult.BuildIdentity(item);
						if ((selectedReferenceIdentity == null || !string.Equals(identity, selectedReferenceIdentity, StringComparison.Ordinal)) && !candidates.Any(candidate => string.Equals(candidate.Identity, identity, StringComparison.Ordinal) && candidate.Status != SemanticCandidateStatus.Rejected))
						{
							candidates.Add(state.BuildSymbolCandidate(item, isMember: false, arguments, SemanticCandidateStatus.Rejected, SemanticUnknownReason.None, "同项目同名声明，但当前文件未显式 import 或被当前绑定遮蔽"));
						}
					}
				}
			}
		}

    internal static SemanticTypeEvidence BuildTypeEvidence(this SidecarState state, SymbolInfo symbol, SemanticBindingSource source, SemanticTypeInferenceSnapshot inferenceSnapshot)
		{
			SemanticSourceSpan declaredAt = SemanticModelBuilderHelpers.ToSpan(symbol.Location, symbol.Name.Length);
			if (source == SemanticBindingSource.ModuleAlias)
			{
				return new SemanticTypeEvidence("module", TypeEvidenceKind.Declaration, SemanticNullability.NonNull, "模块别名指向模块 '" + symbol.Type + "'", SemanticUnknownReason.None, declaredAt);
			}
			if (TypeResolver.IsTypeDeclaration(symbol))
			{
				return new SemanticTypeEvidence(symbol.Name, TypeEvidenceKind.Declaration, SemanticNullability.NonNull, "类型声明 '" + symbol.Name + "'", SemanticUnknownReason.None, declaredAt);
			}
			SymbolKind kind = symbol.Kind;
			if (kind is SymbolKind.Function or SymbolKind.Method)
			{
				if (!symbol.HasExplicitTypeAnnotation && (!inferenceSnapshot.Enabled || !inferenceSnapshot.InferReturnTypesFromBody))
				{
					return SemanticTypeEvidence.Unknown(SemanticUnknownReason.TypeInferenceDisabled, "函数返回类型未显式注解，且类型推断或返回类型推断已关闭。", declaredAt);
				}
				string? text = TypeResolver.ExtractRawReturnType(symbol.Type)?.Trim();
				if (string.IsNullOrWhiteSpace(text))
				{
					text = symbol.Type?.Trim();
				}
				return state.FromRawType(text, symbol, inferenceSnapshot, declaredAt, "函数返回类型来自显式类型注解", "函数返回类型由声明签名或函数体推断");
			}
			if (!symbol.HasExplicitTypeAnnotation)
			{
				if (!inferenceSnapshot.Enabled)
				{
					return SemanticTypeEvidence.Unknown(SemanticUnknownReason.TypeInferenceDisabled, "声明没有显式类型注解，且类型推断已禁用。", declaredAt);
				}
				if (symbol.Kind == SymbolKind.Parameter && !inferenceSnapshot.InferParameterTypesFromCalls)
				{
					return SemanticTypeEvidence.Unknown(SemanticUnknownReason.TypeInferenceDisabled, "参数没有显式类型注解，且调用点参数推断已关闭。", declaredAt);
				}
			}
			string? text2 = symbol.Type?.Trim();
			if (text2 != null && text2.StartsWith("static ", StringComparison.Ordinal))
			{
				text2 = text2.Substring("static ".Length).Trim();
			}
			return state.FromRawType(text2, symbol, inferenceSnapshot, declaredAt, "声明类型来自显式类型注解", "声明类型由初始化或赋值推断");
		}

    internal static SemanticTypeEvidence FromRawType(this SidecarState state, string? rawType, SymbolInfo symbol, SemanticTypeInferenceSnapshot inferenceSnapshot, SemanticSourceSpan declaredAt, string explicitReason, string inferredReason)
		{
			if (string.IsNullOrWhiteSpace(rawType))
			{
				return SemanticTypeEvidence.Unknown(SemanticUnknownReason.MissingTypeAnnotation, "声明缺少显式类型注解，且没有可用的推断结果。", declaredAt);
			}
			if (TypeResolver.IsDynamicType(rawType))
			{
				string text = (symbol.HasExplicitTypeAnnotation ? ("显式类型为动态类型 '" + rawType + "'，静态类型证据不足。") : ("推断结果为动态类型 '" + rawType + "'，静态类型证据不足。"));
				if (!symbol.HasExplicitTypeAnnotation && !inferenceSnapshot.FallbackToDynamic)
				{
					text += " 动态类型回退已关闭。";
				}
				return new SemanticTypeEvidence(rawType, TypeEvidenceKind.Unknown, SemanticNullability.Unknown, text, SemanticUnknownReason.DynamicType, declaredAt);
			}
			TypeEvidenceKind kind = ((!symbol.HasExplicitTypeAnnotation) ? TypeEvidenceKind.Inferred : TypeEvidenceKind.ExplicitAnnotation);
			string text2 = (symbol.HasExplicitTypeAnnotation ? explicitReason : inferredReason);
			return new SemanticTypeEvidence(rawType, kind, state.InferNullability(rawType), text2 + "：'" + rawType + "'", SemanticUnknownReason.None, declaredAt);
		}

    internal static SemanticNullability InferNullability(this SidecarState state, string rawType)
		{
			string text = rawType.Trim();
			if (text.StartsWith("static ", StringComparison.Ordinal))
			{
				text = text.Substring("static ".Length).Trim();
			}
			if (TypeResolver.IsDynamicType(text))
			{
				return SemanticNullability.Unknown;
			}
			if (string.Equals(text, "null", StringComparison.OrdinalIgnoreCase))
			{
				return SemanticNullability.Nullable;
			}
			if (text.EndsWith("?", StringComparison.Ordinal))
			{
				return SemanticNullability.Nullable;
			}
			if (text.Split('|').Any(part => string.Equals(part.Trim(), "null", StringComparison.OrdinalIgnoreCase)))
			{
				return SemanticNullability.Nullable;
			}
			return SemanticNullability.NonNull;
		}

    internal static string? GetReturnTypeName(this SidecarState state, SymbolInfo symbol)
		{
			if (symbol.Kind == SymbolKind.Class)
			{
				return symbol.Name;
			}
			SymbolKind kind = symbol.Kind;
			if (kind is SymbolKind.Function or SymbolKind.Method)
			{
				string? text = TypeResolver.ExtractRawReturnType(symbol.Type)?.Trim();
				if (string.IsNullOrEmpty(text))
				{
					text = symbol.Type?.Trim();
				}
				return text;
			}
			return symbol.Type?.Trim();
		}

    internal static void AddRelated(this SidecarState state, List<SemanticSourceSpan> related, SourceLocation location, int fallbackLength, SemanticSourceSpan occurrenceLocation)
		{
			if (!string.Equals(location.Uri, occurrenceLocation.Uri, StringComparison.Ordinal) || location.Line != occurrenceLocation.Line || location.Column != occurrenceLocation.Column)
			{
				related.Add(SemanticModelBuilderHelpers.ToSpan(location, fallbackLength));
			}
		}

    internal static IReadOnlyList<SemanticSourceSpan> SortAndDeduplicate(this SidecarState state, IEnumerable<SemanticSourceSpan> spans)
		{
			List<SemanticSourceSpan> list = new List<SemanticSourceSpan>();
			HashSet<string> hashSet = new HashSet<string>(StringComparer.Ordinal);
			foreach (SemanticSourceSpan span in spans)
			{
				string item = $"{span.Uri}|{span.Line}:{span.Column}:{span.EndLine}:{span.EndColumn}";
				if (hashSet.Add(item))
				{
					list.Add(span);
				}
			}
			list.Sort((left, right) =>
			{
				int num = string.CompareOrdinal(left.Uri, right.Uri);
				if (num != 0)
				{
					return num;
				}
				int num2 = left.Line.CompareTo(right.Line);
				return (num2 != 0) ? num2 : left.Column.CompareTo(right.Column);
			});
			return list;
		}

}
