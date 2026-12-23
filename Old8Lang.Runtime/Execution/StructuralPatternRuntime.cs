using System.Collections;
using System.Reflection;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using Old8Lang.Runtime;
using Old8Lang.Interpreter;
using Old8Lang.Runtime.IlSupport;
using Old8Lang.Bytecode.Core;

namespace Old8Lang.Execution;

/// <summary>
/// 结构模式（对象 <c>{a: x}</c> / 列表 <c>[x, ..rest]</c>）的共享匹配语义。
/// 以 <see cref="object"/> 视角读取成员与元素，解释器包装层与 IL/VM 共用同一套规则：
/// 对象模式接受类实例和字符串键字典，缺成员表示不匹配；列表模式接受有限数组/列表原样，
/// 尾捕获为独立浅拷贝列表。匹配失败不影响外部状态。
/// </summary>
public static class StructuralPatternRuntime
{
    /// <summary>尝试匹配结构模式；成功返回按文本顺序收集的绑定，失败返回 null。</summary>
    public static Dictionary<string, object?>? TryMatch(
        StructuralPattern pattern,
        object? value,
        Func<string, UnionPatternResolution?>? resolveUnionType = null,
        VariateManager? manager = null)
    {
        var bindings = new Dictionary<string, object?>(StringComparer.Ordinal);
        return TryMatchPattern(pattern, value, bindings, resolveUnionType, manager) ? bindings : null;
    }

    /// <summary>把原始绑定转换为解释器使用的语言值绑定（保留已是 LangValueType 的引用）。</summary>
    public static Dictionary<string, LangValueType> ToLangValueBindings(
        Dictionary<string, object?> bindings)
    {
        var result = new Dictionary<string, LangValueType>(bindings.Count, StringComparer.Ordinal);
        foreach (var (name, value) in bindings)
            result[name] = ToLangValue(value);
        return result;
    }

    /// <summary>按源码顺序收集结构模式绑定的变量名（供各后端写回局部变量）。</summary>
    public static string[] CollectBindingNames(StructuralPattern? pattern)
    {
        var names = new List<string>();
        CollectBindingNames(pattern, names);
        return [.. names];
    }

    private static void CollectBindingNames(StructuralPattern? pattern, List<string> names)
    {
        switch (pattern)
        {
            case StructuralBindingPattern binding:
                names.Add(binding.Name);
                break;
            case StructuralObjectPattern objectPattern:
                foreach (var field in objectPattern.Fields)
                    CollectBindingNames(field.Target, names);
                break;
            case StructuralListPattern listPattern:
                foreach (var element in listPattern.Elements)
                    CollectBindingNames(element, names);
                if (listPattern.Rest is { IsDiscard: false } rest)
                    names.Add(rest.Name);
                break;
            case StructuralUnionPattern unionPattern:
                foreach (var payload in unionPattern.PayloadPatterns)
                    CollectBindingNames(payload, names);
                break;
            case StructuralTypePattern typed:
                if (!string.IsNullOrEmpty(typed.BindingName) && typed.BindingName != "_")
                    names.Add(typed.BindingName);
                break;
            case StructuralTuplePattern tuple:
                foreach (var element in tuple.Elements)
                    CollectBindingNames(element, names);
                break;
        }
    }

    /// <summary>把单个原始值转换为语言值；已是语言值时不重复包装。</summary>
    public static LangValueType ToLangValue(object? value)
    {
        return value switch
        {
            null => NullLangValue.Instance,
            LangValueType langValue => langValue,
            List<object?> tail => new ListLangValue(tail.Select(ToLangValue).ToList()),
            _ => LangValueType.ObjToValue(value)
        };
    }

    private static bool TryMatchPattern(StructuralPattern pattern, object? value,
        Dictionary<string, object?> bindings,
        Func<string, UnionPatternResolution?>? resolveUnionType = null,
        VariateManager? manager = null)
    {
        switch (pattern)
        {
            case StructuralWildcardPattern:
                return true;

            case StructuralBindingPattern binding:
                bindings[binding.Name] = value;
                return true;

            case StructuralTypePattern typed:
                if (!IfPatternRuntime.IsTypeMatch(value, typed.TypeName, manager))
                    return false;
                if (!string.IsNullOrEmpty(typed.BindingName) && typed.BindingName != "_")
                    bindings[typed.BindingName] = value;
                return true;

            case StructuralTuplePattern tuplePattern:
                return TryMatchTuple(tuplePattern, value, bindings, resolveUnionType, manager);

            case StructuralRangePattern rangePattern:
                return TryMatchRange(rangePattern, value);

            case StructuralObjectPattern objectPattern:
                return TryMatchObject(objectPattern, value, bindings, resolveUnionType, manager);

            case StructuralListPattern listPattern:
                return TryMatchList(listPattern, value, bindings, resolveUnionType, manager);

            case StructuralRestPattern rest:
                // 剩余捕获只由列表模式在末尾消费，单独出现属于解析器已拦截的形态。
                if (!rest.IsDiscard)
                    bindings[rest.Name] = value;
                return true;

            case StructuralLiteralPattern literal:
                return LiteralEquals(literal.LiteralValue, value);

            case StructuralUnionPattern unionPattern:
                return TryMatchUnion(unionPattern, value, bindings, resolveUnionType, manager);

            default:
                return false;
        }
    }

    private static bool TryMatchUnion(StructuralUnionPattern pattern, object? value,
        Dictionary<string, object?> bindings,
        Func<string, UnionPatternResolution?>? resolveUnionType = null,
        VariateManager? manager = null)
    {
        if (!UnionRuntime.TryGetUnionParts(value, out var className, out var tagName,
                out var tags, out var payload, out var identity, out var typeArguments))
            return false;

        if (!string.IsNullOrEmpty(pattern.DeclarationIdentity))
        {
            if (!string.Equals(pattern.DeclarationIdentity, identity?.ToString(), StringComparison.Ordinal))
                return false;
        }
        else
        {
            var resolved = resolveUnionType?.Invoke(pattern.TypeName);
            if (resolved is not null)
            {
                // 解析到声明身份时按身份比较：不同模块的同名 union 互不匹配。
                if (resolved.Identity is not null &&
                    !Equals(resolved.Identity, identity))
                    return false;
                if (resolved.Identity is null && !UnionRuntime.MatchesTypeName(pattern.TypeName, className))
                    return false;
            }
            else if (!UnionRuntime.MatchesTypeName(pattern.TypeName, className))
            {
                return false;
            }
        }

        if (!UnionRuntime.TypeArgumentsMatch(pattern.TypeArguments, typeArguments))
            return false;
        if (!string.Equals(pattern.TagName, tagName, StringComparison.Ordinal))
            return false;

        var tag = tags.FirstOrDefault(t => string.Equals(t.Name, tagName, StringComparison.Ordinal));
        if (tag is null)
            return false;
        if (tag.Fields.Count != pattern.PayloadPatterns.Count)
            return false;
        if (payload.Count < tag.Fields.Count)
            return false;

        // 先匹配到临时绑定表，全部通过后才合并，保证失败不写出任何绑定。
        var localBindings = new Dictionary<string, object?>(StringComparer.Ordinal);
        for (var i = 0; i < pattern.PayloadPatterns.Count; i++)
        {
            if (!TryMatchPattern(pattern.PayloadPatterns[i], payload[i], localBindings, resolveUnionType, manager))
                return false;
        }
        foreach (var (key, bound) in localBindings)
            bindings[key] = bound;
        return true;
    }

    private static bool LiteralEquals(object? expected, object? actual)
    {
        if (expected is null)
            return actual is null or NullLangValue;
        if (actual is NullLangValue)
            return false;

        var expectedValue = UnwrapScalar(expected);
        var actualValue = UnwrapScalar(actual);
        if (expectedValue is null)
            return actualValue is null;

        if (expectedValue is long l)
        {
            return actualValue switch
            {
                long al => al == l,
                int ai => ai == l,
                double ad => ad == l,
                _ => false
            };
        }
        if (expectedValue is double d)
        {
            return actualValue switch
            {
                double ad => ad == d,
                long al => al == d,
                int ai => ai == d,
                _ => false
            };
        }
        return expectedValue.Equals(actualValue);
    }

    private static object? UnwrapScalar(object? value)
    {
        return value switch
        {
            null or NullLangValue => null,
            IntLangValue i => i.Value,
            DoubleLangValue d => d.Value,
            StringLangValue s => s.Value,
            BoolLangValue b => b.Value,
            CharLangValue c => c.Value,
            _ => value
        };
    }

    private static bool TryMatchObject(StructuralObjectPattern pattern, object? value,
        Dictionary<string, object?> bindings,
        Func<string, UnionPatternResolution?>? resolveUnionType = null,
        VariateManager? manager = null)
    {
        // 对象模式只接受类实例与字符串键字典；标量、数组、列表与 null（含 NullLangValue）不匹配，
        // 否则空模式 {} 会错误匹配任意值。
        if (!IsObjectLike(value))
            return false;

        foreach (var field in pattern.Fields)
        {
            if (!TryGetMember(value!, field.MemberName, pattern.Position, manager, out var memberValue))
                return false;

            if (!TryMatchPattern(field.Target, memberValue, bindings, resolveUnionType, manager))
                return false;
        }

        return true;
    }

    private static bool IsObjectLike(object? value)
    {
        return value switch
        {
            DictionaryLangValue => true,
            AnyLangValue => true,
            BytecodeObjectInstance => true,
            NativeAnyLangValue => true,
            Old8Lang.Runtime.IlSupport.IlClassInstance => true,
            LangObject => true,
            IDictionary => true,
            _ => false
        };
    }

    private static bool TryMatchList(StructuralListPattern pattern, object? value,
        Dictionary<string, object?> bindings,
        Func<string, UnionPatternResolution?>? resolveUnionType = null,
        VariateManager? manager = null)
    {
        if (!TryGetListItems(value, out var items))
            return false;

        var fixedCount = pattern.Elements.Count;
        if (pattern.Rest is null)
        {
            if (items.Count != fixedCount)
                return false;
        }
        else if (items.Count < fixedCount)
        {
            return false;
        }

        for (var i = 0; i < fixedCount; i++)
        {
            if (!TryMatchPattern(pattern.Elements[i], items[i], bindings, resolveUnionType, manager))
                return false;
        }

        if (pattern.Rest is { IsDiscard: false } rest)
        {
            var tail = new List<object?>(items.Count - fixedCount);
            for (var i = fixedCount; i < items.Count; i++)
                tail.Add(items[i]);
            bindings[rest.Name] = tail;
        }

        return true;
    }

    private static bool TryMatchTuple(StructuralTuplePattern pattern, object? value,
        Dictionary<string, object?> bindings,
        Func<string, UnionPatternResolution?>? resolveUnionType,
        VariateManager? manager)
    {
        IReadOnlyList<object?>? elements = null;
        if (value is TupleLangValue tuple)
        {
            elements = [.. tuple.GetItems()];
        }
        else if (VmTupleShape.TryGetElements(value, out var vmElements))
        {
            elements = vmElements;
        }
        if (elements is null || elements.Count != pattern.Elements.Count)
            return false;
        for (var i = 0; i < pattern.Elements.Count; i++)
        {
            if (!TryMatchPattern(pattern.Elements[i], elements[i], bindings, resolveUnionType, manager))
                return false;
        }
        return true;
    }

    private static bool TryMatchRange(StructuralRangePattern pattern, object? value)
    {
        if (!TryNumeric(value, out var number) ||
            !TryNumeric(pattern.Start, out var start) ||
            !TryNumeric(pattern.End, out var end))
            return false;
        var aboveStart = pattern.IncludeStart ? number >= start : number > start;
        var belowEnd = pattern.IncludeEnd ? number <= end : number < end;
        return aboveStart && belowEnd;
    }

    private static bool TryNumeric(object? value, out double number)
    {
        switch (value)
        {
            case IntLangValue i: number = i.Value; return true;
            case DoubleLangValue d: number = d.Value; return true;
            case CharLangValue c: number = c.Value; return true;
            case long l: number = l; return true;
            case int n: number = n; return true;
            case double x: number = x; return true;
            case char ch: number = ch; return true;
            default: number = 0; return false;
        }
    }

    private static bool TryGetMember(object target, string memberName, SourcePosition position,
        VariateManager? manager, out object? value)
    {
        switch (target)
        {
            case DictionaryLangValue dictionary:
                foreach (var (key, item) in dictionary.Value)
                {
                    if (key is StringLangValue { Value: var keyText } && keyText == memberName)
                    {
                        value = item;
                        return true;
                    }
                }

                value = null;
                return false;

            case AnyLangValue any:
                if (any.Metadata.MethodTable.LookupMethod(PropertyRuntime.GetterName(memberName)) is { Count: > 0 })
                {
                    value = any.AccessMemberById(new LangId(memberName, position: position),
                        manager ?? RuntimeGlobalWriter.CurrentManager ?? new VariateManager());
                    return true;
                }

                if (any.InstanceData.TryGetValue(memberName, out var instanceValue))
                {
                    var fieldDefinition = any.Metadata.FieldTable.LookupField(memberName);
                    if (fieldDefinition is not null && !fieldDefinition.IsAccessibleFrom(false))
                    {
                        throw new AccessViolationError(position, memberName, any.ClassId.IdName,
                            DescribeFieldModifier(fieldDefinition));
                    }

                    value = instanceValue;
                    return true;
                }

                value = null;
                return false;

            case BytecodeObjectInstance vmObject:
                if (VMContext.CurrentVM is { } vm &&
                    vm.TryGetPropertyValue(vmObject, memberName, position, out var propertyValue))
                {
                    value = propertyValue;
                    return true;
                }

                if (vmObject.TryGetFieldVmValue(memberName, out var vmValue))
                {
                    var fieldMetadata = vmObject.Metadata?.Fields.FirstOrDefault(
                        field => string.Equals(field.Name, memberName, StringComparison.Ordinal));
                    if (fieldMetadata is not null && fieldMetadata.AccessModifier != AccessModifier.Public)
                    {
                        throw new AccessViolationError(position, memberName, vmObject.ClassName,
                            fieldMetadata.AccessModifier == AccessModifier.Private ? "private" : "protected");
                    }

                    value = vmValue.ToObject();
                    return true;
                }

                value = null;
                return false;

            case NativeAnyLangValue nativeAny:
                // IL 编译出的类实例经 IlValueBridge 包装成 NativeAnyLangValue，
                // 成员读取回落到原生对象（LangObject 子类）的字段或属性 getter。
                if (nativeAny.GetNativeObject() is { } nativeTarget)
                {
                    return TryGetMember(nativeTarget, memberName, position, manager, out value);
                }

                value = null;
                return false;

            case Old8Lang.Runtime.IlSupport.IlClassInstance ilInstance:
                if (ilInstance.GetFieldAccess(memberName) is { } fieldAccess &&
                    fieldAccess != IlMemberAccess.Public)
                {
                    throw new AccessViolationError(position, memberName, ilInstance.ClassName,
                        fieldAccess == IlMemberAccess.Private ? "private" : "protected");
                }

                if (ilInstance.TryGetField(memberName, out var ilValue))
                {
                    value = ilValue;
                    return true;
                }

                var ilGetterName = PropertyRuntime.GetterName(memberName);
                if (ilInstance.GetMethodAccess(ilGetterName) is { } getterAccess &&
                    getterAccess != IlMemberAccess.Public)
                {
                    throw new AccessViolationError(position, memberName, ilInstance.ClassName,
                        getterAccess == IlMemberAccess.Private ? "private" : "protected");
                }

                if (ilInstance.TryInvokeMethodValue(ilGetterName,
                        new IlCallArguments([], []), out var getterValue))
                {
                    value = getterValue;
                    return true;
                }

                value = null;
                return false;

            case LangObject:
                var type = target.GetType();
                if (type.GetMethod(PropertyRuntime.GetterName(memberName),
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance |
                        BindingFlags.FlattenHierarchy) is { } getter)
                {
                    if (!getter.IsPublic)
                    {
                        throw new AccessViolationError(position, memberName, type.Name,
                            getter.IsPrivate ? "private" : "protected");
                    }

                    try
                    {
                        value = getter.Invoke(target, null);
                    }
                    catch (TargetInvocationException ex) when (ex.InnerException is not null)
                    {
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                        throw;
                    }
                    return true;
                }

                var field = type.GetField(
                    memberName,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.FlattenHierarchy);
                if (field is not null)
                {
                    // 结构模式按外部访问处理：私有/受保护字段与普通成员访问一样报错，不能借模式绕过访问控制。
                    if (!field.IsPublic)
                    {
                        throw new AccessViolationError(position, memberName, target.GetType().Name,
                            field.IsPrivate ? "private" : "protected");
                    }

                    value = field.GetValue(target);
                    return true;
                }

                value = null;
                return false;

            case IDictionary rawDictionary:
                foreach (DictionaryEntry entry in rawDictionary)
                {
                    if (entry.Key is string keyText && keyText == memberName)
                    {
                        value = entry.Value;
                        return true;
                    }
                }

                value = null;
                return false;

            default:
                value = null;
                return false;
        }
    }

    private static string DescribeFieldModifier(FieldDefinition field) =>
        field.HasModifier(AccessModifierType.Private) ? "private" : "protected";

    private static bool TryGetListItems(object? value, out IReadOnlyList<object?> items)
    {
        switch (value)
        {
            case ArrayLangValue array:
                items = array.RunResult;
                return true;

            case ListLangValue list:
                items = list.Values;
                return true;

            case object?[] objectArray:
                items = objectArray;
                return true;

            case List<object?> objectList:
                items = objectList;
                return true;

            case IList list:
                var copy = new List<object?>(list.Count);
                for (var i = 0; i < list.Count; i++)
                    copy.Add(list[i]);
                items = copy;
                return true;

            default:
                items = [];
                return false;
        }
    }
}
