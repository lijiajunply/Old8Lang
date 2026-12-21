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

/// <summary>
/// 语义分析器 - 基于 AST、词法作用域链与工作区索引执行语义诊断：
/// 1. 作用域感知的未定义符号检测；
/// 2. 同作用域重复定义检测；
/// 3. 显式类型注解赋值、return 返回值与函数/方法调用参数的类型不匹配检测；
/// 4. 未使用的局部变量警告；
/// 5. 已知用户类上的成员不存在、静态/实例误用与可见性违规检测；
/// 6. 跨文件导入解析与跨文件符号/类型检查。
/// </summary>
public partial class SemanticAnalyzer(DocumentParseResult document, WorkspaceIndex? workspaceIndex = null)
{
    private const string DiagnosticSource = "Old8Lang Semantic";

    private static readonly HashSet<string> BuiltInTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "int", "double", "string", "bool", "char", "void", "any", "var", "object", "null", "function",
        "list", "dict", "dictionary", "tuple", "array", "set", "task", "thread", "channel",
        "comparable", "equatable", "cloneable", "disposable", "iterable", "enumerable",
        "icomparable", "iequatable", "icloneable", "idisposable"
    };

    private static readonly HashSet<string> BuiltInRuntimeNamespaces = new(StringComparer.OrdinalIgnoreCase)
    {
        "Task", "Thread", "Channel", "Mutex", "Semaphore", "AtomicInt", "ReadWriteLock",
        "CountDownLatch", "CyclicBarrier", "CancellationTokenSource", "Lock", "Assert",
        "Math", "OS", "File", "Time", "Terminal", "Json", "Csv", "Crypto", "Vector", "Regex",
        "ColorfulTerminal", "TemplateEngine", "AssertLib", "CollectionLib", "MockLib", "TestRunner",
        "Net", "Http", "Socket", "WebSocket", "Database", "Sqlite", "MySql", "Postgres",
        "Serialization", "Protobuf", "MessagePack", "ML", "MachineLearning"
    };

    private static readonly HashSet<string> UniversalObjectMethods = new(StringComparer.OrdinalIgnoreCase)
    {
        "ToStr", "ToString", "GetType", "Equals", "HashCode", "GetHashCode",
        "ToInt", "ToDouble", "ToBool", "ToChar", "Dispose", "Clone"
    };

    private readonly List<DiagnosticInfo> _diagnostics = [];
    private readonly HashSet<SymbolInfo> _readSymbols = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, SymbolInfo> _importedSymbols = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, SymbolInfo>> _importedModules = new(StringComparer.Ordinal);
    private readonly HashSet<string> _knownExternalModules = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _reportedSpeculativeNames = new(StringComparer.Ordinal);

    private SymbolScope? _rootScope;
    private Dictionary<string, SymbolInfo> _combinedSymbols = new(StringComparer.Ordinal);
    private HashSet<string> _builtInFunctions = new(StringComparer.OrdinalIgnoreCase);
    private bool _duplicatesChecked;
    private BindingResolver? _bindingResolver;
    private IndexedFile? _currentIndexedFile;

    /// <summary>
    /// 执行完整语义分析并返回诊断列表。
    /// </summary>
    public List<DiagnosticInfo> Analyze()
    {
        _diagnostics.Clear();
        _readSymbols.Clear();
        _importedSymbols.Clear();
        _importedModules.Clear();
        _knownExternalModules.Clear();
        _reportedSpeculativeNames.Clear();
        _duplicatesChecked = false;

        if (document.Ast == null)
        {
            return _diagnostics;
        }

        // 确保全局函数注册表已初始化
        _builtInFunctions = ExtractBuiltInFunctionNames();

        // 确保存在词法作用域树（兼容手工构造 DocumentParseResult 的旧单测）
        _rootScope = document.RootScope;
        if (_rootScope == null)
        {
            var builder = new SymbolTableBuilder(document.Uri, document.Tokens);
            _rootScope = builder.BuildWithScope(document.Ast);
        }

        // 与定义、引用、补全、重命名共用同一套绑定解析（项目、实际 import 与模块导出）
        _bindingResolver = BindingResolver.ForDocument(document, workspaceIndex);
        _currentIndexedFile = _bindingResolver.FindFileByUri(document.Uri);

        // 1. 解析跨文件 import 与工作区符号
        CollectImports(document.Ast);
        BuildCombinedSymbolTable();

        // 2. 检查同作用域重复定义
        CollectDuplicateDefinitionDiagnostics();

        // 3. 基于 AST 与作用域链遍历语句与表达式
        AnalyzeBlock(document.Ast, _rootScope, enclosingCallable: null, activeGenerics: []);

        // 4. 与解释器/IL/VM 共用的 try-else 确定赋值检查
        CollectTryElseDefiniteAssignmentDiagnostics();

        // 5. 检查未使用的局部变量
        CheckUnusedLocalVariables(_rootScope);

        // 6. 与内置 nameof 上下文语法重名的用户函数给出迁移提示
        ReportNameOfFunctionConflict();

        return _diagnostics;
    }

    /// <summary>每次调用生成独立快照，反映 GlobalFunctionRegistry 的运行时注册/注销。</summary>
    internal static HashSet<string> ExtractBuiltInFunctionNames()
    {
        GlobalFunctionInitializer.EnsureInitialized();
        var names = new HashSet<string>(
            GlobalFunctionRegistry.Instance.GetAllFunctionNames(),
            StringComparer.OrdinalIgnoreCase);
        foreach (var nativeName in NativeLibraryRegistry.GetAllFunctionNames())
        {
            names.Add(nativeName);
        }

        return names;
    }

    /// <summary>供只读语义模型按每次 Build 取一次的内置名称快照，包含语言内置类型与运行时命名空间。</summary>
    internal static HashSet<string> ExtractBuiltInSymbolNames()
    {
        var names = ExtractBuiltInFunctionNames();
        names.UnionWith(BuiltInTypes);
        names.UnionWith(BuiltInRuntimeNamespaces);
        return names;
    }

    /// <summary>
    /// 检查同一作用域内的重复定义，并写入 document.Diagnostics（供独立调用的兼容入口）。
    /// </summary>
    public void CheckDuplicateDefinitions()
    {
        var added = CollectDuplicateDefinitionDiagnostics();
        if (added.Count > 0)
        {
            document.Diagnostics.AddRange(added);
        }
    }

    private void ReportNameOfFunctionConflict()
    {
        if (_rootScope is null)
            return;

        foreach (var symbol in _rootScope.Symbols.Values)
        {
            if (symbol.Kind != SymbolKind.Function ||
                !string.Equals(symbol.Name, "nameof", StringComparison.Ordinal))
                continue;

            _diagnostics.Add(new DiagnosticInfo
            {
                Severity = DiagnosticSeverity.Warning,
                Message = "存在用户函数 'nameof'：nameof(...) 会继续调用旧函数；重命名该函数后可使用内置 nameof 名称语法",
                Line = symbol.Location.Line,
                Column = symbol.Location.Column,
                Source = DiagnosticSource
            });
        }
    }

    private List<DiagnosticInfo> CollectDuplicateDefinitionDiagnostics()
    {
        if (_duplicatesChecked)
        {
            return [];
        }

        _duplicatesChecked = true;

        var rootScope = _rootScope ?? document.RootScope;
        if (rootScope == null && document.Ast != null)
        {
            var builder = new SymbolTableBuilder(document.Uri, document.Tokens);
            rootScope = builder.BuildWithScope(document.Ast);
            _rootScope = rootScope;
        }

        if (rootScope == null)
        {
            return [];
        }

        var added = new List<DiagnosticInfo>();

        foreach (var scope in rootScope.EnumerateAllScopes())
        {
            var groups = scope.AllDeclarations
                .Where(d => d.Kind is SymbolKind.Function or SymbolKind.Class or SymbolKind.Interface
                    or SymbolKind.Enum or SymbolKind.Method or SymbolKind.Property or SymbolKind.Field
                    or SymbolKind.Parameter)
                .GroupBy(d => d.Name, StringComparer.Ordinal);

            foreach (var group in groups)
            {
                var declarations = group.ToList();
                if (declarations.Count <= 1)
                {
                    continue;
                }

                // 类内同名方法若参数个数全部不同，属于合法重载，不报重复定义
                if (scope.Kind == ScopeKind.Class &&
                    declarations.All(d => d.Kind == SymbolKind.Method) &&
                    declarations.Select(d => d.Parameters.Count).Distinct().Count() == declarations.Count)
                {
                    continue;
                }

                foreach (var dup in declarations)
                {
                    var diagnostic = new DiagnosticInfo
                    {
                        Severity = DiagnosticSeverity.Error,
                        Message = $"符号 '{dup.Name}' 重复定义",
                        Line = dup.Location.Line + 1,
                        Column = dup.Location.Column,
                        Source = DiagnosticSource
                    };
                    _diagnostics.Add(diagnostic);
                    added.Add(diagnostic);
                }
            }
        }

        return added;
    }

    private void CollectTryElseDefiniteAssignmentDiagnostics()
    {
        if (document.Ast is null)
            return;

        try
        {
            TryElseDefiniteAssignmentValidator.Validate(document.Ast);
        }
        catch (SemanticError error)
        {
            _diagnostics.Add(new DiagnosticInfo
            {
                Severity = DiagnosticSeverity.Error,
                Message = error.Message,
                Line = error.Position.Line,
                Column = error.Position.Column,
                Source = DiagnosticSource
            });
        }
    }

    private void ReportCatchVariableShadowing(CatchClause clause, SymbolScope scope)
    {
        var variable = clause.Variable;
        if (variable is null || string.IsNullOrEmpty(variable.IdName))
            return;

        for (var current = scope; current is not null; current = current.Parent)
        {
            if (!current.Symbols.TryGetValue(variable.IdName, out var outer) ||
                outer.Kind is not (SymbolKind.Variable or SymbolKind.Parameter))
                continue;

            _diagnostics.Add(new DiagnosticInfo
            {
                Severity = DiagnosticSeverity.Warning,
                Message = $"catch 变量 '{variable.IdName}' 遮挡外层同名变量",
                Line = variable.Position.Line,
                Column = variable.Position.Column,
                Source = DiagnosticSource
            });
            return;
        }
    }

    private void CollectImports(BlockStatement ast)
    {
        if (_bindingResolver == null || _currentIndexedFile == null)
        {
            return;
        }

        foreach (var import in _currentIndexedFile.Imports)
        {
            if (import.IsDynamic)
            {
                continue;
            }

            var moduleName = import.ModuleName;
            if (string.IsNullOrWhiteSpace(moduleName))
            {
                continue;
            }

            if (IsStandardOrBuiltinModule(moduleName))
            {
                RegisterExternalModule(import, moduleName);
                continue;
            }

            var resolution = _bindingResolver.ResolveImport(_currentIndexedFile, import);
            var targetFile = resolution.TargetFile;
            if (targetFile != null)
            {
                BindImportedFileSymbols(import, moduleName, targetFile);
                continue;
            }

            // 仅对明确指向本地相对路径且当前文档在真实磁盘目录下时报告模块不存在，避免虚拟 URI 单测误报
            if (LooksLikeLocalFileImport(moduleName) && TryGetExistingDocumentDirectory(document.Uri, out _))
            {
                AddDiagnostic(
                    DiagnosticSeverity.Error,
                    $"无法解析导入的模块 '{moduleName}'",
                    new SourcePosition(import.ModuleNameLocation.Line + 1, import.ModuleNameLocation.Column));
            }
            else
            {
                // 无法定位具体文件时，至少把别名或选择导入名视为已知符号，避免连锁未定义误报
                RegisterExternalModule(import, moduleName);
            }
        }
    }

    private void RegisterExternalModule(ModuleImportInfo import, string moduleName)
    {
        _knownExternalModules.Add(moduleName);
        if (!string.IsNullOrEmpty(import.ModuleAlias))
        {
            _knownExternalModules.Add(import.ModuleAlias);
        }

        if (import.IsSelective)
        {
            foreach (var specifier in import.Specifiers)
            {
                var localName = specifier.Alias;
                if (!string.IsNullOrEmpty(localName))
                {
                    _knownExternalModules.Add(localName);
                }
            }
        }
    }

    private void BindImportedFileSymbols(ModuleImportInfo import, string moduleName, IndexedFile targetFile)
    {
        if (import.IsSelective)
        {
            foreach (var specifier in import.Specifiers)
            {
                var localName = specifier.Alias;
                if (targetFile.Symbols.TryGetValue(specifier.Name, out var exported))
                {
                    _importedSymbols[localName] = exported;
                }
                else
                {
                    AddDiagnostic(
                        DiagnosticSeverity.Error,
                        $"模块 '{moduleName}' 中不存在导出符号 '{specifier.Name}'",
                        new SourcePosition(specifier.NameLocation.Line + 1, specifier.NameLocation.Column));
                }
            }

            return;
        }

        if (!string.IsNullOrEmpty(import.ModuleAlias))
        {
            _importedModules[import.ModuleAlias] = targetFile.Symbols;
            return;
        }

        // 非选择性直接导入：将目标文件全部顶层符号导入当前文件可见集
        foreach (var (name, sym) in targetFile.Symbols)
        {
            _importedSymbols[name] = sym;
        }
    }

    private void BuildCombinedSymbolTable()
    {
        _combinedSymbols = new Dictionary<string, SymbolInfo>(StringComparer.Ordinal);
        foreach (var (name, sym) in _importedSymbols)
        {
            _combinedSymbols[name] = sym;
        }

        if (document.SymbolTable != null)
        {
            foreach (var (name, sym) in document.SymbolTable)
            {
                _combinedSymbols[name] = sym;
            }
        }
    }

    private void AnalyzeBlock(
        BlockStatement block,
        SymbolScope currentScope,
        SymbolInfo? enclosingCallable,
        HashSet<string> activeGenerics)
    {
        foreach (var stmt in block.ImportStatements)
        {
            AnalyzeStatement(stmt, currentScope, enclosingCallable, activeGenerics);
        }

        foreach (var stmt in block.OtherStatements)
        {
            AnalyzeStatement(stmt, currentScope, enclosingCallable, activeGenerics);
        }

        CheckProvableDeletedReads(block.OtherStatements, currentScope);
    }

    private void AnalyzeStatement(
        IOldLangTree statement,
        SymbolScope currentScope,
        SymbolInfo? enclosingCallable,
        HashSet<string> activeGenerics)
    {
        switch (statement)
        {
            case FuncInit funcInit:
            {
                var funcSymbol = funcInit.Id != null && currentScope.Symbols.TryGetValue(funcInit.Id.IdName, out var sym)
                    ? sym
                    : null;
                var funcScope = FindChildScopeForOwner(currentScope, ScopeKind.Function, funcSymbol)
                                ?? FindChildScopeAt(currentScope, funcInit.Position);
                var nextGenerics = ExtendGenerics(activeGenerics, funcSymbol?.GenericParameters);
                AnalyzeBlock(funcInit.Body, funcScope, funcSymbol, nextGenerics);
                break;
            }

            case AsyncFuncInit asyncFuncInit:
            {
                var funcSymbol = asyncFuncInit.Id != null && currentScope.Symbols.TryGetValue(asyncFuncInit.Id.IdName, out var sym)
                    ? sym
                    : null;
                var funcScope = FindChildScopeForOwner(currentScope, ScopeKind.Function, funcSymbol)
                                ?? FindChildScopeAt(currentScope, asyncFuncInit.Position);
                var nextGenerics = ExtendGenerics(activeGenerics, funcSymbol?.GenericParameters);
                AnalyzeBlock(asyncFuncInit.Body, funcScope, funcSymbol, nextGenerics);
                break;
            }

            case ClassInit classInit:
                AnalyzeClass(classInit, currentScope, activeGenerics);
                break;

            case SetStatement setStmt:
                AnalyzeSetStatement(setStmt, currentScope, activeGenerics);
                break;

            case ReturnStatement returnStmt:
                AnalyzeReturnStatement(returnStmt, currentScope, enclosingCallable, activeGenerics);
                break;

            case FuncRunStatement runStmt:
                if (runStmt.Expression != null)
                {
                    AnalyzeExpression(runStmt.Expression, currentScope, activeGenerics);
                }
                break;

            case ThrowStatement throwStmt:
                if (throwStmt.Expression is not null)
                {
                    AnalyzeExpression(throwStmt.Expression, currentScope, activeGenerics);
                }

                if (throwStmt.CauseExpression is not null)
                {
                    AnalyzeExpression(throwStmt.CauseExpression, currentScope, activeGenerics);
                }
                break;

            case YieldStatement yieldStmt:
                AnalyzeExpression(yieldStmt.YieldExpression, currentScope, activeGenerics);
                break;

            case IfStatement ifStmt:
                foreach (var child in ifStmt.Children)
                {
                    var branchScope = FindChildScopeAt(currentScope, child.Condition.Position);
                    if (ReferenceEquals(branchScope, currentScope))
                        branchScope = FindChildScopeAt(currentScope, child.Block.Position);
                    AnalyzeExpression(child.Condition, branchScope, activeGenerics);
                    AnalyzeBlock(child.Block, branchScope, enclosingCallable, activeGenerics);
                }

                if (ifStmt.ElseBlock != null)
                {
                    var elseScope = FindChildScopeAt(currentScope, ifStmt.ElseBlock.Position);
                    AnalyzeBlock(ifStmt.ElseBlock, elseScope, enclosingCallable, activeGenerics);
                }
                break;

            case WhileStatement whileStmt:
            {
                AnalyzeExpression(whileStmt.Condition, currentScope, activeGenerics);
                var blockScope = FindChildScopeAt(currentScope, whileStmt.Block.Position);
                if (whileStmt.Block is BlockStatement wb)
                {
                    AnalyzeBlock(wb, blockScope, enclosingCallable, activeGenerics);
                }
                else
                {
                    AnalyzeStatement(whileStmt.Block, blockScope, enclosingCallable, activeGenerics);
                }
                break;
            }

            case ForStatement forStmt:
            {
                var loopScope = FindChildScopeAt(currentScope, forStmt.Position, ScopeKind.Loop);
                AnalyzeSetStatement(forStmt.Init, loopScope, activeGenerics);
                AnalyzeExpression(forStmt.Condition, loopScope, activeGenerics);
                AnalyzeStatement(forStmt.Operation, loopScope, enclosingCallable, activeGenerics);
                AnalyzeBlock(forStmt.Block, loopScope, enclosingCallable, activeGenerics);
                break;
            }

            case ForInStatement forInStmt:
            {
                AnalyzeExpression(forInStmt.Expression, currentScope, activeGenerics);
                var loopScope = FindChildScopeAt(currentScope, forInStmt.Position, ScopeKind.Loop);
                if (forInStmt.Body is BlockStatement fb)
                {
                    AnalyzeBlock(fb, loopScope, enclosingCallable, activeGenerics);
                }
                else
                {
                    AnalyzeStatement(forInStmt.Body, loopScope, enclosingCallable, activeGenerics);
                }
                break;
            }

            case AsyncForInStatement asyncForInStmt:
            {
                AnalyzeExpression(asyncForInStmt.Expression, currentScope, activeGenerics);
                var loopScope = FindChildScopeAt(currentScope, asyncForInStmt.Position, ScopeKind.Loop);
                if (asyncForInStmt.Body is BlockStatement afb)
                {
                    AnalyzeBlock(afb, loopScope, enclosingCallable, activeGenerics);
                }
                else
                {
                    AnalyzeStatement(asyncForInStmt.Body, loopScope, enclosingCallable, activeGenerics);
                }
                break;
            }

            case TryStatement tryStmt:
            {
                var tryScope = FindChildScopeAt(currentScope, tryStmt.TryBlock.Position);
                AnalyzeBlock(tryStmt.TryBlock, tryScope, enclosingCallable, activeGenerics);

                foreach (var clause in tryStmt.CatchClauses)
                {
                    var catchScope = FindChildScopeAt(currentScope, clause.Body.Position, ScopeKind.Catch);
                    ReportCatchVariableShadowing(clause, currentScope);
                    if (clause.Filter != null)
                    {
                        AnalyzeExpression(clause.Filter, catchScope, activeGenerics);
                    }

                    AnalyzeBlock(clause.Body, catchScope, enclosingCallable, activeGenerics);
                }

                if (tryStmt.ElseBlock != null)
                {
                    var elseScope = FindChildScopeAt(currentScope, tryStmt.ElseBlock.Position);
                    AnalyzeBlock(tryStmt.ElseBlock, elseScope, enclosingCallable, activeGenerics);
                }

                if (tryStmt.FinallyBlock != null)
                {
                    var finallyScope = FindChildScopeAt(currentScope, tryStmt.FinallyBlock.Position);
                    AnalyzeBlock(tryStmt.FinallyBlock, finallyScope, enclosingCallable, activeGenerics);
                }
                break;
            }

            case UsingStatement usingStmt:
            {
                AnalyzeExpression(usingStmt.ResourceExpression, currentScope, activeGenerics);
                var usingScope = FindChildScopeAt(currentScope, usingStmt.Position, ScopeKind.Using);
                AnalyzeBlock(usingStmt.BlockStatement, usingScope, enclosingCallable, activeGenerics);
                break;
            }

            case SwitchStatement switchStmt:
            {
                AnalyzeExpression(switchStmt.SwitchExpression, currentScope, activeGenerics);
                foreach (var caseStmt in switchStmt.SwitchCaseList)
                {
                    AnalyzeExpression(caseStmt.Expression, currentScope, activeGenerics);
                    var caseScope = FindChildScopeAt(currentScope, caseStmt.BlockStatement.Position);
                    AnalyzeBlock(caseStmt.BlockStatement, caseScope, enclosingCallable, activeGenerics);
                }

                if (switchStmt.DefaultBlockStatement != null)
                {
                    var defaultScope = FindChildScopeAt(currentScope, switchStmt.DefaultBlockStatement.Position);
                    AnalyzeBlock(switchStmt.DefaultBlockStatement, defaultScope, enclosingCallable, activeGenerics);
                }
                break;
            }

            case SelectStatement selectStmt:
            {
                foreach (var selectCase in selectStmt.Cases)
                {
                    AnalyzeExpression(selectCase.ChannelExpression, currentScope, activeGenerics);
                    if (selectCase.SendValueExpression != null)
                    {
                        AnalyzeExpression(selectCase.SendValueExpression, currentScope, activeGenerics);
                    }

                    var caseScope = FindChildScopeAt(currentScope, selectCase.BlockStatement.Position);
                    AnalyzeBlock(selectCase.BlockStatement, caseScope, enclosingCallable, activeGenerics);
                }

                if (selectStmt.DefaultCase != null)
                {
                    var defaultScope = FindChildScopeAt(currentScope, selectStmt.DefaultCase.Position);
                    AnalyzeBlock(selectStmt.DefaultCase, defaultScope, enclosingCallable, activeGenerics);
                }
                break;
            }

            case DeferStatement deferStmt:
                AnalyzeStatement(deferStmt.Statement, currentScope, enclosingCallable, activeGenerics);
                break;

            case BlockStatement nestedBlock:
            {
                var nestedScope = FindChildScopeAt(currentScope, nestedBlock.Position);
                AnalyzeBlock(nestedBlock, nestedScope, enclosingCallable, activeGenerics);
                break;
            }
        }
    }

}
