using System.Collections;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Closures;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Bytecode.ModuleSystem;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.InstanceMethods.Core;
using ClassMetadata = Old8Lang.Bytecode.Metadata.ClassMetadata;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private void ExecuteGetFieldInstruction(Instruction instruction, CallFrame frame)
    {
        switch (instruction.OpCode)
        {
            case OpCode.GetField:
            {
                // 栈顶: object
                // 操作数: fieldName (string)
                var obj = Stack.PopObject();
                string fieldName = (string)instruction.Operand!;
                if (obj == null)
                {
                    throw new NullReferenceError(GetPosition(instruction), fieldName);
                }

                // 宿主对象在虚拟机栈上按原生 CLR 实例处理；TaskLangValue.Result 等路径
                // 交回来的 NativeAnyLangValue 先解包，属性读取与解释器一致。
                if (obj is NativeAnyLangValue { InstanceObj: { } nativeInstance })
                {
                    obj = nativeInstance;
                }

                if (obj is DistinctValueLangValue distinctValue)
                {
                    if (fieldName == "Value")
                    {
                        Stack.PushObject(UnwrapValueWrapper(distinctValue.BaseValue));
                        break;
                    }
                    throw new AttributeError(GetPosition(instruction), fieldName, distinctValue.TypeName);
                }

                if (obj is BytecodeObjectInstance businessReceiver &&
                    BusinessErrorRuntime.IsBusinessException(businessReceiver) &&
                    BusinessErrorRuntime.IsReservedMember(fieldName))
                {
                    Stack.PushObject(ReadVmErrorProperty(businessReceiver, fieldName, GetPosition(instruction)));
                    break;
                }

                if (!BusinessErrorRuntime.IsBusinessException(obj) &&
                    LangErrorBridge.GetErrorCapture(obj) is not null)
                {
                    Stack.PushObject(ReadVmErrorProperty(obj, fieldName, GetPosition(instruction)));
                    break;
                }

                // 如果是 ClassMetadata（访问静态字段或嵌套类）
                if (obj is ClassMetadata classMetadata)
                {
                    // 首先检查是否是嵌套类访问
                    // 嵌套类的完整名称格式为 "OuterClass.NestedClass"
                    string nestedClassName = classMetadata.Name + "." + fieldName;
                    var nestedClass = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == nestedClassName);

                    // 如果在当前字节码文件中没找到，从全局变量中查找
                    if (nestedClass == null && TryGetGlobalValue(nestedClassName, out var globalNestedClass) &&
                        globalNestedClass is ClassMetadata importedNestedClass)
                    {
                        nestedClass = importedNestedClass;
                    }

                    if (nestedClass != null)
                    {
                        // 这是嵌套类访问，将嵌套类的 ClassMetadata 压入栈
                        Stack.PushRef(nestedClass);
                    }
                    else if (FindStaticFieldOwnerInHierarchy(classMetadata, fieldName) is { } staticOwner)
                    {
                        // 静态字段沿父类链解析：子类名限定访问与子类方法体裸名访问
                        // 都落到声明该字段的类级存储（不复制字段）。
                        EnsureStaticFieldsInitialized(staticOwner);
                        ValidateFieldAccess(staticOwner.Name, fieldName, isStatic: true, instruction, staticOwner);
                        Stack.PushObject(staticOwner.StaticFieldValues[fieldName]);
                    }
                    else if (classMetadata.IsUnion &&
                             classMetadata.UnionTags.Any(candidate =>
                                 string.Equals(candidate.Name, fieldName, StringComparison.Ordinal)))
                    {
                        Stack.PushRef(CreateVmNullaryUnion(classMetadata, fieldName));
                    }
                    else
                    {
                        throw new AttributeError(GetPosition(instruction), fieldName, classMetadata.Name);
                    }
                }
                // 如果是 BytecodeObjectInstance（Old8Lang 对象）
                else if (obj is BytecodeObjectInstance bytecodeObj)
                {
                    if (bytecodeObj.Metadata is { } propClassMeta &&
                        FindPropertyGetterInHierarchy(propClassMeta, fieldName) is { } propAccessor)
                    {
                        var (propDeclaringClass, propGetter) = propAccessor;
                        ValidatePropertyAccessorAccess(propDeclaringClass, propGetter, instruction, fieldName);
                        var propResult = ExecuteFunction(propGetter.Function, [bytecodeObj]);
                        Stack.PushObject(propResult);
                        break;
                    }
                    if (bytecodeObj.TryGetFieldVmValue(fieldName, out var vmVal))
                    {
                        ValidateFieldAccess(bytecodeObj.ClassName, fieldName, isStatic: false, instruction, bytecodeObj.Metadata);
                        int slotIndex = bytecodeObj.Layout != null && bytecodeObj.Layout.TryGetSlotIndex(fieldName, out var sIdx) ? sIdx : -1;
                        RecordFieldInlineCache(instruction, bytecodeObj.Metadata, fieldName, isStatic: false, slotIndex);
                        Stack.Push(vmVal);
                    }
                    else if (bytecodeObj.Metadata is { } objClassMeta &&
                             FindStaticFieldOwnerInHierarchy(objClassMeta, fieldName) is { } staticOwner)
                    {
                        EnsureStaticFieldsInitialized(staticOwner);
                        ValidateFieldAccess(staticOwner.Name, fieldName, isStatic: true, instruction, staticOwner);
                        Stack.PushObject(staticOwner.StaticFieldValues[fieldName]);
                    }
                    else
                    {
                        // 与解释器/IL 一致：类型名取对象声明的类名，不暴露 VM 内部表示名。
                        throw new AttributeError(GetPosition(instruction), fieldName, bytecodeObj.ClassName);
                    }
                }
                // 如果是静态类值对象（如 t <- Task; t.Factory 或 f <- t.Delay）
                else if (obj is VmStaticClassValue staticClassVal)
                {
                    if (!VmStaticClassRegistry.TryCanonicalize(staticClassVal.ClassName, fieldName, out _, out var qualifiedName))
                    {
                        throw new AttributeError(GetPosition(instruction), fieldName, staticClassVal.ClassName);
                    }

                    if (VmStaticClassRegistry.IsPropertyLikeMember(staticClassVal.ClassName, fieldName))
                    {
                        if (TryInvokeStaticClassMethod(qualifiedName, [], instruction, out var propVal))
                        {
                            Stack.PushObject(propVal);
                        }
                        else
                        {
                            throw new AttributeError(GetPosition(instruction), fieldName, staticClassVal.ClassName);
                        }
                    }
                    else
                    {
                        Stack.PushRef(new VmStaticMethodValue(qualifiedName));
                    }
                }
                // 文件模块别名（import "mod" as m）：成员读取按导出符号解析
                else if (obj is VmModuleValue moduleValue)
                {
                    if (moduleValue.TryGetSymbol(fieldName, out var moduleMember))
                    {
                        Stack.PushObject(moduleMember);
                    }
                    else
                    {
                        throw new AttributeError(GetPosition(instruction), fieldName, moduleValue.Name);
                    }
                }
                // 如果是字典对象（含字典字面量与分组结果）
                else if (obj is IDictionary dictObj)
                {
                    // 与解释器 DictionaryLangValue.Dot 一致：Length/Count 是集合属性而不是同名键，
                    // Keys/Values 是集合成员，其余成员按字符串键取值，缺失报 KEY_ERROR。
                    if (fieldName is "Length" or "Count")
                    {
                        Stack.PushInt(dictObj.Count);
                    }
                    else if (fieldName == "Keys")
                    {
                        Stack.PushObject(dictObj.Keys.Cast<object?>().ToList());
                    }
                    else if (fieldName == "Values")
                    {
                        Stack.PushObject(dictObj.Values.Cast<object?>().ToList());
                    }
                    else if (dictObj.Contains(fieldName))
                    {
                        Stack.PushObject(dictObj[fieldName]);
                    }
                    else
                    {
                        throw new KeyError(GetPosition(instruction), fieldName);
                    }
                }
                // 如果是标准库统一模块（访问导出符号，如 Vector.Vector2）
                else if (obj is AST.Expression.ModuleObjects.UnifiedModule unifiedModule)
                {
                    if (unifiedModule.GetSymbol(fieldName) is not { } moduleSymbol)
                    {
                        throw new AttributeError(GetPosition(instruction), fieldName, unifiedModule.ModuleName);
                    }

                    // 导出符号本身是语言值（原生类引用 / 模块函数 / 静态属性常量）。
                    // 原生类引用必须保持包装对象（其原生目标为 null，解包会把类引用变成 null）；
                    // 基础类型按 VM 栈原生表示入栈，避免与原生值比较时因包装方向不一致。
                    if (moduleSymbol is NativeAnyLangValue { InstanceObj: null })
                        Stack.PushRef(moduleSymbol);
                    else
                        Stack.PushObject(UnwrapToVmValue(moduleSymbol));
                }
                // 如果是 from 导入的原生类（访问静态成员，如 Vector2.Zero）
                else if (obj is NativeAnyLangValue
                         { InstanceObj: null, ClassType: { } nativeStaticType })
                {
                    const System.Reflection.BindingFlags staticFlags =
                        System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static;
                    var staticProperty = nativeStaticType.GetProperty(fieldName, staticFlags);
                    var staticField = staticProperty is null ? nativeStaticType.GetField(fieldName, staticFlags) : null;
                    if (staticProperty is null && staticField is null)
                    {
                        throw new AttributeError(GetPosition(instruction), fieldName, nativeStaticType.Name);
                    }

                    Stack.PushObject(staticProperty is not null
                        ? GetReflectedPropertyValue(staticProperty, null)
                        : staticField!.GetValue(null));
                }
                // 如果是枚举模板（访问枚举成员）
                else if (obj is EnumTemplate enumTemplate)
                {
                    var enumValue = enumTemplate.GetMemberValue(fieldName, GetPosition(instruction));
                    Stack.PushRef(enumValue);
                }
                else if (obj is Tuple<object?, object?>)
                {
                    if (Execution.TupleElementStore.TryGetNameIndex(obj, fieldName, out var namedIndex) &&
                        Runtime.VmTupleShape.TryGetElements(obj, out var namedElements) &&
                        namedIndex < namedElements.Length)
                    {
                        Stack.PushObject(namedElements[namedIndex]);
                    }
                    else if (fieldName == "Length")
                    {
                        Stack.PushInt(Runtime.VmTupleShape.Count(obj));
                    }
                    else if (fieldName.StartsWith("Item") && int.TryParse(fieldName.Substring(4), out int itemNum) &&
                             Runtime.VmTupleShape.TryGetElements(obj, out var directElements) &&
                             itemNum >= 1 && itemNum <= directElements.Length)
                    {
                        Stack.PushObject(directElements[itemNum - 1]);
                    }
                    else
                    {
                        throw new AttributeError(GetPosition(instruction), fieldName, "Tuple");
                    }
                }
                else if (obj is IList list)
                {
                    if (fieldName == "Length")
                    {
                        Stack.PushInt(list.Count);
                    }
                    else
                    {
                        // 尝试使用反射获取其他属性
                        var type = obj.GetType();
                        var prop = type.GetProperty(fieldName);
                        if (prop != null)
                        {
                            Stack.PushObject(GetReflectedPropertyValue(prop, obj));
                        }
                        else
                        {
                            var field = type.GetField(fieldName);
                            if (field != null)
                            {
                                Stack.PushObject(field.GetValue(obj));
                            }
                            else
                            {
                                throw new AttributeError(GetPosition(instruction), fieldName, DescribeValueType(obj));
                            }
                        }
                    }
                }
                else if (obj is Array array)
                {
                    if (fieldName == "Length")
                    {
                        Stack.PushInt(array.Length);
                    }
                    else
                    {
                        // 尝试使用反射获取其他属性
                        var type = obj.GetType();
                        var prop = type.GetProperty(fieldName);
                        if (prop != null)
                        {
                            Stack.PushObject(prop.GetValue(obj));
                        }
                        else
                        {
                            throw new AttributeError(GetPosition(instruction), fieldName, DescribeValueType(obj));
                        }
                    }
                }
                else if (obj is TupleLangValue tupleLanguageValue &&
                         tupleLanguageValue.TryGetFieldValue(fieldName, out var tupleFieldValue))
                {
                    Stack.PushObject(UnwrapToVmValue(tupleFieldValue));
                }
                // 并发资源包装对象：属性按解释器 Dot 语义读取（Id/Value/Count 等）
                else if (obj is Old8Lang.AST.Expression.StaticValues.ConcurrencyResourceLangValue concurrencyResource)
                {
                    var propertyValue = concurrencyResource.GetPropertyFromLang(fieldName,
                        GetPosition(instruction));
                    Stack.PushObject(UnwrapToVmValue(propertyValue));
                }
                // 锁定变量：.Value 读取内部值（R02），其余属性按解释器 Dot 语义转发给内部值
                else if (obj is LockedVariableLangValue lockedVar)
                {
                    if (fieldName == "Value")
                    {
                        // VM 栈只存原生 CLR 值；Runtime 核心返回的 LangValueType 必须解包。
                        Stack.PushObject(IlValueBridge.Unwrap(lockedVar.GetLockedValue()));
                    }
                    else
                    {
                        // 解释器把非 .Value 的成员读取转发给内部值（如 l.Length）；
                        // 内部值没有该成员时沿用它自己的 ATTRIBUTE_ERROR 口径。
                        var innerValue = lockedVar.GetLockedValue();
                        try
                        {
                            var forwarded = innerValue.Dot(
                                new AST.Expression.LangId(fieldName),
                                new Interpreter.VariateManager());
                            Stack.PushObject(UnwrapToVmValue(forwarded));
                        }
                        catch (AttributeError)
                        {
                            // 与解释器/IL 一致：类型名取内部值的语言类型（如 String），
                            // 不暴露 LockedVariable 包装器。
                            throw new AttributeError(GetPosition(instruction), fieldName,
                                DescribeValueType(innerValue));
                        }
                    }
                }
                else
                {
                    // 使用反射获取字段或属性（用于内置类型）
                    var objType = obj.GetType();

                    // 特殊处理：Old8Exception 的 Message 属性返回 OriginalMessage
                    if (obj is Old8Exception old8Ex && fieldName == "Message")
                    {
                        Stack.PushRef(old8Ex.OriginalMessage);
                    }
                    else
                    {
                        // 先尝试获取属性
                        var property = objType.GetProperty(fieldName);
                        if (property != null)
                        {
                            Stack.PushObject(GetReflectedPropertyValue(property, obj));
                        }
                        else
                        {
                            // 再尝试获取字段
                            var field = objType.GetField(fieldName);
                            if (field != null)
                            {
                                Stack.PushObject(field.GetValue(obj));
                            }
                            else
                            {
                                throw new AttributeError(GetPosition(instruction), fieldName, DescribeValueType(obj));
                            }
                        }
                    }
                }
            }
                break;
        }
    }

    private void RecordFieldInlineCache(
        Instruction instruction,
        ClassMetadata? classMetadata,
        string fieldName,
        bool isStatic,
        int slotIndex = -1)
    {
        if (classMetadata == null)
        {
            return;
        }

        // 查找字段元数据（沿继承链，按每层声明文件解析父类）
        FieldMetadata? fieldMeta = null;
        var classFile = ResolveClassFile(classMetadata);
        foreach (var (current, _) in GetClassHierarchyWithFiles(classMetadata, classFile))
        {
            var list = isStatic ? current.StaticFields : current.Fields;
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].Name == fieldName)
                {
                    fieldMeta = list[i];
                    break;
                }
            }

            if (fieldMeta != null)
            {
                break;
            }
        }

        var access = fieldMeta?.AccessModifier ?? AccessModifier.Public;
        var typeName = fieldMeta?.TypeName;

        if (instruction.InlineCache is not FieldAccessInlineCache cache)
        {
            cache = new FieldAccessInlineCache();
            instruction.InlineCache = cache;
        }

        cache.Record(classMetadata, access, typeName, isStatic, slotIndex, _globalsOwnerId);
    }

    /// <summary>
}
