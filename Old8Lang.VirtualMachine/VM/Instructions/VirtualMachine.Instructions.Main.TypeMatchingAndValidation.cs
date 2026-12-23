using System.Collections;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.TypeSystem;

namespace Old8Lang.Bytecode.VM;

/// <summary>Partial implementation split from VirtualMachine.Instructions.Main.</summary>
public partial class VirtualMachine
{

    private bool CheckTypeMatchInContext(string typeName, VmValue val,
        string? sourceFile, BytecodeFile? definingFile)
    {
        if (typeName.Contains("->", StringComparison.Ordinal))
            return CheckFunctionTypeMatch(typeName, val.ToObject());
        if (typeName.Length >= 2 && typeName[0] == '[' && typeName[^1] == ']')
        {
            return val.Kind == VmValueKind.Object && val.ObjectRef is Array or IList;
        }
        // 空值走统一的 null 契约（与解释器 TypeChecker 一致）：
        // 非可空值类型注解拒绝，引用类型注解与 any/object 接受。
        if (val.Kind == VmValueKind.Null ||
            (val.Kind == VmValueKind.Object &&
             val.ObjectRef is null or AST.Expression.Value.NullLangValue))
        {
            return CheckTypeMatchInContext(typeName, null, sourceFile, definingFile);
        }

        switch (typeName)
        {
            case "int":
                if (val.Kind == VmValueKind.Int) return true;
                if (val.Kind != VmValueKind.Object) return false;
                return val.ObjectRef is AST.Expression.Value.IntLangValue;
            case "double":
                if (val.Kind is VmValueKind.Double or VmValueKind.Int) return true;
                if (val.Kind != VmValueKind.Object) return false;
                return val.ObjectRef is AST.Expression.Value.DoubleLangValue or AST.Expression.Value.IntLangValue;
            case "bool":
                if (val.Kind == VmValueKind.Bool) return true;
                if (val.Kind != VmValueKind.Object) return false;
                return val.ObjectRef is AST.Expression.Value.BoolLangValue;
            case "char":
                if (val.Kind == VmValueKind.Char) return true;
                if (val.Kind != VmValueKind.Object) return false;
                return val.ObjectRef is AST.Expression.Value.CharLangValue;
            case "string":
                return val.Kind == VmValueKind.Object &&
                       val.ObjectRef is string or AST.Expression.Value.StringLangValue;
            case "any":
            case "object":
                return true;
            case "null":
                return val.Kind == VmValueKind.Null ||
                       (val.Kind == VmValueKind.Object && val.ObjectRef is AST.Expression.Value.NullLangValue);
            case "array":
                return val.Kind == VmValueKind.Object && val.ObjectRef is Array;
            case "list":
                return val.Kind == VmValueKind.Object && val.ObjectRef is IList;
            case "dict":
            case "dictionary":
                return val.Kind == VmValueKind.Object &&
                       val.ObjectRef is IDictionary or AST.Expression.Value.DictionaryLangValue;
            case "tuple":
                return val.Kind == VmValueKind.Object && val.ObjectRef is Tuple<object?, object?>;
        }

        if (val.Kind == VmValueKind.Object &&
            val.ObjectRef is BytecodeObjectInstance businessObj)
        {
            var businessMatch = TryMatchBusinessExceptionType(
                businessObj, typeName, sourceFile, definingFile);
            if (businessMatch.HasValue)
                return businessMatch.Value;
        }

        // 自定义类 / 接口 / Mixin 零分配快速路径（使用预计算 ClassInstanceLayout）
        if (val.Kind == VmValueKind.Object &&
            val.ObjectRef is BytecodeObjectInstance bObj &&
            typeName.AsSpan().IndexOfAny(ComplexTypeChars) < 0)
        {
            // 普通类按当前可见声明解析身份：选择性别名导入只绑定别名，未导入的原名
            // 不得因为对象自身类名恰好相同而命中；别名解析到同一声明时正常命中。
            var visibleClassMatch = TryMatchVisibleUserClass(bObj, typeName, sourceFile, definingFile);
            if (visibleClassMatch.HasValue)
            {
                return visibleClassMatch.Value;
            }

            if (bObj.Layout is { } bLayout && bLayout.IsAssignableTo(typeName))
            {
                return true;
            }

            if (typeName.Equals("any", StringComparison.OrdinalIgnoreCase) ||
                typeName.Equals("object", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        return CheckTypeMatchInContext(typeName, val.ToObject(), sourceFile, definingFile);
    }

    private bool CheckTypeMatch(string typeName, object? val) =>
        CheckTypeMatchInContext(typeName, val, null, null);

    private bool CheckTypeMatchInContext(string typeName, object? val,
        string? sourceFile, BytecodeFile? definingFile)
    {
        if (typeName.Contains("->", StringComparison.Ordinal))
            return CheckFunctionTypeMatch(typeName, val);
        if (typeName.Length >= 2 && typeName[0] == '[' && typeName[^1] == ']')
        {
            return val is Array or IList;
        }
        if (val is Old8Exception codedError &&
            string.Equals(codedError.ErrorCode, typeName.Trim(), StringComparison.Ordinal))
        {
            return true;
        }

        if (val is BytecodeObjectInstance businessObj)
        {
            var businessMatch = TryMatchBusinessExceptionType(
                businessObj, typeName, sourceFile, definingFile);
            if (businessMatch.HasValue)
                return businessMatch.Value;
        }

        if (val is not null && LangErrorBridge.GetErrorCapture(val) is { } sharedErrorCapture)
        {
            var expected = typeName.Trim();
            if (expected is "any" or "object" or "Exception" or "Old8Exception")
                return true;
            if (string.Equals(sharedErrorCapture.Body.ErrorCode, expected, StringComparison.Ordinal))
                return true;
            return LangErrorTypes.IsSameOrSubtype(sharedErrorCapture.Body.TypeName, expected);
        }

        // await 等异步路径会把结果包在 LangValueType 里（如 IntLangValue），
        // 而类型注解校验按底层 CLR 值判断；先拆包，否则 `func f() -> int { return await g() }`
        // 会误报「期望 int，但得到 IntLangValue」。
        val = UnwrapValueWrapper(val);

        // null 契约（G1）：非可空值类型注解与无法解析的未知类型名拒绝 null；string、容器、
        // 已定义类/枚举等引用类型注解与 any/object/含 null 的联合类型接受 null。
        if (val == null)
        {
            var nullTarget = typeName.Trim();
            if (ContainsTopLevelChar(nullTarget, '&'))
            {
                return SplitTopLevel(nullTarget, '&').All(type => CheckTypeMatchInContext(type, null, sourceFile, definingFile));
            }

            if (ContainsTopLevelChar(nullTarget, '|'))
            {
                return SplitTopLevel(nullTarget, '|').Any(type => CheckTypeMatchInContext(type, null, sourceFile, definingFile));
            }

            return TypeChecker.AcceptsNullAnnotation(nullTarget, IsKnownVmTypeName);
        }

        // 基础类型零分配快速判定。
        // 通用分支会对类型名调用多次 ToLower()（每次都会分配一个新字符串），而
        // 返回值校验与参数校验在热路径上每次都调用本方法，因此这里先用精确匹配短路。
        // 语义与下面的通用分支完全一致（含 null 的处理差异）。
        switch (typeName)
        {
            case "int": return val is int;
            case "double": return val is double or int;
            case "string": return val is string;
            case "bool": return val is bool;
            case "char": return val is char;
            case "any": return true;
            // object 表示「任意值」，null 也算（与解释器 TypeChecker 及本方法下面的通用分支一致）
            case "object": return true;
            case "null": return val == null;
            case "array": return val is Array;
            case "list": return val is IList;
            case "dict": return val is IDictionary or AST.Expression.Value.DictionaryLangValue;
            case "tuple": return val is Tuple<object?, object?>;
        }

        typeName = typeName.Trim();

        // 1. Intersection Types (A & B) - but only at top level, not inside generics
        if (ContainsTopLevelChar(typeName, '&'))
        {
            var types = SplitTopLevel(typeName, '&');
            foreach (var type in types)
            {
                if (!CheckTypeMatchInContext(type, val, sourceFile, definingFile)) return false;
            }

            return true;
        }

        // 2. Union Types (A | B) - but only at top level, not inside generics
        if (ContainsTopLevelChar(typeName, '|'))
        {
            var types = SplitTopLevel(typeName, '|');
            foreach (var type in types)
            {
                if (CheckTypeMatchInContext(type, val, sourceFile, definingFile)) return true;
            }

            return false;
        }

        // 3. Nullable Types (T?)
        if (typeName.EndsWith("?"))
        {
            if (val == null) return true;
            return CheckTypeMatchInContext(typeName.Substring(0, typeName.Length - 1), val, sourceFile, definingFile);
        }

        // 4. Null Value Check
        if (val == null)
        {
            return typeName is "null" or "any";
        }

        // 5. Generic Types (list<T>/List<T>, array<T>/Array<T>, dict<K,V>/Dict<K,V>)
        var typeNameLower = typeName.ToLowerInvariant();
        if (typeNameLower.StartsWith("list<") && typeNameLower.EndsWith(">"))
        {
            if (val is not IList list) return false;
            var innerType = typeName.Substring(5, typeName.Length - 6);
            foreach (var item in list)
            {
                if (!CheckTypeMatchInContext(innerType, item, sourceFile, definingFile)) return false;
            }

            return true;
        }

        if (typeNameLower.StartsWith("array<") && typeNameLower.EndsWith(">"))
        {
            if (val is not Array array) return false;
            var innerType = typeName.Substring(6, typeName.Length - 7);
            foreach (var item in array)
            {
                if (!CheckTypeMatchInContext(innerType, item, sourceFile, definingFile)) return false;
            }

            return true;
        }

        if (typeNameLower.StartsWith("dict<") && typeNameLower.EndsWith(">"))
        {
            if (val is not IDictionary dict) return false;
            var innerTypes = SplitGenericArgs(typeName.Substring(5, typeName.Length - 6));
            if (innerTypes.Length != 2) return false; // Invalid syntax
            var keyType = innerTypes[0];
            var valueType = innerTypes[1];

            foreach (DictionaryEntry entry in dict)
            {
                if (!CheckTypeMatchInContext(keyType, entry.Key, sourceFile, definingFile)) return false;
                if (!CheckTypeMatchInContext(valueType, entry.Value, sourceFile, definingFile)) return false;
            }

            return true;
        }

        // 6. Generic Tuple Types (tuple<T1, T2, ...>)
        // 虚拟机把元组编码成 Tuple<object?, object?>（3 元及以上为右嵌套），
        // 元素类型与个数按 VmTupleShape 登记的直接元素逐项校验，
        // 否则 tuple<int, int> 这类注解会落到 CheckCustomType 而误报。
        if (typeNameLower.StartsWith("tuple<") && typeNameLower.EndsWith(">"))
        {
            if (!Runtime.VmTupleShape.TryGetElements(val, out var tupleElements)) return false;

            var elementTypes = SplitGenericArgs(typeName.Substring(6, typeName.Length - 7));
            if (elementTypes.Length != tupleElements.Length) return false;

            for (var i = 0; i < elementTypes.Length; i++)
            {
                if (!CheckTypeMatchInContext(elementTypes[i], tupleElements[i], sourceFile, definingFile)) return false;
            }

            return true;
        }

        // 7. Function Types (function, function<int>, function<int, string, bool>)
        var typeNameLowerForFunc = typeName.ToLowerInvariant();
        if (typeNameLowerForFunc == "function" || typeNameLowerForFunc.StartsWith("function<"))
        {
            return CheckFunctionTypeMatch(typeName, val);
        }

        // 8. Basic Types (with implicit numeric conversion: int -> double)
        return typeName.ToLowerInvariant() switch
        {
            "int" => val is int,
            "double" => val is double or int,  // int can be implicitly converted to double
            "string" => val is string,
            "bool" => val is bool,
            "char" => val is char,
            "array" => val is Array,
            "list" => val is IList,
            "dict" => val is IDictionary or AST.Expression.Value.DictionaryLangValue,  // DictionaryLangValue 也是 dict 类型
            "tuple" => val is Tuple<object?, object?>,
            "null" => val is null,
            "any" => true,
            "object" => true,
            _ => CheckCustomType(typeName, val, sourceFile, definingFile)
        };
    }

    /// <summary>
    /// 普通类实例的可见类型身份匹配。返回 <c>null</c> 表示该类型名不是简单类名，
    /// 或目标是接口/Mixin/内置错误名，交回既有名称匹配路径。
    /// </summary>
    private bool? TryMatchVisibleUserClass(BytecodeObjectInstance instance, string typeName,
        string? sourceFile, BytecodeFile? definingFile)
    {
        // 没有帧文件上下文（如形参类型热路径校验）时无法判断调用方可见名，
        // 保持既有按类名匹配语义；显式类型操作/捕获检查才有可见性作用域。
        if (string.IsNullOrEmpty(sourceFile) && definingFile is null)
        {
            return null;
        }

        var normalized = typeName.TrimEnd('?');
        if (normalized.Length == 0 ||
            normalized is "Exception" or "Old8Exception" or "any" or "object" or "null" ||
            normalized.IndexOfAny(['<', '>', '.', '$', '|', '&']) >= 0)
        {
            return null;
        }

        var visibleFile = ResolveVisibleBytecodeFile(sourceFile, definingFile);
        if (DeclaresInterfaceOrMixin(visibleFile, normalized))
        {
            return null;
        }

        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var moduleFile = _moduleRegistry.GetModule(moduleName)?.BytecodeFile;
            if (moduleFile is not null && DeclaresInterfaceOrMixin(moduleFile, normalized))
            {
                return null;
            }
        }

        var resolvedClass = ResolveVisibleClassForTypeName(normalized, visibleFile);
        if (resolvedClass is null)
        {
            return false;
        }

        if (instance.Metadata is null)
        {
            return instance.ClassName == resolvedClass.Name;
        }

        var classFile = FindClassModule(instance.Metadata)?.BytecodeFile ?? visibleFile;
        foreach (var (metadata, _) in GetClassHierarchyWithFiles(instance.Metadata, classFile))
        {
            if (ReferenceEquals(metadata, resolvedClass))
                return true;
        }

        return false;
    }

    private static bool DeclaresInterfaceOrMixin(BytecodeFile file, string name)
    {
        if (file.Interfaces.Any(item => item.Name == name) ||
            file.Mixins.Any(item => item.Name == name))
        {
            return true;
        }

        // 泛型接口/带泛参的接口不一定写入 file.Interfaces；类的实现列表仍记录接口名。
        foreach (var cls in file.Classes)
        {
            if (cls.ImplementsInterfaces.Contains(name, StringComparer.Ordinal) ||
                cls.Mixins.Contains(name, StringComparer.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 供 null 注解契约判定自定义类型名是否已定义：字节码类/接口/mixin，
    /// 以及运行期已注册的枚举/类型模板全局。未定义的名字不得默认当作可空引用。
    /// </summary>
    private bool IsKnownVmTypeName(string typeName)
    {
        var normalized = NormalizeGenericTypeName(typeName.Trim()).TrimEnd('?');
        foreach (var cls in _bytecodeFile.Classes)
        {
            if (cls.Name == typeName || cls.Name == normalized) return true;
        }

        foreach (var iface in _bytecodeFile.Interfaces)
        {
            if (iface.Name == typeName || iface.Name == normalized) return true;
        }

        foreach (var mixin in _bytecodeFile.Mixins)
        {
            if (mixin.Name == typeName || mixin.Name == normalized) return true;
        }

        // 从模块导入的接口/Mixin/类只登记在模块自己的字节码文件里，不在主文件名表中。
        // `as` 转换失败时要把这些名字识别为「已知类型」才能返回 null，
        // 否则会把原值当作转换结果返回（解释器/IL 为 null）。
        foreach (var moduleName in _moduleRegistry.GetLoadedModuleNames())
        {
            var moduleFile = _moduleRegistry.GetModule(moduleName)?.BytecodeFile;
            if (moduleFile is null)
                continue;

            foreach (var iface in moduleFile.Interfaces)
            {
                if (iface.Name == typeName || iface.Name == normalized) return true;
            }

            foreach (var mixin in moduleFile.Mixins)
            {
                if (mixin.Name == typeName || mixin.Name == normalized) return true;
            }

            foreach (var cls in moduleFile.Classes)
            {
                if (cls.Name == typeName || cls.Name == normalized) return true;
            }
        }

        return _globals.TryGetValue(typeName, out var slot) &&
               slot.Value is AST.Expression.AnyValues.EnumTemplate or AST.Expression.AnyValues.TypeTemplate;
    }

    /// <summary>
    /// 验证函数参数类型
    /// </summary>
    private void ValidateParameterTypes(FunctionMetadata function, object?[] args, Instruction instruction)
    {
        // 如果没有参数类型信息，跳过检查
        if (function.ParameterTypes == null || function.ParameterTypes.Count == 0)
            return;

        var checkCount = Math.Min(args.Length, function.ParameterTypes.Count);
        var hasGenericMapping = function.GenericTypeMapping is { Count: > 0 };

        for (int i = 0; i < checkCount; i++)
        {
            var expectedType = function.ParameterTypes[i];

            // 如果没有类型注解（空字符串），跳过检查
            if (string.IsNullOrEmpty(expectedType))
                continue;

            var actualValue = args[i];

            // 热路径快速校验：无泛型映射时，常见基础类型可直接判定，避免通用类型解析分支开销。
            if (!hasGenericMapping)
            {
                var fastTypeKind = function.GetFastParameterTypeKind(i);
                if (fastTypeKind is not FunctionMetadata.FastParameterTypeKind.Other and
                    not FunctionMetadata.FastParameterTypeKind.None)
                {
                    if (!FastTypeMatches(fastTypeKind, actualValue))
                    {
                        var actualType = GetValueTypeName(actualValue);
                        var paramName = i < function.Parameters.Count ? function.Parameters[i] : $"参数{i}";
                        throw new TypeError(
                            GetPosition(instruction),
                            expectedType,
                            actualType,
                            $"参数 '{paramName}' 类型不匹配"
                        );
                    }

                    continue;
                }
            }

            // 如果函数有泛型类型映射，替换泛型类型参数
            var resolvedType = expectedType;
            if (hasGenericMapping)
            {
                // 检查 GenericTypeMapping 中是否包含泛型类型参数（如 Wrapper<T>）
                // 这是编译器的一个 bug，会导致类型解析错误
                // 作为临时变通方案，如果检测到这种情况，跳过类型检查
                bool hasNestedGenericMapping = function.GenericTypeMapping?.Values.Any(v => v?.Contains('<') == true) == true;
                if (hasNestedGenericMapping)
                {
                    // 跳过类型检查，因为编译器生成的 GenericTypeMapping 可能不正确
                    continue;
                }

                resolvedType = ResolveGenericType(expectedType, function.GenericTypeMapping!);
            }

            // 使用 CheckTypeMatch 进行类型检查
            if (!CheckTypeMatch(resolvedType, actualValue))
            {
                var actualType = GetValueTypeName(actualValue);
                var paramName = i < function.Parameters.Count ? function.Parameters[i] : $"参数{i}";
                throw new TypeError(
                    GetPosition(instruction),
                    resolvedType,
                    actualType,
                    $"参数 '{paramName}' 类型不匹配"
                );
            }
        }
    }

    /// <summary>
    /// 在同名重载方法中选出一个与实参匹配的候选：先按实参个数（含默认值补全）过滤，
    /// 再按已注解形参类型打分，精确元数与类型全匹配的优先级最高。
    /// </summary>
    /// <param name="candidates">候选方法（可含其他名字，内部按 <paramref name="methodName"/> 过滤）。</param>
    /// <param name="methodName">目标方法名。</param>
    /// <param name="positionalArgs">位置实参（不含隐式 this）。</param>
    /// <param name="thisOffset">形参列表开头隐式 this 的个数：实例方法 1，静态方法 0。</param>
    /// <param name="namedArgCount">命名实参个数（参与元数判断，不参与位置类型匹配）。</param>
    private MethodMetadata? SelectOverloadedMethod(
        IEnumerable<MethodMetadata> candidates,
        string methodName,
        object?[] positionalArgs,
        int thisOffset,
        int namedArgCount = 0)
    {
        MethodMetadata? best = null;
        var bestScore = int.MinValue;
        foreach (var candidate in candidates)
        {
            if (candidate.Name != methodName)
            {
                continue;
            }

            var score = ScoreOverload(candidate.Function, positionalArgs, thisOffset, namedArgCount);
            if (score > bestScore)
            {
                bestScore = score;
                best = candidate;
            }
        }

        return best;
    }
}
