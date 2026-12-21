using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using System.Reflection.Emit;
using Old8Lang.Compiler.Helpers;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.ModuleObjects;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AsyncGeneration;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Execution;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.Interpreter;
using Old8Lang.ModuleSystem.Resolution;
using Old8Lang.ModuleSystem.StandardLibrary;
using Old8Lang.Runtime;
using Old8Lang.TypeSystem;
using System.Reflection;

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    /// 槽位按「模块 + 变量名」隔离（批次 44），合并时经当前模块映射换名，
    /// 两模块的同名变量不再共用裸名槽位。
    /// </remarks>
    private void MergeImportedModuleGlobals(BlockStatement block)
    {
        if (local.Globals is not { } globals || local.Interpreter is not { } interpreter)
        {
            return;
        }

        var moduleScope = Old8Lang.Compiler.GlobalVariableAnalysis.Analyze(block, local.FilePath, interpreter);
        foreach (var (name, type) in moduleScope.Types)
        {
            var slotName = globals.ResolveSlotName(name);
            globals.Types.TryAdd(slotName, type);
            // 模块顶层变量一律提升为隔离槽位：即使没有模块函数引用它，
            // 导入方的函数体也要能按导出表绑定到同一份存储（批次 51）。
            globals.Promote(slotName);
            var annotation = moduleScope.GetAnnotation(name);
            if (!string.IsNullOrEmpty(annotation))
            {
                globals.Annotations.TryAdd(slotName, annotation);
            }
        }

        foreach (var name in moduleScope.SlotNames)
        {
            globals.Promote(globals.ResolveSlotName(name));
        }
    }

    /// <summary>
    /// 收集模块体内在模块作用域赋值的名字（跳过函数/类等独立作用域的声明）。
    /// </summary>
    private static void CollectModuleAssignedNames(OldStatement statement, HashSet<string> names)
    {
        switch (statement)
        {
            case SetStatement { Id: { } id } when !string.IsNullOrEmpty(id.IdName):
                names.Add(id.IdName);
                return;
            case FuncInit or AsyncFuncInit or ClassInit or ClassFuncInitStatement or ClassFieldSetStatement
                or ExtensionDeclaration or ImportStatement or NativeStatement or ExternStatement or EnumInit:
                return;
        }

        for (var i = 0; i < statement.Count; i++)
        {
            if (statement[i] is { } child)
            {
                CollectModuleAssignedNames(child, names);
            }
        }
    }

    /// <summary>
    /// 复制具名函数的委托条目（含裸名字键与 <c>name$参数类型</c> 精确键）及其形参信息。
    /// </summary>
    private void RegisterFunctionAlias(string name, string alias, FileModuleExports? exports)
    {
        var sourceDelegates = exports?.Delegates ?? local.DelegateVar;
        var sourceParameters = exports?.Parameters ?? local.FuncParameters;
        var prefix = $"{name}$";
        foreach (var (key, method) in sourceDelegates.ToArray())
        {
            if (key != name && !key.StartsWith(prefix, StringComparison.Ordinal))
            {
                continue;
            }

            var aliasKey = alias + key[name.Length..];
            local.DelegateVar[aliasKey] = method;
            if (sourceParameters.TryGetValue(key, out var parameters))
            {
                local.FuncParameters[aliasKey] = parameters;
            }
        }
    }

    private void RegisterClassAlias(string name, string alias, FileModuleExports? exports)
    {
        var sourceClasses = exports?.Classes ?? local.ClassVar;
        if (sourceClasses.TryGetValue(name, out var classType))
        {
            local.ClassVar[alias] = classType;
        }

        foreach (var (key, value) in sourceClasses.ToArray())
        {
            if (!key.StartsWith($"{name}.", StringComparison.Ordinal))
            {
                continue;
            }

            // 嵌套类以 `Outer.Inner` 形式登记，别名同样替换前缀。
            local.ClassVar[alias + key[name.Length..]] = value;
        }
    }

    private void RegisterGenericAlias(string name, string alias, FileModuleExports? exports)
    {
        var sourceClasses = exports?.GenericClasses ?? local.GenericClasses;
        var sourceFunctions = exports?.GenericFunctions ?? local.GenericFunctions;
        if (sourceClasses.TryGetValue(name, out var genericClass))
        {
            local.GenericClasses[alias] = genericClass;
        }

        if (sourceFunctions.TryGetValue(name, out var genericFunction))
        {
            local.GenericFunctions[alias] = genericFunction;
        }
    }

    /// <summary>
    /// 复制模块变量的当前值到别名槽位。
    /// </summary>
    /// <remarks>
    /// 与函数/类不同，模块变量在导入时已有确定的值，别名以「导入那一刻的副本」绑定，
    /// 此后两者的写入互不影响（解释器里别名导入同样是导入的独立绑定）。
    /// 优先取该模块自身的导出快照：同名变量被后导入模块覆盖后，
    /// 只有快照还能给出「本模块」的槽位。
    /// </remarks>
    private void RegisterVariableAlias(string name, string alias, FileModuleExports? exports)
    {
        LocalBuilder? sourceLocal = null;
        Type? sourceType = null;
        if (exports is not null && exports.Variables.TryGetValue(name, out sourceLocal))
        {
            sourceType = exports.VariableTypes.TryGetValue(name, out var exportedType)
                ? exportedType
                : sourceLocal.LocalType;
        }
        else if (local.LocalVar.TryGetValue(name, out sourceLocal))
        {
            sourceType = local.LocalVarTypes.TryGetValue(name, out var localType)
                ? localType
                : sourceLocal.LocalType;
        }

        var entryGlobals = local.Globals is { } candidateGlobals &&
                           candidateGlobals.ActiveModuleVariables is null &&
                           candidateGlobals.IsSlot(alias)
            ? candidateGlobals
            : null;

        if (sourceLocal is not null)
        {
            sourceType ??= sourceLocal.LocalType;
            if (alias == name && exports is null)
            {
                // 同名且没有模块快照时槽位已在裸名下，无需复制。
                return;
            }

            local.EmitCheckDeletionFlag(ilGenerator, name);
            ilGenerator.Emit(OpCodes.Ldloc, sourceLocal);
            if (entryGlobals is not null)
            {
                // 入口函数在独立 DynamicMethod 中读取入口槽位；导入值直接写入槽位，
                // 不能再建入口局部副本，否则顶层重赋值和函数读取会分叉（I1/I2）。
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitStoreGlobal(
                    ilGenerator, local, alias, entryGlobals.GetType(alias), sourceType);
                local.LocalVarAnnotations.Remove(alias);
                return;
            }

            var aliasLocal = ilGenerator.DeclareLocal(sourceType);
            ilGenerator.Emit(OpCodes.Stloc, aliasLocal);
            local.LocalVar[alias] = aliasLocal;
            local.LocalVarTypes[alias] = sourceType;
            local.LocalVarAnnotations.Remove(alias);
            return;
        }

        // 被函数体引用而提升到全局槽位的模块变量：读取槽位后落到别名局部变量。
        if (local.Globals is { } globals && globals.IsSlot(name))
        {
            var slotType = globals.GetType(name);
            Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitLoadGlobal(ilGenerator, local, name, slotType);
            if (entryGlobals is not null)
            {
                Old8Lang.Compiler.Persistence.PersistedAssemblyHelper.EmitStoreGlobal(
                    ilGenerator, local, alias, entryGlobals.GetType(alias), slotType);
                local.LocalVarAnnotations.Remove(alias);
                return;
            }

            var aliasLocal = ilGenerator.DeclareLocal(slotType);
            ilGenerator.Emit(OpCodes.Stloc, aliasLocal);
            local.LocalVar[alias] = aliasLocal;
            local.LocalVarTypes[alias] = slotType;
        }
    }

    private void RegisterStaticClassAlias(string name, string alias)
    {
        if (local.GlobalStaticClasses.TryGetValue(name, out var staticClass))
        {
            local.GlobalStaticClasses[alias] = staticClass;
        }
    }

    /// <summary>
    /// 访问 NativeStatement 节点（编译器）
    /// </summary>
    public object? VisitNativeStatement(NativeStatement node)
    {
        // 优先从当前 AppDomain 已加载程序集中解析（如 Old8LangLib），避免重复 LoadFile 隔离加载上下文
        Assembly? assembly = AppDomain.CurrentDomain.GetAssemblies()
            .FirstOrDefault(a => string.Equals(a.GetName().Name, node.DllName, StringComparison.OrdinalIgnoreCase));

        if (assembly is null)
        {
            string path;
            try
            {
                path = DllPathResolver.ResolveDllPath(
                    node.DllName,
                    null,
                    local.FilePath,
                    local.Interpreter?.Manager.StandardLibraries ?? StandardLibraryCatalog.Empty);
            }
            catch (FileNotFoundException ex)
            {
                throw new ImportError(new SourcePosition(0, 0), $"IL 模式：导入原生库失败：\n{ex.Message}");
            }

            try
            {
                assembly = Assembly.LoadFrom(path);
            }
            catch (Exception ex)
            {
                throw new ImportError(new SourcePosition(0, 0), $"IL 模式：加载 DLL 文件失败：{path}\n错误：{ex.Message}");
            }
        }

        var type = assembly.GetType($"{node.DllName}.{node.ClassName}")
                   ?? assembly.GetType(node.ClassName)
                   ?? assembly.GetTypes().FirstOrDefault(t => t.Name == node.ClassName || t.FullName == node.ClassName);

        if (!string.IsNullOrEmpty(node.Name))
        {
            type = assembly.GetType($"{node.Name}.{node.ClassName}") ?? Type.GetType($"{node.Name}.{node.ClassName}") ?? type;
            if (type is null)
                throw new TypeError(node, $"找不到类型 {node.Name}.{node.ClassName}");

            local.ClassVar[node.ClassName] = type;
            return null;
        }

        if (type is null)
        {
            throw new TypeError(node, $"在程序集 '{node.DllName}' 中找不到类型 '{node.ClassName}'");
        }

        static void RegisterNativeMethod(LocalManager targetLocal, string registerName, MethodInfo method)
        {
            var paramTypeNames = string.Join("_", method.GetParameters().Select(p => p.ParameterType.Name));
            targetLocal.DelegateVar.TryAdd($"{registerName}${paramTypeNames}", method);
            targetLocal.DelegateVar.TryAdd(registerName, method);
        }

        if (!string.IsNullOrEmpty(node.MethodName))
        {
            var matched = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == node.MethodName)
                .ToArray();
            if (matched.Length == 0)
                throw new InvalidOperationError(node, $"找不到方法 {node.MethodName} 在 {node.ClassName} 类中");

            var registerName = string.IsNullOrEmpty(node.NativeName) ? node.MethodName : node.NativeName;
            foreach (var method in matched)
            {
                RegisterNativeMethod(local, registerName, method);
            }
            return null;
        }

        // 处理批量导入所有方法：extern "DllName" ClassName *
        if (node.ImportAll)
        {
            var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static);
            if (methods.Length == 0)
            {
                throw new InvalidOperationError(node, $"类 {node.ClassName} 中没有找到公共静态方法");
            }

            foreach (var method in methods)
            {
                if (method.DeclaringType == typeof(object))
                    continue;

                RegisterNativeMethod(local, method.Name, method);
            }

            return null;
        }

        // 处理选择性导入多个方法：extern "DllName" ClassName { Method1, Method2 }
        if (node.MethodList is { Count: > 0 })
        {
            foreach (var methodName in node.MethodList)
            {
                var matched = type.GetMethods(BindingFlags.Public | BindingFlags.Static)
                    .Where(m => m.Name == methodName)
                    .ToArray();
                if (matched.Length == 0)
                {
                    throw new InvalidOperationError(node, $"找不到方法 {methodName} 在 {node.ClassName} 类中");
                }

                foreach (var method in matched)
                {
                    RegisterNativeMethod(local, methodName, method);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// 把具名函数的名称与形参登记到运行期反射表，供 IL 模式的 GetFunctionInfo 使用。
    /// </summary>
    private static void RegisterCompiledFunctionReflection(
        System.Reflection.MethodInfo method,
        string methodName,
        FuncLangValue func)
    {
        var parameters = func.Ids?.Select(id => id.IdName).ToList() ?? [];
        FunctionReflectionRegistry.Register(
            method,
            func.Id?.IdName ?? methodName,
            parameters,
            func.Ids?.Any(id => id.DefaultValue != null) ?? false,
            func.IsGeneric);
    }

    /// <summary>
    /// 异步函数版本的反射元数据登记。
    /// </summary>
    private static void RegisterCompiledFunctionReflection(
        System.Reflection.MethodInfo method,
        string methodName,
        AsyncFuncLangValue func)
    {
        var parameters = func.Ids?.Select(id => id.IdName).ToList() ?? [];
        FunctionReflectionRegistry.Register(
            method,
            func.Id?.IdName ?? methodName,
            parameters,
            func.Ids?.Any(id => id.DefaultValue != null) ?? false,
            isGeneric: false);
    }
} 
