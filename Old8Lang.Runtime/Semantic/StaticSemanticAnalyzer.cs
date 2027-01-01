using System.Security.Cryptography;
using System.Text;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.LangParser;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;
using Old8Lang.Interpreter;
using Old8Lang.Execution;

namespace Old8Lang.Semantic;

public static class StaticSemanticAnalysis
{
    public static StaticSemanticResult Analyze(StaticSemanticOptions options)
        => new StaticSemanticAnalyzer(options).Run();

    public static StaticSemanticResult AnalyzeText(
        string sourceText,
        string uri = "file:///memory/main.old8",
        string? filePath = null,
        TypeCheckLevel level = TypeCheckLevel.Dynamic,
        SemanticTargetMode mode = SemanticTargetMode.Interpreter,
        string? cliTypeCheckOverride = null,
        string? projectRoot = null,
        bool explicitTargetRequested = false,
        bool typeInferenceEnabled = true,
        StaticSemanticAnalysisCache? cache = null,
        Func<string, string?, StaticResolvedModule?>? moduleProvider = null,
        bool legacyNoTypeCheck = false,
        PreprocessorSymbols? preprocessorSymbols = null)
    {
        var parsed = StaticSemanticFrontend.Parse(sourceText, uri, filePath, preprocessorSymbols);
        var selection = TypeCheckConfig.Resolve(cliTypeCheckOverride, parsed.HeaderDirectives, filePath, projectRoot, uri,
            legacyNoTypeCheck);
        if (cliTypeCheckOverride is null && level != TypeCheckLevel.Dynamic && selection.Source.Kind == TypeCheckSourceKind.Default)
        {
            selection = selection with
            {
                Level = level,
                Source = new TypeCheckSource(TypeCheckSourceKind.Default, $"显式级别 {level.ToString().ToLowerInvariant()}", null,
                    level.ToString().ToLowerInvariant())
            };
        }

        if (parsed.Error is not null)
        {
            return new StaticSemanticResult(
                uri, selection, mode, [parsed.Error, .. selection.Diagnostics], [], [], [], [],
                [], [], ["parse failed"], ConfigKey(uri, sourceText, selection, mode, typeInferenceEnabled),
                Fingerprint(parsed, selection, mode, typeInferenceEnabled));
        }

        return Analyze(new StaticSemanticOptions
        {
            Uri = uri,
            SourceText = sourceText,
            Ast = parsed.Ast!,
            FilePath = filePath,
            TypeCheck = selection,
            Mode = mode,
            TypeInferenceEnabled = typeInferenceEnabled,
            CliTypeCheckOverride = cliTypeCheckOverride,
            ProjectRoot = projectRoot,
            ExplicitTargetRequested = explicitTargetRequested,
            ModuleProvider = moduleProvider,
            Cache = cache,
            HeaderDirectives = parsed.HeaderDirectives
        });
    }

    public static string ConfigKey(string uri, string sourceText, TypeCheckSelection selection, SemanticTargetMode mode, bool inference)
    {
        var builder = new StringBuilder();
        builder.Append(uri).Append('|').Append(selection.Level).Append('|').Append(selection.Source.Description)
            .Append('|').Append(mode).Append('|').Append(inference ? '1' : '0').Append('|')
            .Append(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sourceText))));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))[..24];
    }

    private static string Fingerprint(StaticParsedSource parsed, TypeCheckSelection selection, SemanticTargetMode mode, bool inference)
    {
        var builder = new StringBuilder();
        builder.Append(parsed.Uri).Append('|').Append(selection.Level).Append('|').Append(selection.Source.Description)
            .Append('|').Append(mode).Append('|').Append(inference ? '1' : '0').Append('|')
            .Append(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(parsed.SourceText))));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))[..24];
    }
}

internal sealed partial class StaticSemanticAnalyzer
{
    private readonly StaticSemanticOptions _options;
    private readonly string _uri;
    private readonly TypeCheckSelection _selection;
    private readonly TypeCheckLevel _level;
    private readonly SemanticTargetMode _mode;
    private readonly SemanticAnalysisSnapshot _snapshot;
    private readonly bool _ownsSnapshot;
    private readonly TypeAnnotationManager _annotationManager;
    private readonly GenericTypeInference _genericInference;
    private readonly TypeInferenceConfig _inferenceConfig;
    private int _lambdaConflictCount;
    private string? _lastLambdaConflictMessage;
    private readonly Dictionary<LambdaExpression, HashSet<string>> _lambdaCapturedByNode = new();
    private readonly Dictionary<string, HashSet<string>> _closureWritesByVariable = new(StringComparer.Ordinal);
    private readonly Stack<HashSet<string>> _tryWriteStacks = new();

    private readonly List<StaticSemanticDiagnostic> _diagnostics = [];
    private readonly List<StaticSemanticEvidence> _evidence = [];
    private readonly List<StaticCallCandidateInfo> _calls = [];
    private readonly List<StaticBranchCoverage> _coverage = [];
    private readonly List<StaticNullabilityFact> _nullFacts = [];
    private readonly List<string> _notes = [];
    private readonly List<string> _analyzedModules = [];
    private readonly List<string> _externalModules = [];
    private readonly List<StaticFunctionAnalysisFact> _functionFacts = [];
    private readonly HashSet<FunctionSyntax> _recordedFunctionFactSyntaxes =
        new(ReferenceEqualityComparer.Instance);

    internal readonly Dictionary<string, List<FunctionDecl>> Functions = new(StringComparer.Ordinal);
    internal readonly Dictionary<string, ClassDecl> Classes = new(StringComparer.Ordinal);
    internal readonly Dictionary<string, EnumDecl> Enums = new(StringComparer.Ordinal);
    internal readonly Dictionary<string, TypeAliasDeclaration> TypeAliases = new(StringComparer.Ordinal);
    internal readonly Dictionary<string, VarInfo> Globals = new(StringComparer.Ordinal);

    private readonly Stack<ScopeInfo> _scopes = new();
    private readonly Stack<FunctionContext> _functionStack = new();
    private int _lambdaDepth;
    private int _callDepth;
    private readonly HashSet<string> _activeInferenceKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _analyzedDeclarations = new(StringComparer.Ordinal);
    private readonly HashSet<string> _visitedImports = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ModuleInfoSnapshot?> _moduleInfos = new(StringComparer.Ordinal);
    private FlowState _flow = new();
    private readonly Dictionary<string, string> _moduleAliases = new(StringComparer.Ordinal);
    private int _scopeCounter;
    private int _declarationCounter;

    public StaticSemanticAnalyzer(StaticSemanticOptions options)
    {
        _options = options;
        _uri = options.Uri;
        _selection = options.TypeCheck;
        _level = options.TypeCheck.Level;
        _mode = options.Mode;
        _ownsSnapshot = options.Snapshot is null;
        _snapshot = options.Snapshot ?? StaticReadOnlySnapshotBuilder.CreateForSource(
            _uri,
            options.FilePath,
            options.ProjectRoot,
            _mode,
            _selection,
            options.TypeInferenceEnabled,
            options.InferParameterTypesFromCalls,
            options.InferReturnTypesFromBody,
            options.FallbackToDynamic,
            parsed: true,
            options.HeaderDirectives);
        RuntimeSemanticBridge.EnsureInitialized();
        var variateManager = new VariateManager();
        _annotationManager = new TypeAnnotationManager(variateManager);
        _inferenceConfig = TypeInferenceConfig.CreateScoped(
            _options.TypeInferenceEnabled,
            _options.InferParameterTypesFromCalls,
            _options.InferReturnTypesFromBody,
            _options.FallbackToDynamic);
        _genericInference = new GenericTypeInference(_annotationManager)
        {
            ClassTypeResolver = ResolveAnnotatedType,
            MemberTypeResolver = ResolveSharedMemberTypeInfo
        };
        StaticType.AliasResolverSlot.Value = ResolveAliasTarget;
    }

    private string? ResolveAliasTarget(string name)
    {
        if (!TypeAliases.TryGetValue(name, out var declaration) || declaration.IsDistinct)
            return null;
        var target = declaration.TargetType;
        return Old8Lang.TypeSystem.TypeAliasRuntime.ExpandAnnotation(target);
    }

    internal static GenericTypeInference CreateGenericTypeInference() =>
        new(new TypeAnnotationManager(new VariateManager()));

    private ITypeInfo? ResolveAnnotatedType(string name) =>
        _annotationManager.GetTypeFamily().GetType(name);

    private ITypeInfo? ResolveSharedMemberTypeInfo(ITypeInfo owner, string memberName)
    {
        var ownerName = owner.Name;
        if (owner is NullableTypeInfo nullable) return ResolveSharedMemberTypeInfo(nullable.UnderlyingType, memberName);
        if (Classes.TryGetValue(ownerName, out var classDecl))
        {
            if (classDecl.Fields.TryGetValue(memberName, out var field))
                return field.Type.ToTypeInfo();
            if (memberName.StartsWith("get_", StringComparison.Ordinal))
                return ResolveSharedMemberTypeInfo(owner, memberName[4..]);
            var method = classDecl.Methods.FirstOrDefault(m => m.Name == memberName);
            if (method is not null) return method.ReturnType.ToTypeInfo();
            return null;
        }

        if (Enums.TryGetValue(ownerName, out var enumDecl))
            return enumDecl.Members.Any(m => m.Name == memberName) ? new StaticType(enumDecl.Name).ToTypeInfo() : null;

        var staticType = StaticType.FromTypeInfo(owner);
        if (staticType.IsUnknown) staticType = StaticType.Parse(ownerName);
        if (RuntimeSemanticBridge.TryResolveInstanceMethod(staticType, memberName, [], null,
                out var returnType, out _))
            return returnType.ToTypeInfo();
        return null;
    }

    internal string? ResolveSnapshotIdentity(SourcePosition position, string? name = null)
    {
        var line0 = Math.Max(0, position.Line - 1);
        var column = Math.Max(0, position.Column);
        foreach (var occurrence in _snapshot.Occurrences)
        {
            if (!string.Equals(occurrence.Location.Uri, _uri, StringComparison.Ordinal)) continue;
            if (occurrence.Location.Line != line0 || occurrence.Location.Column != column) continue;
            if (name is not null && !string.Equals(occurrence.Name, name, StringComparison.Ordinal)) continue;
            return occurrence.ReferenceIdentity ?? occurrence.SymbolIdentity;
        }

        return null;
    }

    internal string BindingIdentity(string name, SourcePosition position, string fallback, string kind = "Variable")
    {
        if (string.Equals(position.FileName, ResultPrelude.FileName, StringComparison.Ordinal))
            return fallback;
        var resolved = ResolveSnapshotIdentity(position, name);
        if (resolved is not null) return resolved;
        if (!_ownsSnapshot) return fallback;
        var line = Math.Max(0, position.Line - 1);
        var column = Math.Max(0, position.Column);
        var identity = SemanticSymbolIdentity.Build(_uri, line, column, kind, name);
        if (_snapshot.Occurrences is ICollection<SemanticOccurrence> occurrences)
        {
            occurrences.Add(new SemanticOccurrence(
                SemanticSourceSpan.At(_uri, line, column, name.Length),
                name,
                identity,
                identity,
                SemanticBindingSource.Local,
                false,
                SemanticTypeEvidence.Unknown(SemanticUnknownReason.None, "由第三阶段静态分析登记的声明"),
                [],
                SemanticUnknownReason.None,
                null,
                null,
                []));
        }

        return identity;
    }

    private static StaticType Unknown => StaticType.Unknown;
    private static StaticType Dynamic => StaticType.Dynamic;
    private static StaticType NullType => StaticType.Null;
    internal bool IsDynamic => _level == TypeCheckLevel.Dynamic;
    internal bool IsChecked => _level == TypeCheckLevel.Checked;
    internal bool IsStrict => _level == TypeCheckLevel.Strict;
    internal string Uri => _uri;
    internal StaticSemanticOptions Options => _options;
    internal FlowState Flow => _flow;
    internal IReadOnlyList<StaticSemanticDiagnostic> Diagnostics => _diagnostics;

    public StaticSemanticResult Run()
    {
        BeginScope("module:" + _uri);

        CollectImportsAndTopLevel();
        AnalyzeContracts();
        var ast = _options.Ast;
        AnalyzeBlockBody(ast, createScope: false);

        var cacheKey = StaticSemanticAnalysis.ConfigKey(_uri, _options.SourceText, _selection, _mode, _options.TypeInferenceEnabled);
        var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            $"{cacheKey}|{(int)_level}|{_selection.Source.Description}|{string.Join(",", _analyzedModules)}")))
            [..24];

        var diagnostics = new List<StaticSemanticDiagnostic>();
        if (_options.IncludeConfigurationDiagnostics)
            diagnostics.AddRange(_selection.Diagnostics);
        diagnostics.AddRange(_diagnostics);
        diagnostics = [.. diagnostics
            .GroupBy(d => (d.Code, d.Uri, d.Line, d.Column, d.Message))
            .Select(g => g.First())
            .OrderBy(d => d.Line).ThenBy(d => d.Column).ThenBy(d => d.Code, StringComparer.Ordinal)];

        return new StaticSemanticResult(
            _uri,
            _selection,
            _mode,
            diagnostics,
            _evidence,
            _calls,
            _coverage,
            _nullFacts,
            _analyzedModules,
            _externalModules,
            _notes,
            cacheKey,
            fingerprint)
        {
            Snapshot = _snapshot,
            FunctionFacts = BuildFunctionFacts()
        };
    }

    private void BeginScope(string? identity = null, bool isFunction = false, string? functionName = null)
    {
        var id = identity ?? $"scope:{_uri}:{++_scopeCounter}";
        _scopes.Push(new ScopeInfo(id, _scopes.Count == 0 ? null : _scopes.Peek(), isFunction, functionName));
    }

    private ScopeInfo EndScope() => _scopes.Pop();

    internal ScopeInfo CurrentScope => _scopes.Peek();

    // ------------------------------------------------------------------
    // Declaration collection
    // ------------------------------------------------------------------
    private void CollectImportsAndTopLevel()
    {
        var block = _options.Ast;
        foreach (var statement in block.ImportStatements)
        {
            if (statement is ImportStatement import)
                ProcessImport(import);
        }

        CollectDeclarations(block, isTopLevel: true);
    }

    private void CollectDeclarations(BlockStatement block, bool isTopLevel, string? methodOwner = null)
    {
        foreach (var statement in block.ImportStatements)
        {
            switch (statement)
            {
                case FuncInit func:
                    RegisterFunction(func.Syntax, isTopLevel, methodOwner);
                    break;
                case AsyncFuncInit asyncFunc:
                    RegisterFunction(asyncFunc.Syntax, isTopLevel, methodOwner);
                    break;
                case ClassInit classInit:
                    RegisterClass(classInit.Syntax);
                    break;
                case EnumInit enumInit:
                    RegisterEnum(enumInit);
                    break;
            }
        }

        foreach (var statement in block.OtherStatements)
        {
            switch (statement)
            {
                case EnumInit enumInit when isTopLevel:
                    RegisterEnum(enumInit);
                    break;
                case TypeAliasDeclaration alias:
                    TypeAliases[alias.Name] = alias;
                    break;
            }
        }
    }

    private void RegisterFunction(FunctionSyntax syntax, bool isTopLevel, string? methodOwner)
    {
        var name = syntax.Id?.IdName ?? syntax.Id?.ToString() ?? "<anonymous>";
        var parameters = syntax.Parameters;
        var genericParameters = syntax.GenericParameters?.Select(g => g.Name).ToList() ?? [];
        var returnAnnotation = syntax.Id?.AssumptionType;
        var decl = new FunctionDecl(
            name,
            syntax,
            _uri,
            isTopLevel,
            methodOwner,
            parameters,
            genericParameters,
            returnAnnotation,
            syntax.IsAsync,
            syntax.Id?.Position ?? syntax.Position,
            ++_declarationCounter)
        {
            SnapshotIdentity = BindingIdentity(name, syntax.Id?.Position ?? syntax.Position,
                $"{_uri}#function#{name}", "Function")
        };

        if (!Functions.TryGetValue(name, out var list))
        {
            list = [];
            Functions[name] = list;
        }

        // Deduplicate identical registration when a declaration is revisited.
        if (!list.Any(existing => ReferenceEquals(existing.Syntax, syntax)))
        {
            list.Add(decl);
            RecordFunctionFact(syntax, name, decl.Identity, owner: methodOwner);
        }
    }

    private void RegisterClass(ClassSyntax syntax)
    {
        if (Classes.ContainsKey(syntax.ClassName)) return;
        _annotationManager.RegisterClassType(syntax.ClassName);
        var fields = new Dictionary<string, FieldDecl>(StringComparer.Ordinal);
        foreach (var recordField in syntax.RecordFields)
        {
            fields[recordField.Name] = new FieldDecl(
                recordField.Name,
                StaticType.Parse(recordField.Type),
                recordField.Position,
                IsRequired: false,
                IsProperty: true,
                IsPublic: true,
                Owner: syntax.ClassName);
        }

        var methods = new List<FunctionDecl>();
        var classStatements = syntax.Body.ImportStatements.Concat(syntax.Body.OtherStatements).ToList();
        RecordRawClassMethodFacts(classStatements, syntax.ClassName);
        foreach (var statement in classStatements)
        {
            if (statement is ClassFuncInitStatement methodInit)
            {
                var memberId = methodInit.Id;
                var function = methodInit.Function;
                var methodName = memberId.IdName;
                var returnAnnotation = !string.IsNullOrWhiteSpace(function.Id?.AssumptionType)
                    ? function.Id!.AssumptionType
                    : memberId.AssumptionType;
                var functionId = new LangId(methodName, returnAnnotation, null, false,
                    function.Id?.Position ?? function.Position);
                var syntaxWithId = new FunctionSyntax(
                    functionId,
                    function.Parameters,
                    function.Body,
                    function.GenericParameters,
                    function.Decorators,
                    function.DocComment,
                    function.IsAsync,
                    function.Position,
                    function.IsDeclarationOnly,
                    function.IsExpressionBody,
                    function.ArrowPosition,
                    function.ExpressionBodyPosition,
                    function.ExpressionBodyEndPosition,
                    function.ContractClauses);
                var decl = new FunctionDecl(
                    methodName,
                    syntaxWithId,
                    _uri,
                    isTopLevel: false,
                    methodOwner: syntax.ClassName,
                    function.Parameters,
                    function.GenericParameters?.Select(g => g.Name).ToList() ?? [],
                    returnAnnotation,
                    function.IsAsync,
                    memberId.Position,
                    ++_declarationCounter)
                {
                    ContractSyntax = function
                };
                methods.Add(decl);
                RecordFunctionFact(syntaxWithId, methodName, decl.Identity, syntax.ClassName);
                if (!Functions.TryGetValue(methodName, out var methodList))
                {
                    methodList = [];
                    Functions[methodName] = methodList;
                }
                if (!methodList.Any(existing => ReferenceEquals(existing.Syntax, syntaxWithId)))
                    methodList.Add(decl);

                if (methodName.StartsWith(PropertyRuntime.GetterPrefix, StringComparison.Ordinal))
                {
                    var propertyName = methodName[PropertyRuntime.GetterPrefix.Length..];
                    var propertyType = StaticType.Parse(memberId.AssumptionType);
                    fields[propertyName] = fields.TryGetValue(propertyName, out var existingProperty)
                        ? existingProperty with { Type = propertyType.IsUnknown ? existingProperty.Type : propertyType }
                        : new FieldDecl(propertyName, propertyType, memberId.Position,
                            IsRequired: false, IsProperty: true, IsPublic: true, Owner: syntax.ClassName);
                }
            }
        }

        foreach (var statement in classStatements)
        {
            if (statement is not ClassFieldSetStatement fieldSet) continue;
            var fieldName = fieldSet.Id.IdName;
            if (fieldName.StartsWith(PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal))
            {
                var propertyName = fieldName[PropertyRuntime.RequiredMarkerPrefix.Length..];
                var required = fieldSet.Value is ScalarLiteralExpression { Kind: LiteralKind.Bool } marker &&
                               marker.LiteralValue is true;
                fields[propertyName] = fields.TryGetValue(propertyName, out var existingRequired)
                    ? existingRequired with { IsRequired = required }
                    : new FieldDecl(propertyName, StaticType.Parse(fieldSet.Id.AssumptionType),
                        fieldSet.Id.Position, required, true, true, syntax.ClassName);
                continue;
            }

            if (fieldName.StartsWith(PropertyRuntime.FieldPrefix, StringComparison.Ordinal))
            {
                var propertyName = fieldName[PropertyRuntime.FieldPrefix.Length..];
                if (!fields.ContainsKey(propertyName))
                {
                    fields[propertyName] = new FieldDecl(propertyName,
                        StaticType.Parse(fieldSet.Id.AssumptionType), fieldSet.Id.Position,
                        IsRequired: false, IsProperty: true, IsPublic: false, Owner: syntax.ClassName);
                }
                continue;
            }

            var type = StaticType.Parse(fieldSet.Id.AssumptionType);
            fields[fieldName] = new FieldDecl(
                fieldName,
                type,
                fieldSet.Id.Position,
                IsRequired: string.IsNullOrWhiteSpace(fieldSet.Id.AssumptionType) && fieldSet.Value is null,
                IsProperty: true,
                IsPublic: true,
                Owner: syntax.ClassName);
        }

        Classes[syntax.ClassName] = new ClassDecl(syntax.ClassName, syntax, syntax.RecordFields, fields, methods,
            syntax.NamePosition, _uri, syntax.IsRecord)
        {
            SnapshotIdentity = BindingIdentity(syntax.ClassName, syntax.NamePosition,
                $"{_uri}#class#{syntax.ClassName}", "Class")
        };
    }

    private void RegisterEnum(EnumInit enumInit)
    {
        var members = new List<EnumMemberDecl>();
        var nextValue = 0;
        foreach (var (name, valueExpr) in enumInit.Members)
        {
            var value = nextValue;
            if (valueExpr is ScalarLiteralExpression { Kind: LiteralKind.Int } scalar && scalar.LiteralValue is not null)
            {
                value = Convert.ToInt32(scalar.LiteralValue);
            }

            members.Add(new EnumMemberDecl(name, value, enumInit.Position));
            nextValue = value + 1;
        }

        _annotationManager.RegisterEnumType(enumInit.EnumName, [.. members.Select(m => m.Name)]);
        Enums[enumInit.EnumName] = new EnumDecl(enumInit.EnumName, members, enumInit.Position, _uri,
            openDomain: true)
        {
            SnapshotIdentity = BindingIdentity(enumInit.EnumName, enumInit.Position,
                $"{_uri}#enum#{enumInit.EnumName}", "Enum")
        };
    }

    private void ProcessImport(ImportStatement import)
    {
        var importString = import.ImportString;
        if (string.IsNullOrWhiteSpace(importString) || import.IsDynamicImport) return;

        var key = importString.Trim();
        var moduleAlias = import.ModuleAlias;
        var restriction = StaticModeCompatibility.GetImportRestriction(
            key,
            import.ModuleNamePosition,
            key.Trim('"', '\'').Length,
            _mode);
        if (restriction is not null)
        {
            Report(
                restriction.DiagnosticCode,
                restriction.Reason,
                import.ModuleNamePosition,
                restriction.Category,
                allowInDynamic: true,
                source: restriction.Source,
                endColumn: restriction.EndColumn);
        }

        var resolvedLocal = TryResolveLocalModule(importString, out var providerModule);
        if (resolvedLocal is null)
        {
            if (!_externalModules.Contains(key))
                _externalModules.Add(key);
            _notes.Add($"导入模块 '{key}' 为外部模块或无法在本地解析，分析范围限于已声明符号，未执行模块代码。");
            if (moduleAlias is not null)
                _moduleAliases[moduleAlias] = key;
            return;
        }

        ModuleInfoSnapshot? moduleInfo;
        if (_visitedImports.Add(resolvedLocal))
        {
            _analyzedModules.Add(providerModule?.Uri ?? TypeCheckConfig.ToFileUri(resolvedLocal));
            moduleInfo = providerModule is not null ? LoadProviderModule(providerModule) : LoadModule(resolvedLocal);
            _moduleInfos[resolvedLocal] = moduleInfo;
        }
        else if (!_moduleInfos.TryGetValue(resolvedLocal, out moduleInfo))
        {
            return;
        }

        if (moduleInfo is null) return;

        if (import.ModuleAlias is not null)
        {
            _moduleAliases[import.ModuleAlias] = resolvedLocal;
            foreach (var pair in moduleInfo.Classes)
                Classes[$"{import.ModuleAlias}.{pair.Key}"] = pair.Value;
        }

        foreach (var specifier in import.Specifiers)
        {
            var sourceName = specifier.Name;
            var targetName = specifier.Alias;
            if (moduleInfo.Functions.TryGetValue(sourceName, out var funcs))
            {
                Functions[targetName] = [.. funcs.Select(f => f.WithImportedName(targetName, _uri))];
            }

            if (moduleInfo.Classes.TryGetValue(sourceName, out var cls))
            {
                Classes[targetName] = cls;
                _annotationManager.RegisterClassType(targetName);
            }

            if (moduleInfo.Enums.TryGetValue(sourceName, out var en))
            {
                Enums[targetName] = en.WithAliasedName(targetName);
                _annotationManager.RegisterEnumType(targetName, [.. en.Members.Select(m => m.Name)]);
            }

            if (moduleInfo.Globals.TryGetValue(sourceName, out var global))
            {
                Globals[targetName] = global;
            }
        }

        // Unqualified import (from ... import * / import module) exposes exports when no specifiers are present.
        if (import.Specifiers.Count == 0 && import.ModuleAlias is null && !import.IsSelective)
        {
            foreach (var pair in moduleInfo.Functions)
                Functions[pair.Key] = [.. pair.Value.Select(f => f.WithImportedName(pair.Key, _uri))];
            foreach (var pair in moduleInfo.Classes)
            {
                Classes[pair.Key] = pair.Value;
                _annotationManager.RegisterClassType(pair.Key);
            }
            foreach (var pair in moduleInfo.Enums)
            {
                Enums[pair.Key] = pair.Value;
                _annotationManager.RegisterEnumType(pair.Key, [.. pair.Value.Members.Select(m => m.Name)]);
            }
            foreach (var pair in moduleInfo.Globals)
                Globals[pair.Key] = pair.Value;
        }
    }

    private string? TryResolveLocalModule(string importString, out StaticResolvedModule? providerModule)
    {
        providerModule = null;
        var raw = importString.Trim().Trim('"', '\'');
        if (string.IsNullOrWhiteSpace(raw)) return null;

        if (_options.ModuleProvider is not null)
        {
            var resolved = _options.ModuleProvider(raw, _options.FilePath);
            if (resolved is not null)
            {
                providerModule = resolved;
                _notes.Add($"模块 '{raw}' 由宿主提供：{resolved.Uri}（有效级别 {resolved.TypeCheck.LevelName}）。");
                return resolved.FilePath ?? resolved.Uri;
            }
        }

        string? baseDir = null;
        if (!string.IsNullOrWhiteSpace(_options.FilePath))
            baseDir = Path.GetDirectoryName(Path.GetFullPath(_options.FilePath));
        else if (!string.IsNullOrWhiteSpace(_options.ProjectRoot))
            baseDir = _options.ProjectRoot;

        if (baseDir is null) return null;

        var candidates = new List<string>();
        var fileName = raw.EndsWith(".old8", StringComparison.OrdinalIgnoreCase) ? raw : raw + ".old8";
        if (raw.StartsWith("./", StringComparison.Ordinal) || raw.StartsWith("../", StringComparison.Ordinal) ||
            raw.Contains('/') || raw.Contains('\\'))
        {
            candidates.Add(Path.Combine(baseDir, fileName));
        }
        else
        {
            candidates.Add(Path.Combine(baseDir, fileName));
            candidates.Add(Path.Combine(baseDir, raw, Path.GetFileName(fileName)));
        }

        foreach (var candidate in candidates)
        {
            var full = Path.GetFullPath(candidate);
            if (File.Exists(full)) return full;
        }

        return null;
    }

    private ModuleInfoSnapshot? LoadProviderModule(StaticResolvedModule resolved)
    {
        var ownSelection = resolved.TypeCheck;
        var cacheKey = ModuleCacheKey(resolved.Uri, resolved.SourceText, ownSelection);
        if (_options.Cache is not null &&
            _options.Cache.TryGetModule(cacheKey, out _) &&
            _options.Cache.TryGetModuleInfo(cacheKey, out var cached) &&
            cached is not null)
        {
            _notes.Add($"命中模块摘要缓存 {resolved.Uri}（有效级别 {cached.Selection?.LevelName ?? ownSelection.LevelName}）。");
            return cached;
        }

        var ast = resolved.Ast;
        if (ast is null)
        {
            var parsed = StaticSemanticFrontend.Parse(resolved.SourceText, resolved.Uri, resolved.FilePath);
            ast = parsed.Ast;
        }
        if (ast is null) return null;
        var extra = BuildModuleInfo(ast, resolved.Uri, resolved.HeaderDirectives);
        extra.Selection = ownSelection;
        _notes.Add($"导入文件 {resolved.Uri} 使用其自身有效级别 {ownSelection.LevelName}（来源：{ownSelection.Source.Description}），不继承入口文件头。");
        _options.Cache?.StoreModule(cacheKey, BuildModuleSummary(resolved.Uri, resolved.SourceText, ast, extra));
        _options.Cache?.StoreModuleInfo(cacheKey, extra);
        return extra;
    }

    private ModuleInfoSnapshot? LoadModule(string path)
    {
        try
        {
            var text = File.ReadAllText(path);
            var uri = TypeCheckConfig.ToFileUri(path);

            // Resolve the imported file's own configuration (never inherited from the entry header).
            var directives = TypeCheckConfig.ParseHeaderDirectives(text);
            var ownSelection = TypeCheckConfig.Resolve(null, directives, path, null, uri);
            var cacheKey = ModuleCacheKey(uri, text, ownSelection);
            if (_options.Cache is not null &&
                _options.Cache.TryGetModule(cacheKey, out _) &&
                _options.Cache.TryGetModuleInfo(cacheKey, out var cached) &&
                cached is not null)
            {
                _notes.Add($"命中模块摘要缓存 {uri}（有效级别 {cached.Selection?.LevelName ?? ownSelection.LevelName}）。");
                return cached;
            }

            var parsed = StaticSemanticFrontend.Parse(text, uri, path);
            if (parsed.Ast is null) return null;
            var extra = BuildModuleInfo(parsed.Ast, uri, parsed.HeaderDirectives);
            extra.Selection = ownSelection;
            _notes.Add($"导入文件 {uri} 使用其自身有效级别 {ownSelection.LevelName}（来源：{ownSelection.Source.Description}），不继承入口文件头。");
            _options.Cache?.StoreModule(cacheKey, BuildModuleSummary(uri, text, parsed.Ast, extra));
            _options.Cache?.StoreModuleInfo(cacheKey, extra);
            return extra;
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            _notes.Add($"导入模块 '{path}' 无法读取或解析，已跳过其导出声明。");
            return null;
        }
    }

    private static string ModuleCacheKey(string uri, string text, TypeCheckSelection selection)
    {
        var sourceHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        return $"{uri}|{sourceHash}|{selection.Level}|{selection.Source.Kind}:{selection.Source.RawValue}";
    }

    private ModuleInfoSnapshot BuildModuleInfo(BlockStatement ast, string uri, IReadOnlyList<FileHeaderDirectiveInfo> headerDirectives)
    {
        var extra = new ModuleInfoSnapshot { HeaderDirectives = headerDirectives };
        var declarations = ast.ImportStatements.Concat(ast.OtherStatements).ToList();
        foreach (var statement in declarations)
        {
            switch (statement)
            {
                case FuncInit func:
                {
                    var name = func.Syntax.Id?.IdName ?? "<anonymous>";
                    extra.Functions.TryAdd(name, []);
                    extra.Functions[name].Add(new FunctionDecl(
                        name, func.Syntax, uri, true, null, func.Syntax.Parameters,
                        func.Syntax.GenericParameters?.Select(g => g.Name).ToList() ?? [],
                        func.Syntax.Id?.AssumptionType, func.Syntax.IsAsync,
                        func.Syntax.Id?.Position ?? func.Syntax.Position, ++_declarationCounter));
                    break;
                }
                case AsyncFuncInit asyncFunc:
                {
                    var name = asyncFunc.Syntax.Id?.IdName ?? "<anonymous>";
                    extra.Functions.TryAdd(name, []);
                    extra.Functions[name].Add(new FunctionDecl(
                        name, asyncFunc.Syntax, uri, true, null, asyncFunc.Syntax.Parameters,
                        asyncFunc.Syntax.GenericParameters?.Select(g => g.Name).ToList() ?? [],
                        asyncFunc.Syntax.Id?.AssumptionType, asyncFunc.Syntax.IsAsync,
                        asyncFunc.Syntax.Id?.Position ?? asyncFunc.Syntax.Position, ++_declarationCounter));
                    break;
                }
                case ClassInit classInit:
                {
                    var syntax = classInit.Syntax;
                    var fields = new Dictionary<string, FieldDecl>(StringComparer.Ordinal);
                    foreach (var field in syntax.RecordFields)
                        fields[field.Name] = new FieldDecl(field.Name, StaticType.Parse(field.Type), field.Position,
                            false, true, true, syntax.ClassName);
                    extra.Classes[syntax.ClassName] = new ClassDecl(syntax.ClassName, syntax, syntax.RecordFields,
                        fields, [], syntax.NamePosition, uri, syntax.IsRecord);
                    break;
                }
                case EnumInit enumInit:
                {
                    var members = new List<EnumMemberDecl>();
                    var nextValue = 0;
                    foreach (var (name, valueExpr) in enumInit.Members)
                    {
                        var value = nextValue;
                        if (valueExpr is ScalarLiteralExpression { Kind: LiteralKind.Int } scalar &&
                            scalar.LiteralValue is not null)
                            value = Convert.ToInt32(scalar.LiteralValue);
                        members.Add(new EnumMemberDecl(name, value, enumInit.Position));
                        nextValue = value + 1;
                    }

                    extra.Enums[enumInit.EnumName] = new EnumDecl(enumInit.EnumName, members, enumInit.Position, uri, true);
                    break;
                }
            }
        }

        return extra;
    }

    private StaticModuleSummary BuildModuleSummary(string uri, string text, BlockStatement ast, ModuleInfoSnapshot snapshot)
    {
        _ = ast;
        var exports = new List<StaticExportedSymbol>();
        foreach (var pair in snapshot.Functions)
        {
            foreach (var f in pair.Value)
            {
                exports.Add(new StaticExportedSymbol(
                    f.Name, "function", $"{uri}#{f.Name}", uri, f.Position.Line, f.Position.Column,
                    f.ReturnType.DisplayName,
                    string.Join(", ", f.ParameterTypes.Select(p => p.DisplayName)),
                    f.Parameters.Count, f.Parameters.Count(p => p.DefaultValue is null),
                    f.GenericParameters, f.IsAsync));
            }
        }

        foreach (var pair in snapshot.Classes)
        {
            exports.Add(new StaticExportedSymbol(pair.Key, pair.Value.IsRecord ? "record" : "class",
                $"{uri}#{pair.Key}", uri, pair.Value.Position.Line, pair.Value.Position.Column, pair.Key));
        }

        var enums = snapshot.Enums.Values.Select(e => new StaticModuleEnum(e.Name, e.Uri, e.Position.Line, e.Position.Column,
            [.. e.Members.Select(m => (m.Name, m.Value, m.Position.Line, m.Position.Column))], !e.OpenDomain)).ToList();
        return new StaticModuleSummary(uri, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16],
            snapshot.Selection?.LevelName ?? "dynamic", exports, enums, []);
    }

    // ------------------------------------------------------------------
    // Diagnostics and severity mapping
    // ------------------------------------------------------------------
    internal void Report(
        string code,
        string message,
        SourcePosition position,
        string category,
        string? fixTitle = null,
        string? fixKind = null,
        IReadOnlyList<StaticTextEdit>? edits = null,
        string? fixDescription = null,
        IReadOnlyList<StaticRelatedLocation>? related = null,
        bool proofError = false,
        bool allowInDynamic = false,
        SemanticTargetMode? modeRestricted = null,
        string? source = null,
        int? endColumn = null)
    {
        if (IsDynamic && !allowInDynamic && !proofError && modeRestricted is null)
            return;
        if (IsDynamic && proofError)
            return;

        StaticSemanticDiagnosticSeverity severity;
        if (code == StaticDiagnosticCodes.Configuration)
            severity = StaticSemanticDiagnosticSeverity.Warning;
        else if (code == StaticDiagnosticCodes.Unreachable)
            severity = IsStrict ? StaticSemanticDiagnosticSeverity.Warning : StaticSemanticDiagnosticSeverity.Information;
        else if (code == StaticDiagnosticCodes.UnknownEvidence)
            severity = IsStrict ? StaticSemanticDiagnosticSeverity.Error : StaticSemanticDiagnosticSeverity.Information;
        else if (code == StaticDiagnosticCodes.ModeIncompatible)
            severity = IsStrict ? StaticSemanticDiagnosticSeverity.Error : StaticSemanticDiagnosticSeverity.Warning;
        else
            severity = IsStrict ? StaticSemanticDiagnosticSeverity.Error : StaticSemanticDiagnosticSeverity.Warning;

        if (modeRestricted is not null && IsDynamic && !_options.ExplicitTargetRequested)
            return;

        var line = Math.Max(1, position.Line);
        var column = Math.Max(0, position.Column);
        StaticQuickFix? fix = null;
        if (fixTitle is not null && edits is not null && edits.Count > 0 && fixKind is not null)
            fix = new StaticQuickFix(fixKind, fixTitle, edits, fixDescription);

        var end = Math.Max(column + 1, endColumn ?? ComputeDiagnosticEndColumn(line, column));
        _diagnostics.Add(new StaticSemanticDiagnostic(
            code, severity, message, _uri, line, column, line, end,
            source ?? StaticDiagnosticSource.Name, category, related, fix));
    }

    private int ComputeDiagnosticEndColumn(int line, int column)
    {
        var source = _options.SourceText;
        if (string.IsNullOrEmpty(source)) return column + 1;
        var lines = source.Replace("\r\n", "\n").Split('\n');
        if (line < 1 || line > lines.Length) return column + 1;
        var text = lines[line - 1];
        if (column < 0 || column >= text.Length) return column + 1;
        var i = column;
        while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] is '_' or '?' or '.'))
            i++;
        if (i == column) i++;
        return Math.Max(column + 1, i);
    }

    internal void AddEvidence(
        string kind,
        string name,
        SourcePosition position,
        StaticType type,
        TypeEvidenceKind evidenceKind,
        SemanticUnknownReason unknownReason,
        string reason,
        string? symbolIdentity = null,
        string? declarationIdentity = null,
        string? scopeIdentity = null,
        IReadOnlyList<StaticCallCandidateInfo>? candidateDetails = null)
    {
        var snapshotIdentity = ResolveSnapshotIdentity(position, name);
        _evidence.Add(new StaticSemanticEvidence(
            kind,
            name,
            _uri,
            Math.Max(1, position.Line),
            Math.Max(0, position.Column),
            Math.Max(1, position.Line),
            Math.Max(0, position.Column),
            type.IsUnknown ? "unknown" : type.DisplayName,
            NullabilityOf(type),
            evidenceKind,
            unknownReason,
            reason,
            symbolIdentity ?? snapshotIdentity,
            declarationIdentity ?? snapshotIdentity,
            scopeIdentity,
            candidateDetails));
    }

    internal static SemanticNullability NullabilityOf(StaticType type)
    {
        if (type.IsUnknown) return SemanticNullability.Unknown;
        if (type.IsNull) return SemanticNullability.Nullable;
        if (type.IsNullable) return SemanticNullability.Nullable;
        return SemanticNullability.NonNull;
    }
}

internal sealed class ScopeInfo(string identity, ScopeInfo? parent, bool isFunction, string? functionName)
{
    public string Identity { get; } = identity;
    public ScopeInfo? Parent { get; } = parent;
    public bool IsFunction { get; } = isFunction;
    public string? FunctionName { get; } = functionName;
    public Dictionary<string, VarInfo> Variables { get; } = new(StringComparer.Ordinal);
}

internal sealed class VarInfo
{
    public required string Name { get; init; }
    public required StaticType Type { get; set; }
    public bool IsExplicit { get; init; }
    public bool IsDynamicBoundary { get; init; }
    public bool IsMutable { get; set; }
    public bool IsFieldOrProperty { get; init; }
    public bool IsConst { get; init; }
    public string Identity { get; init; } = string.Empty;
    public string ScopeIdentity { get; init; } = string.Empty;
    public SourcePosition Position { get; init; }
    public int Depth { get; init; }
    public bool IsStable => !IsMutable && !IsFieldOrProperty;

    public VarInfo Clone() => new()
    {
        Name = Name,
        Type = Type,
        IsExplicit = IsExplicit,
        IsDynamicBoundary = IsDynamicBoundary,
        IsMutable = IsMutable,
        IsFieldOrProperty = IsFieldOrProperty,
        IsConst = IsConst,
        Identity = Identity,
        ScopeIdentity = ScopeIdentity,
        Position = Position,
        Depth = Depth
    };
}

internal sealed class FlowState
{
    public Dictionary<string, VarInfo> Variables { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, string> Aliases { get; } = new(StringComparer.Ordinal);
    public HashSet<string> ProvenNonNull { get; } = new(StringComparer.Ordinal);
    public HashSet<string> ProvenNull { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, StaticType> NarrowedTypes { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, Runtime.Contracts.ContractScalar?> KnownScalars { get; } = new(StringComparer.Ordinal);
    /// <summary>已知条件证明当前路径不会执行，规约调用不报告确定违反。</summary>
    public bool ContractUnreachable { get; set; }
    public bool Terminated { get; set; }
    public bool Breaks { get; set; }
    public bool Continues { get; set; }
    public bool HasAwait { get; set; }

    public FlowState Clone()
    {
        var clone = new FlowState { Terminated = Terminated, Breaks = Breaks, Continues = Continues, HasAwait = HasAwait };
        foreach (var pair in Variables) clone.Variables[pair.Key] = pair.Value.Clone();
        foreach (var pair in Aliases) clone.Aliases[pair.Key] = pair.Value;
        clone.ProvenNonNull.UnionWith(ProvenNonNull);
        clone.ProvenNull.UnionWith(ProvenNull);
        foreach (var pair in NarrowedTypes) clone.NarrowedTypes[pair.Key] = pair.Value;
        foreach (var pair in KnownScalars) clone.KnownScalars[pair.Key] = pair.Value;
        clone.ContractUnreachable = ContractUnreachable;
        return clone;
    }

    public void CopyFrom(FlowState other)
    {
        Variables.Clear();
        foreach (var pair in other.Variables) Variables[pair.Key] = pair.Value.Clone();
        Aliases.Clear();
        foreach (var pair in other.Aliases) Aliases[pair.Key] = pair.Value;
        ProvenNonNull.Clear();
        ProvenNonNull.UnionWith(other.ProvenNonNull);
        ProvenNull.Clear();
        ProvenNull.UnionWith(other.ProvenNull);
        NarrowedTypes.Clear();
        foreach (var pair in other.NarrowedTypes) NarrowedTypes[pair.Key] = pair.Value;
        KnownScalars.Clear();
        foreach (var pair in other.KnownScalars) KnownScalars[pair.Key] = pair.Value;
        ContractUnreachable = other.ContractUnreachable;
        Terminated = other.Terminated;
        Breaks = other.Breaks;
        Continues = other.Continues;
        HasAwait = other.HasAwait;
    }

    public static FlowState Merge(FlowState fallthrough, FlowState branch)
    {
        var result = new FlowState();
        foreach (var pair in fallthrough.Variables)
        {
            if (branch.Variables.TryGetValue(pair.Key, out var other))
            {
                var merged = pair.Value;
                if (merged.Type.IsUnknown && !other.Type.IsUnknown) merged = other;
                result.Variables[pair.Key] = merged.Clone();
            }
            else
            {
                result.Variables[pair.Key] = pair.Value.Clone();
            }
        }

        foreach (var pair in branch.Variables)
        {
            if (!result.Variables.ContainsKey(pair.Key))
                result.Variables[pair.Key] = pair.Value.Clone();
        }

        foreach (var pair in fallthrough.Aliases)
        {
            if (!branch.Aliases.TryGetValue(pair.Key, out var otherTarget)) continue;
            if (string.Equals(pair.Value, otherTarget, StringComparison.Ordinal))
                result.Aliases[pair.Key] = pair.Value;
        }

        foreach (var key in fallthrough.ProvenNonNull)
        {
            if (branch.ProvenNonNull.Contains(key)) result.ProvenNonNull.Add(key);
        }

        foreach (var key in fallthrough.ProvenNull)
        {
            if (branch.ProvenNull.Contains(key)) result.ProvenNull.Add(key);
        }

        foreach (var (key, value) in fallthrough.KnownScalars)
        {
            if (value is not null && branch.KnownScalars.TryGetValue(key, out var other) &&
                other is not null && value.Value.Equals(other.Value))
                result.KnownScalars[key] = value;
        }

        foreach (var pair in fallthrough.NarrowedTypes)
        {
            if (branch.NarrowedTypes.TryGetValue(pair.Key, out var otherType) && pair.Value.Equals(otherType))
                result.NarrowedTypes[pair.Key] = pair.Value;
        }

        result.ContractUnreachable = fallthrough.ContractUnreachable && branch.ContractUnreachable;
        result.Terminated = fallthrough.Terminated && branch.Terminated;
        result.Breaks = fallthrough.Breaks && branch.Breaks;
        result.Continues = fallthrough.Continues && branch.Continues;
        result.HasAwait = fallthrough.HasAwait || branch.HasAwait;

        // Merged proof withdrawal: a variable proven in only one branch is not proven.
        foreach (var key in result.ProvenNonNull.ToList())
        {
            if (fallthrough.Terminated && !branch.Terminated)
            {
                if (!branch.ProvenNonNull.Contains(key)) result.ProvenNonNull.Remove(key);
            }
            else if (branch.Terminated && !fallthrough.Terminated)
            {
                if (!fallthrough.ProvenNonNull.Contains(key)) result.ProvenNonNull.Remove(key);
            }
        }

        return result;
    }
}

internal sealed class FunctionDecl(
    string name,
    FunctionSyntax syntax,
    string uri,
    bool isTopLevel,
    string? methodOwner,
    List<LangId> parameters,
    List<string> genericParameters,
    string? returnAnnotation,
    bool isAsync,
    SourcePosition position,
    int declarationId)
{
    public string Name { get; } = name;
    public FunctionSyntax Syntax { get; } = syntax;

    /// <summary>绑定规约时使用的原始方法/函数语法节点（类方法副本可能换了带修饰符的 Id）。</summary>
    public FunctionSyntax ContractSyntax { get; init; } = syntax;

    public string Uri { get; } = uri;
    public bool IsTopLevel { get; } = isTopLevel;
    public string? MethodOwner { get; } = methodOwner;
    public List<LangId> Parameters { get; } = parameters;
    public List<string> GenericParameters { get; } = genericParameters;
    public string? ReturnAnnotation { get; } = returnAnnotation;
    public bool IsAsync { get; } = isAsync;
    public SourcePosition Position { get; } = position;
    public int DeclarationId { get; } = declarationId;
    public string? SnapshotIdentity { get; set; }
    public string Identity => SnapshotIdentity ?? $"{Uri}#{MethodOwner ?? "<module>"}.{Name}/{Parameters.Count}/{DeclarationId}";
    public StaticType? CachedInferredReturn { get; set; }
    public bool ReturnInferenceInProgress { get; set; }
    public StaticType ReturnType => StaticType.Parse(ReturnAnnotation);
    public IReadOnlyList<StaticType> ParameterTypes => [.. Parameters.Select(p => StaticType.Parse(p.AssumptionType))];

    public FunctionDecl WithImportedName(string newName, string importingUri)
        => new(newName, Syntax, Uri, IsTopLevel, MethodOwner, Parameters, GenericParameters, ReturnAnnotation,
            IsAsync, Position, DeclarationId)
        {
            SnapshotIdentity = SnapshotIdentity,
            ContractSyntax = ContractSyntax
        };
}

internal sealed class ClassDecl(
    string name,
    ClassSyntax syntax,
    List<RecordFieldSyntax> recordFields,
    Dictionary<string, FieldDecl> fields,
    List<FunctionDecl> methods,
    SourcePosition position,
    string uri,
    bool isRecord)
{
    public string Name { get; } = name;
    public ClassSyntax Syntax { get; } = syntax;
    public List<RecordFieldSyntax> RecordFields { get; } = recordFields;
    public Dictionary<string, FieldDecl> Fields { get; } = fields;
    public List<FunctionDecl> Methods { get; } = methods;
    public SourcePosition Position { get; } = position;
    public string Uri { get; } = uri;
    public bool IsRecord { get; } = isRecord;
    public string? SnapshotIdentity { get; set; }
    public string Identity => SnapshotIdentity ?? $"{Uri}#{Name}";
}

internal sealed record FieldDecl(
    string Name,
    StaticType Type,
    SourcePosition Position,
    bool IsRequired,
    bool IsProperty,
    bool IsPublic,
    string Owner)
{
    public string Identity => $"{Owner}.{Name}";
}

internal sealed record EnumMemberDecl(string Name, int Value, SourcePosition Position);

internal sealed class EnumDecl(
    string name,
    List<EnumMemberDecl> members,
    SourcePosition position,
    string uri,
    bool openDomain)
{
    public string Name { get; } = name;
    public List<EnumMemberDecl> Members { get; } = members;
    public SourcePosition Position { get; } = position;
    public string Uri { get; } = uri;
    public bool OpenDomain { get; } = openDomain;
    public string? SnapshotIdentity { get; set; }
    public string Identity => SnapshotIdentity ?? $"{Uri}#{Name}";

    public EnumDecl WithAliasedName(string alias)
        => new(alias, Members, Position, Uri, OpenDomain) { SnapshotIdentity = SnapshotIdentity };
}

internal sealed class FunctionContext
{
    public required string Name { get; init; }
    public required string Identity { get; init; }
    public required StaticType DeclaredReturn { get; init; }
    public required bool IsAsync { get; init; }
    public required string ScopeIdentity { get; init; }
    public bool IsLambda { get; init; }
    /// <summary>会被嵌套闭包访问、因而不能静态跟踪取值的名字。</summary>
    public IReadOnlySet<string> UnstableNames { get; init; } = new HashSet<string>();
    public HashSet<string> CapturedWrites { get; } = new(StringComparer.Ordinal);
    public HashSet<string> AssignedNames { get; } = new(StringComparer.Ordinal);
    public List<StaticType> ReturnTypes { get; } = [];
}

internal sealed class ModuleInfoSnapshot
{
    public Dictionary<string, List<FunctionDecl>> Functions { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, ClassDecl> Classes { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, EnumDecl> Enums { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, VarInfo> Globals { get; } = new(StringComparer.Ordinal);
    public TypeCheckSelection? Selection { get; set; }
    public IReadOnlyList<FileHeaderDirectiveInfo> HeaderDirectives { get; set; } = [];
}
