using System.Collections;
using Old8Lang.Syntax;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Generators;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.Linq;
using Old8Lang.AST.Expression.StaticValues;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Compiler.Specialization;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Runtime;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;
using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Visitor;

/// <summary>Partial implementation split from CompilerVisitor.ExpressionsAndValues.Part6.</summary>
partial class CompilerVisitor
{

    private Type EmitOperationOutputType(Operation operation)
    {
        var right = operation.Opera is LangTokenType.Dot or LangTokenType.QuestionDot
            ? CallSyntaxAdapter.Normalize(operation.Right)
            : operation.Right;

        if (operation.Opera == LangTokenType.Dot && StandardLibraryILHelper.TryResolve(operation.Left, right, local, out var library, out var libraryCall))
        {
            // 模块桥接的参数错误要指向调用处（接收者表达式），而不是被调原生方法的 0:0。
            var callPosition = operation.Left is { Position.Line: > 0 } receiverPosition
                ? receiverPosition.Position
                : operation.Position;
            if (callPosition.Line > 0)
                libraryCall = new Instance(libraryCall.Id, libraryCall.Ids, libraryCall.NamedArgs,
                    callPosition);
            return StandardLibraryILHelper.EmitCall(library, libraryCall, ilGenerator, local);
        }

        if (operation.Opera == LangTokenType.Dot &&
            StandardLibraryILHelper.TryResolveStaticMember(operation.Left, right, local, out var nativeClass, out var staticMember))
            return StandardLibraryILHelper.EmitStaticMember(nativeClass, staticMember, ilGenerator);

        // 模块链 / 模块别名链 / 选择性导入的原生类静态成员与静态方法：
        // Vector.Vector2.Zero、V.VectorN.Unit(3, 1)、VectorN.Zero(3)
        if (operation.Opera == LangTokenType.Dot &&
            StandardLibraryILHelper.TryResolveNativeClass(operation.Left, local, out var nativeType))
        {
            switch (right)
            {
                case LangId nativeMember:
                    return StandardLibraryILHelper.EmitNativeStaticMember(nativeType, nativeMember.IdName, ilGenerator);
                case Instance nativeCall:
                    return StandardLibraryILHelper.EmitNativeStaticMethod(nativeType, nativeCall, ilGenerator, local);
            }
        }

        if (TryEmitErrorStaticCall(operation, right, out var errorStaticType))
            return errorStaticType;

        var leftType = operation.Left?.Accept(new TypeInferenceVisitor(local));
        // 点成员的右侧是成员名或调用式，不是独立表达式；不要单独推断调用式，
        // 否则带命名实参的 `Take(count: 2)` 会被当成裸全局函数调用而报缺 source。
        var rightType = operation.Opera is LangTokenType.Dot or LangTokenType.QuestionDot &&
                        right is LangId or Instance
            ? null
            : right?.Accept(new TypeInferenceVisitor(local));

        // 如果leftType是TypeBuilder，需要查找对应的已完成的类型
        if (leftType is TypeBuilder typeBuilder && typeBuilder != local.InClassEnv && !typeBuilder.IsCreated())
        {
            // 尝试从local.ClassVar中查找对应的已完成类型
            var typeName = typeBuilder.Name;
            leftType = local.ClassVar.TryGetValue(typeName, out var completedType)
                ? completedType
                : typeof(object); // 如果找不到对应的类型，说明类还在编译中，返回object
        }

        // 如果rightType是TypeBuilder，需要查找对应的已完成的类型
        if (rightType is TypeBuilder rightTypeBuilder && !rightTypeBuilder.IsCreated())
        {
            // 尝试从local.ClassVar中查找对应的已完成类型
            var typeName = rightTypeBuilder.Name;
            rightType = local.ClassVar.TryGetValue(typeName, out var completedType)
                ? completedType
                : typeof(object); // 如果找不到对应的类型，说明类还在编译中，返回object
        }

        // 无正常出口操作数：求值即抛出，运算不产生正常结果。
        if (operation.Left is not null && NoNormalExitType.Is(leftType))
        {
            operation.Left.Accept(new CompilerVisitor(ilGenerator, local));
            return NoNormalExitType.Value;
        }

        if (NoNormalExitType.Is(rightType) && operation.Opera != LangTokenType.NullishCoalescing)
        {
            if (operation.Left is null)
            {
                // 单目运算：右操作数求值即抛出
                operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                return NoNormalExitType.Value;
            }

            if (operation.Opera is LangTokenType.And or LangTokenType.Or)
            {
                // 短路运算：左值决定结果时正常退出，只有求值右操作数的路径抛出。
                return EmitShortCircuitWithThrowingRight(operation);
            }

            // 其余二元运算从左到右求值：先求值并暂存左侧（保留副作用），右侧必然抛出。
            operation.Left.Accept(new CompilerVisitor(ilGenerator, local));
            if (leftType is null)
            {
                ilGenerator.Emit(OpCodes.Pop);
            }
            else
            {
                var leftLocal = ilGenerator.DeclareLocal(leftType);
                ilGenerator.Emit(OpCodes.Stloc, leftLocal);
            }

            operation.Right!.Accept(new CompilerVisitor(ilGenerator, local));
            return NoNormalExitType.Value;
        }

        if (operation.Left is null)
        {
            // 处理单目运算符
            switch (operation.Opera)
            {
                case LangTokenType.Exclamation:
                    if (rightType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(rightType))
                    {
                        operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                        ilGenerator.Emit(OpCodes.Callvirt,
                            typeof(Old8Lang.Runtime.LangObject).GetMethod(nameof(Old8Lang.Runtime.LangObject._not))!);
                        return typeof(bool);
                    }

                    if (rightType == typeof(object))
                    {
                        operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(Old8Lang.Runtime.LangObject).GetMethod(nameof(Old8Lang.Runtime.LangObject.DynamicLogicalNot))!);
                        return typeof(bool);
                    }

                    // 其余布尔表达式取反
                    ConditionIlHelper.EmitBoolOperand(operation.Right, ilGenerator, local);
                    ilGenerator.Emit(OpCodes.Ldc_I4_1); // 加载常量 1
                    ilGenerator.Emit(OpCodes.Xor); // 进行异或运算
                    return typeof(bool);
                case LangTokenType.Minus:
                    if (rightType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(rightType))
                    {
                        operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                        ilGenerator.Emit(OpCodes.Callvirt,
                            typeof(Old8Lang.Runtime.LangObject).GetMethod(nameof(Old8Lang.Runtime.LangObject._neg))!);
                        var negReturnType = TypeInferenceVisitor.ResolveOperatorReturnType(rightType, "_neg", local);
                        if (negReturnType != typeof(object))
                        {
                            ilGenerator.Emit(negReturnType.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, negReturnType);
                        }
                        return negReturnType;
                    }

                    if (rightType == typeof(object))
                    {
                        operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                        ilGenerator.Emit(OpCodes.Call,
                            typeof(IlDynamicArithmetic).GetMethod(nameof(IlDynamicArithmetic.Negate), [typeof(object)])!);
                        return typeof(object);
                    }

                    operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                    ilGenerator.Emit(OpCodes.Neg);
                    return rightType ?? throw new InvalidOperationError(operation, "右操作数不能为空");

                case LangTokenType.NullIdentityCheck:
                    return NullIdentityCheckILHelper.GenerateNullIdentityCheck(operation.Right, ilGenerator, local, rightType);
                default:
                    throw new InvalidOperationError(operation, $"不支持的一元运算符: {operation.Opera}");
            }
        }

        switch (operation.Opera)
        {
            case LangTokenType.Plus:
                if (leftType is not null && typeof(Old8Lang.Runtime.LangObject).IsAssignableFrom(leftType))
                {
                    return NumericBinaryOpHelper.GenerateAddition(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
                }

                if (leftType == typeof(string) || rightType == typeof(string))
                {
                    // 处理字符串连接：先按语言的显示规则把操作数转成字符串，再拼接。
                    // 直接 string.Concat(object, object) 会走 CLR ToString(),
                    // bool 会输出 True/False、原生集合会输出 System.Collections.Generic.List`1[...]，
                    // 与解释器的 true/false 和 [1, 2] 不一致。
                    operation.Left?.Accept(new CompilerVisitor(ilGenerator, local));
                    EmitConcatOperand(ilGenerator, leftType);

                    operation.Right?.Accept(new CompilerVisitor(ilGenerator, local));
                    EmitConcatOperand(ilGenerator, rightType);

                    var concatMethod = typeof(string).GetMethod("Concat", [typeof(string), typeof(string)])!;
                    ilGenerator.Emit(OpCodes.Call, concatMethod);
                    return typeof(string);
                }

                // 数组 / 列表的 + 按顺序拼接（解释器与虚拟机同样支持）。
                if (leftType is { IsArray: true } && rightType is { IsArray: true })
                {
                    operation.Left!.Accept(new CompilerVisitor(ilGenerator, local));
                    operation.Right!.Accept(new CompilerVisitor(ilGenerator, local));
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Runtime.LangCollectionOperations).GetMethod(
                            nameof(Old8Lang.Runtime.LangCollectionOperations.ConcatArrays))!);
                    return typeof(object[]);
                }

                static bool IsListType(Type? type) =>
                    type is { IsGenericType: true } && type.GetGenericTypeDefinition() == typeof(List<>);

                if (IsListType(leftType) && IsListType(rightType))
                {
                    operation.Left!.Accept(new CompilerVisitor(ilGenerator, local));
                    operation.Right!.Accept(new CompilerVisitor(ilGenerator, local));
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(Old8Lang.Runtime.LangCollectionOperations).GetMethod(
                            nameof(Old8Lang.Runtime.LangCollectionOperations.ConcatLists))!);
                    return typeof(List<object>);
                }

                // 处理数值类型加法
                return NumericBinaryOpHelper.GenerateAddition(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Minus:
                return NumericBinaryOpHelper.GenerateSubtraction(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Star:
                return NumericBinaryOpHelper.GenerateMultiplication(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Slash:
                return NumericBinaryOpHelper.GenerateDivision(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Percent:
                return NumericBinaryOpHelper.GenerateModulo(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.Caret:
                return NumericBinaryOpHelper.GeneratePower(operation.Left, operation.Right, ilGenerator, local, leftType, rightType);
            case LangTokenType.GreaterThan:
                return ComparisonOpHelper.GenerateGreaterThan(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.LessThan:
                return ComparisonOpHelper.GenerateLessThan(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.Equals:
                return ComparisonOpHelper.GenerateEquals(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.NotEquals:
                return ComparisonOpHelper.GenerateNotEquals(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.And:
                return LogicalOpILHelper.GenerateAnd(operation.Left!, operation.Right!, ilGenerator, local);
            case LangTokenType.Or:
                return LogicalOpILHelper.GenerateOr(operation.Left!, operation.Right!, ilGenerator, local);
            case LangTokenType.Xor:
                return LogicalOpILHelper.GenerateXor(operation.Left!, operation.Right!, ilGenerator, local);
            case LangTokenType.LessThanEquals:
                return ComparisonOpHelper.GenerateLessThanEquals(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.GreaterThanEquals:
                return ComparisonOpHelper.GenerateGreaterThanEquals(operation.Left, operation.Right, ilGenerator, local);
            case LangTokenType.In:
                return InOperatorHelper.GenerateInOperator(operation.Left!, operation.Right!, ilGenerator, local, rightType, operation);
            case LangTokenType.As:
                return TypeCheckILHelper.GenerateAsOperator(operation.Left!, operation.Right!, ilGenerator, local, leftType, operation);
            case LangTokenType.Is:
                return TypeCheckILHelper.GenerateIsOperator(operation.Left!, operation.Right!, ilGenerator, local, leftType);
            case LangTokenType.IsNot:
                return TypeCheckILHelper.GenerateIsNotOperator(operation.Left!, operation.Right!, ilGenerator, local, leftType);
            case LangTokenType.NullishCoalescing:
                return NullishCoalescingILHelper.GenerateNullishCoalescing(operation.Left!, operation.Right!, ilGenerator, local, leftType!, rightType);
            case LangTokenType.Dot:
                return DotOperatorILHelper.GenerateDotOperator(operation.Left, right, ilGenerator, local, leftType, rightType, operation);
            case LangTokenType.QuestionDot:
                return SafeMemberAccessILHelper.GenerateSafeMemberAccess(operation.Left!, right, ilGenerator, local, leftType, rightType, operation);
            default:
                throw new InvalidOperationError(operation, $"不支持的二元运算符: {operation.Opera}");
        }
    }
}
