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
    /// <summary>
    /// 执行异常处理指令
    /// </summary>
    private void ExecuteExceptionOperation(Instruction instruction, CallFrame frame)
    {
        switch (instruction.OpCode)
        {
            case OpCode.Throw:
            {
                var exceptionValue = Stack.Pop();

                // 抛出点位置在分发侧登记，覆盖内联快速路径与慢路径
                NoteThrowPosition(exceptionValue, instruction);

                // 异常断点：在 throw 点、按 caught/uncaught 分类决定是否暂停。
                MaybePauseOnException(exceptionValue, frame, instruction);

                // 快速路径：当前帧存在匹配的 catch 块时直接跳转，跳过 new VmException + .NET 栈回溯
                if (TryHandleExceptionInline(exceptionValue, frame, frame.Function))
                    return;
                // 慢路径：当前帧无匹配处理器，通过 C# 异常机制跨帧传播
                throw new VmException(exceptionValue.ToObject());
            }

            case OpCode.ThrowError:
            {
                // 操作数: [错误类别, 消息]。直接抛结构化语言异常（非 VmException），
                // 未捕获时宿主按 Old8Exception 分类；本帧 catch 由外层 HandleException 处理。
                var operands = (object[])instruction.Operand!;
                var category = (string)operands[0];
                var message = (string)operands[1];
                throw CreateStructuredError(category, message, GetPosition(instruction));
            }

            case OpCode.TryBegin:
            {
                // TryBegin操作：开始try块
                // 操作数: [catchOffset, finallyOffset]
                var operands = (int[])instruction.Operand!;
                int catchOffset = operands[0];
                int finallyOffset = operands.Length > 1 ? operands[1] : -1;

                // 创建异常处理器并压入栈
                var handler = new ExceptionHandler
                {
                    CatchIP = catchOffset,
                    FinallyIP = finallyOffset,
                    EndIP = -1, // 将在TryEnd时设置
                    InFinally = false
                };
                ExceptionHandlers.Push(handler);
            }
                break;

            case OpCode.TryEnd:
            {
                // TryEnd操作：结束try块
                // 如果没有异常，跳过catch块，执行finally块（如果有）
                if (ExceptionHandlers.Count > 0)
                {
                    var handler = ExceptionHandlers.Peek();

                    // 如果有finally块，跳转到finally
                    if (handler.FinallyIP >= 0)
                    {
                        frame.IP = handler.FinallyIP;
                    }
                    // 否则跳过整个try-catch块
                    else if (handler.EndIP >= 0)
                    {
                        frame.IP = handler.EndIP;
                    }
                }
            }
                break;

            case OpCode.CatchBegin:
            {
                // CatchBegin操作：开始catch块
                // 异常对象应该已经在栈上
                // 这里不需要做特殊处理，只是标记进入catch块
            }
                break;

            case OpCode.CatchEnd:
            {
                // CatchEnd操作：结束catch块
                // 跳转到finally块（如果有）或结束
                if (ExceptionHandlers.Count > 0)
                {
                    var handler = ExceptionHandlers.Peek();

                    // 如果有finally块，跳转到finally
                    if (handler.FinallyIP >= 0)
                    {
                        frame.IP = handler.FinallyIP;
                    }
                    // 否则跳到结束
                    else if (handler.EndIP >= 0)
                    {
                        frame.IP = handler.EndIP;
                    }
                }
            }
                break;

            case OpCode.FinallyBegin:
            {
                // FinallyBegin操作：开始finally块
                if (ExceptionHandlers.Count > 0)
                {
                    var handler = ExceptionHandlers.Peek();
                    handler.InFinally = true;
                }
            }
                break;

            case OpCode.FinallyEnd:
            {
                // FinallyEnd操作：结束finally块
                // 弹出异常处理器
                if (ExceptionHandlers.Count > 0)
                {
                    ExceptionHandlers.Pop();
                }
            }
                break;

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
                        if (TryInvokeStaticClassMethod(qualifiedName, [], out var propVal))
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

                    // 导出符号本身是语言值（原生类引用 / 模块函数），后续访问继续按原生语义分派
                    Stack.PushRef(moduleSymbol);
                }
                // 如果是 from 导入的原生类（访问静态成员，如 Vector2.Zero）
                else if (obj is AST.Expression.Intermediates.NativeAnyLangValue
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
                    var enumValue = enumTemplate.GetMemberValue(fieldName);
                    Stack.PushRef(enumValue);
                }
                else if (obj is Tuple<object?, object?>)
                {
                    if (Old8Lang.Execution.TupleElementStore.TryGetNameIndex(obj, fieldName, out var namedIndex) &&
                        Old8Lang.Runtime.VmTupleShape.TryGetElements(obj, out var namedElements) &&
                        namedIndex < namedElements.Length)
                    {
                        Stack.PushObject(namedElements[namedIndex]);
                    }
                    else if (fieldName == "Length")
                    {
                        Stack.PushInt(Old8Lang.Runtime.VmTupleShape.Count(obj));
                    }
                    else if (fieldName.StartsWith("Item") && int.TryParse(fieldName.Substring(4), out int itemNum) &&
                             Old8Lang.Runtime.VmTupleShape.TryGetElements(obj, out var directElements) &&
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
                                new Old8Lang.AST.Expression.LangId(fieldName),
                                new Old8Lang.Interpreter.VariateManager());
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
                                if (!name.StartsWith(Old8Lang.AST.PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal))
                                    continue;
                                var markerVal = checkInstance.GetSlotUnchecked(i);
                                if (markerVal.Kind == VmValueKind.Bool && markerVal.AsBool)
                                    throw new InvalidOperationError(GetPosition(instruction),
                                        $"缺少必填属性 '{name[Old8Lang.AST.PropertyRuntime.RequiredMarkerPrefix.Length..]}'");
                            }
                        }
                        else if (checkInstance.HasFieldsDictionary)
                        {
                            foreach (var (name, fieldValue) in checkInstance.Fields)
                            {
                                if (name.StartsWith(Old8Lang.AST.PropertyRuntime.RequiredMarkerPrefix, StringComparison.Ordinal) &&
                                    fieldValue is true)
                                    throw new InvalidOperationError(GetPosition(instruction),
                                        $"缺少必填属性 '{name[Old8Lang.AST.PropertyRuntime.RequiredMarkerPrefix.Length..]}'");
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
                        var normalized = names.Select(n => n.Length == 0 ? (string?)null : n).ToArray();
                        Old8Lang.Execution.TupleElementStore.RegisterNames(tupleObj, normalized);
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

                // 如果是 ClassMetadata（设置静态字段）
                if (obj is ClassMetadata classMetadata)
                {
                    if (FindStaticFieldOwnerInHierarchy(classMetadata, fieldName) is { } staticOwner)
                    {
                        // 静态字段沿父类链解析：写入落在声明该字段的类级存储。
                        ValidateFieldAccess(staticOwner.Name, fieldName, isStatic: true, instruction, staticOwner);
                        ValidateStaticFieldType(staticOwner, fieldName, value, instruction);
                        staticOwner.StaticFieldValues[fieldName] = value;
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
                            Old8Lang.AST.PropertyRuntime.InitSetterPrefix, StringComparison.Ordinal);
                        if (isInitOnly && !Old8Lang.Execution.PropertyInitGuard.IsInitializing(bytecodeObj))
                            throw new InvalidOperationError(GetPosition(instruction),
                                $"属性 '{fieldName}' 只能在构造阶段写入");
                        ValidatePropertyAccessorAccess(propDeclaringClass, propSetter, instruction, fieldName);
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
                        ValidateFieldAccess(bytecodeObj.ClassName, fieldName, isStatic: false, instruction, bytecodeObj.Metadata);
                        // 检查字段类型
                        ValidateFieldType(bytecodeObj.ClassName, fieldName, value, instruction, bytecodeObj.Metadata);
                        int slotIndex = bytecodeObj.Layout != null && bytecodeObj.Layout.TryGetSlotIndex(fieldName, out var sIdx) ? sIdx : -1;
                        RecordFieldInlineCache(instruction, bytecodeObj.Metadata, fieldName, isStatic: false, slotIndex);
                        bytecodeObj.TrySetFieldVmValue(fieldName, VmValue.FromObject(value));
                        var markerName = Old8Lang.AST.PropertyRuntime.RequiredMarkerName(fieldName);
                        if (bytecodeObj.HasField(markerName))
                            bytecodeObj.TrySetFieldVmValue(markerName, VmValue.FromObject(false));
                    }
                    else if (bytecodeObj.Metadata is { } objClassMeta &&
                             FindStaticFieldOwnerInHierarchy(objClassMeta, fieldName) is { } staticOwner)
                    {
                        ValidateFieldAccess(staticOwner.Name, fieldName, isStatic: true, instruction, staticOwner);
                        ValidateStaticFieldType(staticOwner, fieldName, value, instruction);
                        staticOwner.StaticFieldValues[fieldName] = value;
                    }
                    else if (bytecodeObj.Metadata != null)
                    {
                        throw new FieldNotDeclaredError(
                            new AST.Expression.Value.NullLangValue(GetPosition(instruction)),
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

                var classFile = FindClassModule(classMetadata)?.BytecodeFile ?? _bytecodeFile;
                var layout = GetOrBuildClassLayout(classMetadata, classFile);
                instruction.InlineCache = new NewObjectInlineCache(classMetadata, layout, _globalsOwnerId);
                var createdInstance = AllocateObjectInstanceFromLayout(classMetadata, layout);
                frame.BeginObjectInitialization(Math.Max(0, frame.IP - 1), createdInstance);
                Stack.PushRef(createdInstance);
            }
                break;

            case OpCode.CallMethod:
            {
                // 操作数: argCount (int), methodName (string)
                var operands = (object[])instruction.Operand!;
                int argCount = (int)operands[0];
                string methodName = (string)operands[1];

                // 零分配快速路径：无命名参数且命中 BytecodeObjectInstance 方法内联缓存时，
                // 直接从求值栈将 [this, arg1, ...] 弹入池化 CallFrame.Locals，避免两次 object?[] 分配与装箱。
                if (operands.Length == 2 &&
                    instruction.InlineCache is MethodCallInlineCache methodCache &&
                    Stack.Count >= argCount)
                {
                    var receiverVal = Stack.PeekAt(argCount - 1);
                    if (receiverVal.Kind == VmValueKind.Object &&
                        receiverVal.ObjectRef is BytecodeObjectInstance cachedObj &&
                        cachedObj.Metadata is { } cachedClassMeta)
                    {
                        var cachedEntry = LookupMethodCallInlineCache(methodCache, cachedClassMeta);
                        if (cachedEntry is { CanFastPositional: true } &&
                            cachedEntry.ExpectedArgCount == argCount &&
                            TryInvokeResolvedFunctionPositionalFastFromStack(
                                cachedEntry.Method.Function,
                                argCount,
                                cachedEntry.FastParamKinds!,
                                null,
                                cachedEntry.ModuleConstantPool,
                                instruction,
                                moduleGlobals: cachedEntry.DefiningModule?.Globals))
                        {
                            break;
                        }
                    }
                }

                // 从栈中弹出参数（逆序）
                var args = new object?[argCount - 1]; // -1 因为第一个参数是对象本身
                for (int i = args.Length - 1; i >= 0; i--)
                {
                    args[i] = Stack.PopObject();
                }

                // 命名参数的值紧跟在位置参数之后；只有标准库模块调用按名绑定，
                // 其余目标维持按位置传参（命名值不参与）。
                string[]? callNamedNames = operands.Length > 2 ? operands[2] as string[] : null;
                object?[]? callNamedValues = null;
                if (callNamedNames is { Length: > 0 } && callNamedNames.Length <= args.Length)
                {
                    callNamedValues = args[^callNamedNames.Length..];
                    args = args[..^callNamedNames.Length];
                }

                // 弹出对象
                var obj = Stack.PopObject();
                if (obj == null)
                {
                    // 与解释器/IL 一致：空引用的 ToStr() 返回 "null"，
                    // GetType() 与 TypeOf(null) 一样给出语言类型值 Null。
                    if (methodName == "ToStr" && args.Length == 0)
                    {
                        Stack.PushRef("null");
                        break;
                    }

                    if (methodName == "GetType" && args.Length == 0 &&
                        callNamedNames is null or { Length: 0 })
                    {
                        Stack.PushObject(new TypeLangValue("Null"));
                        break;
                    }

                    throw new NullReferenceError(GetPosition(instruction), methodName);
                }

                if (obj is BytecodeObjectInstance businessReceiver &&
                    BusinessErrorRuntime.IsBusinessException(businessReceiver) &&
                    BusinessErrorRuntime.IsReservedMember(methodName))
                {
                    var businessResult = LangErrorBridge.InvokeMemberOrThrow(businessReceiver, methodName, args,
                        callNamedNames, callNamedValues, GetPosition(instruction));
                    Stack.PushObject(UnwrapToVmValue(businessResult));
                    break;
                }

                if (!BusinessErrorRuntime.IsBusinessException(obj) &&
                    LangErrorBridge.GetErrorCapture(obj) is not null)
                {
                    var errorResult = LangErrorBridge.InvokeMemberOrThrow(obj, methodName, args,
                        callNamedNames, callNamedValues, GetPosition(instruction));
                    Stack.PushObject(UnwrapToVmValue(errorResult));
                    break;
                }

                // 检查是否是静态类一等值（如 t <- Task; t.Delay(10) 或 a <- Assert; a.Equal(expected: 1, actual: 1)）
                if (obj is VmStaticClassValue staticClassValue)
                {
                    if (!VmStaticClassRegistry.TryCanonicalize(staticClassValue.ClassName, methodName, out _, out var qualifiedName))
                    {
                        throw new AttributeError(GetPosition(instruction), methodName, staticClassValue.ClassName);
                    }

                    var finalArgs = args;
                    if (callNamedNames is { Length: > 0 } && callNamedValues is not null)
                    {
                        var namedPairs = new List<(string Name, object? Value)>(callNamedNames.Length);
                        for (int i = 0; i < callNamedNames.Length; i++)
                        {
                            namedPairs.Add((callNamedNames[i], callNamedValues[i]));
                        }

                        if (!VmStaticClassRegistry.TryReorderNamedArguments<object?>(
                                qualifiedName, args, namedPairs, null, out var reordered, out var reorderError))
                        {
                            throw new ArgumentError(GetPosition(instruction), reorderError);
                        }

                        finalArgs = reordered.ToArray();
                    }

                    if (TryInvokeStaticClassMethod(qualifiedName, finalArgs, out var staticCallResult))
                    {
                        Stack.PushObject(staticCallResult);
                        break;
                    }

                    throw new AttributeError(GetPosition(instruction), methodName, staticClassValue.ClassName);
                }

                // 检查是否是 ClassMetadata（静态方法调用或嵌套类访问）
                if (obj is ClassMetadata staticClassMetadata)
                {
                    // 首先检查是否是嵌套类访问
                    // 嵌套类的完整名称格式为 "OuterClass.NestedClass"
                    string nestedClassName = staticClassMetadata.Name + "." + methodName;
                    var nestedClass = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == nestedClassName);

                    // 如果在当前字节码文件中没找到，从全局变量中查找
                    if (nestedClass == null && TryGetGlobalValue(nestedClassName, out var globalNestedClass) &&
                        globalNestedClass is ClassMetadata importedNestedClass)
                    {
                        nestedClass = importedNestedClass;
                    }

                    if (nestedClass != null)
                    {
                        // 这是嵌套类访问
                        // 如果有参数（argCount > 1，因为第一个参数是类本身），说明是调用构造函数，需要创建对象实例
                        if (argCount > 1 || (argCount == 1 && args.Length == 0))
                        {
                            // 创建嵌套类的实例
                            // 首先创建对象
                            var nestedObj = new BytecodeObjectInstance(nestedClassName);
                            Old8Lang.Execution.PropertyInitGuard.Begin(nestedObj);
                            try
                            {
                            // 初始化接口信息（包括父类实现的接口）
                            var allInterfaces = new HashSet<string>();
                            var currentClassForInterfaces = nestedClass;
                            while (currentClassForInterfaces != null)
                            {
                                // 添加当前类实现的接口
                                foreach (var interfaceName in currentClassForInterfaces.InterfaceNames)
                                    allInterfaces.Add(interfaceName);
                                foreach (var interfaceName in currentClassForInterfaces.ImplementsInterfaces)
                                    allInterfaces.Add(interfaceName);

                                // 查找父类
                                if (!string.IsNullOrEmpty(currentClassForInterfaces.BaseClassName))
                                {
                                    currentClassForInterfaces = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == currentClassForInterfaces.BaseClassName);
                                }
                                else
                                {
                                    break;
                                }
                            }
                            nestedObj.Interfaces = allInterfaces.ToList();

                            // 初始化所有字段为默认值
                            var allFields = new List<FieldMetadata>();
                            var currentClass = nestedClass;
                            while (currentClass != null)
                            {
                                allFields.AddRange(currentClass.Fields);
                                if (!string.IsNullOrEmpty(currentClass.BaseClassName))
                                {
                                    currentClass = _bytecodeFile.Classes.FirstOrDefault(c => c.Name == currentClass.BaseClassName);
                                }
                                else
                                {
                                    break;
                                }
                            }

                            foreach (var field in allFields)
                            {
                                if (!nestedObj.Fields.ContainsKey(field.Name))
                                {
                                    object? defaultValue = null;
                                    if (field.DefaultValueIndex >= 0 && field.DefaultValueIndex < _bytecodeFile.ConstantPool.Count)
                                    {
                                        defaultValue = _bytecodeFile.ConstantPool.GetConstant(field.DefaultValueIndex);
                                    }
                                    else if (field.IsDefaultNull)
                                    {
                                        defaultValue = null;
                                    }
                                    nestedObj.Fields[field.Name] = defaultValue;
                                }
                            }

                            // 查找并调用构造函数（init方法，多个重载按实参选择）
                            var initMethod = SelectOverloadedMethod(nestedClass.Methods, "init", args, 1);
                            if (initMethod != null)
                            {
                                // 调用构造函数，传入对象实例和参数
                                var initArgs = new object?[args.Length + 1];
                                initArgs[0] = nestedObj;
                                Array.Copy(args, 0, initArgs, 1, args.Length);
                                CallFunction(initMethod.Function, initArgs);
                            }

                            // 将对象实例压入栈
                            Stack.PushRef(nestedObj);
                            }
                            finally
                            {
                                Old8Lang.Execution.PropertyInitGuard.End(nestedObj);
                            }
                        }
                        else
                        {
                            // 没有参数，只是访问嵌套类，将嵌套类的 ClassMetadata 压入栈
                            Stack.PushRef(nestedClass);
                        }
                        break;
                    }

                    // 不是嵌套类，尝试查找静态方法（同名重载按实参个数/类型选择）。
                    // 经子类名调用继承的静态方法沿 BaseClassName 上溯（子类同名声明遮蔽父类），
                    // 与静态字段、解释器的按名回退保持同一条语义。
                    var staticMethodOwner = FindStaticMethodInHierarchy(staticClassMetadata, methodName, args,
                        callNamedNames?.Length ?? 0, out var staticMethod);

                    if (staticMethodOwner == null || staticMethod == null)
                    {
                        throw new MethodNotFoundError(GetPosition(instruction), methodName, staticClassMetadata.Name);
                    }

                    // 检查方法访问修饰符（按声明该方法的类判定内部访问）
                    if (staticMethod.AccessModifier == AccessModifier.Private)
                    {
                        // 检查是否在类内部调用
                        bool isInternalCall = false;
                        foreach (var callFrame in CallStack)
                        {
                            // 检查当前帧的第一个参数（this）是否是同一个类的实例
                            if (callFrame.Arguments is { Length: > 0 } &&
                                callFrame.Arguments[0] is BytecodeObjectInstance frameObj &&
                                frameObj.ClassName == staticMethodOwner.Name)
                            {
                                isInternalCall = true;
                                break;
                            }

                            // 检查当前帧是否是同一个类的静态方法
                            // 函数名格式为 "ClassName.MethodName"
                            var funcName = callFrame.Function.Name;
                            if (funcName.StartsWith(staticMethodOwner.Name + "."))
                            {
                                isInternalCall = true;
                                break;
                            }
                        }

                        if (!isInternalCall)
                        {
                            throw new AccessViolationError(GetPosition(instruction), methodName,
                                staticMethodOwner.Name, "private");
                        }
                    }

                    // 命名参数按方法形参名重排并补默认值
                    if (callNamedNames is { Length: > 0 } && callNamedValues is not null)
                    {
                        args = ArrangeArgumentsWithNamed(staticMethod.Function, args, callNamedNames, callNamedValues);
                    }

                    // 检查参数类型
                    ValidateParameterTypes(staticMethod.Function, args, instruction);

                    // 静态方法不需要 this 参数，直接传递参数；关联声明类的定义模块全局存储
                    CallFunction(staticMethod.Function, args, null, FindClassModule(staticMethodOwner)?.Globals);
                }
                // 检查是否是 BytecodeObjectInstance
                else if (obj is BytecodeObjectInstance bytecodeObj)
                {
                    // Old8Lang 对象，查找类方法
                    var classMetadata = bytecodeObj.Metadata ??
                        _bytecodeFile.Classes.FirstOrDefault(c => c.Name == bytecodeObj.ClassName);

                    // 如果在当前字节码文件中没找到，从全局变量和已加载模块中查找
                    if (classMetadata == null)
                    {
                        if (TryGetGlobalValue(bytecodeObj.ClassName, out var globalClass) &&
                            globalClass is ClassMetadata importedClass)
                        {
                            classMetadata = importedClass;
                        }
                    }

                    if (classMetadata == null)
                    {
                        foreach (var loadedModuleName in _moduleRegistry.GetLoadedModuleNames())
                        {
                            try
                            {
                                var symbol = _moduleRegistry.GetModuleSymbol(loadedModuleName, bytecodeObj.ClassName);
                                if (symbol is ClassMetadata moduleClass)
                                {
                                    classMetadata = moduleClass;
                                    break;
                                }
                            }
                            catch
                            {
                                // 继续查找
                            }
                        }
                    }

                    if (classMetadata == null)
                    {
                        throw new ClassNotFoundError(GetPosition(instruction), bytecodeObj.ClassName);
                    }

                    var moduleFile = FindClassModule(classMetadata)?.BytecodeFile;
                    var classFile = moduleFile ?? _bytecodeFile;

                    // 在类的方法列表中查找方法（包括父类方法）
                    MethodMetadata? methodMetadata = null;
                    BytecodeFile methodFile = classFile;

                    // 沿着继承链查找方法（同名重载按实参个数/类型选择）
                    foreach (var (candidate, candidateFile) in GetClassHierarchyWithFiles(classMetadata, classFile))
                    {
                        methodMetadata = SelectOverloadedMethod(candidate.Methods, methodName, args, 1,
                            callNamedNames?.Length ?? 0);
                        if (methodMetadata != null)
                        {
                            methodFile = candidateFile;
                            break;
                        }
                    }

                    // 如果在类继承链中没找到，尝试在 Mixin 中查找。
                    // 解析顺序与解释器一致：派生类声明的 mixin 优先于父类的；同一层里
                    // `with A, B` 靠后的 B 优先；mixin 自身成员优先于它的父 mixin。
                    // 类与 mixin 的 Mixins 列表在编译期都已按优先级排好序，
                    // 因此这里按正序深度优先展开即可。
                    if (methodMetadata == null && bytecodeObj.HasMixins)
                    {
                        var orderedMixins = new List<(MixinMetadata Mixin, BytecodeFile File)>();
                        var visitedMixins = new HashSet<string>(StringComparer.Ordinal);

                        void CollectMixins(IReadOnlyList<string>? mixinNames, BytecodeFile ownerFile)
                        {
                            if (mixinNames == null)
                            {
                                return;
                            }

                            for (var i = 0; i < mixinNames.Count; i++)
                            {
                                var name = mixinNames[i];
                                if (!visitedMixins.Add(name))
                                {
                                    continue;
                                }

                                var mixinResolution = ResolveMixinWithFile(name, ownerFile);
                                if (mixinResolution is null)
                                {
                                    continue;
                                }

                                var resolvedMixin = mixinResolution.Value;
                                orderedMixins.Add(resolvedMixin);
                                if (resolvedMixin.Mixin.Mixins.Count > 0)
                                {
                                    CollectMixins(resolvedMixin.Mixin.Mixins, resolvedMixin.File);
                                }
                            }
                        }

                        var mixinOwner = classMetadata;
                        var mixinOwnerFile = classFile;
                        while (mixinOwner != null)
                        {
                            CollectMixins(mixinOwner.Mixins, mixinOwnerFile);
                            var parentResolution = ResolveDirectParent(mixinOwner, mixinOwnerFile);
                            if (parentResolution is null)
                            {
                                break;
                            }

                            mixinOwner = parentResolution.Value.ParentClass;
                            mixinOwnerFile = parentResolution.Value.ParentFile;
                        }

                        for (var mi = 0; mi < orderedMixins.Count && methodMetadata == null; mi++)
                        {
                            var mixinEntry = orderedMixins[mi];
                            var mixinMethods = mixinEntry.Mixin.Methods;
                            for (var methodIndex = 0; methodIndex < mixinMethods.Count; methodIndex++)
                            {
                                if (mixinMethods[methodIndex].Name == methodName)
                                {
                                    methodMetadata = mixinMethods[methodIndex];
                                    methodFile = mixinEntry.File;
                                    break;
                                }
                            }
                        }
                    }

                    if (methodMetadata == null)
                    {
                        // 类方法优先：找不到时回退到用户类扩展方法
                        var classExtension = TryGetVmClassExtensionMethod(bytecodeObj, methodName);
                        if (classExtension != null)
                        {
                            Stack.PushObject(classExtension.ExecuteInVM(bytecodeObj, args));
                            break;
                        }

                        // 若类没有同名方法，但存在保存函数值的字段（如 `this.validator(x)`），
                        // 按字段访问权限校验后直接调用该函数值
                        if (bytecodeObj.TryGetFieldVmValue(methodName, out var fieldVmVal) &&
                            fieldVmVal.ToObject() is { } fieldValue &&
                            fieldValue is FunctionMetadata or Closures.ClosureValue)
                        {
                            ValidateFieldAccess(bytecodeObj.ClassName, methodName, isStatic: false, instruction,
                                objectClass: classMetadata);
                            var fieldCallResult = CallFunctionObject(fieldValue, args);
                            Stack.Push(VmValue.FromObject(fieldCallResult));
                            break;
                        }

                        // 语言层 GetType() 返回类型值（等价 TypeOf）：类实例没有同名的
                        // 字节码方法时，原先会报 METHOD_NOT_FOUND；这里统一成类名类型值。
                        // 类自己声明的方法、扩展方法与可调用字段已在上方优先命中。
                        if (methodName == "GetType" && args.Length == 0 &&
                            callNamedNames is null or { Length: 0 })
                        {
                            Stack.PushObject(new TypeLangValue(bytecodeObj.ClassName));
                            break;
                        }

                        if (callNamedNames is null or { Length: 0 })
                        {
                            InstanceMethods.Core.InstanceMethodInitializer.EnsureInitialized();
                            var builtinMethod = InstanceMethods.Core.InstanceMethodRegistry.Instance
                                .ResolveMethodByArity(
                                    [typeof(Old8Lang.AST.Expression.LangValueType), VMTypeMapper.GetEquivalentLangType(bytecodeObj.GetType())],
                                    methodName, args.Length, includeExtensions: false);
                            if (builtinMethod is not null)
                            {
                                try
                                {
                                    Stack.PushObject(builtinMethod.ExecuteInVM(bytecodeObj, args));
                                    break;
                                }
                                catch (NotSupportedException)
                                {
                                    // 回落到类方法未找到错误
                                }
                            }
                        }

                        // 目标为 object（如按需导入的 Let/Also）的扩展声明也适用于用户类实例。
                        var objectExtension = TryGetVmExtensionMethod(bytecodeObj.GetType(), methodName);
                        if (objectExtension != null)
                        {
                            Stack.PushObject(objectExtension.ExecuteInVM(bytecodeObj, args));
                            break;
                        }

                        throw new MethodNotFoundError(GetPosition(instruction), methodName, bytecodeObj.ClassName);
                    }

                    // 检查方法访问修饰符
                    if (methodMetadata.AccessModifier == AccessModifier.Private)
                    {
                        // 检查是否在类内部调用（通过检查当前调用栈中是否有该类的方法）
                        bool isInternalCall = false;
                        foreach (var callFrame in CallStack)
                        {
                            // 检查当前帧的第一个参数（this）是否是同一个类的实例（兼容快路径 Locals[0]）
                            if ((callFrame.Arguments is { Length: > 0 } &&
                                 callFrame.Arguments[0] is BytecodeObjectInstance frameObj &&
                                 frameObj.ClassName == bytecodeObj.ClassName) ||
                                (callFrame.Arguments == null &&
                                 callFrame.Locals.Length > 0 &&
                                 callFrame.Locals[0].Kind == VmValueKind.Object &&
                                 callFrame.Locals[0].ObjectRef is BytecodeObjectInstance fastFrameObj &&
                                 fastFrameObj.ClassName == bytecodeObj.ClassName))
                            {
                                isInternalCall = true;
                                break;
                            }

                            // 检查当前帧是否是同一个类的静态方法
                            // 函数名格式为 "ClassName.MethodName"
                            var funcName = callFrame.Function.Name;
                            if (funcName.StartsWith(bytecodeObj.ClassName + "."))
                            {
                                isInternalCall = true;
                                break;
                            }
                        }

                        if (!isInternalCall)
                        {
                            throw new AccessViolationError(GetPosition(instruction), methodName, bytecodeObj.ClassName,
                                "private");
                        }
                    }

                    // 回填方法调用内联缓存（仅无命名参数且对象携带 ClassMetadata 时）。
                    // 需按现有解析顺序证明目标唯一：允许同签名覆盖折叠，但真实重载、
                    // 同名跨模块、非公开/默认参数/泛型/异步或参数形态不确定时退回常规分派。
                    if (operands.Length == 2 && bytecodeObj.Metadata != null &&
                        TryGetUniqueMethodCacheTarget(
                            bytecodeObj.Metadata,
                            classFile,
                            methodFile,
                            methodName,
                            methodMetadata,
                            args.Length,
                            argCount,
                            out var cachedDeclaringClass,
                            out var cachedDefiningModule))
                    {
                        var fastKindsReady = methodMetadata.Function.TryGetPositionalFastCallTypeKinds(argCount, out var fastParamKinds);
                        var callMethodCache = instruction.InlineCache as MethodCallInlineCache;
                        if (callMethodCache == null)
                        {
                            callMethodCache = new MethodCallInlineCache();
                            instruction.InlineCache = callMethodCache;
                        }
                        callMethodCache.Record(
                            bytecodeObj.Metadata,
                            methodMetadata,
                            methodFile.ConstantPool,
                            fastKindsReady ? fastParamKinds : null,
                            argCount,
                            _globalsOwnerId,
                            cachedDefiningModule,
                            cachedDeclaringClass);
                    }

                    // 准备方法调用参数：第一个参数是 this（对象本身）
                    object?[] methodArgs;
                    if (callNamedNames is { Length: > 0 } && callNamedValues is not null)
                    {
                        // 命名参数按形参名重排并补默认值；this 占形参首位，一并参与排列
                        var argsWithThis = new object?[args.Length + 1];
                        argsWithThis[0] = bytecodeObj;
                        Array.Copy(args, 0, argsWithThis, 1, args.Length);
                        methodArgs = ArrangeArgumentsWithNamed(
                            methodMetadata.Function, argsWithThis, callNamedNames, callNamedValues);
                    }
                    else
                    {
                        methodArgs = new object?[args.Length + 1];
                        methodArgs[0] = bytecodeObj;
                        Array.Copy(args, 0, methodArgs, 1, args.Length);
                    }

                    // 检查参数类型
                    ValidateParameterTypes(methodMetadata.Function, methodArgs, instruction);

                    // 调用方法（返回值会自动压入栈），关联定义模块全局存储
                    CallFunction(methodMetadata.Function, methodArgs, methodFile.ConstantPool,
                        FindLoadedModuleForFile(methodFile)?.Globals);
                }
                // 锁定变量成员（R02）：原子操作在 Runtime 核心方法内加锁，与解释器语义一致
                else if (obj is LockedVariableLangValue lockedVar)
                {
                    Stack.PushObject(InvokeLockedVariableMember(lockedVar, methodName, args, instruction));
                }
                // 文件模块别名（import "mod" as m）：方法调用按导出符号解析后直接调用
                else if (obj is VmModuleValue moduleValue)
                {
                    if (!moduleValue.TryGetSymbol(methodName, out var moduleMember))
                    {
                        throw new AttributeError(GetPosition(instruction), methodName, moduleValue.Name);
                    }

                    switch (moduleMember)
                    {
                        case ClosureValue moduleClosure:
                            InvokeResolvedFunction(moduleClosure.Function, args,
                                moduleClosure.CapturedVariables, moduleClosure.ConstantPool);
                            break;
                        case FunctionMetadata moduleFunction:
                            InvokeResolvedFunction(moduleFunction, args, null, null);
                            break;
                        default:
                            throw new AttributeError(GetPosition(instruction), methodName, moduleValue.Name);
                    }
                }
                else
                {
                    // 原生 C# 对象或 Old8Lang 类型：先尝试内建实例方法内联缓存
                    object? result;
                    if (callNamedNames == null &&
                        obj is not AST.Expression.ModuleObjects.UnifiedModule &&
                        obj is not AST.Expression.Intermediates.NativeAnyLangValue &&
                        obj is not System.Runtime.CompilerServices.ITuple &&
                        instruction.InlineCache is BuiltinMethodInlineCache builtinCache &&
                        builtinCache.OwnerId == _globalsOwnerId &&
                        builtinCache.ArgCount == args.Length &&
                        ReferenceEquals(builtinCache.ReceiverType, obj.GetType()))
                    {
                        if (builtinCache.InstanceMethod != null)
                        {
                            result = builtinCache.InstanceMethod.ExecuteInVM(obj, args);
                        }
                        else
                        {
                            result = GetReflectedPropertyValue(builtinCache.Property!, obj);
                        }
                    }
                    else
                    {
                        result = InvokeTypeMethod(obj, methodName, args, callNamedNames, callNamedValues,
                            GetPosition(instruction));

                        // 仅当无命名参数、非模块/元组且无 VM 扩展方法覆盖时填充内联缓存
                        if (callNamedNames == null &&
                            obj is not AST.Expression.ModuleObjects.UnifiedModule &&
                            obj is not AST.Expression.Intermediates.NativeAnyLangValue &&
                            obj is not System.Runtime.CompilerServices.ITuple &&
                            !(methodName == "Sqrt" && args.Length == 0 && obj is double or int or long or float or decimal))
                        {
                            var receiverType = obj.GetType();
                            if (TryGetVmExtensionMethod(receiverType, methodName) == null)
                            {
                                // 与 InvokeTypeMethod 的分派顺序一致：注册表优先，CLR 属性兜底，
                                // 否则 Keys/Values 会把宿主集合属性缓存进内联缓存。
                                var resolvedMethod = ResolveVmInstanceMethod(
                                    InstanceMethods.Core.InstanceMethodRegistry.Instance,
                                    receiverType, methodName, args.Length);
                                if (resolvedMethod != null)
                                {
                                    instruction.InlineCache = new BuiltinMethodInlineCache(
                                        receiverType, args.Length, resolvedMethod, null, _globalsOwnerId);
                                }
                                else
                                {
                                    var prop = args.Length == 0 ? receiverType.GetProperty(methodName) : null;
                                    if (prop is { CanRead: true })
                                    {
                                        instruction.InlineCache = new BuiltinMethodInlineCache(
                                            receiverType, args.Length, null, prop, _globalsOwnerId);
                                    }
                                }
                            }
                        }
                    }

                    // 必须无条件压入：调用方按"一次调用在栈上留下一个值"的约定消费。
                    // 无返回值的方法本身就以 VoidLangValue 表示"没有值"，直接压它即可
                    // （与解释器语义一致：void 不是 null）；漏压则会把无返回值的方法调用当作值使用时读到空栈。
                    Stack.PushObject(result);
                }
            }
                break;

            case OpCode.LoadSuper:
            {
                // 加载当前实例（this）作为 super 上下文
                // this 是方法的第一个参数
                var currentFrame = CallStack.Peek();

                // 优先从 Arguments 中获取 this（第一个参数）
                if (currentFrame.Arguments is { Length: > 0 })
                {
                    var thisInstance = currentFrame.Arguments[0];
                    if (thisInstance == null)
                    {
                        throw new StateError(GetPosition(instruction), "super 只能在实例方法中使用");
                    }

                    Stack.PushObject(thisInstance);
                }
                // 如果 Arguments 为空，尝试从 Locals 获取
                else if (currentFrame.Locals.Length > 0)
                {
                    var thisVal = currentFrame.Locals[0];
                    var resolved = thisVal.Kind == VmValueKind.UpValue ? thisVal.AsUpValue.Value : thisVal;
                    if (resolved.IsNull)
                    {
                        throw new StateError(GetPosition(instruction), "super 只能在实例方法中使用");
                    }

                    Stack.Push(resolved);
                }
                else
                {
                    throw new StateError(GetPosition(instruction), "super 只能在实例方法中使用");
                }
            }
                break;

            case OpCode.LoadThis:
            {
                // 加载当前实例（this）
                // 普通方法是第一个参数；lambda 的 Arguments[0] 是它的第一个形参，
                // 因此闭包内必须先查捕获环境里的 this。
                var currentFrame = CallStack.Peek();

                if (currentFrame.ClosureEnvironment is { } closureEnvironment &&
                    closureEnvironment.TryGetVmValue("this", out var capturedThis) &&
                    !capturedThis.IsNull)
                {
                    Stack.Push(capturedThis);
                }
                // 优先从 Arguments 中获取 this（第一个参数）
                else if (currentFrame.Arguments is { Length: > 0 })
                {
                    var thisInstance = currentFrame.Arguments[0];
                    if (thisInstance == null)
                    {
                        throw new StateError(GetPosition(instruction), "this 只能在实例方法中使用");
                    }

                    Stack.PushObject(thisInstance);
                }
                // 如果 Arguments 为空，尝试从 Locals 获取
                else if (currentFrame.Locals.Length > 0)
                {
                    var thisVal = currentFrame.Locals[0];
                    var resolved = thisVal.Kind == VmValueKind.UpValue ? thisVal.AsUpValue.Value : thisVal;
                    if (resolved.IsNull)
                    {
                        throw new StateError(GetPosition(instruction), "this 只能在实例方法中使用");
                    }

                    Stack.Push(resolved);
                }
                else
                {
                    throw new StateError(GetPosition(instruction), "this 只能在实例方法中使用");
                }
            }
                break;

            case OpCode.CallSuperMethod:
            {
                // 操作数: argCount (int), methodName (string)
                var operands = (object[])instruction.Operand!;
                int argCount = (int)operands[0];
                string methodName = (string)operands[1];
                // 命名实参的名字跟在位置参数之后（与 CallMethod 的操作数布局一致）。
                string[]? callNamedNames = operands.Length > 2 ? operands[2] as string[] : null;

                // 从栈中弹出参数（逆序）
                var args = new object?[argCount - 1]; // -1 因为第一个参数是 this
                for (int i = args.Length - 1; i >= 0; i--)
                {
                    args[i] = Stack.PopObject();
                }

                // 弹出 this 实例
                var thisInstance = Stack.PopObject();
                if (thisInstance == null)
                {
                    throw new NullReferenceError(GetPosition(instruction), methodName);
                }

                // 检查是否是 BytecodeObjectInstance
                if (thisInstance is BytecodeObjectInstance bytecodeObj)
                {
                    // 命名实参的值紧跟在位置实参之后；分开后按父类形参名重排。
                    var positionalArgs = args;
                    object?[]? callNamedValues = null;
                    if (callNamedNames is { Length: > 0 } && callNamedNames.Length <= positionalArgs.Length)
                    {
                        callNamedValues = positionalArgs[^callNamedNames.Length..];
                        positionalArgs = positionalArgs[..^callNamedNames.Length];
                    }

                    // super 的分派起点必须是「定义当前方法的类」，而不是运行时对象类。
                    // 运行时类恒为最派生类：若每层 super 都从它找父类，会反复落到同一父类
                    // （C -> B -> B -> ...），最终栈溢出。
                    var (currentClass, classFile) =
                        ResolveSuperDeclaringClass(bytecodeObj, frame, GetPosition(instruction));

                    // 查找父类
                    if (string.IsNullOrEmpty(currentClass.BaseClassName))
                    {
                        // 与解释器/IL 一致：没有父类的类里用 super 报 INVALID_OPERATION_ERROR，
                        // 消息带语言层类名（super 的解析起点，而不是最派生实例类）。
                        throw new InvalidOperationError(GetPosition(instruction), $"类 '{currentClass.Name}' 没有父类");
                    }

                    EnsureVmBusinessRegistration(currentClass);
                    if (BusinessErrorRuntime.TryGetInfo(currentClass, out var currentBusinessInfo) &&
                        currentBusinessInfo.Parent is not { HasExplicitInit: true } &&
                        (methodName == "init" || methodName == currentClass.BaseClassName))
                    {
                        var superPosition = GetPosition(instruction);
                        BusinessErrorRuntime.InitializeBusinessBaseFromArgs(
                            bytecodeObj, positionalArgs, callNamedNames, callNamedValues,
                            superPosition.Line, superPosition.Column, superPosition.FileName);
                        Stack.PushRef(VoidLangValue.Instance);
                        break;
                    }

                    var parentResolution = ResolveDirectParent(currentClass, classFile);
                    if (parentResolution == null)
                    {
                        throw new ClassNotFoundError(GetPosition(instruction), currentClass.BaseClassName);
                    }

                    var (parentClass, parentFile) = parentResolution.Value;

                    // super.父类名(...) 与 super.init(...) 在解释器里都映射到父类构造：
                    // 先查 init，只有该名字完全缺席时才退回「与父类同名」的旧式构造方法。
                    var lookupNames = methodName == "init" || methodName == parentClass.Name
                        ? new[] { "init", parentClass.Name }
                        : new[] { methodName };

                    MethodMetadata? methodMetadata = null;
                    BytecodeFile? methodFile = null;
                    foreach (var lookupName in lookupNames)
                    {
                        // 从父类开始沿继承链查找：中间层未覆盖时继续上溯到祖先实现，
                        // 每层按声明类自己的文件解析父类，目标方法保留其所属文件供常量/函数解析。
                        var visited = new HashSet<ClassMetadata>();
                        var searchClass = (ClassMetadata?)parentClass;
                        var searchFile = parentFile;
                        while (searchClass != null && visited.Add(searchClass))
                        {
                            methodMetadata = SelectOverloadedMethod(searchClass.Methods, lookupName, positionalArgs, 1,
                                callNamedNames?.Length ?? 0);
                            if (methodMetadata != null)
                            {
                                methodFile = searchFile;
                                break;
                            }

                            if (string.IsNullOrEmpty(searchClass.BaseClassName))
                            {
                                break;
                            }

                            var nextParent = ResolveDirectParent(searchClass, searchFile);
                            if (nextParent == null)
                            {
                                break;
                            }

                            searchClass = nextParent.Value.ParentClass;
                            searchFile = nextParent.Value.ParentFile;
                        }

                        if (methodMetadata != null)
                        {
                            break;
                        }
                    }

                    if (methodMetadata == null)
                    {
                        throw new MethodNotFoundError(GetPosition(instruction), methodName, parentClass.Name);
                    }

                    // 准备方法调用参数：第一个参数是 this
                    object?[] methodArgs;
                    if (callNamedNames is { Length: > 0 } && callNamedValues is not null)
                    {
                        // 命名实参按父类形参重排并补默认值；this 占形参首位，一并参与排列。
                        // 重复/未知/与位置实参冲突/缺失都由 ArrangeArgumentsWithNamed 报 ARGUMENT_ERROR。
                        var argsWithThis = new object?[positionalArgs.Length + 1];
                        argsWithThis[0] = bytecodeObj;
                        Array.Copy(positionalArgs, 0, argsWithThis, 1, positionalArgs.Length);
                        methodArgs = ArrangeArgumentsWithNamed(
                            methodMetadata.Function, argsWithThis, callNamedNames, callNamedValues);
                        ValidateParameterTypes(methodMetadata.Function, methodArgs, instruction);
                    }
                    else
                    {
                        // 目标方法存在但实参元数不匹配：与解释器同文抛 ARGUMENT_ERROR
                        // （原先由 NormalizeArguments 抛措辞不同、计数含隐式 this 的错误）。
                        ValidateSuperArguments(methodMetadata, positionalArgs, GetPosition(instruction));
                        methodArgs = new object?[positionalArgs.Length + 1];
                        methodArgs[0] = bytecodeObj;
                        Array.Copy(positionalArgs, 0, methodArgs, 1, positionalArgs.Length);
                    }

                    // 调用父类方法（常量与函数按目标方法所属文件解析），并关联定义模块全局存储
                    CallFunction(methodMetadata.Function, methodArgs, methodFile?.ConstantPool,
                        FindLoadedModuleForFile(methodFile)?.Globals);
                }
                else
                {
                    // 原生 C# 对象，使用反射调用父类方法
                    var objType = thisInstance.GetType();
                    var method = objType.GetMethod(methodName);

                    if (method == null)
                    {
                        throw new MethodNotFoundError(GetPosition(instruction), methodName,
                            objType.BaseType?.Name ?? "unknown");
                    }

                    var result = method.Invoke(thisInstance, args);

                    // 如果方法有返回值，压入栈
                    if (method.ReturnType != typeof(void))
                    {
                        Stack.PushObject(result);
                    }
                }
            }
                break;

        }
    }

    /// <summary>
    /// 登记语言 throw 的抛出点。内联 catch、跨帧慢路径与任务收尾都按载荷读取该位置；
    /// null 与基础类型也必须登记，否则 WhenAll 子项记录拿不到 throw 行号。
    /// </summary>
    private void NoteThrowPosition(VmValue exceptionValue, Instruction instruction)
    {
        var payload = exceptionValue.Kind == VmValueKind.Object
            ? exceptionValue.ObjectRef
            : exceptionValue.ToObject();
        LangErrorBridge.NoteVmThrowPosition(payload, GetPosition(instruction));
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

        var cache = instruction.InlineCache as FieldAccessInlineCache;
        if (cache == null)
        {
            cache = new FieldAccessInlineCache();
            instruction.InlineCache = cache;
        }

        cache.Record(classMetadata, access, typeName, isStatic, slotIndex, _globalsOwnerId);
    }

    /// <summary>
    /// <see cref="OpCode.ThrowError"/> 的错误类别：<c>type</c> / <c>argument</c> / 其它（无效操作）。
    /// </summary>
    private static Old8Exception CreateStructuredError(string category, string message, SourcePosition position)
    {
        return category switch
        {
            "type" => new TypeError(position, message),
            "argument" => new ArgumentError(position, message),
            _ => new InvalidOperationError(position, message)
        };
    }

    /// <summary>
    /// 解析 super 的声明类：沿实例的类层级找到「当前正在执行帧所属的类」，
    /// 即定义该方法的类，而不是运行时最派生类。
    /// </summary>
    private (ClassMetadata CurrentClass, BytecodeFile ClassFile) ResolveSuperDeclaringClass(
        BytecodeObjectInstance bytecodeObj,
        CallFrame frame,
        SourcePosition position)
    {
        var runtimeClass = bytecodeObj.Metadata
                           ?? FindClassMetadataAcrossFiles(bytecodeObj.ClassName)
                           ?? throw new ClassNotFoundError(position, bytecodeObj.ClassName);
        var classFile = ResolveClassFile(runtimeClass);

        ClassMetadata? currentClass = null;
        BytecodeFile? currentFile = null;
        foreach (var (candidate, candidateFile) in GetClassHierarchyWithFiles(runtimeClass, classFile))
        {
            if (candidate.Methods.Any(m => ReferenceEquals(m.Function, frame.Function)))
            {
                currentClass = candidate;
                currentFile = candidateFile;
                break;
            }
        }

        return (currentClass ?? runtimeClass, currentFile ?? classFile);
    }

    /// <summary>
    /// <c>super</c> 调用的实参元数校验：措辞与解释器的 ARGUMENT_ERROR 保持一致。
    /// </summary>
    /// <remarks>
    /// 通用的 <c>NormalizeArguments</c> 用带类前缀的完整函数名，且把隐式 this 计入实际实参数，
    /// 与解释器对不上；<c>super</c> 在确定目标重载后按语言层用户实参个数单独校验。
    /// </remarks>
    private static void ValidateSuperArguments(MethodMetadata method, object?[] arguments, SourcePosition position)
    {
        var function = method.Function;
        const int thisOffset = 1; // CallSuperMethod 只用于实例方法
        var userParameterCount = Math.Max(0, function.Parameters.Count - thisOffset);

        if (function.ParamsParameterIndex >= 0)
        {
            // params 形参把多余实参打包，只要求普通形参够数。
            var regularCount = Math.Max(0, function.ParamsParameterIndex - thisOffset);
            if (arguments.Length < regularCount)
            {
                throw new ArgumentError(position,
                    $"函数 '{method.Name}' 至少需要 {regularCount} 个参数，但实际提供了 {arguments.Length} 个参数");
            }

            return;
        }

        if (arguments.Length > userParameterCount)
        {
            throw new ArgumentError(position,
                $"函数 '{method.Name}' 期望最多 {userParameterCount} 个参数，但实际提供了 {arguments.Length} 个参数");
        }

        for (var i = arguments.Length; i < userParameterCount; i++)
        {
            var parameterIndex = i + thisOffset;
            var hasDefault = parameterIndex < function.DefaultValues.Count &&
                             function.DefaultValues[parameterIndex] != null;
            if (hasDefault)
            {
                continue;
            }

            var parameterName = parameterIndex < function.Parameters.Count
                ? function.Parameters[parameterIndex]
                : $"参数{i}";
            throw new ArgumentError(position,
                $"函数 '{method.Name}' 的参数 '{parameterName}' 缺少实参且没有默认值");
        }
    }
}
