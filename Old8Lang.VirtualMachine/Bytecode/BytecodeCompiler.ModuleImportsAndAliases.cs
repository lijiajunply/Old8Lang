using Old8Lang.AST.Statement;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Visitor;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.TypeSystem;
using Old8Lang.Error.Enhanced;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode;

public partial class BytecodeCompiler
{
    /// <summary>
    /// 编译期登记 plain import（<c>import "mod"</c>）带来的模块顶层变量名。
    /// </summary>
    /// <remarks>
    /// 运行时导入发生在编译之后，编译器若不知道这些名字，模块函数体里的
    /// <c>x &lt;- 值</c> 会被当成新声明的局部变量，写入落不到提供方模块的存储上（Todo 2456）。
    /// 这里按运行时同一条路径解析模块、只解析出 AST，取顶层变量名登记为导入名；
    /// 解析不到（运行时才可见的路径、解析失败等）时保持旧行为，不影响编译结果。
    /// </remarks>
    private void RegisterPlainImportedVariableNames(string moduleName)
    {
        try
        {
            var resolver = new ModuleResolver(StandardLibraries);
            var resolution = resolver.ResolveModule(moduleName, ImportResolutionFileName);
            if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath))
            {
                return;
            }

            var resolvedPath = resolution.ResolvedPath;
            if (!File.Exists(resolvedPath) || !RuntimeVisitors.HasInterpreterHost)
            {
                return;
            }

            var host = RuntimeVisitors.CreateInterpreterHost(StandardLibraries);
            var block = host.BuildModule(File.ReadAllText(resolvedPath), resolvedPath, CreateModulePreprocessorSymbols());
            foreach (var statement in block.OtherStatements)
            {
                // 顶层无注解的 `_ <- ...` 是弃元，不会成为模块变量（与全局变量预处理一致）
                if (statement is SetStatement { Id: not null } setStatement &&
                    (setStatement.Id.IdName != "_" || !string.IsNullOrEmpty(setStatement.Id.AssumptionType)))
                {
                    RegisterImportedName(setStatement.Id.IdName);
                }
            }

            foreach (var statement in EnumerateTopLevelStatements(block))
            {
                if (statement is ClassInit importedClass)
                {
                    _importedClassSyntaxes.TryAdd(importedClass.Syntax.ClassName, importedClass.Syntax);
                    RegisterImportedGenericClass(importedClass.Syntax.ClassName, importedClass.Syntax);
                }
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 编译期探测失败不改变编译结果：运行时仍按原有导入流程装载模块。
        }
    }

    /// <summary>
    /// 登记导入模块中的泛型类模板：入口文件在编译期特化跨模块泛型类时需要模板，
    /// 否则泛型构造/静态访问会报找不到泛型类定义。
    /// </summary>
    private void RegisterImportedGenericClass(string localName, ClassSyntax syntax)
    {
        if (syntax.GenericParameters is not { Count: > 0 })
        {
            return;
        }

        var template = ClassSyntaxRuntimeFactory.Create(syntax);
        GenericClasses.TryAdd(template.ClassName, template);
        if (!string.Equals(localName, template.ClassName, StringComparison.Ordinal))
            GenericClasses.TryAdd(localName, template);
    }

    private readonly Dictionary<(string ModuleAlias, string ClassName), string> _moduleAliasGenericClasses = new();

    /// <summary>登记模块别名导入模块里的泛型类模板，供 <c>m.Type&lt;T&gt;</c> 编译时解析。</summary>
    private void RegisterModuleAliasClasses(string moduleName, string moduleAlias)
    {
        try
        {
            var resolver = new ModuleResolver(StandardLibraries);
            var resolution = resolver.ResolveModule(moduleName, ImportResolutionFileName);
            if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath))
            {
                return;
            }

            var resolvedPath = resolution.ResolvedPath;
            if (!File.Exists(resolvedPath) || !RuntimeVisitors.HasInterpreterHost)
            {
                return;
            }

            var host = RuntimeVisitors.CreateInterpreterHost(StandardLibraries);
            var block = host.BuildModule(File.ReadAllText(resolvedPath), resolvedPath, CreateModulePreprocessorSymbols());
            foreach (var statement in EnumerateTopLevelStatements(block))
            {
                if (statement is not ClassInit importedClass ||
                    importedClass.Syntax.GenericParameters is not { Count: > 0 })
                {
                    continue;
                }

                var template = ClassSyntaxRuntimeFactory.Create(importedClass.Syntax);
                GenericClasses.TryAdd(template.ClassName, template);
                GenericClasses.TryAdd(BuildModuleScopedGenericKey(template.ClassName, resolvedPath), template);
                _moduleAliasGenericClasses[(moduleAlias, importedClass.Syntax.ClassName)] =
                    BuildModuleScopedGenericKey(template.ClassName, resolvedPath);
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 探测失败不影响常规导入流程
        }
    }

    private static string BuildModuleScopedGenericKey(string className, string resolvedPath)
    {
        ulong hash = 14695981039346656037UL;
        foreach (var ch in resolvedPath + "|" + className)
        {
            hash ^= ch;
            hash *= 1099511628211UL;
        }
        return $"{className}__m{hash:x16}";
    }

    /// <summary>把模块别名限定的泛型类名解析到本文件编译期的泛型模板键。</summary>
    public bool TryResolveModuleAliasGenericClass(string moduleAlias, string className, out string localName)
    {
        if (_moduleAliasGenericClasses.TryGetValue((moduleAlias, className), out var resolved))
        {
            localName = resolved;
            return true;
        }

        localName = string.Empty;
        return false;
    }

    private readonly Dictionary<string, ClassSyntax> _pendingClassSyntaxes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ClassSyntax> _importedClassSyntaxes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _nonInheritableSymbolNames = new(StringComparer.Ordinal);

    private void RegisterImportedClassSyntaxes(string moduleName, IEnumerable<(string Name, string Alias)> specifiers)
    {
        try
        {
            var resolver = new ModuleResolver(StandardLibraries);
            var resolution = resolver.ResolveModule(moduleName, ImportResolutionFileName);
            if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath))
            {
                return;
            }

            var resolvedPath = resolution.ResolvedPath;
            if (!File.Exists(resolvedPath) || !RuntimeVisitors.HasInterpreterHost)
            {
                return;
            }

            var host = RuntimeVisitors.CreateInterpreterHost(StandardLibraries);
            var block = host.BuildModule(File.ReadAllText(resolvedPath), resolvedPath, CreateModulePreprocessorSymbols());
            var moduleClasses = new Dictionary<string, ClassSyntax>(StringComparer.Ordinal);
            foreach (var statement in EnumerateTopLevelStatements(block))
            {
                if (statement is ClassInit importedClass)
                {
                    moduleClasses.TryAdd(importedClass.Syntax.ClassName, importedClass.Syntax);
                }
            }

            foreach (var specifier in specifiers)
            {
                if (moduleClasses.TryGetValue(specifier.Name, out var syntax))
                {
                    _importedClassSyntaxes.TryAdd(specifier.Alias, syntax);
                    RegisterImportedGenericClass(specifier.Alias, syntax);
                }
            }
        }
        catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
            // 探测失败不影响常规导入流程
        }
    }

    /// <summary>
    /// 在当前编译上下文中解析类的 TypeTemplate（冒号继承按符号种类分类且不污染共享静态缓存）。
    /// </summary>
    public TypeTemplate ResolveClassTemplate(ClassInit node)
    {
        if (!ClassSyntaxRuntimeFactory.ContainsColonInheritance(node.Syntax))
        {
            return node.GetTypeTemplate();
        }

        var classified = ClassInheritanceClassifier.Classify(node.Syntax, ResolveInheritableSymbol);
        return ClassSyntaxRuntimeFactory.CreateResolved(node.Syntax, classified, ResolveClassTemplate);
    }

    private ResolvedInheritableSymbol ResolveInheritableSymbol(string name)
    {
        if (name == "LangObject")
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.Class, name);
        }

        if (ClassInheritanceClassifier.IsBuiltinNonInheritableName(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
        }

        if (_pendingClassSyntaxes.TryGetValue(name, out var pendingSyntax))
        {
            var kind = pendingSyntax.IsInterface
                ? InheritableSymbolKind.Interface
                : pendingSyntax.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                pendingSyntax.ClassName,
                pendingSyntax.GenericParameters is { Count: > 0 },
                pendingSyntax.GenericParameters?.Count ?? 0);
        }

        if (_importedClassSyntaxes.TryGetValue(name, out var importedSyntax))
        {
            var kind = importedSyntax.IsInterface
                ? InheritableSymbolKind.Interface
                : importedSyntax.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                importedSyntax.ClassName,
                importedSyntax.GenericParameters is { Count: > 0 },
                importedSyntax.GenericParameters?.Count ?? 0);
        }

        if (GetInterfaceMetadata(name) is not null)
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.Interface, name);
        }

        if (GenericClasses.TryGetValue(name, out var genericTemplate))
        {
            var kind = genericTemplate.IsInterface
                ? InheritableSymbolKind.Interface
                : genericTemplate.IsMixin
                    ? InheritableSymbolKind.Mixin
                    : InheritableSymbolKind.Class;
            return new ResolvedInheritableSymbol(
                kind,
                genericTemplate.ClassName,
                genericTemplate.IsGeneric,
                genericTemplate.GenericParameters?.Count ?? 0);
        }

        if (GetClassMetadata(name) is not null)
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.Class, name);
        }

        if (_nonInheritableSymbolNames.Contains(name) || IsGlobalVariable(name) || IsImportedName(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.NonInheritable, name);
        }

        if (LangErrorTypes.IsSubclassable(name))
        {
            return new ResolvedInheritableSymbol(InheritableSymbolKind.Class, name);
        }

        return new ResolvedInheritableSymbol(InheritableSymbolKind.Unknown, name);
    }

    /// <summary>
    /// 预处理阶段：遍历AST，注册所有类定义
    /// </summary>
    /// <remarks>
    /// 分三步：先登记泛型类模板（否则「子类在前、泛型父类在后」解析父链时看不到模板），
    /// 再登记全部类元数据（类名/父链/字段/方法签名），最后统一编译方法体。
    /// 父类、mixin、接口都可能写在子类之后，方法体里的裸字段名与隐式 <c>this.method()</c>
    /// 必须等所有类名与签名就位后才有完整父链可查。
    /// </remarks>
    private void PreprocessClassDefinitions(BlockStatement ast)
    {
        // 类方法体在本阶段末尾统一编译；先登记顶层泛型函数，方法体内才能解析到它们。
        foreach (var statement in EnumerateTopLevelStatements(ast))
        {
            if (statement is FuncInit { Id: not null } genericFunction)
            {
                var genericValue = genericFunction.GetFuncValue();
                if (genericValue.GenericParameters is { Count: > 0 })
                    RegisterGenericFunction(genericFunction.Id.IdName, genericValue);
            }
        }

        _pendingClassSyntaxes.Clear();
        _nonInheritableSymbolNames.Clear();
        foreach (var statement in EnumerateTopLevelStatements(ast))
        {
            switch (statement)
            {
                case ClassInit classInit:
                    _pendingClassSyntaxes.TryAdd(classInit.Syntax.ClassName, classInit.Syntax);
                    break;
                case EnumInit enumInit:
                    _nonInheritableSymbolNames.Add(enumInit.EnumName);
                    break;
                case FuncInit { Id: not null } funcInit:
                    _nonInheritableSymbolNames.Add(funcInit.Id.IdName);
                    break;
            }
        }

        // 第一遍：登记所有顶层泛型类模板。
        // 非泛型子类继承写在后面的泛型父类（class IntBox extends Box / class Box<T>）时，
        // ResolveDeclaredParentClassName 要查 GenericClasses；模板缺席会退回裸父类名而丢掉父链。
        foreach (var statement in EnumerateTopLevelStatements(ast))
        {
            if (statement is ClassInit classInit &&
                classInit.Syntax.GenericParameters is { Count: > 0 })
            {
                var genericTemplate = ResolveClassTemplate(classInit);
                RegisterGenericClass(genericTemplate.ClassName, genericTemplate);
            }
        }

        // 第二遍：登记全部类元数据与方法签名，方法体入队延迟编译
        var visitor = RuntimeVisitors.CreateBytecode(this);
        BeginClassDeclarationBatch();
        try
        {
            // 遍历 ImportStatements 中的类定义
            foreach (var statement in ast.ImportStatements)
            {
                if (statement is ClassInit classInit)
                {
                    // 编译类定义
                    classInit.Accept(visitor);
                }
            }

            // 遍历 OtherStatements 中的类定义
            foreach (var statement in ast.OtherStatements)
            {
                if (statement is ClassInit classInit)
                {
                    // 编译类定义
                    classInit.Accept(visitor);
                }
            }
        }
        catch
        {
            // 声明中途失败时复位批处理状态，避免同一编译器实例的后续编译仍处于延迟模式
            CancelClassDeclarationBatch();
            throw;
        }

        try
        {
            RegisterBusinessClasses();
        }
        catch
        {
            CancelClassDeclarationBatch();
            throw;
        }

        // 第三遍：统一编译方法体（含批处理期间并入的接口默认方法）
        CompleteClassDeclarationBatch();
    }

    /// <summary>
    /// 登记本文件的业务异常类型。父类在本文件内未知（模块导入）时留待运行期按模块身份登记。
    /// </summary>
    private void RegisterBusinessClasses()
    {
        foreach (var classMetadata in _bytecodeFile.Classes.ToArray())
        {
            TryRegisterBusinessClass(classMetadata);
        }
    }

    private bool TryRegisterBusinessClass(ClassMetadata metadata)
    {
        if (metadata.IsBusinessExceptionClass.HasValue)
            return metadata.IsBusinessExceptionClass.Value;
        if (!_businessRegistrationInProgress.Add(metadata))
            return false;

        try
        {
            if (metadata.IsInterface || metadata.IsMixin || string.IsNullOrEmpty(metadata.BaseClassName))
            {
                metadata.IsBusinessExceptionClass = false;
                return false;
            }

            var parentName = metadata.BaseClassName;

            var localParent = GetClassMetadata(parentName);
            if (localParent != null)
            {
                if (!TryRegisterBusinessClass(localParent))
                {
                    // 父类本身依赖导入身份、尚未在编译期定下是否业务异常时，
                    // 子类也必须留到运行期判定，不能提前缓存为非业务类。
                    if (!localParent.IsBusinessExceptionClass.HasValue)
                        return false;
                    metadata.IsBusinessExceptionClass = false;
                    return false;
                }

                if (!BusinessErrorRuntime.TryGetInfo(localParent, out _))
                {
                    metadata.IsBusinessExceptionClass = false;
                    return false;
                }
            }
            else if (_importedClassSyntaxes.ContainsKey(parentName) || IsImportedName(parentName))
            {
                // 导入类型在编译期没有稳定身份，交由运行期按声明文件的模块依赖解析。
                return false;
            }
            else if (_nonInheritableSymbolNames.Contains(parentName) || IsGlobalVariable(parentName))
            {
                metadata.IsBusinessExceptionClass = false;
                return false;
            }
            else if (!LangErrorTypes.IsSubclassable(parentName))
            {
                metadata.IsBusinessExceptionClass = false;
                return false;
            }

            if (metadata.DeclaredMemberPositions.Count > 0)
            {
                BusinessErrorRuntime.ValidateReservedMembers(
                    metadata.Name,
                    metadata.DeclaredMemberPositions.Select(kv => (kv.Key, kv.Value)));
            }

            var initPosition = metadata.InitPosition.Line > 0 ? metadata.InitPosition : metadata.DeclarationPosition;
            var info = BusinessErrorRuntime.Register(
                metadata.Name,
                metadata,
                parentName,
                metadata.HasExplicitInit,
                initPosition,
                resolveBusinessParent: name =>
                {
                    var parent = GetClassMetadata(name);
                    return parent != null && BusinessErrorRuntime.TryGetInfo(parent, out var info) ? info : null;
                },
                isShadowedByNonBusiness: name =>
                    GetClassMetadata(name) != null || _nonInheritableSymbolNames.Contains(name) ||
                    IsGlobalVariable(name) || IsImportedName(name));

            metadata.BusinessInfo = info;
            metadata.IsBusinessExceptionClass = true;
            return true;
        }
        finally
        {
            _businessRegistrationInProgress.Remove(metadata);
        }
    }

    /// <summary>
    /// 开始类声明批处理：<c>DeclareClass</c> 只登记类元数据与方法签名，方法体进入延迟队列。
    /// </summary>
    public void BeginClassDeclarationBatch() => _deferClassMethodBodies = true;

    /// <summary>
    /// 结束类声明批处理并编译所有延迟的方法体。
    /// </summary>
    public void CompleteClassDeclarationBatch()
    {
        _deferClassMethodBodies = false;
        try
        {
            CompileDeferredClassMethodBodies();
        }
        finally
        {
            _deferredClassMethodBodies.Clear();
        }
    }

    /// <summary>放弃类声明批处理：复位延迟模式并丢弃队列（编译已失败时调用）。</summary>
    public void CancelClassDeclarationBatch()
    {
        _deferClassMethodBodies = false;
        _deferredClassMethodBodies.Clear();
    }

    private void CompileDeferredClassMethodBodies()
    {
        // 编译方法体时可能生成新的泛型特化类（它们此刻不再延迟，直接编译）。
        // 队列在遍历中可能增长，因此按批取走再处理。
        while (_deferredClassMethodBodies.Count > 0)
        {
            var batch = _deferredClassMethodBodies.ToArray();
            _deferredClassMethodBodies.Clear();

            foreach (var deferred in batch)
            {
                var oldClass = _currentClass;
                var oldMapping = CurrentTypeParameterMapping;
                _currentClass = deferred.Owner;
                CurrentTypeParameterMapping = deferred.TypeParameterMapping;
                try
                {
                    if (deferred.AsyncBody is not null)
                        CompileAsyncClassMethodBody(deferred.Owner, deferred.Method, deferred.AsyncBody);
                    else
                        CompileClassMethodBody(deferred.Owner, deferred.Method, deferred.Body!);
                }
                finally
                {
                    _currentClass = oldClass;
                    CurrentTypeParameterMapping = oldMapping;
                }
            }
        }
    }

} 
