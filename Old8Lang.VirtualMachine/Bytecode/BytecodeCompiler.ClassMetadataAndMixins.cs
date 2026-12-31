using Old8Lang.AST.Expression;
using Old8Lang.Runtime;
using Old8Lang.AST;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.AnyValues;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

namespace Old8Lang.Bytecode;

public partial class BytecodeCompiler
{
    public bool IsClassName(string name)
    {
        return _bytecodeFile.Classes.Any(c => c.Name == name);
    }

    /// <summary>
    /// 类方法体内按裸名引用嵌套类时解析为完整名（<c>Outer.Inner</c>）。
    /// 嵌套类以完整名登记在类表中，方法体内的 <c>Inner()</c> 只有经此映射
    /// 才能按类实例化处理，而不是当成未定义函数。
    /// </summary>
    public bool TryResolveNestedClassName(string name, out string qualifiedName)
    {
        qualifiedName = name;
        if (_currentClass is null || string.IsNullOrEmpty(_currentClass.Name))
        {
            return false;
        }

        var candidate = _currentClass.Name + "." + name;
        if (GetClassMetadata(candidate) is null)
        {
            return false;
        }

        qualifiedName = candidate;
        return true;
    }

    /// <summary>
    /// 获取类元数据
    /// </summary>
    public ClassMetadata? GetClassMetadata(string name)
    {
        return _bytecodeFile.Classes.FirstOrDefault(c => c.Name == name);
    }

    /// <summary>
    /// 当前是否正在编译类方法体本身（而不是方法体内嵌套的 lambda / 具名函数）。
    /// 实例方法的第一个形参固定是 <c>this</c>，闭包里的 <c>this</c> 只能来自捕获环境。
    /// </summary>
    public bool IsCompilingClassMethodBody =>
        _currentClass is not null &&
        _currentFunction is { Parameters.Count: > 0, ParameterTypes.Count: > 0 } function &&
        function.Parameters[0] == "this" &&
        function.ParameterTypes[0] == _currentClass.Name;

    /// <summary>
    /// 类（含父类链）是否声明了指定名称的实例方法。
    /// 供类方法体内的裸方法调用按隐式 <c>this.method()</c> 解析。
    /// </summary>
    /// <remarks>
    /// 方法体编译期的「当前类」也可能是一个 mixin（<see cref="DeclareMixin"/> 以 mixin 名
    /// 作 <c>this</c> 的声明类型）：mixin 方法体里的裸名调用要沿 mixin 自身与父 mixin
    /// 的方法表解析，运行期再按实现类的实际类型分派。
    /// </remarks>
    public bool IsInstanceMethodInClassChain(string className, string methodName)
    {
        // mixin 与同名静态外壳类可能同时存在，先按 mixin 处理：
        // 外壳类只登记静态成员，查不到实例方法。
        if (_bytecodeFile.Mixins.Any(mixin => mixin.Name == className))
        {
            return IsInstanceMethodInMixin(className, methodName, new HashSet<string>(StringComparer.Ordinal));
        }

        var visitedClasses = new HashSet<string>(StringComparer.Ordinal);
        var visitedMixins = new HashSet<string>(StringComparer.Ordinal);
        var current = className;
        while (current is not null && visitedClasses.Add(current))
        {
            var metadata = GetClassMetadata(current);
            if (metadata is null)
            {
                return false;
            }

            if (metadata.Methods.Any(method => method.Name == methodName))
            {
                return true;
            }

            // mixin 方法经运行期方法表参与实例分派，编译期同样要算进类的实例方法面。
            foreach (var mixinName in metadata.Mixins)
            {
                if (IsInstanceMethodInMixin(mixinName, methodName, visitedMixins))
                {
                    return true;
                }
            }

            current = metadata.BaseClassName;
        }

        return false;
    }

    private bool IsInstanceMethodInMixin(string mixinName, string methodName, HashSet<string> visited)
    {
        if (!visited.Add(mixinName))
        {
            return false;
        }

        var metadata = _bytecodeFile.Mixins.FirstOrDefault(mixin => mixin.Name == mixinName);
        if (metadata is null)
        {
            return false;
        }

        if (metadata.Methods.Any(method => method.Name == methodName))
        {
            return true;
        }

        return metadata.Mixins.Any(nested => IsInstanceMethodInMixin(nested, methodName, visited));
    }

    /// <summary>
    /// 已声明的类（按声明顺序）。
    /// </summary>
    /// <remarks>
    /// 接口默认方法要在编译期并入实现类，而类可能先于接口声明，
    /// 因此接口编译完需要回查已经声明过、直接实现该接口的类。
    /// </remarks>
    public IReadOnlyList<ClassMetadata> DeclaredClasses => _bytecodeFile.Classes;

    /// <summary>
    /// 收集 mixin（含父 mixin）声明的方法名。
    /// </summary>
    /// <remarks>
    /// 与 IL 后端的合并顺序保持一致：mixin 成员先合并、接口默认方法后合并且跳过同名，
    /// 因此接口默认方法遇到 mixin 已提供的方法名时不应再补进类方法表。
    /// mixin 尚未声明时（后置声明）查不到，按空集合处理。
    /// </remarks>
    public HashSet<string> CollectMixinMethodNames(IEnumerable<string> mixinNames)
    {
        var methodNames = new HashSet<string>(StringComparer.Ordinal);
        var visitedMixins = new HashSet<string>(StringComparer.Ordinal);

        void Collect(string mixinName)
        {
            if (!visitedMixins.Add(mixinName))
            {
                return;
            }

            var mixinMetadata = _bytecodeFile.Mixins.FirstOrDefault(m => m.Name == mixinName);
            if (mixinMetadata == null)
            {
                return;
            }

            foreach (var method in mixinMetadata.Methods)
            {
                methodNames.Add(method.Name);
            }

            foreach (var parentMixin in mixinMetadata.Mixins)
            {
                Collect(parentMixin);
            }
        }

        foreach (var mixinName in mixinNames)
        {
            Collect(mixinName);
        }

        return methodNames;
    }

    // ===== 泛型类和函数管理 =====

    /// <summary>
    /// 注册泛型类定义
    /// </summary>
    public void RegisterGenericClass(string className, TypeTemplate typeTemplate)
    {
        GenericClasses[className] = typeTemplate;
    }

    /// <summary>
    /// 注册泛型函数定义
    /// </summary>
    public void RegisterGenericFunction(string funcName, FuncLangValue funcValue)
    {
        GenericFunctions[funcName] = funcValue;
    }

    /// <summary>
    /// 检查是否是泛型类
    /// </summary>
    public bool IsGenericClass(string name)
    {
        return GenericClasses.ContainsKey(name);
    }

    /// <summary>
    /// 检查是否是泛型函数
    /// </summary>
    public bool IsGenericFunction(string name)
    {
        return GenericFunctions.ContainsKey(name);
    }

    /// <summary>
    /// 判断形参默认值表达式其实是被解析成 lambda 的函数类型注解（形如 <c>(int, string) -> bool</c>）。
    /// </summary>
    /// <remarks>
    /// 解析器对「冒号后不是标识符」的形参走默认值分支，函数类型注解因此落成 lambda 形态的
    /// <see cref="LangId.DefaultValue"/>：无形参/返回注解的同步 lambda、形参名全是类型名、
    /// 函数体只有一个 <c>return &lt;类型名&gt;</c>。把类型名当变量读的 lambda 没有实际意义，
    /// 据此把它与真正的默认值表达式区分开（调用时从不求值）。
    /// </remarks>
    public bool IsFunctionTypeAnnotation(LangExpression expression)
    {
        if (expression is not LambdaExpression { IsAsync: false, Id: null } lambda)
            return false;

        if (lambda.Parameters.Count == 0)
            return false;

        if (lambda.Body.ImportStatements.Count != 0 ||
            lambda.Body.OtherStatements is not [ReturnStatement { Expression: LangId returnType }])
        {
            return false;
        }

        return IsTypeNameIdentifier(returnType) && lambda.Parameters.All(IsFunctionTypeParameter);
    }

    private bool IsFunctionTypeParameter(LangId parameter) =>
        !parameter.IsParams && parameter.DefaultValue is null && IsTypeNameIdentifier(parameter);

    private bool IsTypeNameIdentifier(LangId id) =>
        string.IsNullOrEmpty(id.AssumptionType) && IsTypeName(id.IdName);

    private bool IsTypeName(string name) =>
        name is "int" or "string" or "double" or "bool" or "char" or "long" or "float" or "byte" or "short"
            or "decimal" or "void" or "object" or "dynamic" or "any" or "array" or "list" or "dict" or "function"
        || IsClassName(name)
        // 泛型特化时形参注解里的 T 不是默认值表达式，而是当前映射中的类型参数。
        || CurrentTypeParameterMapping.ContainsKey(name);

    /// <summary>
    /// 计算常量表达式的值（用于默认参数）
    /// </summary>
    private object? EvaluateConstantExpression(LangExpression expr)
    {
        return expr switch
        {
            ScalarLiteralExpression literal => EvaluateConstantExpression(ScalarLiteralRuntimeValueFactory.Create(literal)),
            IntLangValue intVal => intVal.Value,
            DoubleLangValue doubleVal => doubleVal.Value,
            StringLangValue stringVal => stringVal.Value,
            BoolLangValue boolVal => boolVal.Value,
            CharLangValue charVal => charVal.Value,
            NullLangValue => null,
            // 字段/默认参数的集合字面量：递归求值后按 VM 运行期表示构造，
            // 与 NewList / NewArray / NewDict 指令压栈的类型一致。
            ListLiteralExpression list =>
                list.Elements.Select(EvaluateConstantExpression).ToList(),
            ArrayLiteralExpression array =>
                array.Elements.Select(EvaluateConstantExpression).ToArray(),
            DictionaryLiteralExpression dictionary => EvaluateConstantDictionary(dictionary),
            _ => throw new NotSupportedException($"虚拟机模式不支持非常量默认参数表达式: {expr.GetType().Name}")
        };
    }

    private object? EvaluateConstantDictionary(DictionaryLiteralExpression dictionary)
    {
        var result = Old8Lang.Execution.DictionaryConstructionRuntime.CreateObjectDictionary();
        foreach (var item in dictionary.Items)
        {
            switch (item)
            {
                case DictionaryKeyValueItem pair:
                    Old8Lang.Execution.DictionaryConstructionRuntime.SetObjectEntry(result,
                        EvaluateConstantExpression(pair.Key), EvaluateConstantExpression(pair.Value), pair.Position);
                    break;
                case DictionarySpreadItem spread:
                    Old8Lang.Execution.DictionaryConstructionRuntime.AppendObjectSpread(result,
                        EvaluateConstantExpression(spread.Source), spread.Position);
                    break;
                default:
                    throw new NotSupportedException($"虚拟机模式不支持字典项类型: {item.GetType().Name}");
            }
        }

        return result;
    }

    /// <summary>字段默认值延迟到运行期求值的元数据标记。</summary>
    public const int DeferredFieldInitializerMarker = Old8Lang.Bytecode.Metadata.FieldMetadata.DeferredFieldInitializerMarker;

    /// <summary>常量池可无损序列化的标量默认值；集合与对象默认值走运行期初始化函数。</summary>
    internal static bool IsStorableDefaultConstant(object? value) =>
        value is null or int or double or string or bool or char;

    /// <summary>
    /// 尝试在编译期求值；非常量表达式返回 false。
    /// </summary>
    private bool TryEvaluateConstantExpression(LangExpression expr, out object? value)
    {
        try
        {
            value = EvaluateConstantExpression(expr);
            return true;
        }
        catch (NotSupportedException)
        {
            value = null;
            return false;
        }
    }

    /// <summary>
    /// 字段默认值初始化函数的命名约定：<c>&lt;field_default:类名.字段名&gt;</c>。
    /// 虚拟机在实例创建时按该名字查找并调用，让非常量默认值在运行期按语言作用域求值。
    /// </summary>
    public static string FieldDefaultInitializerName(string className, string fieldName) =>
        $"<field_default:{className}.{fieldName}>";

    /// <summary>
    /// 把非常量的字段默认值表达式编译成无参函数，并登记进当前字节码文件。
    /// </summary>
    private void CompileDeferredFieldInitializer(string className, string fieldName, LangExpression initialValue)
    {
        // WHY: 字段默认值在实例创建时于类作用域之外求值，裸名不能解析成 this.字段。
        var oldClass = _currentClass;
        _currentClass = null;
        try
        {
            var body = new BlockStatement([new ReturnStatement(initialValue)], initialValue.Position);
            CompileFunction(FieldDefaultInitializerName(className, fieldName), [], [], [], body,
                declarationPosition: initialValue.Position);
        }
        finally
        {
            _currentClass = oldClass;
        }
    }

    /// <summary>
    /// 局部槽位分配器：同一作用域链上的所有作用域共享一个分配器，
    /// 保证子作用域分配的槽位不会被父作用域后续声明复用，LocalCount 也能覆盖全部槽位。
    /// </summary>
    private sealed class LocalSlotAllocator
    {
        public int Next;
    }

    /// <summary>
    /// 局部作用域
    /// </summary>
    private class Scope
    {
        private readonly Dictionary<string, int> _locals = new();
        private readonly Dictionary<string, string> _localTypes = new();
        private readonly Dictionary<string, string> _nameOfTypeHints = new(StringComparer.Ordinal);
        private readonly HashSet<string> _lockedNames = new(StringComparer.Ordinal);
        private readonly HashSet<string> _readonlyNames = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Stack<BindingShadowState>> _bindingShadows =
            new(StringComparer.Ordinal);
        private readonly LocalSlotAllocator _allocator;
        private readonly Scope? _parent;

        private readonly record struct BindingShadowState(
            bool HadLocal, int Index, bool HadType, string? Type,
            bool HadNameOfHint, string? NameOfHint, bool WasReadonly, bool WasLocked);

        public Scope(Scope? parent)
        {
            _parent = parent;
            _allocator = parent?._allocator ?? new LocalSlotAllocator();
        }

        /// <summary>查找最近绑定所在的作用域（含自身）。（T10）</summary>
        public bool TryGetBindingScope(string name, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Scope? bindingScope)
        {
            for (var scope = this; scope is not null; scope = scope._parent)
            {
                if (!scope._locals.ContainsKey(name))
                    continue;
                bindingScope = scope;
                return true;
            }

            bindingScope = null;
            return false;
        }

        /// <summary>在本作用域登记锁定标记。（T10）</summary>
        public void MarkLockedHere(string name) => _lockedNames.Add(name);

        /// <summary>本作用域是否带该名字的锁定标记。（T10）</summary>
        public bool IsLockedHere(string name) => _lockedNames.Contains(name);

        /// <summary>在本作用域登记 `const` 只读标记（随作用域退出一起消失）。</summary>
        public void MarkReadonlyHere(string name) => _readonlyNames.Add(name);

        /// <summary>本作用域是否把该绑定声明为 `const`。</summary>
        public bool IsReadonlyHere(string name) => _readonlyNames.Contains(name);

        public int DeclareLocal(string name, string type = "")
        {
            if (_locals.TryGetValue(name, out var local))
            {
                // 如果变量已存在，更新类型（如果有新类型）
                if (!string.IsNullOrEmpty(type))
                {
                    _localTypes[name] = type;
                }

                return local;
            }

            int index = _allocator.Next++;
            _locals[name] = index;
            if (!string.IsNullOrEmpty(type))
            {
                _localTypes[name] = type;
            }

            return index;
        }

        public bool HasLocal(string name)
        {
            return _locals.ContainsKey(name) || (_parent?.HasLocal(name) ?? false);
        }

        /// <summary>本作用域自身声明的绑定（不含父作用域）。</summary>
        public IEnumerable<(string Name, int Index, string Type, bool IsReadonly, bool IsLocked)> GetOwnBindings()
        {
            foreach (var (name, index) in _locals)
            {
                yield return (name, index, _localTypes.GetValueOrDefault(name, string.Empty),
                    _readonlyNames.Contains(name), _lockedNames.Contains(name));
            }
        }

        /// <summary>在当前作用域重新登记一个已存在的绑定（不分配新槽位）。</summary>
        public void BindExisting(string name, int index, string type, bool isReadonly, bool isLocked)
        {
            _locals[name] = index;
            if (!string.IsNullOrEmpty(type))
                _localTypes[name] = type;
            if (isReadonly)
                _readonlyNames.Add(name);
            if (isLocked)
                _lockedNames.Add(name);
        }

        public int BeginBindingShadow(string name)
        {
            var hadLocal = _locals.TryGetValue(name, out var oldIndex);
            var hadType = _localTypes.TryGetValue(name, out var oldType);
            var hadNameOfHint = _nameOfTypeHints.TryGetValue(name, out var oldNameOfHint);
            var state = new BindingShadowState(
                hadLocal, oldIndex, hadType, oldType,
                hadNameOfHint, oldNameOfHint,
                _readonlyNames.Contains(name), _lockedNames.Contains(name));
            if (!_bindingShadows.TryGetValue(name, out var stack))
            {
                stack = new Stack<BindingShadowState>();
                _bindingShadows[name] = stack;
            }

            stack.Push(state);
            _readonlyNames.Remove(name);
            _lockedNames.Remove(name);
            _nameOfTypeHints.Remove(name);
            var index = _allocator.Next++;
            _locals[name] = index;
            _localTypes.Remove(name);
            return index;
        }

        public void EndBindingShadow(string name)
        {
            if (!_bindingShadows.TryGetValue(name, out var stack) || stack.Count == 0)
            {
                return;
            }

            var state = stack.Pop();
            if (state.HadLocal)
            {
                _locals[name] = state.Index;
            }
            else
            {
                _locals.Remove(name);
            }

            if (state.HadType)
            {
                _localTypes[name] = state.Type!;
            }
            else
            {
                _localTypes.Remove(name);
            }

            if (state.HadNameOfHint)
            {
                _nameOfTypeHints[name] = state.NameOfHint!;
            }
            else
            {
                _nameOfTypeHints.Remove(name);
            }

            if (state.WasReadonly)
            {
                _readonlyNames.Add(name);
            }
            else
            {
                _readonlyNames.Remove(name);
            }

            if (state.WasLocked)
            {
                _lockedNames.Add(name);
            }
            else
            {
                _lockedNames.Remove(name);
            }
        }

        public int GetLocalIndex(string name)
        {
            if (_locals.TryGetValue(name, out int index))
                return index;
            return _parent?.GetLocalIndex(name) ?? -1;
        }

        public string GetLocalType(string name)
        {
            if (_locals.ContainsKey(name))
                return _localTypes.GetValueOrDefault(name, "");
            return _parent?.GetLocalType(name) ?? "";
        }

        /// <summary>只取最近绑定所在作用域登记的类型提示，不向父作用域穿透同名绑定。</summary>
        public string GetBindingNameOfTypeHint(string name)
        {
            if (_locals.ContainsKey(name))
                return _nameOfTypeHints.GetValueOrDefault(name, "");
            return _parent?.GetBindingNameOfTypeHint(name) ?? "";
        }

        public void SetNameOfTypeHint(string name, string? typeName)
        {
            if (string.IsNullOrEmpty(typeName))
                _nameOfTypeHints.Remove(name);
            else
                _nameOfTypeHints[name] = typeName;
        }

        public string GetNameOfTypeHint(string name)
        {
            if (_nameOfTypeHints.TryGetValue(name, out var hint))
                return hint;
            return _parent?.GetNameOfTypeHint(name) ?? "";
        }

        public int LocalCount => _allocator.Next;
    }

} 
