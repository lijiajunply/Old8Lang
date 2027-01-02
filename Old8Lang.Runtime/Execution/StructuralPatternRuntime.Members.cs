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
public static partial class StructuralPatternRuntime
{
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
}
