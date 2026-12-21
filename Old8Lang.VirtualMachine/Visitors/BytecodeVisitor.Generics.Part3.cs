using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Execution;
using Old8Lang.Syntax;
using Old8Lang.TypeSystem;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from BytecodeVisitor.Generics.</summary>
public partial class BytecodeVisitor
{

    /// <summary>
    /// 分割泛型类型参数（考虑嵌套泛型）
    /// 例如：T, List<U>, Dict<K, V> => ["T", "List<U>", "Dict<K, V>"]
    /// </summary>
    private List<string> SplitGenericTypeArgs(string typeArgs)
    {
        var result = new List<string>();
        var current = new System.Text.StringBuilder();
        int depth = 0;

        foreach (var ch in typeArgs)
        {
            if (ch == '<')
            {
                depth++;
                current.Append(ch);
            }
            else if (ch == '>')
            {
                depth--;
                current.Append(ch);
            }
            else if (ch == ',' && depth == 0)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            else
            {
                current.Append(ch);
            }
        }

        if (current.Length > 0)
        {
            result.Add(current.ToString());
        }

        return result;
    }

    // ===== 普通调用点的泛型类型实参推断 =====

    /// <summary>
    /// 省略类型参数的调用点在编译期无法确定类型实参时，写进特化名的动态占位类型名。
    /// </summary>
    /// <remarks>
    /// 虚拟机按动态类型执行，特化体里的 T 只用于形参/返回注解和运行期 <c>IsType</c> 校验；
    /// 映射成 <c>any</c> 后这些校验恒真，等价于解释器按实参实际值实例化泛型函数的效果，
    /// 因此同一份 <c>f$any</c> 特化可以服务任意运行期类型，不必在运行期再生成特化。
    /// </remarks>
    private const string DynamicTypeArgumentPlaceholder = "any";

    /// <summary>
    /// 确保泛型函数的特化版本已生成（同一次编译内每个特化只生成一次）。
    /// </summary>
    /// <remarks>
    /// 递归泛型函数（特化体里再次调用同一份特化）在编译期会重新进入生成流程：
    /// <see cref="BytecodeCompiler.GetFunctionIndex"/> 此时还查不到尚未注册完的函数，
    /// 因此用编译器级的「正在生成」标记让内层调用直接按名字发指令，避免无限递归生成。
    /// 函数元数据会在外层特化编译完成后入表，运行期按名字即可解析到。
    /// </remarks>
    private void EnsureSpecializedFunction(FuncLangValue genericFunc, IReadOnlyList<string> typeArguments,
        string specializedFuncName, bool skipConstraintValidation = false)
    {
        if (_compiler.GetFunctionIndex(specializedFuncName) != -1)
            return;

        if (!_compiler.TryBeginSpecializingFunction(specializedFuncName))
            return;

        try
        {
            GenerateSpecializedFunction(genericFunc, [.. typeArguments], specializedFuncName,
                skipConstraintValidation);
        }
        finally
        {
            _compiler.EndSpecializingFunction(specializedFuncName);
        }
    }

    /// <summary>
    /// 尽量在编译期确定表达式的静态类型名（内建类型用小写名，用户类型用原类型名）。
    /// </summary>
    /// <remarks>
    /// 只使用编译期可靠的证据：字面量、变量/形参/全局变量的类型注解、当前泛型特化的类型映射。
    /// 拿不到时返回 <c>null</c>，由调用方决定是退回动态分派还是报「请写显式类型参数」。
    /// </remarks>
    private string? TryGetStaticTypeName(LangExpression expression)
    {
        switch (expression)
        {
            case IntLangValue:
                return "int";
            case DoubleLangValue:
                return "double";
            case StringLangValue:
                return "string";
            case BoolLangValue:
                return "bool";
            case CharLangValue:
                return "char";
            case ScalarLiteralExpression literal:
                return literal.Kind switch
                {
                    LiteralKind.Int => "int",
                    LiteralKind.Double => "double",
                    LiteralKind.String => "string",
                    LiteralKind.RawString => "string",
                    LiteralKind.Bool => "bool",
                    LiteralKind.Char => "char",
                    _ => null
                };
            case Instance call:
                // 类构造表达式（Widget()）的静态类型就是类名，VM 函数表里没有构造函数的返回注解。
                if (_compiler.IsClassName(call.Id.IdName))
                    return call.Id.IdName;
                return GetCallReturnTypeName(call);
            case CallExpression call:
                // 类构造表达式（Widget()）在语法树里是 CallExpression，静态类型就是类名。
                if (_compiler.IsClassName(call.Id.IdName))
                    return call.Id.IdName;
                return GetCallReturnTypeName(call);
            case LangId id:
            {
                if (!TryGetIdentifierStaticTypeName(id, out var typeName))
                    return null;

                // 泛型函数体里形参注解仍是 T，按当前特化映射换成实际类型（T -> double）
                typeName = ReplaceTypeParameters(typeName, _compiler.CurrentTypeParameterMapping);
                return ResolveSimpleTypeName(typeName);
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// 取一组实参的静态类型名（拿不到的位置为 <c>null</c>），供重载选择使用。
    /// </summary>
    private List<string?> GetStaticArgumentTypeNames(IReadOnlyList<LangExpression> arguments)
    {
        var typeNames = new List<string?>(arguments.Count);
        foreach (var argument in arguments)
        {
            typeNames.Add(TryGetStaticTypeName(argument));
        }

        return typeNames;
    }

    /// <summary>
    /// 把函数调用的返回类型注解解析成静态类型名；没有注解或推断不出时返回 <c>null</c>。
    /// </summary>
    /// <remarks>
    /// 泛型函数在特化前不在函数表里（<see cref="BytecodeCompiler.GetFunctionReturnType"/> 查不到），
    /// 这里先按同一套规则推断内层调用的类型实参，再把返回注解里的 T 换成实际类型，
    /// 使 <c>wrap(identity(42))</c> 这类嵌套调用也能作为推断来源。
    /// </remarks>
    private string? GetCallReturnTypeName(Instance call) =>
        GetCallReturnTypeName(call.Id.IdName, call.Ids, call.Id.AssumptionType);

    /// <summary>
    /// 把 <see cref="CallExpression"/> 的返回类型注解解析成静态类型名；推断不出时返回 <c>null</c>。
    /// </summary>
    private string? GetCallReturnTypeName(CallExpression call) =>
        GetCallReturnTypeName(call.Id.IdName, call.Arguments, call.Id.AssumptionType);

    private string? GetCallReturnTypeName(
        string functionName,
        IReadOnlyList<LangExpression>? arguments,
        string callAnnotation = "")
    {
        // 构造函数调用 Class(...) 的静态类型就是类名本身。
        // 这里先于函数表查询，与调用生成时「类构造优先」的判定保持一致。
        if (_compiler.GetClassMetadata(functionName) is { } classMetadata)
            return classMetadata.Name;

        if (TryGetDeclaredCallableReturnTypeName(functionName, arguments?.Count, callAnnotation) is { } callableReturn)
            return callableReturn;

        var returnType = _compiler.GetFunctionReturnType(functionName);
        if (!string.IsNullOrEmpty(returnType))
            return ResolveSimpleTypeName(ReplaceTypeParameters(returnType, _compiler.CurrentTypeParameterMapping));

        if (!_compiler.IsGenericFunction(functionName) || arguments is null)
            return null;

        var genericFunc = _compiler.GenericFunctions[functionName];
        var annotation = genericFunc.Id?.AssumptionType;
        if (string.IsNullOrEmpty(annotation))
            return null;

        var typeArguments = TryInferTypeArgumentNames(genericFunc.GenericParameters, genericFunc.Ids, arguments,
            out var usesDynamicPlaceholder);
        // 动态占位不是可用的静态返回类型：让上层调用点自己退回动态占位或报错
        if (typeArguments is null || usesDynamicPlaceholder)
            return null;

        var mapping = new Dictionary<string, string>();
        for (var i = 0; i < genericFunc.GenericParameters!.Count && i < typeArguments.Count; i++)
            mapping[genericFunc.GenericParameters[i].Name] = typeArguments[i];

        return ResolveSimpleTypeName(ReplaceTypeParameters(annotation, mapping));
    }

    private string? TryGetDeclaredCallableReturnTypeName(string name, int? argumentCount, string annotation)
    {
        if (!TryGetIdentifierStaticTypeName(new LangId(name, annotation), out var typeName))
            return null;

        typeName = ReplaceTypeParameters(typeName.Trim(), _compiler.CurrentTypeParameterMapping);
        if (!TypeChecker.TryGetFunctionReturnType(typeName, argumentCount, out var returnType))
            return null;

        return ResolveSimpleTypeName(ReplaceTypeParameters(returnType, _compiler.CurrentTypeParameterMapping));
    }

    /// <summary>
    /// 按最近绑定解析标识符的静态类型注解；无注解的局部/形参/捕获变量仍遮蔽外层与全局同名绑定。
    /// </summary>
    private bool TryGetIdentifierStaticTypeName(LangId id, out string typeName)
    {
        var name = id.IdName;
        typeName = id.AssumptionType ?? "";
        if (!string.IsNullOrEmpty(typeName))
            return true;

        if (_compiler.IsLocalVariable(name))
        {
            typeName = _compiler.GetLocalType(name);
            if (!string.IsNullOrEmpty(typeName))
                return true;
            if (_compiler.IsParameter(name))
            {
                typeName = _compiler.GetParameterType(name);
                if (!string.IsNullOrEmpty(typeName))
                    return true;
            }

            typeName = _compiler.GetLocalBindingNameOfTypeHint(name);
            return !string.IsNullOrEmpty(typeName);
        }

        if (_compiler.IsCapturedVariable(name))
        {
            typeName = _compiler.GetCapturedVariableType(name);
            return !string.IsNullOrEmpty(typeName);
        }

        if (_compiler.IsParameter(name))
        {
            typeName = _compiler.GetParameterType(name);
            return !string.IsNullOrEmpty(typeName);
        }

        if (_compiler.IsGlobalVariable(name))
        {
            typeName = _compiler.GetGlobalVariableType(name);
            if (!string.IsNullOrEmpty(typeName))
                return true;
            typeName = _compiler.GetNameOfTypeHint(name);
            return !string.IsNullOrEmpty(typeName);
        }

        typeName = _compiler.GetNameOfTypeHint(name);
        return !string.IsNullOrEmpty(typeName);
    }

    /// <summary>
    /// 用一个形参注解模式匹配实参的静态类型名，把推出来的类型实参写进 <paramref name="mapping"/>。
    /// </summary>
    /// <returns>无法统一（例如 T 同时出现 int 与 string）时返回 false。</returns>
    private bool TryMatchGenericPattern(string pattern, string actualTypeName,
        HashSet<string> genericParameterNames, Dictionary<string, string> mapping)
    {
        pattern = pattern.Trim();
        actualTypeName = actualTypeName.Trim();
        if (pattern.Length == 0 || actualTypeName.Length == 0)
            return true;

        // 1. 形参本身就是类型参数：T
        if (genericParameterNames.Contains(pattern))
        {
            if (mapping.TryGetValue(pattern, out var existing))
            {
                if (string.Equals(existing, actualTypeName, StringComparison.OrdinalIgnoreCase))
                    return true;

                // f<T>(a:T, b:T) 传 int 与 double 时 T 取 double（与 TypeUnifier 的数值提升一致），
                // int 与 string 这类无法统一的组合直接判定推断失败。
                var promoted = PromoteNumericTypeNames(existing, actualTypeName);
                if (promoted is null)
                    return false;

                mapping[pattern] = promoted;
                return true;
            }

            mapping[pattern] = actualTypeName;
            return true;
        }

        // 2. 形参是泛型形状：List<T> / SortedList<T, U>
        var patternOpen = pattern.IndexOf('<');
        if (patternOpen < 0)
            return true; // 具体类型形参无需推断，兼容性交给运行期

        var patternBase = pattern[..patternOpen].Trim();
        var actualOpen = actualTypeName.IndexOf('<');
        if (actualOpen < 0)
            return true; // 实参静态类型不是泛型形状，不作为反例

        var actualBase = actualTypeName[..actualOpen].Trim();
        if (!string.Equals(patternBase, actualBase, StringComparison.OrdinalIgnoreCase))
            return true;

        var patternClose = pattern.LastIndexOf('>');
        var actualClose = actualTypeName.LastIndexOf('>');
        if (patternClose < patternOpen || actualClose < actualOpen)
            return true;

        var patternArgs = SplitGenericTypeArgs(pattern[(patternOpen + 1)..patternClose]);
        var actualArgs = SplitGenericTypeArgs(actualTypeName[(actualOpen + 1)..actualClose]);
        if (patternArgs.Count != actualArgs.Count)
            return false;

        for (var i = 0; i < patternArgs.Count; i++)
        {
            if (!TryMatchGenericPattern(patternArgs[i], actualArgs[i], genericParameterNames, mapping))
                return false;
        }

        return true;
    }

    /// <summary>
    /// 合并两次推断结果：同类型保持，整型/浮点混合按 double 提升，其余组合返回 <c>null</c>。
    /// </summary>
    private static string? PromoteNumericTypeNames(string first, string second)
    {
        static bool IsNumeric(string name) => name is "int" or "long" or "short" or "byte" or "float" or "double" or "decimal";

        if (!IsNumeric(first) || !IsNumeric(second))
            return null;

        if (first is "double" or "float" or "decimal" || second is "double" or "float" or "decimal")
            return "double";
        if (first == "long" || second == "long")
            return "long";

        return "int";
    }

    /// <summary>
    /// 复用共享泛型推断：VM 侧补上类/record 元数据与现有静态类型名兜底，
    /// 使 Lambda 形参/成员访问和 record 实参参与同一套模式匹配。
    /// </summary>
    private List<string>? TryInferTypeArgumentNamesShared(
        IReadOnlyList<GenericParameter> genericParameters,
        IReadOnlyList<LangId> parameterIds,
        IReadOnlyList<LangExpression> arguments)
    {
        var fallbackTypes = new List<ITypeInfo?>(arguments.Count);
        foreach (var argument in arguments)
        {
            var staticTypeName = TryGetStaticTypeName(argument);
            fallbackTypes.Add(string.IsNullOrWhiteSpace(staticTypeName)
                ? null
                : new PrimitiveTypeInfo(staticTypeName));
        }

        var inference = new GenericTypeInference(
            new TypeAnnotationManager(new Old8Lang.Interpreter.VariateManager()))
        {
            ClassTypeResolver = name =>
                _compiler.GetClassMetadata(name) is not null ? new ClassTypeInfo(name) : null,
            MemberTypeResolver = (owner, member) => ResolveVmMemberType(owner.Name, member),
            IdentifierTypeResolver = id =>
            {
                var typeName = TryGetStaticTypeName(id);
                return string.IsNullOrWhiteSpace(typeName) ? null : new PrimitiveTypeInfo(typeName);
            },
            FunctionResolver = name =>
                _compiler.GenericFunctions.TryGetValue(name, out var function) ? function : null,
            CallReturnTypeResolver = (name, arguments, _) =>
            {
                var returnTypeName = GetCallReturnTypeName(name, arguments);
                return string.IsNullOrWhiteSpace(returnTypeName) ? null : new PrimitiveTypeInfo(returnTypeName);
            }
        };
        var mapping = inference.InferTypeArgumentsFromSyntax(
            genericParameters,
            parameterIds,
            [.. arguments],
            null,
            fallbackTypes);
        if (mapping is null)
        {
            return null;
        }

        var genericParameterNames = genericParameters.Select(p => p.Name).ToHashSet();
        var typeArguments = new List<string>(genericParameters.Count);
        foreach (var parameter in genericParameters)
        {
            if (!mapping.TryGetValue(parameter.Name, out var typeInfo) ||
                string.IsNullOrWhiteSpace(typeInfo.Name) ||
                genericParameterNames.Contains(typeInfo.Name))
            {
                return null;
            }

            typeArguments.Add(typeInfo.Name);
        }

        return typeArguments;
    }

    private ITypeInfo? ResolveVmMemberType(string ownerName, string memberName)
    {
        var genericStart = ownerName.IndexOf('<');
        var baseName = genericStart > 0 ? ownerName[..genericStart].Trim() : ownerName.Trim();
        var metadata = _compiler.GetClassMetadata(baseName);
        if (metadata is null)
        {
            return null;
        }

        foreach (var field in metadata.RecordFields)
        {
            if (field.Name == memberName)
            {
                return string.IsNullOrWhiteSpace(field.TypeName) || field.TypeName == "Dynamic"
                    ? new PrimitiveTypeInfo("any")
                    : new PrimitiveTypeInfo(field.TypeName);
            }
        }

        foreach (var field in metadata.Fields)
        {
            if (field.Name == memberName || field.Name == PropertyRuntime.BackingFieldName(memberName))
            {
                if (!string.IsNullOrWhiteSpace(field.TypeName) && field.TypeName != "Dynamic")
                {
                    return new PrimitiveTypeInfo(field.TypeName);
                }
            }
        }

        var getterName = PropertyRuntime.GetterName(memberName);
        foreach (var method in metadata.Methods)
        {
            if (method.Name == getterName && !string.IsNullOrWhiteSpace(method.Function.ReturnType) &&
                method.Function.ReturnType != "Dynamic")
            {
                return new PrimitiveTypeInfo(method.Function.ReturnType);
            }
        }

        return null;
    }
}
