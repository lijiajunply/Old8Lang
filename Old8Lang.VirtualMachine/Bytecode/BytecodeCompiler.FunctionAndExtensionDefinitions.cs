using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.Closures;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.Execution;

namespace Old8Lang.Bytecode;

public partial class BytecodeCompiler
{
    /// <summary>
    /// 预处理阶段：遍历AST，注册所有函数定义
    /// </summary>
    private void PreprocessFunctionDefinitions(BlockStatement ast)
    {
        var declaredSignatures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var statement in EnumerateTopLevelStatements(ast))
        {
            switch (statement)
            {
                case FuncInit { Id: { } id } func:
                    CheckDuplicateOverload(id.IdName, func.Syntax.GenericParameters?.Count ?? 0,
                        func.Syntax.Parameters, func.Position, declaredSignatures);
                    break;
                case AsyncFuncInit { Id: { } asyncId } asyncFunc:
                    CheckDuplicateOverload(asyncId.IdName, asyncFunc.Syntax.GenericParameters?.Count ?? 0,
                        asyncFunc.Syntax.Parameters, asyncFunc.Position, declaredSignatures);
                    break;
            }
        }

        // 先登记所有函数的返回类型注解：调用点可能前向引用写在后面的函数
        RegisterFunctionSignatures(ast);

        // 登记函数声明名：`del` 不允许删除函数声明
        foreach (var statement in EnumerateTopLevelStatements(ast))
        {
            switch (statement)
            {
                case FuncInit { Id.IdName: { } funcName }:
                    _declaredFunctionNames.Add(funcName);
                    break;
                case AsyncFuncInit { Id.IdName: { } asyncName }:
                    _declaredFunctionNames.Add(asyncName);
                    break;
            }
        }

        // 遍历所有语句，找到函数定义并编译它们
        // 这样在编译 Spawn(funcName) 时，函数索引已经存在
        var visitor = RuntimeVisitors.CreateBytecode(this);

        // 遍历 ImportStatements 中的函数定义
        foreach (var statement in ast.ImportStatements)
        {
            if (statement is FuncInit funcInit)
            {
                // 编译函数定义
                funcInit.Accept(visitor);
            }
            else if (statement is AsyncFuncInit asyncFuncInit)
            {
                // 编译异步函数定义
                asyncFuncInit.Accept(visitor);
            }
        }

        // 遍历 OtherStatements 中的函数定义
        foreach (var statement in ast.OtherStatements)
        {
            if (statement is FuncInit funcInit)
            {
                // 编译函数定义
                funcInit.Accept(visitor);
            }
            else if (statement is AsyncFuncInit asyncFuncInit)
            {
                // 编译异步函数定义
                asyncFuncInit.Accept(visitor);
            }
        }
    }

    private static void CheckDuplicateOverload(string name, int genericParameterCount,
        IReadOnlyList<LangId> parameters, SourcePosition position,
        HashSet<string> declaredSignatures)
    {
        var parameterTypes = parameters.Select(parameter =>
            Old8Lang.TypeSystem.TypeAliasRuntime.ExpandAnnotation(parameter.AssumptionType).Trim());
        var key = $"{name}|{genericParameterCount}|{string.Join("\u001f", parameterTypes)}";
        if (!declaredSignatures.Add(key))
            throw new Old8Lang.Error.DuplicateNameError(position, name, "函数");
    }

    /// <summary>
    /// 预处理阶段：登记非泛型、非异步函数的返回类型注解。
    /// </summary>
    private void RegisterFunctionSignatures(BlockStatement ast)
    {
        foreach (var statement in EnumerateTopLevelStatements(ast))
        {
            if (statement is not FuncInit funcInit)
                continue;

            // 泛型函数的返回注解是类型参数，留给调用点推断；异步函数的返回值要 await 后才有类型
            if (funcInit.Syntax.GenericParameters is { Count: > 0 } || funcInit.Syntax.IsAsync)
                continue;

            if (funcInit.Id is { IdName: not null } id)
                DeclareFunctionSignature(id.IdName, id.AssumptionType);
        }
    }

    /// <summary>
    /// 预处理阶段：遍历AST，注册所有扩展方法定义
    /// </summary>
    private void PreprocessExtensionDefinitions(BlockStatement ast)
    {
        PreprocessExtensionDefinitions(
            ast,
            ImportResolutionFileName,
            new HashSet<string>(StringComparer.Ordinal));
    }

    private void PreprocessExtensionDefinitions(
        BlockStatement ast,
        string? currentFilePath,
        HashSet<string> visited)
    {
        if (!string.IsNullOrWhiteSpace(currentFilePath))
        {
            try
            {
                visited.Add(Path.GetFullPath(currentFilePath));
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 非法路径交给后续模块解析报错
            }
        }

        // 遍历所有语句，找到扩展方法定义并编译它们
        List<ImportStatement> imports = [];

        // 遍历 ImportStatements 中的扩展方法定义
        foreach (var statement in ast.ImportStatements)
        {
            if (statement is ExtensionDeclaration extensionDecl)
            {
                CompileExtensionDeclaration(extensionDecl);
            }
            else if (statement is ImportStatement import && !import.IsDynamicImport)
            {
                imports.Add(import);
            }
        }

        // 遍历 OtherStatements 中的扩展方法定义
        foreach (var statement in ast.OtherStatements)
        {
            if (statement is ExtensionDeclaration extensionDecl)
            {
                CompileExtensionDeclaration(extensionDecl);
            }
            else if (statement is ImportStatement import && !import.IsDynamicImport)
            {
                imports.Add(import);
            }
        }

        foreach (var import in imports)
        {
            var moduleName = import.GetImportString();
            if (string.IsNullOrWhiteSpace(moduleName))
            {
                continue;
            }

            if (StandardLibraries.IsStandardLibrary(moduleName))
            {
                var sourceInfo = StandardLibraries.GetLibraryInfo(moduleName);
                if (sourceInfo?.SourceCode is { } sourceCode && RuntimeVisitors.HasInterpreterHost)
                {
                    var sourceKey = $"<std:{moduleName}>";
                    if (visited.Add(moduleName))
                    {
                        BlockStatement sourceBlock;
                        try
                        {
                            var host = RuntimeVisitors.CreateInterpreterHost(StandardLibraries);
                            sourceBlock = host.BuildModule(sourceCode, sourceKey, CreateModulePreprocessorSymbols());
                        }
                        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
                        {
                            continue;
                        }

                        PreprocessExtensionDefinitions(sourceBlock, sourceKey, visited);
                    }
                }

                continue;
            }

            ModuleResolutionResult resolution;
            try
            {
                resolution = new ModuleResolver(StandardLibraries).ResolveModule(moduleName, currentFilePath);
            }
            catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
            {
                continue;
            }

            if (!resolution.IsSuccess || string.IsNullOrEmpty(resolution.ResolvedPath))
            {
                continue;
            }

            var resolvedPath = Path.GetFullPath(resolution.ResolvedPath);
            if (!visited.Add(resolvedPath) || (!File.Exists(resolvedPath) && !Directory.Exists(resolvedPath)) ||
                !RuntimeVisitors.HasInterpreterHost)
            {
                continue;
            }

            BlockStatement moduleBlock;
            try
            {
                var code = Directory.Exists(resolvedPath)
                    ? Apis.FromDirectory(resolvedPath)
                    : Apis.FromFile(resolvedPath);
                var host = RuntimeVisitors.CreateInterpreterHost(StandardLibraries);
                moduleBlock = host.BuildModule(code, resolvedPath, CreateModulePreprocessorSymbols());
            }
            catch (Exception caughtException) when (caughtException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException or ObjectDisposedException) {
                // 解析失败交由真正的模块加载流程报告
                continue;
            }

            // 导入模块的扩展方法由导入方从这棵独立解析的语法树编译，需要单独登记
            Testing.Coverage.CoverageCollector.Current?.AddSource(resolvedPath, moduleBlock);
            PreprocessExtensionDefinitions(moduleBlock, resolvedPath, visited);
        }
    }

    /// <summary>
    /// 编译扩展方法声明
    /// </summary>
    private void CompileExtensionDeclaration(ExtensionDeclaration extensionDecl)
    {
        var extensionMetadata = new ExtensionMetadata
        {
            TargetTypeName = extensionDecl.TargetTypeName,
            TargetGenericParameters = extensionDecl.TargetGenericParameters is { Count: > 0 }
                ? [.. extensionDecl.TargetGenericParameters]
                : []
        };

        // 编译每个扩展方法
        foreach (var method in extensionDecl.GetExtensionMethods())
        {
            // 扩展方法不按接收者特化，返回注解中的类型参数在运行期没有实参，按动态类型处理。
            var typeParameterErasure = (extensionDecl.TargetGenericParameters ?? [])
                .Concat(method.GenericParameters ?? [])
                .Select(static parameter => parameter.Name)
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(static name => name, static _ => "any", StringComparer.Ordinal);
            // 将扩展方法编译为普通函数
            // 扩展方法的第一个隐式参数是 'this'
            List<string> parameters = ["this"];
            parameters.AddRange(method.Ids!.Select(id => id.IdName));

            List<string> parameterTypes = [extensionDecl.TargetTypeName];
            // 扩展方法通常没有显式类型注解，使用空字符串
            parameterTypes.AddRange(Enumerable.Repeat("", method.Ids!.Count));

            List<object?> defaultValues = [];
            // this 参数没有默认值
            defaultValues.Add(null);
            // 其他参数也没有默认值（扩展方法目前不支持默认参数）
            defaultValues.AddRange(Enumerable.Repeat<object?>(null, method.Ids!.Count));

            // 生成唯一的函数名：TargetType$MethodName
            var funcName = $"{extensionDecl.TargetTypeName}${method.Id!.IdName}";

            var extensionDiscards = ComputeDiscardParameters(method.Ids);
            if (extensionDiscards is not null)
            {
                extensionDiscards.Insert(0, false); // 扩展方法的 this 参数占首位
            }

            var funcMetadata = CompileFunction(
                funcName,
                parameters,
                parameterTypes,
                defaultValues,
                method.BlockStatement,
                paramsParameterIndex: -1,
                capturedVars: null,
                returnType: Old8Lang.TypeSystem.TypeAliasRuntime.ReplaceTypeParameters(
                    method.Id?.AssumptionType ?? "", typeParameterErasure),
                discardParameters: extensionDiscards,
                declarationPosition: method.Position
            );

            // 标记为扩展方法
            funcMetadata.IsExtensionMethod = true;

            extensionMetadata.Methods.Add(funcMetadata);
            _bytecodeFile.Functions.Add(funcMetadata);
        }

        _bytecodeFile.Extensions.Add(extensionMetadata);
    }

    /// <summary>
    /// 为「将被本函数体内嵌套闭包捕获的本层局部变量」提前分配槽位
    /// </summary>
    /// <remarks>
    /// 字节码里嵌套闭包（lambda 或具名函数）的声明被提升到兄弟语句之前，而它们可能按引用
    /// 捕获本函数的局部变量。提前分配槽位才能让闭包在编译时拿到该变量的下标。
    /// 只处理「本层自己的局部名 ∩ 嵌套闭包需要的名字」这个交集：嵌套闭包引用的全局名若
    /// 也在此声明，会把它遮蔽成局部变量。
    /// </remarks>
    private void PredeclareLocalsCapturedByNestedClosures(BlockStatement body, List<string> parameters)
    {
        var preScan = new ClosureCaptureAnalyzer();
        preScan.AnalyzeCaptures(body, parameters);

        foreach (var neededName in preScan.NamesNeededByNestedClosures)
        {
            if (!preScan.AssignedVariables.Contains(neededName))
            {
                continue;
            }

            // 仅为本层真正新声明的局部变量预分配槽位；已存在的局部/形参、上层捕获变量、
            // 全局变量、类字段与导入符号必须保留既有解析路径，避免虚假局部槽遮蔽外层绑定。
            if (IsLocalVariable(neededName) ||
                IsCapturedVariable(neededName) ||
                IsGlobalVariable(neededName) ||
                IsClassField(neededName) ||
                IsImportedName(neededName))
            {
                continue;
            }

            DeclareLocalVariable(neededName, preScan.AnnotationFor(neededName));
        }
    }

    /// <summary>
    /// 编译函数定义
    /// </summary>
    public FunctionMetadata CompileFunction(string funcName, List<string> parameters, List<string> parameterTypes, List<object?> defaultValues,
        BlockStatement body, int paramsParameterIndex = -1, List<string>? capturedVars = null, string returnType = "",
        IReadOnlyList<bool>? discardParameters = null, SourcePosition declarationPosition = default,
        Runtime.Contracts.BoundFunctionContract? contract = null,
        Runtime.Contracts.BoundClassContract? ownerContract = null,
        List<int>? defaultInitializerIndices = null)
    {
        // 检测函数是否包含yield语句
        bool isGenerator = ContainsYieldStatement(body);

        var func = new FunctionMetadata
        {
            Name = funcName,
            DeclarationPosition = declarationPosition,
            Parameters = parameters,
            ParameterTypes = parameterTypes,
            DefaultValues = defaultValues,
            DefaultInitializerIndices = defaultInitializerIndices ?? [],
            ReturnType = returnType,
            ParamsParameterIndex = paramsParameterIndex,
            IsAsync = false,
            IsGenerator = isGenerator, // 设置生成器标记
            GenericTypeMapping = CurrentTypeParameterMapping.Count > 0
                ? new Dictionary<string, string>(CurrentTypeParameterMapping)
                : null,
            Contract = contract,
            OwnerContract = ownerContract
        };

        return CompileFunctionBody(func, parameters, body, capturedVars, discardParameters);
    }

    /// <summary>
    /// 编译异步函数
    /// </summary>
    public FunctionMetadata CompileAsyncFunction(string funcName, List<string> parameters, List<string> parameterTypes, List<object?> defaultValues,
        BlockStatement body, int paramsParameterIndex = -1, string returnType = "", List<string>? capturedVars = null,
        IReadOnlyList<bool>? discardParameters = null, SourcePosition declarationPosition = default,
        List<int>? defaultInitializerIndices = null)
    {
        var func = new FunctionMetadata
        {
            Name = funcName,
            DeclarationPosition = declarationPosition,
            Parameters = parameters,
            ParameterTypes = parameterTypes,
            DefaultValues = defaultValues,
            DefaultInitializerIndices = defaultInitializerIndices ?? [],
            ReturnType = returnType,
            ParamsParameterIndex = paramsParameterIndex,
            IsAsync = true // 标记为异步函数
        };

        return CompileFunctionBody(func, parameters, body, capturedVars, discardParameters);
    }

    /// <summary>
    /// 编译异步生成器函数
    /// </summary>
    public FunctionMetadata CompileAsyncGeneratorFunction(string funcName, List<string> parameters, List<string> parameterTypes,
        List<object?> defaultValues, BlockStatement body, int paramsParameterIndex = -1, string returnType = "",
        IReadOnlyList<bool>? discardParameters = null, SourcePosition declarationPosition = default,
        List<int>? defaultInitializerIndices = null, List<string>? capturedVars = null)
    {
        // 检测函数是否包含yield语句
        bool isGenerator = ContainsYieldStatement(body);

        var func = new FunctionMetadata
        {
            Name = funcName,
            DeclarationPosition = declarationPosition,
            Parameters = parameters,
            ParameterTypes = parameterTypes,
            DefaultValues = defaultValues,
            DefaultInitializerIndices = defaultInitializerIndices ?? [],
            ReturnType = returnType,
            ParamsParameterIndex = paramsParameterIndex,
            IsAsync = true, // 标记为异步函数
            IsGenerator = isGenerator // 标记为生成器函数
        };

        return CompileFunctionBody(func, parameters, body, capturedVars, discardParameters);
    }

    /// <summary>
    /// 在隔离的函数作用域中编译函数体并归并元数据（同步、异步与异步生成器共用）。
    /// </summary>
    private FunctionMetadata CompileFunctionBody(
        FunctionMetadata func,
        List<string> parameters,
        BlockStatement body,
        List<string>? capturedVars,
        IReadOnlyList<bool>? discardParameters)
    {
        var oldFunc = _currentFunction;
        _currentFunction = func;
        // 本函数体有独立的嵌套函数命名空间：同名嵌套函数按所在外层函数区分
        _nestedFunctionScopes.Push(new Dictionary<string, int>(StringComparer.Ordinal));
        // 捕获变量的声明注解从外层作用域快照进来（必须在压入隔离作用域前读取）
        _capturedVarAnnotationStack.Push(_currentCapturedVarAnnotations);
        _currentCapturedVarAnnotations = SnapshotCapturedVarAnnotations(capturedVars, oldFunc);
        _capturedReadonlyStack.Push(_currentCapturedReadonlyNames);
        _currentCapturedReadonlyNames = SnapshotCapturedReadonlyNames(capturedVars);
        // 函数有独立的作用域和局部变量索引空间，不继承父作用域
        _scopes.Push(new Scope(null));

        DeclareParameters(parameters, func.ParameterTypes, discardParameters);

        // 保存捕获的变量列表到函数元数据
        //
        // 捕获来的名字**不**声明为本函数的局部变量：它们在运行期由闭包环境按名解析，
        // 环境里存的是与外层共用的共享单元（UpValueCell），因此读写都直接落到外层那个
        // 变量上。此前把捕获值复制进局部变量的做法是一次性快照，外层之后再赋值闭包看不到，
        // 闭包内的赋值也传不回去。
        //
        // 必须先于嵌套闭包预声明登记，否则预声明无法把捕获变量识别为「已捕获」而会
        // 误建未初始化局部槽，遮蔽闭包环境中的共享单元。
        if (capturedVars is { Count: > 0 })
        {
            func.CapturedVariables = new List<string>(capturedVars);
        }

        // 嵌套闭包会按引用捕获本函数的局部变量，提前为这些变量分配槽位
        PredeclareLocalsCapturedByNestedClosures(body, parameters);

        // 编译函数体
        var visitor = RuntimeVisitors.CreateBytecode(this);

        // 异常捕获信息按函数体单独判定：同一字节码文件里的函数/类方法/lambda 各自走快路径或完整捕获。
        var savedNeedsErrorCapture = NeedsErrorCapture;
        NeedsErrorCapture = ErrorSyntaxScanner.NeedsVmErrorCapture(body);

        // 嵌套函数/闭包有独立的局部槽位空间：编译期间挂起外层 try...else 的绑定捕获，
        // 避免函数体局部同名变量混入外层成功分支的可见集合。
        var savedTryElseCaptures = _tryElseCaptures.Count > 0 ? _tryElseCaptures.ToArray() : null;
        if (savedTryElseCaptures is not null)
            _tryElseCaptures.Clear();

        try
        {
            body.Accept(visitor);
            func.Instructions = visitor.GetInstructions();
            func.MaxStackSize = visitor.MaxStackSize;

            func.LocalCount = _scopes.Peek().LocalCount;

            LeaveScope();
        }
        finally
        {
            NeedsErrorCapture = savedNeedsErrorCapture;
            if (savedTryElseCaptures is not null)
            {
                _tryElseCaptures.Clear();
                _tryElseCaptures.AddRange(savedTryElseCaptures);
            }
        }
        _currentCapturedVarAnnotations = _capturedVarAnnotationStack.Pop();
        _currentCapturedReadonlyNames = _capturedReadonlyStack.Pop();
        _nestedFunctionScopes.Pop();
        _currentFunction = oldFunc;

        _bytecodeFile.Functions.Add(func);

        return func;
    }

    /// <summary>
    /// 声明函数参数为局部变量。
    /// </summary>
    /// <remarks>
    /// 弃元形参仍需占据参数槽位（实参按位置绑定到 <c>Locals[i]</c>），
    /// 但用一个不可见的隐藏名声明，使函数体内不存在可读的 `_` 绑定。
    /// </remarks>
    /// <summary>
    /// 计算形参中哪些是弃元（所有名为 `_` 的形参）。
    /// </summary>
    private static List<bool>? ComputeDiscardParameters(IReadOnlyList<LangId>? ids)
    {
        if (ids is not { Count: > 0 })
        {
            return null;
        }

        var hasDiscard = false;
        foreach (var id in ids)
        {
            if (id.IdName == "_")
            {
                hasDiscard = true;
                break;
            }
        }

        if (!hasDiscard)
        {
            return null;
        }

        var result = new List<bool>(ids.Count);
        foreach (var id in ids)
        {
            result.Add(id.IdName == "_");
        }

        return result;
    }

    private void DeclareParameters(List<string> parameters, IReadOnlyList<string> parameterTypes,
        IReadOnlyList<bool>? discardParameters)
    {
        for (var i = 0; i < parameters.Count; i++)
        {
            var isDiscard = discardParameters is not null &&
                            i < discardParameters.Count &&
                            discardParameters[i];
            var type = i < parameterTypes.Count ? parameterTypes[i] : "";
            DeclareLocalVariable(isDiscard ? $"<discard_param_{i}>" : parameters[i], type);
        }
    }

} 
