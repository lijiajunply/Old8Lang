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
    private void ExecuteObjectFieldWriteOrNewInstruction(Instruction instruction, CallFrame frame)
    {
        switch (instruction.OpCode)
        {
            case OpCode.SetField:
            {
                // 栈布局(从栈顶到栈底): value, object
                // 操作数: fieldName (string)
                if (instruction.Operand is string markerOperand && markerOperand.Length > 0 &&
                    markerOperand[0] == '\u0002')
                {
                    var top = Stack.Peek();
                    if (top.IsObject && top.AsObject is BytecodeObjectInstance checkInstance)
                    {
                        if (checkInstance.Layout is { } checkLayout && checkInstance.SlotCount > 0)
                        {
                            var fieldNames = checkLayout.FieldNames;
                            for (int i = 0; i < fieldNames.Length; i++)
                            {
                                var name = fieldNames[i];
                                if (!name.StartsWith(AST.PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal))
                                    continue;
                                var markerVal = checkInstance.GetSlotUnchecked(i);
                                if (markerVal.Kind == VmValueKind.Bool && markerVal.AsBool)
                                    throw new InvalidOperationError(GetPosition(instruction),
                                        $"缺少必填属性 '{name[AST.PropertyRuntime.RequiredMarkerPrefix.Length..]}'");
                            }
                        }
                        else if (checkInstance.HasFieldsDictionary)
                        {
                            foreach (var (name, fieldValue) in checkInstance.Fields)
                            {
                                if (name.StartsWith(AST.PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal) &&
                                    fieldValue is true)
                                    throw new InvalidOperationError(GetPosition(instruction),
                                        $"缺少必填属性 '{name[AST.PropertyRuntime.RequiredMarkerPrefix.Length..]}'");
                            }
                        }
                        frame.EndObjectInitialization(checkInstance);
                    }
                    break;
                }
                if (instruction.Operand is string tupleNamesOperand && tupleNamesOperand.Length > 0 &&
                    tupleNamesOperand[0] == '\u0003')
                {
                    var namesValue = Stack.PopObject();
                    var tupleObj = Stack.PopObject();
                    if (tupleObj is not null)
                    {
                        var names = tupleNamesOperand.Substring(1).Split(',');
                        var normalized = names.Select(n => n.Length == 0 ? null : n).ToArray();
                        Execution.TupleElementStore.RegisterNames(tupleObj, normalized);
                    }
                    if (namesValue is not null) Stack.PushObject(namesValue);
                    break;
                }
                var allowInitOnly = instruction.Operand is string initializerOperand &&
                                    initializerOperand.Length > 0 && initializerOperand[0] == '\u0001';
                var value = Stack.PopObject();
                var obj = Stack.PopObject();
                string fieldName = (string)instruction.Operand!;
                if (allowInitOnly) fieldName = fieldName[1..];

                if (obj == null)
                {
                    throw new NullReferenceError(GetPosition(instruction), fieldName);
                }

                // 与字段读取一致：宿主对象包装器在写入前解包为原生 CLR 实例。
                if (obj is NativeAnyLangValue { InstanceObj: { } nativeInstance })
                {
                    obj = nativeInstance;
                }

                if (obj is Old8Lang.AST.Expression.Value.DistinctValueLangValue distinctObj)
                {
                    throw new InvalidOperationError(GetPosition(instruction),
                        $"强类型别名 '{distinctObj.TypeName}' 的 'Value' 为只读成员，不能写入");
                }

                // 如果是 ClassMetadata（设置静态字段）
                if (obj is ClassMetadata classMetadata)
                {
                    if (FindStaticFieldOwnerInHierarchy(classMetadata, fieldName) is { } staticOwner)
                    {
                        // 静态字段沿父类链解析：写入落在声明该字段的类级存储。
                        EnsureStaticFieldsInitialized(staticOwner);
                        ValidateFieldAccess(staticOwner.Name, fieldName, isStatic: true, instruction, staticOwner);
                        value = ValidateStaticFieldType(staticOwner, fieldName, value, instruction);
                        staticOwner.SetStaticFieldValue(fieldName, value);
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
                        FindPropertyAccessorInHierarchy(propClassMeta, fieldName) is { } propAccessor)
                    {
                        var (propDeclaringClass, propSetter) = propAccessor;
                        var isInitOnly = propSetter.Name.StartsWith(
                            AST.PropertyRuntime.InitSetterPrefix, StringComparison.Ordinal);
                        if (isInitOnly && !Execution.PropertyInitGuard.IsInitializing(bytecodeObj))
                            throw new InvalidOperationError(GetPosition(instruction),
                                $"属性 '{fieldName}' 只能在构造阶段写入");
                        ValidatePropertyAccessorAccess(propDeclaringClass, propSetter, instruction, fieldName);
                        value = ValidateConstrainedPropertyValue(propSetter, fieldName, value, instruction);
                        ExecuteFunction(propSetter.Function, [bytecodeObj, value]);
                        break;
                    }
                    if (BusinessErrorRuntime.IsBusinessException(bytecodeObj) &&
                        BusinessErrorRuntime.IsReservedMember(fieldName))
                    {
                        throw new AttributeError(GetPosition(instruction), fieldName, bytecodeObj.ClassName);
                    }

                    if (bytecodeObj.HasField(fieldName))
                    {
                        if (bytecodeObj.Metadata is { } writeMeta &&
                            TryResolveInstanceField(writeMeta, fieldName, out var fieldOwner, out var fieldDef))
                        {
                            ValidateFieldAccess(fieldOwner, fieldDef, instruction);
                            value = ValidateFieldType(fieldOwner, fieldDef, value, instruction, writeMeta);
                        }
                        else
                        {
                            ValidateFieldAccess(bytecodeObj.ClassName, fieldName, isStatic: false, instruction, bytecodeObj.Metadata);
                            value = ValidateFieldType(bytecodeObj.ClassName, fieldName, value, instruction, bytecodeObj.Metadata);
                        }
                        int slotIndex = bytecodeObj.Layout != null && bytecodeObj.Layout.TryGetSlotIndex(fieldName, out var sIdx) ? sIdx : -1;
                        RecordFieldInlineCache(instruction, bytecodeObj.Metadata, fieldName, isStatic: false, slotIndex);
                        bytecodeObj.TrySetFieldVmValue(fieldName, VmValue.FromObject(value));
                        var markerName = AST.PropertyRuntime.RequiredMarkerName(fieldName);
                        if (bytecodeObj.HasField(markerName))
                            bytecodeObj.TrySetFieldVmValue(markerName, VmValue.FromObject(false));
                    }
                    else if (bytecodeObj.Metadata is { } objClassMeta &&
                             FindStaticFieldOwnerInHierarchy(objClassMeta, fieldName) is { } staticOwner)
                    {
                        EnsureStaticFieldsInitialized(staticOwner);
                        ValidateFieldAccess(staticOwner.Name, fieldName, isStatic: true, instruction, staticOwner);
                        value = ValidateStaticFieldType(staticOwner, fieldName, value, instruction);
                        staticOwner.SetStaticFieldValue(fieldName, value);
                    }
                    else if (bytecodeObj.Metadata != null)
                    {
                        throw new FieldNotDeclaredError(
                            new NullLangValue(GetPosition(instruction)),
                            fieldName,
                            bytecodeObj.ClassName);
                    }
                    else
                    {
                        bytecodeObj.Fields[fieldName] = value;
                    }
                }
                // 如果是字典对象（兼容旧代码）
                else if (obj is Dictionary<string, object?> dictObj)
                {
                    dictObj[fieldName] = value;
                }
                else
                {
                    // 使用反射设置字段或属性（用于内置类型）
                    var objType = obj.GetType();

                    // 先尝试设置属性
                    var property = objType.GetProperty(fieldName);
                    if (property != null && property.CanWrite)
                    {
                        property.SetValue(obj, value);
                    }
                    else
                    {
                        // 再尝试设置字段
                        var field = objType.GetField(fieldName);
                        if (field != null)
                        {
                            field.SetValue(obj, value);
                        }
                        else
                        {
                            throw new AttributeError(GetPosition(instruction), fieldName, DescribeValueType(obj));
                        }
                    }
                }
            }
                break;

            case OpCode.GetSuperField:
            {
                // 栈顶: this 实例
                // 操作数: fieldName (string)
                var thisInstance = Stack.PopObject();
                string fieldName = (string)instruction.Operand!;

                if (thisInstance == null)
                {
                    throw new NullReferenceError(GetPosition(instruction), fieldName);
                }

                // 检查是否是 BytecodeObjectInstance
                if (thisInstance is BytecodeObjectInstance bytecodeObj)
                {
                    // 注意: 在 Old8Lang 中,所有字段(包括父类字段)都存储在对象实例的 Fields 字典中
                    // super.field 访问的是继承自父类的字段,但实际存储位置在对象本身
                    // 因此我们直接从对象的 Fields 字典中获取字段值即可。

                    // 先判父类存在：没有父类的类里使用 super 与 super.method() 同口径，
                    // 报可被语言 catch 的 INVALID_OPERATION_ERROR（批次 47）。
                    var (currentClass, _) = ResolveSuperDeclaringClass(bytecodeObj, frame, GetPosition(instruction));
                    if (string.IsNullOrEmpty(currentClass.BaseClassName))
                    {
                        throw new InvalidOperationError(GetPosition(instruction), $"类 '{currentClass.Name}' 没有父类");
                    }

                    if (BusinessErrorRuntime.IsBusinessException(bytecodeObj) &&
                        BusinessErrorRuntime.IsReservedMember(fieldName))
                    {
                        Stack.PushObject(ReadVmErrorProperty(bytecodeObj, fieldName, GetPosition(instruction)));
                        break;
                    }

                    // 字段不存在,返回 null
                    Stack.PushObject(bytecodeObj.Fields.GetValueOrDefault(fieldName));
                }
                else
                {
                    // 使用反射获取父类字段或属性（用于 C# 对象）
                    var objType = thisInstance.GetType();
                    var baseType = objType.BaseType;

                    if (baseType == null || baseType == typeof(object))
                    {
                        throw new TypeError(GetPosition(instruction), $"类型 {DescribeValueType(thisInstance)} 没有父类");
                    }

                    // 先尝试获取属性
                    var property = baseType.GetProperty(fieldName);
                    if (property != null)
                    {
                        Stack.PushObject(GetReflectedPropertyValue(property, thisInstance));
                    }
                    else
                    {
                        // 再尝试获取字段
                        var field = baseType.GetField(fieldName);
                        if (field != null)
                        {
                            Stack.PushObject(field.GetValue(thisInstance));
                        }
                        else
                        {
                            throw new AttributeError(GetPosition(instruction), fieldName, DescribeTypeName(baseType));
                        }
                    }
                }
            }
                break;

            case OpCode.SetSuperField:
            {
                // 栈布局(从栈顶到栈底): value, this 实例
                // 操作数: fieldName (string)
                var value = Stack.PopObject();
                var thisInstance = Stack.PopObject();
                string fieldName = (string)instruction.Operand!;

                if (thisInstance == null)
                {
                    throw new NullReferenceError(GetPosition(instruction), fieldName);
                }

                // 检查是否是 BytecodeObjectInstance
                if (thisInstance is BytecodeObjectInstance bytecodeObj)
                {
                    // 注意: 在 Old8Lang 中,所有字段(包括父类字段)都存储在对象实例的 Fields 字典中
                    // super.field <- value 设置的是继承自父类的字段,但实际存储位置在对象本身
                    // 因此我们直接设置对象的 Fields 字典中的字段值即可。

                    // 先判父类存在：没有父类时与读取/super.method() 同口径抛
                    // INVALID_OPERATION_ERROR（批次 47）。
                    var (currentClass, _) = ResolveSuperDeclaringClass(bytecodeObj, frame, GetPosition(instruction));
                    if (string.IsNullOrEmpty(currentClass.BaseClassName))
                    {
                        throw new InvalidOperationError(GetPosition(instruction), $"类 '{currentClass.Name}' 没有父类");
                    }

                    if (BusinessErrorRuntime.IsBusinessException(bytecodeObj) &&
                        BusinessErrorRuntime.IsReservedMember(fieldName))
                    {
                        throw new AttributeError(GetPosition(instruction), fieldName, bytecodeObj.ClassName);
                    }

                    bytecodeObj.Fields[fieldName] = value;
                }
                else
                {
                    // 使用反射设置父类字段或属性（用于 C# 对象）
                    var objType = thisInstance.GetType();
                    var baseType = objType.BaseType;

                    if (baseType == null || baseType == typeof(object))
                    {
                        throw new TypeError(GetPosition(instruction), $"类型 {DescribeValueType(thisInstance)} 没有父类");
                    }

                    // 先尝试设置属性
                    var property = baseType.GetProperty(fieldName);
                    if (property != null && property.CanWrite)
                    {
                        property.SetValue(thisInstance, value);
                    }
                    else
                    {
                        // 再尝试设置字段
                        var field = baseType.GetField(fieldName);
                        if (field != null)
                        {
                            field.SetValue(thisInstance, value);
                        }
                        else
                        {
                            throw new AttributeError(GetPosition(instruction), fieldName, DescribeTypeName(baseType));
                        }
                    }
                }
            }
                break;

            case OpCode.NewObject:
            {
                // 操作数: className (string)
                string className = (string)instruction.Operand!;

                if (!TryResolveClassByName(className, frame, out var classMetadata))
                {
                    throw new ClassNotFoundError(GetPosition(instruction), className);
                }

                ValidateClassInstantiable(classMetadata, GetPosition(instruction));
                var classFile = FindClassModule(classMetadata)?.BytecodeFile ?? _bytecodeFile;
                var layout = GetOrBuildClassLayout(classMetadata, classFile);
                instruction.InlineCache = new NewObjectInlineCache(classMetadata, layout, _globalsOwnerId);
                var createdInstance = AllocateObjectInstanceFromLayout(classMetadata, layout);
                if (layout.RequiresPropertyInitGuard)
                    frame.BeginObjectInitialization(Math.Max(0, frame.IP - 1), createdInstance);
                Stack.PushRef(createdInstance);
            }
                break;
        }
    }
}
