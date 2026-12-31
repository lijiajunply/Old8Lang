using Old8Lang.Execution;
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
        if (TypeAliasRuntime.Contains(typeName))
        {
            try
            {
                TypeAliasRuntime.ValidateValueAt(typeName,
                    StructuralPatternRuntime.ToLangValue(val.ToObject()), new SourcePosition());
            }
            catch (TypeError)
            {
                return false;
            }
            if (TypeAliasRuntime.IsDistinctTypeName(typeName))
                return true;
        }
        else if (TypeAliasRuntime.MayRequireValidation(typeName))
        {
            try
            {
                TypeAliasRuntime.ValidateValueAt(typeName,
                    StructuralPatternRuntime.ToLangValue(val.ToObject()), new SourcePosition());
            }
            catch (TypeError)
            {
                return false;
            }

            return true;
        }

        typeName = TypeAliasRuntime.ExpandAnnotation(typeName);
        // 复杂形状（联合/交叉/泛型容器/函数）统一交对象重载按顶层语法顺序处理，
        // 这里不再以 Contains("->") 抢占 `list<(int) -> int>` 等嵌套类型。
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
        val is VmValue vmVal
            ? CheckTypeMatchInContext(typeName, vmVal, null, null)
            : CheckTypeMatchInContext(typeName, val, null, null);

    private bool CheckTypeMatchInContext(string typeName, object? val,
        string? sourceFile, BytecodeFile? definingFile)
    {
        if (TypeAliasRuntime.Contains(typeName))
        {
            try
            {
                var rawAliasVal = val is VmValue vmAliasVal ? vmAliasVal.ToObject() : val;
                TypeAliasRuntime.ValidateValueAt(typeName,
                    StructuralPatternRuntime.ToLangValue(rawAliasVal), new SourcePosition());
            }
            catch (TypeError)
            {
                return false;
            }
            if (TypeAliasRuntime.IsDistinctTypeName(typeName))
                return true;
        }
        else if (TypeAliasRuntime.MayRequireValidation(typeName))
        {
            try
            {
                var rawAliasVal = val is VmValue vmAliasVal ? vmAliasVal.ToObject() : val;
                TypeAliasRuntime.ValidateValueAt(typeName,
                    StructuralPatternRuntime.ToLangValue(rawAliasVal), new SourcePosition());
            }
            catch (TypeError)
            {
                return false;
            }

            return true;
        }

        typeName = FunctionTypeCompatibility.StripWrappingParentheses(
            TypeAliasRuntime.ExpandAnnotation(typeName).Trim());

        // 顶层组合与容器必须先于函数箭头判断；嵌套的 -> 不是顶层函数类型。
        if (ContainsTopLevelChar(typeName, '&'))
        {
            var types = SplitTopLevel(typeName, '&');
            foreach (var type in types)
            {
                if (!CheckTypeMatchInContext(type, val, sourceFile, definingFile)) return false;
            }

            return true;
        }

        if (ContainsTopLevelChar(typeName, '|'))
        {
            var types = SplitTopLevel(typeName, '|');
            foreach (var type in types)
            {
                if (CheckTypeMatchInContext(type, val, sourceFile, definingFile)) return true;
            }

            return false;
        }

        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(typeName))
        {
            if (val is null or AST.Expression.Value.NullLangValue or
                VmValue { Kind: VmValueKind.Null }) return true;
            return CheckTypeMatchInContext(typeName[..^1].Trim(), val, sourceFile, definingFile);
        }

        if (val is null or AST.Expression.Value.NullLangValue or
            VmValue { Kind: VmValueKind.Null })
        {
            return TypeChecker.AcceptsNullAnnotation(typeName, IsKnownVmTypeName);
        }

        if (typeName.Length >= 2 && typeName[0] == '[' && typeName[^1] == ']')
        {
            if (val is VmValue vmArrayValue) val = vmArrayValue.ToObject();
            if (val is not (Array or IList or AST.Expression.Value.ArrayLangValue)) return false;
            List<object?>? rawItems = val switch
            {
                Array array => [.. array.Cast<object?>()],
                IList list => [.. list.Cast<object?>()],
                AST.Expression.Value.ArrayLangValue langArray => [.. langArray.RunResult.Cast<object?>()],
                _ => null
            };
            if (rawItems is null) return false;
            var elementType = typeName[1..^1].Trim();
            foreach (var item in rawItems)
            {
                if (!CheckTypeMatchInContext(elementType, item, sourceFile, definingFile)) return false;
            }

            return true;
        }

        if (typeName.StartsWith("list<", StringComparison.OrdinalIgnoreCase) && typeName.EndsWith('>'))
        {
            if (val is VmValue vmListValue) val = vmListValue.ToObject();
            if (val is not IList list) return false;
            var innerType = typeName[5..^1].Trim();
            foreach (var item in list)
            {
                if (!CheckTypeMatchInContext(innerType, item, sourceFile, definingFile)) return false;
            }

            return true;
        }

        if (typeName.StartsWith("array<", StringComparison.OrdinalIgnoreCase) && typeName.EndsWith('>'))
        {
            if (val is VmValue vmArrayGenericValue) val = vmArrayGenericValue.ToObject();
            if (val is not Array array) return false;
            var innerType = typeName[6..^1].Trim();
            foreach (var item in array)
            {
                if (!CheckTypeMatchInContext(innerType, item, sourceFile, definingFile)) return false;
            }

            return true;
        }

        if (typeName.StartsWith("dict<", StringComparison.OrdinalIgnoreCase) && typeName.EndsWith('>'))
        {
            if (val is VmValue vmDictValue) val = vmDictValue.ToObject();
            if (val is not IDictionary dict) return false;
            var innerTypes = SplitGenericArgs(typeName[5..^1].Trim());
            if (innerTypes.Length != 2) return false;
            foreach (DictionaryEntry entry in dict)
            {
                if (!CheckTypeMatchInContext(innerTypes[0], entry.Key, sourceFile, definingFile) ||
                    !CheckTypeMatchInContext(innerTypes[1], entry.Value, sourceFile, definingFile))
                    return false;
            }

            return true;
        }

        if (typeName.StartsWith("tuple<", StringComparison.OrdinalIgnoreCase) && typeName.EndsWith('>'))
        {
            if (val is VmValue vmTupleValue) val = vmTupleValue.ToObject();
            if (!Runtime.VmTupleShape.TryGetElements(val, out var tupleElements)) return false;
            var elementTypes = SplitGenericArgs(typeName[6..^1].Trim());
            if (elementTypes.Length != tupleElements.Length) return false;
            for (var index = 0; index < elementTypes.Length; index++)
            {
                if (!CheckTypeMatchInContext(elementTypes[index], tupleElements[index], sourceFile, definingFile))
                    return false;
            }

            return true;
        }

        if (FunctionTypeCompatibility.HasTopLevelArrow(typeName))
            return CheckFunctionTypeMatch(typeName, val);
        if (typeName.StartsWith("function<", StringComparison.OrdinalIgnoreCase) ||
            typeName.Equals("function", StringComparison.OrdinalIgnoreCase) ||
            typeName.Equals("async_func", StringComparison.OrdinalIgnoreCase))
            return CheckFunctionTypeMatch(typeName, val);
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

        // 3. Nullable Types (T?)，函数箭头返回类型上的 ? 属于返回注解而非整体可空。
        if (FunctionTypeCompatibility.IsWholeNullableAnnotation(typeName))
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
        if (instance.Metadata is null)
        {
            return resolvedClass is not null && instance.ClassName == resolvedClass.Name;
        }

        var classFile = FindClassModule(instance.Metadata)?.BytecodeFile ?? visibleFile;
        foreach (var (metadata, _) in GetClassHierarchyWithFiles(instance.Metadata, classFile))
        {
            if (resolvedClass is not null && ReferenceEquals(metadata, resolvedClass))
                return true;
            // 泛型实例按开放泛型定义比较：Pair<int, string> 的特化类名是 Pair$int_string，
            // 裸名 Pair 在运行时指向模板/静态外壳，不等同于特化类元数据。
            if (metadata.GenericTypeMapping is { Count: > 0 } &&
                metadata.Name.Length > normalized.Length &&
                metadata.Name.StartsWith(normalized, StringComparison.Ordinal) &&
                metadata.Name[normalized.Length] == '$')
            {
                return true;
            }
        }

        // 已检查实例自身和全部祖先元数据；解析到同名但不同声明的类时不得回退为按名称匹配。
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
}
