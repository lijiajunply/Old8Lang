using Old8Lang.AST.Expression;
using Old8Lang.Runtime;
using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Visitor;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Core;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime.Dsl;
using Old8Lang.TypeSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;
using Old8Lang.Semantic;

namespace Old8Lang.Bytecode;

public partial class BytecodeCompiler
{
    public int GetLocalIndex(string name)
    {
        return _scopes.Peek().GetLocalIndex(name);
    }

    public string GetLocalType(string name)
    {
        return _scopes.Peek().GetLocalType(name);
    }

    /// <summary>
    /// 当前正在编译的函数所捕获变量的声明注解：变量名 → 注解（G1）。
    /// </summary>
    /// <remarks>
    /// 捕获来的变量不在本函数作用域里声明，写回校验只能从这张表取注解；
    /// 注解在编译闭包时从外层作用域快照进来，并沿嵌套闭包继续传递。
    /// </remarks>
    private Dictionary<string, string> _currentCapturedVarAnnotations = new(StringComparer.Ordinal);

    /// <summary>嵌套编译闭包时保存外层函数的捕获注解表。</summary>
    private readonly Stack<Dictionary<string, string>> _capturedVarAnnotationStack = new();

    /// <summary>当前函数捕获到的外层 `const` 绑定名（写回时按只读拒绝）。</summary>
    private HashSet<string> _currentCapturedReadonlyNames = new(StringComparer.Ordinal);

    /// <summary>嵌套编译闭包时保存外层函数的捕获只读集合。</summary>
    private readonly Stack<HashSet<string>> _capturedReadonlyStack = new();

    /// <summary>
    /// 从调用方作用域快照捕获变量的只读标记：外层声明为 `const` 的捕获绑定
    /// 在闭包里同样不可写（与解释器的作用域判定一致）。
    /// </summary>
    private HashSet<string> SnapshotCapturedReadonlyNames(List<string>? capturedVars)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (capturedVars is null)
        {
            return names;
        }

        foreach (var name in capturedVars)
        {
            if (IsReadonlyName(name))
            {
                names.Add(name);
            }
        }

        return names;
    }

    /// <summary>
    /// 查询当前函数捕获变量的声明注解；没有注解时返回空串。
    /// </summary>
    public string GetCapturedVariableType(string name)
    {
        return _currentCapturedVarAnnotations.GetValueOrDefault(name, "");
    }

    private Dictionary<string, string> SnapshotCapturedVarAnnotations(
        List<string>? capturedVars,
        FunctionMetadata? outerFunction)
    {
        var annotations = new Dictionary<string, string>(StringComparer.Ordinal);
        if (capturedVars is null)
            return annotations;

        foreach (var name in capturedVars)
        {
            // 直接捕获外层局部/形参：从调用方作用域和形参注解取；外层也是捕获来的：沿捕获注解表传递。
            var type = _scopes.Peek().GetLocalType(name);
            if (string.IsNullOrEmpty(type) && outerFunction is not null)
            {
                var index = outerFunction.Parameters.IndexOf(name);
                if (index >= 0 && index < outerFunction.ParameterTypes.Count)
                    type = outerFunction.ParameterTypes[index];
            }
            if (string.IsNullOrEmpty(type))
                type = _currentCapturedVarAnnotations.GetValueOrDefault(name, "");

            if (DeletionAnalysis.IsConstAnnotation(type))
                type = type["const".Length..].Trim();

            if (!string.IsNullOrEmpty(type))
                annotations[name] = type;
        }

        return annotations;
    }

    /// <summary>
    /// 检查变量是否是当前类的静态字段（静态成员属于类型本身，读写都不经过 this）。
    /// </summary>
    public bool IsStaticClassField(string name)
    {
        return GetStaticFieldOwner(name) != null;
    }

    /// <summary>
    /// 解析静态字段的声明类型名：本类静态字段优先，其次按混入优先级查找 mixin 的静态外壳类，
    /// 最后沿父类链上溯（更近的类遮蔽更远父类的同名静态成员）。
    /// </summary>
    /// <remarks>
    /// mixin 的静态成员挂在同名「静态外壳」类上（<see cref="DeclareMixinStaticHolder"/>），
    /// 类只记录混入名。类方法体里的裸名静态字段必须落到声明它的 mixin 类型上，
    /// 才能与限定名 <c>MixinName.field</c> 共享同一份存储；泛型特化类（<c>Holder$int</c>）
    /// 同理落到未特化的外壳类 <c>Holder</c>。返回空表示不是静态字段。
    /// </remarks>
    public string? GetStaticFieldOwner(string name)
    {
        if (_currentClass == null)
        {
            return null;
        }

        var visitedMixins = new HashSet<string>(StringComparer.Ordinal);
        foreach (var metadata in EnumerateCurrentClassHierarchy())
        {
            if (metadata.StaticFields.Any(f => f.Name == name))
            {
                return metadata.Name;
            }

            // 泛型特化类（Holder$int / static 外壳）的静态字段声明在未特化类名的外壳上，
            // 特化本体只共享外壳的静态值字典；方法体裸名必须落到外壳，才能与
            // Holder.count / Holder<int>.count 读同一份存储。
            if (ResolveGenericStaticShellName(metadata) is { } shellName &&
                GetClassMetadata(shellName) is { } shell &&
                shell.StaticFields.Any(f => f.Name == name))
            {
                return shellName;
            }

            // 每层先看本层 mixin：更近的类遮蔽更远父类的静态字段。
            var mixinOwner = FindMixinStaticFieldOwner(metadata.Mixins, name, visitedMixins);
            if (mixinOwner != null)
            {
                return mixinOwner;
            }
        }

        return null;
    }

    /// <summary>
    /// 把泛型特化类名（<c>Holder$int</c>）映射回声明静态字段的未特化外壳类名（<c>Holder</c>）。
    /// </summary>
    /// <remarks>
    /// 特化类由 <see cref="EnsureSpecializedClass"/> 命名（模板名 + <c>$</c> + 实参）；
    /// 静态成员只在 <see cref="DeclareGenericStaticShell"/> 的外壳类上声明一份。
    /// 非特化类返回 <c>null</c>。
    /// </remarks>
    private string? ResolveGenericStaticShellName(ClassMetadata metadata)
    {
        foreach (var templateName in GenericClasses.Keys)
        {
            if (metadata.Name.Length > templateName.Length + 1 &&
                metadata.Name[templateName.Length] == '$' &&
                metadata.Name.StartsWith(templateName, StringComparison.Ordinal))
            {
                return templateName;
            }
        }

        return null;
    }

    /// <summary>
    /// 按混入优先级（列表正序）在 mixin 链上查找声明静态字段的外壳类名。
    /// </summary>
    private string? FindMixinStaticFieldOwner(List<string> mixinNames, string name, HashSet<string> visited)
    {
        foreach (var mixinName in mixinNames)
        {
            if (!visited.Add(mixinName))
            {
                continue;
            }

            // 静态外壳与 mixin 同名；外壳只含静态成员，命中即归它所有。
            if (GetClassMetadata(mixinName) is { } holder &&
                holder.StaticFields.Any(f => f.Name == name))
            {
                return mixinName;
            }

            var mixin = _bytecodeFile.Mixins.FirstOrDefault(m => m.Name == mixinName);
            if (mixin is { Mixins.Count: > 0 })
            {
                var owner = FindMixinStaticFieldOwner(mixin.Mixins, name, visited);
                if (owner != null)
                {
                    return owner;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// 沿当前类 → 父类链枚举类元数据（父类按 <see cref="ClassMetadata.BaseClassName"/> 解析）。
    /// </summary>
    /// <remarks>
    /// mixin 方法体编译时 <see cref="_currentClass"/> 是临时的字段上下文，不在字节码文件里，
    /// 此时链到此为止（其字段已合并在上下文自身）。
    /// </remarks>
    private IEnumerable<ClassMetadata> EnumerateCurrentClassHierarchy()
    {
        var visited = new HashSet<ClassMetadata>();
        ClassMetadata? current = _currentClass;
        while (current is not null && visited.Add(current))
        {
            yield return current;

            if (string.IsNullOrEmpty(current.BaseClassName))
            {
                yield break;
            }

            current = _bytecodeFile.Classes.FirstOrDefault(candidate => candidate.Name == current.BaseClassName);
        }
    }

    /// <summary>
    /// 当前类（含父类链）是否声明了指定名称的实例字段。
    /// </summary>
    public bool IsInstanceFieldInClassChain(string name)
    {
        return _currentClass is not null &&
               EnumerateCurrentClassHierarchy().Any(metadata => metadata.Fields.Any(f => f.Name == name));
    }

    /// <summary>
    /// 检查变量是否是当前类或其父类的字段（实例字段优先，其次静态字段）。
    /// </summary>
    public bool IsClassField(string name)
    {
        return IsInstanceFieldInClassChain(name) || GetStaticFieldOwner(name) is not null;
    }

    /// <summary>
    /// 分配局部变量（用于异常变量等临时变量）
    /// </summary>
    public int AllocateLocal(string name = "")
    {
        // 如果没有提供名称，生成一个临时名称
        if (string.IsNullOrEmpty(name))
        {
            name = $"<temp_{Guid.NewGuid():N}>";
        }

        return DeclareLocalVariable(name);
    }

    /// <summary>
    /// 释放局部变量（用于临时变量）
    /// 注意：这是一个占位方法，实际的局部变量管理由作用域处理
    /// </summary>
    public void FreeLocal(int localIndex)
    {
        // 在当前实现中，局部变量在作用域结束时自动释放
        // 这个方法主要用于代码可读性，表明临时变量不再使用
    }

    /// <summary>
    /// 添加常量到常量池
    /// </summary>
    public int AddConstant(object? value)
    {
        if (value is null)
            throw new ArgumentNullException(nameof(value), "常量池不接受 null 常量");
        return ConstantPool.AddConstant(value);
    }

    /// <summary>
    /// 添加异常表条目到当前函数
    /// </summary>
    public void AddExceptionTableEntry(ExceptionTableEntry entry)
    {
        _currentFunction?.ExceptionTable.Add(entry);
    }

    /// <summary>
    /// 全局变量名 → 类型注解。
    /// </summary>
    /// <remarks>
    /// 全局变量槽位本身不保存类型；这里记录 SetStatement 上的注解（<c>x:int &lt;- ...</c>），
    /// 供泛型调用点的类型实参推断使用（形参注解在 <see cref="FunctionMetadata.ParameterTypes"/>）。
    /// </remarks>
    public readonly Dictionary<string, string> GlobalVariableTypes = new();

    public void DeclareGlobalVariable(string name, string type = "")
    {
        if (!_bytecodeFile.GlobalVariables.Contains(name))
            _bytecodeFile.GlobalVariables.Add(name);

        if (!string.IsNullOrEmpty(type))
            GlobalVariableTypes[name] = type;
    }

    /// <summary>
    /// 查询全局变量的类型注解；没有注解时返回空串。
    /// </summary>
    public string GetGlobalVariableType(string name)
    {
        return GlobalVariableTypes.GetValueOrDefault(name, "");
    }

    /// <summary>
    /// 查询当前函数形参的类型注解。
    /// </summary>
    /// <remarks>
    /// 形参在 <c>CompileFunction</c> 里以 <c>DeclareLocalVariable(param)</c> 声明，
    /// 类型只保存在函数元数据的 <see cref="FunctionMetadata.ParameterTypes"/> 中，
    /// 因此 <c>GetLocalType</c> 查不到；泛型调用点的推断需要它。
    /// </remarks>
    public string GetParameterType(string name)
    {
        if (_currentFunction is null)
            return "";

        var index = _currentFunction.Parameters.IndexOf(name);
        if (index < 0 || index >= _currentFunction.ParameterTypes.Count)
            return "";

        return _currentFunction.ParameterTypes[index];
    }

    /// <summary>
    /// 当前函数是否存在同名形参（即使形参没有类型注解，也会遮蔽同名的全局绑定）。
    /// </summary>
    public bool IsParameter(string name)
    {
        return _currentFunction is not null && _currentFunction.Parameters.Contains(name);
    }

    /// <summary>
    /// 查询已编译函数的返回类型注解；函数不存在或没有注解时返回空串。
    /// </summary>
    public string GetFunctionReturnType(string name)
    {
        var function = _bytecodeFile.Functions.FirstOrDefault(f => f.Name == name);
        if (!string.IsNullOrEmpty(function?.ReturnType))
            return function.ReturnType;

        return _declaredReturnTypes.GetValueOrDefault(name, "");
    }

    /// <summary>
    /// 正在生成的泛型特化函数名。
    /// </summary>
    /// <remarks>
    /// 必须放在编译器级别而不是 visitor 上：<see cref="CompileFunction"/> 会新建 visitor 编译特化体，
    /// 函数元数据也要等编译结束才登记，visitor 级的防递归标记看不到外层正在生成的特化，
    /// 递归/互递归泛型调用会无限生成特化直到栈溢出。
    /// </remarks>
    private readonly HashSet<string> _functionsBeingSpecialized = new();

    /// <summary>
    /// 函数名 → 返回类型注解（预处理阶段登记，供前向引用的调用点做类型推断）。
    /// </summary>
    /// <remarks>
    /// <see cref="PreprocessFunctionDefinitions"/> 按源码顺序编译函数体，
    /// 被调函数即使写在后面，也能从这里拿到返回注解（已编译函数以函数表里的元数据为准）。
    /// 泛型函数不登记：它们的返回注解是类型参数（<c>T</c>），要按调用点推断后再替换。
    /// </remarks>
    private readonly Dictionary<string, string> _declaredReturnTypes = new();

    /// <summary>
    /// 登记函数声明的返回类型注解；空注解不登记。
    /// </summary>
    public void DeclareFunctionSignature(string name, string returnType)
    {
        if (!string.IsNullOrEmpty(returnType))
            _declaredReturnTypes[name] = returnType;
    }

    /// <summary>
    /// 标记一个泛型特化函数开始生成；已经在生成中时返回 <c>false</c>。
    /// </summary>
    public bool TryBeginSpecializingFunction(string name) => _functionsBeingSpecialized.Add(name);

    /// <summary>
    /// 标记一个泛型特化函数生成结束。
    /// </summary>
    public void EndSpecializingFunction(string name) => _functionsBeingSpecialized.Remove(name);

    public bool IsGlobalVariable(string name)
    {
        return _bytecodeFile.GlobalVariables.Contains(name);
    }

    /// <summary>nameof 编译期可见名字：局部/全局、函数、导入、类与枚举声明。</summary>
    public bool HasVisibleBinding(string name)
    {
        return IsLocalVariable(name) || IsGlobalVariable(name) || HasFunction(name) || IsImportedName(name) ||
               IsKnownClassTypeName(name) || _currentClass?.Name == name;
    }

    /// <summary>当前编译上下文是否把指定名字声明为类型。</summary>
    public bool IsKnownClassTypeName(string name)
    {
        return GetClassMetadata(name) is not null || _pendingClassSyntaxes.ContainsKey(name) ||
               _importedClassSyntaxes.ContainsKey(name) || GenericClasses.ContainsKey(name);
    }

    /// <summary>nameof 点链首段对应的声明类型名；无法证明时返回 null。</summary>
    public string? ResolveVisibleTypeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        if (IsKnownClassTypeName(name) || _currentClass?.Name == name)
            return name;

        if (IsLocalVariable(name))
        {
            var declared = NormalizeNameOfTypeName(GetLocalType(name));
            if (declared is not null)
                return declared;

            var parameter = NormalizeNameOfTypeName(GetParameterType(name));
            if (parameter is not null)
                return parameter;

            var hint = NormalizeNameOfTypeName(GetNameOfTypeHint(name));
            if (hint is not null)
                return hint;
        }

        if (IsGlobalVariable(name))
        {
            var declared = NormalizeNameOfTypeName(GetGlobalVariableType(name));
            if (declared is not null)
                return declared;
            var hint = NormalizeNameOfTypeName(GetNameOfTypeHint(name));
            if (hint is not null)
                return hint;
        }

        return null;
    }

    /// <summary>按声明查找类型的成员，并返回该成员的声明类型（无法证明具体类型时为 null）。</summary>
    public bool TryGetDeclaredMemberType(string? typeName, string memberName, out string? memberType)
    {
        memberType = null;
        var normalized = NormalizeNameOfTypeName(typeName);
        if (normalized is null)
            return false;
        var visited = new HashSet<string>(StringComparer.Ordinal);
        return TryGetDeclaredMemberTypeCore(normalized, memberName, visited, out memberType);
    }

    private bool TryGetDeclaredMemberTypeCore(string typeName, string memberName, HashSet<string> visited,
        out string? memberType)
    {
        memberType = null;
        if (!visited.Add(typeName))
            return false;

        var metadata = GetClassMetadata(typeName);
        if (metadata is not null)
        {
            var fields = metadata.Fields.Concat(metadata.StaticFields)
                .Where(f => f.Name == memberName).ToList();
            if (fields.Count > 0)
            {
                memberType = SingleNormalizedTypeName(fields.Select(f => f.TypeName));
                return true;
            }

            var methods = metadata.Methods.Concat(metadata.StaticMethods)
                .Where(m => m.Name == memberName).ToList();
            if (methods.Count > 0)
            {
                memberType = SingleNormalizedTypeName(methods.Select(m => m.Function.ReturnType));
                return true;
            }

            if (metadata.DeclaredMemberPositions.ContainsKey(memberName))
            {
                var nestedName = typeName + "." + memberName;
                memberType = GetClassMetadata(nestedName) is not null ? nestedName : null;
                return true;
            }

            if (metadata.BaseClassName is not null &&
                TryGetDeclaredMemberTypeCore(metadata.BaseClassName, memberName, visited, out memberType))
                return true;
            foreach (var iface in metadata.InterfaceNames.Concat(metadata.ImplementsInterfaces).Concat(metadata.Mixins))
                if (TryGetDeclaredMemberTypeCore(iface, memberName, visited, out memberType))
                    return true;
        }

        if (_pendingClassSyntaxes.TryGetValue(typeName, out var pending))
            return TryGetTemplateMemberType(typeName, ClassSyntaxRuntimeFactory.Create(pending), memberName, visited, out memberType);
        if (_importedClassSyntaxes.TryGetValue(typeName, out var imported))
            return TryGetTemplateMemberType(typeName, ClassSyntaxRuntimeFactory.Create(imported), memberName, visited, out memberType);
        if (GenericClasses.TryGetValue(typeName, out var template))
            return TryGetTemplateMemberType(typeName, template, memberName, visited, out memberType);
        return false;
    }

} 
