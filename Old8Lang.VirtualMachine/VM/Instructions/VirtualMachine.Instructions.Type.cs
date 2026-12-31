using Old8Lang.TypeSystem;
using Old8Lang.Execution;
using System.Collections;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;
using System.Globalization;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    private static bool IsExactPrimitive(string typeName, VmValueKind kind) => kind switch
    {
        VmValueKind.Int => typeName == "int",
        VmValueKind.Double => typeName == "double",
        VmValueKind.Bool => typeName == "bool",
        VmValueKind.Char => typeName == "char",
        _ => false
    };

    /// <summary>
    /// 执行类型操作指令
    /// </summary>
    private void ExecuteTypeOperation(Instruction instruction, CallFrame? frame = null)
    {
        var definingFile = ResolveFrameBytecodeFile(frame);
        switch (instruction.OpCode)
        {
            case OpCode.Cast:
            {
                var targetTypeName = (string)instruction.Operand!;
                var vmValue = Stack.Pop();

                // 1. 如果类型完全匹配（包括泛型检查），直接返回原值
                if (CheckTypeMatchInContext(targetTypeName, vmValue, instruction.SourceFile, definingFile))
                {
                    Stack.Push(vmValue);
                    break;
                }

                var value = vmValue.ToObject();
                try
                {
                    // 语言值（EnumLangValue / IntLangValue 等）先取出底层原生值，
                    // 否则 Convert.ToInt32(EnumLangValue) 会因不实现 IConvertible 抛 CastError。
                    var rawValue = value switch
                    {
                        EnumLangValue enumValue => enumValue.Value,
                        IntLangValue intValue => intValue.Value,
                        DoubleLangValue doubleValue => doubleValue.Value,
                        BoolLangValue boolValue => boolValue.Value,
                        CharLangValue charValue => charValue.Value,
                        StringLangValue stringValue => stringValue.Value,
                        _ => value
                    };

                    // 执行类型转换
                    object? convertedValue = targetTypeName.ToLowerInvariant() switch
                    {
                        "int" => value == null
                            ? throw new InvalidCastException("Cannot cast null to int")
                            // 解释器/IL 的 double as int 截断取整；Convert.ToInt32 会四舍五入。
                            : rawValue is double doubleValue
                                ? (int)doubleValue
                                : Convert.ToInt32(rawValue),
                        "double" => value == null
                            ? throw new InvalidCastException("Cannot cast null to double")
                            : Convert.ToDouble(rawValue, CultureInfo.InvariantCulture),
                        // 枚举值 as string 取成员名（Green），与解释器一致；
                        // ToStr()/显示仍走数值（见 EnumLangValue.TypeToString）。
                        "string" => value is EnumLangValue enumStringValue
                            ? enumStringValue.MemberName
                            : rawValue?.ToString() ?? "",
                        "bool" => Convert.ToBoolean(rawValue),
                        "char" => Convert.ToChar(rawValue),
                        "list" => ConvertToList(value),
                        "array" => ConvertToArray(value),
                        "dict" => ConvertToDict(value),
                        _ when value is IDictionary or DictionaryLangValue &&
                               TryResolveClassByName(targetTypeName, frame, out var targetClass) =>
                            ConvertDictionaryToObject(
                                value is DictionaryLangValue dictionary ? UnwrapDictionary(dictionary) : (IDictionary)value,
                                targetClass, instruction),
                        // 目标是已定义的用户类型（类/接口/Mixin/枚举）却没匹配上：
                        // as 是安全转换，转换失败返回 null（与解释器的 TypeError→null 一致），
                        // 不能把原值当作转换结果返回。
                        _ => IsKnownVmTypeName(targetTypeName) ? null : value
                    };
                    Stack.PushObject(convertedValue);
                }
                catch (Old8Exception)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    throw new CastError(GetPosition(instruction), DescribeValueType(value), targetTypeName,
                        ex is Old8Exception error ? error.OriginalMessage : ex.Message);
                }
            }
                break;

            case OpCode.IsType:
            {
                var targetTypeName = (string)instruction.Operand!;
                var value = Stack.Pop();
                Stack.PushBool(CheckTypeMatchInContext(targetTypeName, value, instruction.SourceFile, definingFile));
            }
                break;

            case OpCode.AssertType:
            {
                // 操作数: [期望类型名, 变量名]
                // 匹配时原值留在栈上供后续 Store 消费；不匹配时先弹出该值再抛结构化 TypeError，
                // 避免 catch 后残留值顶替调用方的操作数（与解释器/IL 的 TYPE_ERROR 对齐）。
                var operands = (object[])instruction.Operand!;
                var targetTypeName = (string)operands[0];
                var variableName = (string)operands[1];
                var value = Stack.Peek();
                // 基础类型精确匹配是带注解局部变量写入的热路径：别名校验与函数签名都不适用，
                // 不必为诊断文本装箱和取位置。
                if (IsExactPrimitive(targetTypeName, value.Kind))
                {
                    break;
                }

                // 简单类型名（用户类/基础引用类型）的常见赋值走零分配快速路径：
                // null 值与同类型实例不进入通用类型匹配（避免每次遍历模块表与临时分配）。
                if (IsSimpleTypeName(targetTypeName))
                {
                    if (value.Kind == VmValueKind.Null && SimpleTypeAcceptsNull(targetTypeName))
                    {
                        break;
                    }

                    if (!NeedsVisibleClassResolution(targetTypeName) &&
                        value.Kind == VmValueKind.Object &&
                        value.AsObject is BytecodeObjectInstance fastObj &&
                        fastObj.Metadata is not { IsBusinessExceptionClass: true } &&
                        fastObj.Layout is { } fastObjLayout &&
                        fastObjLayout.IsAssignableTo(targetTypeName))
                    {
                        break;
                    }
                }

                if (CheckTypeMatchInContext(targetTypeName, value, instruction.SourceFile, definingFile))
                {
                    try
                    {
                        var coercedValue = CoerceDoubleVmValue(targetTypeName, value);
                        TypeAliasRuntime.ValidateValueAt(targetTypeName,
                            StructuralPatternRuntime.ToLangValue(coercedValue.ToObject()),
                            GetPosition(instruction), $"变量 '{variableName}'");
                        if (coercedValue.Kind == VmValueKind.Object)
                        {
                            NativeNullableListTypeStore.RegisterValidated(coercedValue.ObjectRef, targetTypeName);
                            Old8Lang.Execution.NativeListElementAnnotationStore.RegisterValidated(
                                coercedValue.ObjectRef, targetTypeName);
                        }
                        if (TryAttachFunctionSignature(coercedValue, targetTypeName, out var annotatedValue))
                            coercedValue = annotatedValue;
                        if (coercedValue.Kind != value.Kind || coercedValue.ObjectRef != value.ObjectRef)
                        {
                            Stack.PopDiscard();
                            Stack.Push(coercedValue);
                        }

                        break;
                    }
                    catch (Old8Exception)
                    {
                        Stack.PopDiscard();
                        throw;
                    }
                }

                Stack.PopDiscard();
                var actualType = GetValueTypeName(value);
                throw new TypeError(
                    GetPosition(instruction),
                    $"变量 '{variableName}' 类型不匹配: 期望 {targetTypeName}，但得到 {actualType}");
            }

            case OpCode.TypeOf:
            {
                var vmValue = Stack.Pop();
                string typeName = vmValue.Kind switch
                {
                    VmValueKind.Null => "null",
                    VmValueKind.Int => "int",
                    VmValueKind.Double => "double",
                    VmValueKind.Bool => "bool",
                    VmValueKind.Char => "char",
                    _ => vmValue.ToObject() switch
                    {
                        null => "null",
                        string => "string",
                        Array => "array",
                        IList => "list",
                        IDictionary => "dict",
                        var obj => DescribeValueType(obj)
                    }
                };

                Stack.PushRef(typeName);
            }
                break;

            case OpCode.DefineEnum:
            {
                // 操作数格式: [enumNameIndex, memberCount, memberDataIndex]
                var operands = (object[])instruction.Operand!;
                var enumNameIndex = Convert.ToInt32(operands[0]);
                var memberCount = Convert.ToInt32(operands[1]);
                var memberDataIndex = Convert.ToInt32(operands[2]);

                // 从常量池获取枚举名称
                var enumName = (string)_bytecodeFile.ConstantPool.GetConstant(enumNameIndex);

                // 从常量池获取成员数据
                var memberData = (object[])_bytecodeFile.ConstantPool.GetConstant(memberDataIndex);

                // 构建成员字典
                var members = new Dictionary<string, int>();
                for (int i = 0; i < memberCount; i++)
                {
                    var memberName = (string)memberData[i * 2];
                    var memberValue = Convert.ToInt32(memberData[i * 2 + 1]);
                    members[memberName] = memberValue;
                }

                // 创建枚举模板
                var enumTemplate = new EnumTemplate(
                    enumName,
                    members);

                // 将枚举模板存储到全局变量
                SetGlobalValue(enumName, enumTemplate);
            }
                break;

            case OpCode.DefineInterface:
            case OpCode.DefineMixin:
            case OpCode.ApplyMixin:
            case OpCode.CheckInterface:
                break;
        }
    }
}
