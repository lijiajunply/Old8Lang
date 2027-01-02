using System.Globalization;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.Error;
using Old8Lang.LangParser;
using Old8Lang.Syntax;

namespace Old8Lang.Compiler.Roslyn.Transpilation;

/// <summary>转译生成的模块描述。</summary>
public sealed record TranspiledModule(
    string CSharpSource,
    string Namespace,
    string ClassName,
    string EntryTypeFullName);

/// <summary>
/// 真实 C# 14 转译器：按 AST 语句/表达式直接生成原生 C# 代码，
/// 动态语义调用 Runtime 的 IlDynamicIntrinsics / IlBuiltInBridge 原语，不经过解释器执行 AST。
/// </summary>
public sealed partial class CSharpTranspiler
{
    public const string GeneratedNamespace = "Old8Lang.Compiler.Roslyn.Generated";
    public const string DefaultModuleClassName = "__Old8Module";

    private readonly BlockStatement _program;
    private readonly string _sourcePath;
    private readonly string _moduleId;
    private string _modulePrefix;
    private readonly string _moduleClassName;
    private readonly RoslynPersistedOptions? _persisted;
    private readonly ClassGraphFacts? _classFacts;
    private readonly DeferredStaticFieldRegistry? _deferredStaticFields;
    private readonly bool _isRootModule;
    private readonly ModuleImportBindings _imports;
    private readonly IReadOnlyList<ChildModuleInfo> _childModules;
    private readonly Old8Lang.ModuleSystem.StandardLibrary.StandardLibraryCatalog _standardLibraries;
    private readonly Old8Lang.Interpreter.ILangInterpreter? _interpreter;
    private readonly Stack<Dictionary<string, LocalSlot>> _scopes = new();
    private readonly HashSet<string> _deletedNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> _topLevelAssignedInEmit = new(StringComparer.Ordinal);
    private readonly HashSet<string> _lockedNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> _lockedWrappers = new(StringComparer.Ordinal);
    private VariableSlotPlan _plan = null!;
    private int _localCounter;
    private string _managerExpression = "context.Context";

    private sealed record LocalSlot(string CSharpName, bool HasDeletion, string AliveName, string? AnnotationName = null, bool IsConst = false, string? AnnotationText = null, string? ClrType = null, string? ClassType = null, bool IsPrivateList = false);

    public CSharpTranspiler(BlockStatement program, string sourcePath, CSharpTranspilerOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(program);
        _program = program;
        _sourcePath = sourcePath ?? string.Empty;
        _moduleId = options?.ModuleId ?? "root";
        _modulePrefix = options?.ModulePrefix ?? string.Empty;
        _isRootModule = options?.IsRootModule ?? true;
        _imports = options?.Imports ?? new ModuleImportBindings();
        _childModules = options?.ChildModules ?? [];
        _standardLibraries = options?.StandardLibraries ??
                             Old8Lang.ModuleSystem.StandardLibrary.StandardLibraryRegistry.DefaultCatalog;
        _interpreter = options?.Interpreter;
        _moduleClassName = options?.ModuleClassName ?? DefaultModuleClassName;
        _persisted = options?.Persisted;
        _classFacts = options?.ClassFacts;
        _deferredStaticFields = options?.DeferredStaticFields;
        _coverage = BeginCoverage(_sourcePath, program);
    }

    // 开关按异步上下文可变；一次转译内必须取同一值。
    private readonly bool _typedLowering = Old8Lang.Runtime.Options.IlCompilerOptions.TypedLoweringEnabled;

    private bool _initialized;

    private void EnsureInitialized()
    {
        if (_initialized) return;
        _initialized = true;
        RoslynFrontendValidation.ValidateFunctionAnnotations(_program);
        _plan = VariableSlotPlanner.Plan(_program);
        if (_isRootModule && _imports.Variables.Count > 0)
        {
            var topLevel = new Dictionary<string, VariableSlotInfo>(_plan.TopLevel, StringComparer.Ordinal);
            foreach (var name in _imports.Variables.Keys)
            {
                var hasDeletion = topLevel.TryGetValue(name, out var existing) && existing.HasDeletion;
                topLevel[name] = new VariableSlotInfo(name, "object?", VariableSlotKind.PolymorphicObject, hasDeletion);
            }

            _plan = new VariableSlotPlan(topLevel);
        }

        CollectDeletedNames(_program);
        CollectLockedNames(_program);
        _managerExpression = "__manager";
        InitializeStandardImports();
        InitializeExterns();
        InitializeClasses();
        InitializeEnums();
        InitializeFunctions();
        InitializeExtensions();
        InitializeConstants();
        ResetScopes();
        PlanClassLayouts();
        PlanTopLevelLambdas();
        PlanFunctionSignatures();
        ResetScopes();
    }

    public TranspiledModule Transpile()
    {
        EnsureInitialized();

        var writer = new CSharpSourceWriter();
        writer.WriteLine("// <auto-generated />");
        writer.WriteLine("#nullable enable");
        var ns = _persisted?.Namespace;
        var hasNamespace = !string.IsNullOrWhiteSpace(ns);
        if (hasNamespace)
        {
            writer.WriteLine("namespace " + ns);
            writer.WriteLine("{");
            writer.Indent();
        }
        writer.WriteLine("[global::System.CodeDom.Compiler.GeneratedCode(\"Old8Lang.Compiler.Roslyn\", \"1.0\")]");
        writer.WriteLine($"public sealed class {_moduleClassName} : global::Old8Lang.Runtime.Contracts.IOld8CompiledModule");
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("private global::Old8Lang.Runtime.Contracts.IRuntimeContext __manager = null!;");
        WriteModuleMembers(writer);
        WriteModuleSupport(writer);
        if (_isRootModule) WriteRootExecuteMethod(writer);
        else WriteChildExecuteMethod(writer);
        WriteExportGlobals(writer);
        if (_persisted is not null && _isRootModule) WritePersistedApi(writer, _persisted);
        writer.Dedent();
        writer.WriteLine("}");
        if (hasNamespace)
        {
            writer.Dedent();
            writer.WriteLine("}");
        }
        if (_persisted is not null && _isRootModule) WritePersistedWrappers(writer, _persisted);
        var fullName = hasNamespace ? $"{ns}.{_moduleClassName}" : _moduleClassName;
        return new TranspiledModule(writer.ToSource(), ns ?? string.Empty, _moduleClassName, fullName);
    }

    public void WriteModuleMembers(CSharpSourceWriter writer)
    {
        EnsureInitialized();
        ResetScopes();
        _managerExpression = "__manager";
        _globalPrefix = string.Empty;
        WriteFields(writer);
        WriteStaticClassFields(writer);
        WriteDecoratedFunctionFields(writer);
        WriteClasses(writer);
    }

    public void WriteModuleSupport(CSharpSourceWriter writer)
    {
        EnsureInitialized();
        ResetScopes();
        _managerExpression = "__manager";
        _globalPrefix = string.Empty;
        EmitDeferredStaticFieldAccessors(writer);
        WriteClassSupportMethods(writer);
        WriteTopLevelFunctions(writer);
        WriteExtensionMethods(writer);
    }

    public void WriteChildExecuteMethod(CSharpSourceWriter writer)
    {
        EnsureInitialized();
        writer.WriteLine();
        writer.WriteLine($"private void __exec_{_moduleId}()");
        writer.WriteLine("{");
        writer.Indent();
        ResetScopes();
        PushScope();
        _functionDepth = 0;
        _inAsyncFunction = false;
        _managerExpression = "__manager";
        _globalPrefix = string.Empty;
        _topLevelAssignedInEmit.Clear();
        WriteReflectionMetadataRegistrations(writer);
        EmitModuleBody(writer);
        writer.Dedent();
        writer.WriteLine("}");
        WriteModuleAdapters(writer);
    }

    public void WriteRootExecuteMethod(CSharpSourceWriter writer)
    {
        EnsureInitialized();
        ResetScopes();
        PushScope();
        _functionDepth = 0;
        _inAsyncFunction = false;
        _managerExpression = "__manager";
        _globalPrefix = string.Empty;
        _topLevelAssignedInEmit.Clear();
        writer.WriteLine();
        if (_persisted is null)
        {
            writer.WriteLine("public void Execute(global::Old8Lang.Runtime.Contracts.IlExecutionContext context)");
        }
        else
        {
            writer.WriteLine("private void __ExecuteCore(global::Old8Lang.Runtime.Contracts.IlExecutionContext context)");
        }
        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("__manager = context.Context;");
        writer.WriteLine("using var __writerContext = global::Old8Lang.Runtime.IlSupport.RuntimeGlobalWriter.PushContext(context.Context, context.Globals);");
        EmitAliasSnapshotRegistrations(writer);
        WriteReflectionMetadataRegistrations(writer);
        foreach (var child in _childModules)
        {
            writer.WriteLine($"__exec_{child.ModuleId}();");
        }

        EmitModuleBody(writer);
        writer.Dedent();
        writer.WriteLine("}");
        WriteModuleAdapters(writer);
        if (_persisted is not null)
        {
            writer.WriteLine();
            writer.WriteLine("void global::Old8Lang.Runtime.Contracts.IOld8CompiledModule.Execute(" +
                             "global::Old8Lang.Runtime.Contracts.IlExecutionContext context) => __ExecuteCore(context);");
        }
    }

    private void EmitModuleBody(CSharpSourceWriter writer)
    {
        DeclareHoistedLocals(writer, _program);
        EmitUserTypeRegistration(writer);
        EmitDecoratedFunctionInitializers(writer);
        EmitExtensionRegistrations(writer);
        EmitStaticFieldInitializers(writer);
        if (_isRootModule)
        {
            EmitImportedVariableInitializers(writer);
        }
        foreach (var statement in _program.ImportStatements)
        {
            if (statement is FuncInit or AsyncFuncInit or ClassInit or ExtensionDeclaration or EnumInit
                or ImportStatement or NativeStatement or ExternStatement)
            {
                continue;
            }

            throw Unsupported($"R1 转译器暂不支持声明 {statement.GetType().Name}", statement.Position);
        }

        _definiteTopLevel.Clear();
        _straightLineTopLevel = true;
        EmitStatements(writer, _program.OtherStatements);
        _straightLineTopLevel = false;
        EmitPendingFunctions(writer);
        _definiteTopLevel.Clear();
        writer.WriteRaw("#line default\n");
    }

    private void EmitImportedVariableInitializers(CSharpSourceWriter writer)
    {
        foreach (var (localName, symbol) in _imports.Variables)
        {
            var target = GlobalFieldName(localName);
            var source = ProviderMember(symbol, "__g_" + symbol.Name);
            writer.WriteLine($"{target} = {source};");
            writer.WriteLine($"{GlobalInitName(localName)} = true;");
            _topLevelAssignedInEmit.Add(localName);
        }
    }

    private string ProviderMember(ImportedModuleSymbol symbol, string rawName) =>
        $"{_globalPrefix}{symbol.ModulePrefix}{CSharpIdentifierEscaper.Escape(rawName)}";

    private string ProviderMember(ImportedModuleRef module, string rawName) =>
        $"{_globalPrefix}{module.ModulePrefix}{CSharpIdentifierEscaper.Escape(rawName)}";

    private string ModuleMemberVisibility => _isRootModule ? "private" : "private";

    private void WriteFields(CSharpSourceWriter writer)
    {
        var visibility = ModuleMemberVisibility;
        foreach (var slot in _plan.TopLevel.Values)
        {
            writer.WriteLine($"{visibility} {slot.CSharpType} {FieldName(slot.Name)};");
            writer.WriteLine($"{visibility} string? {AnnotationFieldName(slot.Name)};");
            writer.WriteLine($"{visibility} bool {GlobalInitName(slot.Name)};");
            if (slot.HasDeletion)
            {
                writer.WriteLine($"{visibility} bool {AliveName(slot.Name)} = true;");
            }
        }

        if (_plan.TopLevel.Count > 0) writer.WriteLine();
    }

    public void WriteExportGlobals(CSharpSourceWriter writer)
    {
        writer.WriteLine();
        writer.WriteLine("public void ExportGlobals(global::Old8Lang.Runtime.Contracts.IModuleGlobalStore target)");
        writer.WriteLine("{");
        writer.Indent();
        if (!_isRootModule)
        {
            writer.Dedent();
            writer.WriteLine("}");
            return;
        }

        var lambdaVariables = TopLevelLambdaVariables();
        foreach (var slot in _plan.TopLevel.Values)
        {
            var value = lambdaVariables.Contains(slot.Name) ? ExportedFunctionValue(slot) : FieldName(slot.Name);
            writer.WriteLine(
                $"global::Old8Lang.Runtime.IlSupport.RuntimeGlobalWriter.{(_typedLowering && slot.CSharpType == "int" ? "WriteInt" : "Write")}(target, " +
                $"{CSharpLiteralEncoder.String(slot.Name)}, {value});");
        }

        writer.Dedent();
        writer.WriteLine("}");
    }

    private void EmitStatements(CSharpSourceWriter writer, IEnumerable<OldStatement> statements)
    {
        foreach (var statement in statements)
        {
            EmitStatement(writer, statement);
        }
    }

    private void EmitStatement(CSharpSourceWriter writer, OldStatement statement)
    {
        if (_typedLowering)
        {
            EmitLoweredStatement(writer, statement);
            return;
        }

        var outerPosition = _statementPosition;
        if (statement.Position.Line > 0)
        {
            _statementPosition = statement.Position;
            writer.WriteLine(LocationMark(statement.Position));
            WriteLineDirective(writer, statement.Position);
        }

        EmitStatementCore(writer, statement);
        _statementPosition = outerPosition;
    }

    private void EmitStatementCore(CSharpSourceWriter writer, OldStatement statement)
    {
        EmitCoverageHit(writer, statement);
        switch (statement)
        {
            case SetStatement set when set.Value is ResultPropagationExpression propagation:
            {
                if (set.Id is { } targetId && FindLocalInCurrentFunction(targetId.IdName) is null &&
                    (FindLocal(targetId.IdName) is not null ||
                     _plan.TopLevel.ContainsKey(targetId.IdName) ||
                     _imports.Variables.ContainsKey(targetId.IdName) ||
                     _imports.ModuleAliases.ContainsKey(targetId.IdName)))
                {
                    throw new TypeError(propagation.Position, "单个局部变量", targetId.IdName,
                        "Result 传播只能写入当前函数的局部变量，不能写入全局、导入或外层变量");
                }
                var lowered = Old8Lang.Execution.ResultPropagationLowering.Lower(
                    set, propagation, _currentReturnAnnotation, set.Position, IsBuiltinResultDeclaration());
                foreach (var loweredStatement in lowered)
                    EmitStatement(writer, loweredStatement);
                break;
            }
            case SetStatement set:
                EmitSet(writer, set);
                break;
            case FuncRunStatement { Expression: not null } run:
                writer.WriteLine(ExpressionStatement(run.Expression));
                break;
            case IfStatement ifStatement:
                EmitIf(writer, ifStatement);
                break;
            case WhileStatement whileStatement:
                EmitWhile(writer, whileStatement);
                break;
            case AsyncScopeStatement asyncScope:
                EmitAsyncScope(writer, asyncScope);
                break;
            case ForInStatement forIn:
                EmitForIn(writer, forIn);
                break;
            case AsyncForInStatement asyncForIn:
                EmitAsyncForIn(writer, asyncForIn);
                break;
            case ForStatement forStatement:
                EmitFor(writer, forStatement);
                break;
            case BreakStatement:
                writer.WriteLine(_inFinally && _loopDepth <= _finallyLoopDepth
                    ? EmitFinallyControlSignal("Break")
                    : "break;");
                break;
            case ContinueStatement:
                writer.WriteLine(_inFinally && _loopDepth <= _finallyLoopDepth
                    ? EmitFinallyControlSignal("Continue")
                    : "continue;");
                break;
            case DelStatement del:
                EmitDel(writer, del);
                break;
            case BlockStatement block:
                EmitBlock(writer, block);
                break;
            case ReturnStatement returnStatement:
                EmitReturn(writer, returnStatement);
                break;
            case FuncInit or AsyncFuncInit or ClassInit or ExtensionDeclaration or EnumInit
                or NativeStatement or ExternStatement or ImportStatement or TypeAliasDeclaration:
                break;
            case TryStatement tryStatement:
                EmitTry(writer, tryStatement);
                break;
            case SwitchStatement switchStatement:
                EmitSwitch(writer, switchStatement);
                break;
            case SelectStatement selectStatement:
                EmitSelect(writer, selectStatement);
                break;
            case DeferStatement deferStatement:
                EmitDefer(writer, deferStatement);
                break;
            case UsingStatement usingStatement:
                EmitUsing(writer, usingStatement);
                break;
            case YieldStatement yieldStatement:
                EmitYield(writer, yieldStatement);
                break;
            case ThrowStatement throwStatement:
                EmitThrow(writer, throwStatement);
                break;
            default:
                throw Unsupported($"R1 转译器暂不支持语句 {statement.GetType().Name}", statement.Position);
        }
    }

    private string EmitFinallyControlSignal(string kind)
    {
        var throwSignal =
            $"throw global::Old8Lang.Runtime.IlSupport.IlControlSignalException.{kind}();";
        if (_finallyExceptionGuard is null)
        {
            return throwSignal;
        }

        if (_finallyDoneLabel is null)
        {
            return _pendingFinallySignal is null
                ? $"if (!{_finallyExceptionGuard}) {throwSignal}"
                : $"if (!{_finallyExceptionGuard} && ({_pendingFinallySignal} is null || " +
                  $"{_pendingFinallySignal}.Kind != global::Old8Lang.Runtime.IlSupport.IlControlKind.Return)) {throwSignal}";
        }

        if (_pendingFinallySignal is null)
        {
            return $"if (!{_finallyExceptionGuard}) {throwSignal} else goto {_finallyDoneLabel};";
        }

        return $"if ({_finallyExceptionGuard} || ({_pendingFinallySignal} is not null && " +
               $"{_pendingFinallySignal}.Kind == global::Old8Lang.Runtime.IlSupport.IlControlKind.Return)) " +
               $"goto {_finallyDoneLabel}; {throwSignal}";
    }

    private void EmitBlock(CSharpSourceWriter writer, BlockStatement block)
    {
        writer.WriteLine("{");
        writer.Indent();
        PushScope();
        try
        {
            PreRegisterFunctions(block);
            EmitBlockLocals(writer, block);
            EmitStatements(writer, block.ImportStatements);
            EmitStatements(writer, block.OtherStatements);
            EmitPendingFunctions(writer);
        }
        finally
        {
            PopScope();
            writer.Dedent();
            writer.WriteLine("}");
        }
    }

    private void EmitBlockLocals(CSharpSourceWriter writer, BlockStatement block)
    {
        foreach (var statement in block.OtherStatements)
        {
            if (statement is SetStatement { Id: { } id } set && id.IdName != "_" && FindLocal(id.IdName) is null)
            {
                if (_currentClassName is not null && _classes.TryGetValue(_currentClassName, out var currentClass) &&
                    TryFindMember(currentClass, id.IdName, out var classField, out _, out _) && classField is not null)
                {
                    continue;
                }

                if (!_isRootModule && _imports.Variables.ContainsKey(id.IdName))
                {
                    continue;
                }

                var shadowsTopLevel = _plan.TopLevel.ContainsKey(id.IdName) && _functionDepth > 0 &&
                                      !string.IsNullOrEmpty(id.AssumptionType);
                if (!_plan.TopLevel.ContainsKey(id.IdName) || shadowsTopLevel)
                {
                    var declaredSlot = DeclareLocal(writer, id.IdName, id.AssumptionType);
                    var className = ExtractConstructorClass(set.Value);
                    if (className is not null && _classes.TryGetValue(className, out var constructorClass))
                        RecordLocalClassType(declaredSlot, constructorClass, set.Value);
                }
            }
        }

        DeclareTryHoistedLocals(writer, block);
    }
}
