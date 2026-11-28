using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Bytecode.Core;
using Old8Lang.Bytecode.Metadata;
using Old8Lang.Error;

// ReSharper disable once CheckNamespace
namespace Old8Lang.Bytecode.VM;

public partial class VirtualMachine
{
    /// <summary>
    /// 执行逻辑运算指令
    /// </summary>
    private void ExecuteLogicalOperation(Instruction instruction, CallFrame frame)
    {
        switch (instruction.OpCode)
        {
            case OpCode.And:
            {
                var b = Stack.Pop();
                var a = Stack.Pop();
                // 检查操作数是否为布尔类型
                ValidateLogicalOperand(a, "&&", instruction);
                ValidateLogicalOperand(b, "&&", instruction);
                Stack.PushBool(ToBool(a) && ToBool(b));
            }
                break;

            case OpCode.Or:
            {
                var b = Stack.Pop();
                var a = Stack.Pop();
                // 检查操作数是否为布尔类型
                ValidateLogicalOperand(a, "||", instruction);
                ValidateLogicalOperand(b, "||", instruction);
                Stack.PushBool(ToBool(a) || ToBool(b));
            }
                break;

            case OpCode.Not:
            {
                var a = Stack.Pop();
                if (a.Kind == VmValueKind.Object)
                {
                    if (a.ObjectRef is BytecodeObjectInstance objA)
                    {
                        if (TryCallUnaryOperatorMethod(objA, "_not", out var notResult))
                        {
                            if (notResult is bool b)
                            {
                                Stack.PushBool(b);
                                break;
                            }

                            if (notResult is BoolLangValue bv)
                            {
                                Stack.PushBool(bv.Value);
                                break;
                            }

                            throw new TypeError(GetPosition(instruction), "Bool", DescribeValueType(notResult),
                                $"运算符重载方法 '_not' 必须返回 bool 类型，但实际返回了 '{DescribeValueType(notResult)}'");
                        }

                        throw new InvalidOperationError(GetPosition(instruction),
                            $"类型 '{objA.ClassName}' 不支持逻辑非操作（未定义 _not 方法）");
                    }

                    if (a.ObjectRef is AnyLangValue anyA)
                    {
                        Stack.PushBool(anyA.LogicalNot().Value);
                        break;
                    }
                }

                // 检查操作数是否为布尔类型
                ValidateLogicalOperand(a, "!", instruction);
                Stack.PushBool(!ToBool(a));
            }
                break;
        }
    }
}
