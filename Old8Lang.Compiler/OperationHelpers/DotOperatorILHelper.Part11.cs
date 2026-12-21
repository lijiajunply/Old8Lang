using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.ExceptionServices;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Runtime;
using System.Collections;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Specialization;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.LangParser;

using Old8Lang.AST.Visitor;

namespace Old8Lang.AST.Expression.OperationHelpers;

static partial class DotOperatorILHelper
{
    public static int GetValueTupleLength(Type type)
    {
        if (type.FullName?.StartsWith("System.ValueTuple") != true) return 0;
        var fields = type.GetFields();
        int count = fields.Length;
        // 如果最后一个字段是 Rest (ITuple)，则递归计算
        if (count == 8 && fields[7].Name == "Rest")
        {
            return 7 + GetValueTupleLength(fields[7].FieldType);
        }

        return count;
    }

    public static Type GenerateValueTupleItemAccess(ILGenerator ilGenerator, Type tupleType, int index)
    {
        // 索引越界检查应该在编译期还是运行期？这里假设调用者已经验证或由运行时异常处理
        // ValueTuple 的字段是 Item1, Item2...
        if (index < 7)
        {
            var field = tupleType.GetField($"Item{index + 1}");
            if (field == null)
            {
                // 可能是短元组，索引越界
                throw new InvalidOperationException($"无法访问 ValueTuple 的索引 {index}: 字段 Item{index + 1} 不存在");
            }

            ilGenerator.Emit(OpCodes.Ldfld, field);
            return field.FieldType;
        }

        var restField = tupleType.GetField("Rest");
        if (restField == null)
        {
            throw new InvalidOperationException($"无法访问 ValueTuple 的索引 {index}: Rest 字段不存在");
        }

        ilGenerator.Emit(OpCodes.Ldfld, restField);
        return GenerateValueTupleItemAccess(ilGenerator, restField.FieldType, index - 7);
    }

} 
