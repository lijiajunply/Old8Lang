using System.Reflection.Emit;
using Old8Lang.Syntax;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Expression.Intermediates;
using Old8Lang.AST.Expression.OperationHelpers;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler;
using Old8Lang.AsyncGeneration;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Compiler.Helpers;
using Old8Lang.Concurrency;
using Old8Lang.Execution;
using Old8Lang.ExternProviders;
using Old8Lang.InstanceMethods.Core;
using Old8Lang.TypeSystem;
using System.Collections;
using System.Reflection;
using Old8Lang.LangParser;

namespace Old8Lang.AST.Visitor;

partial class CompilerVisitor
{
    /// <summary>
    /// 按目标字段/属性类型转换栈顶值（非 this 形式的成员写入）。
    /// </summary>
    /// <remarks>
    /// 未标注类型的字段在 IL 里是 <c>object</c>；写入值类型时必须装箱，
    /// 否则字段保存的是裸值类型，后续读取会把它当作对象引用，直接使进程崩溃。
    /// </remarks>
    /// <summary>
    /// 成员写入的 null 守卫（G1）：非可空值类型字段拒绝动态 null，
    /// 在字段转换/写入前抛 TYPE_ERROR，而不是退化为拆箱 NRE。
    /// </summary>
    private void EmitMemberNullGuard(Type memberType, string memberName, Type? valueType)
    {
        if (valueType != typeof(object) || !memberType.IsValueType ||
            Nullable.GetUnderlyingType(memberType) is not null)
        {
            return;
        }

        ilGenerator.Emit(OpCodes.Dup);
        ilGenerator.Emit(OpCodes.Ldstr, memberName);
        ilGenerator.Emit(OpCodes.Ldstr, memberType.Name);
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.GuardNonNullableValueTypeWrite))!);
    }

    private void EmitFieldValueConversion(Type targetType, Type? valueType)
    {
        if (valueType is null || valueType == targetType) return;

        if (targetType == typeof(object) && valueType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, valueType);
            return;
        }

        if (targetType.IsValueType && valueType == typeof(object))
        {
            ilGenerator.Emit(OpCodes.Unbox_Any, targetType);
            return;
        }

        if (targetType.IsValueType && typeof(LangValueType).IsAssignableFrom(valueType))
        {
            // 语言值（IntLangValue/StringLangValue…）写入原生类型字段：先解包再 unbox。
            ilGenerator.Emit(OpCodes.Call,
                typeof(IlValueBridge).GetMethod(nameof(IlValueBridge.UnwrapDynamic))!);
            ilGenerator.Emit(OpCodes.Unbox_Any, targetType);
            return;
        }

        if (SetStatementRuntimeExtensions.IsNumericType(targetType) &&
            SetStatementRuntimeExtensions.IsNumericType(valueType))
        {
            SetStatementRuntimeExtensions.EmitNumericConversion(ilGenerator, targetType);
            return;
        }

        // 引用类型字段窄化写入（object -> string / 用户类）需要显式铸铁。
        if (!targetType.IsValueType && !targetType.IsAssignableFrom(valueType))
        {
            ilGenerator.Emit(OpCodes.Castclass, targetType);
        }
    }

    /// <summary>
    /// 访问 ReturnStatement 节点（编译器）
    /// </summary>
    private void EmitReturnConversion(Type expected, Type actual)
    {
        var expectedUnderlying = Nullable.GetUnderlyingType(expected);
        var actualUnderlying = Nullable.GetUnderlyingType(actual);

        if (ReturnStatementRuntimeExtensions.NeedsRuntimeConversion(expected, actual))
        {
            if (actual.IsValueType) ilGenerator.Emit(OpCodes.Box, actual);
            ilGenerator.Emit(OpCodes.Ldtoken, expected);
            ilGenerator.Emit(OpCodes.Call, typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!);
            ilGenerator.Emit(OpCodes.Call, typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ConvertReturn))!);
            ilGenerator.Emit(expected.IsValueType ? OpCodes.Unbox_Any : OpCodes.Castclass, expected);
        }
        else if (expectedUnderlying is not null && actualUnderlying is null)
        {
            if (actual == typeof(object))
            {
                ilGenerator.Emit(OpCodes.Unbox_Any, expected);
            }
            else
            {
                if (actual != expectedUnderlying &&
                    ReturnStatementRuntimeExtensions.IsNumericType(expectedUnderlying) &&
                    ReturnStatementRuntimeExtensions.IsNumericType(actual))
                {
                    ReturnStatementRuntimeExtensions.EmitNumericConversion(ilGenerator, actual, expectedUnderlying);
                }

                ilGenerator.Emit(OpCodes.Newobj, expected.GetConstructor([expectedUnderlying])!);
            }
        }
        else if (expected.IsValueType && actual == typeof(object))
            ilGenerator.Emit(OpCodes.Unbox_Any, expected);
        else if (!expected.IsValueType && actual.IsValueType)
            ilGenerator.Emit(OpCodes.Box, actual);
        else if (ReturnStatementRuntimeExtensions.IsNumericType(expected) && ReturnStatementRuntimeExtensions.IsNumericType(actual))
            ReturnStatementRuntimeExtensions.EmitNumericConversion(ilGenerator, actual, expected);
        else if (!expected.IsValueType && !actual.IsValueType)
            ilGenerator.Emit(OpCodes.Castclass, expected);
    }

    private static bool ShouldValidateErasedNullableAnnotation(Type expectedReturnType, string? annotation)
    {
        if (expectedReturnType != typeof(object) || string.IsNullOrWhiteSpace(annotation))
            return false;

        var trimmed = annotation.Trim();
        return trimmed.EndsWith('?') && !trimmed.Contains('|') && !trimmed.Contains('&');
    }

    private void EmitAnnotatedNullableReturnValidation(Type? actualType, string annotation)
    {
        if (actualType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, actualType);
        }

        ilGenerator.Emit(OpCodes.Ldstr, annotation.Trim());
        ilGenerator.Emit(OpCodes.Call,
            typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ConvertAnnotatedReturn))!);
    }

    /// <summary>
    /// 返回表达式的静态推断类型可能比实际发射栈类型更精确（例如动态分派返回 object、
    /// 但推断为 string）。若声明返回类型是非 object 的引用类型，补一次 castclass 使栈类型
    /// 与返回签名一致；null 经 castclass 仍为 null，不改变运行期值。
    /// </summary>
    private void EmitReturnReferenceCast(Type expectedType)
    {
        if (expectedType == typeof(object) || expectedType == typeof(void) || expectedType.IsValueType)
        {
            return;
        }

        ilGenerator.Emit(OpCodes.Castclass, expectedType);
    }

    public object? VisitReturnStatement(ReturnStatement node)
    {

        // 检查是否在finally块中使用了return语句，这在.NET IL中是不允许的。
        // 语言 try-finally 的 finally 体（有完成状态上下文）例外：改写为完成标志，
        // 由 endfinally 之后的派发执行真正的返回（T19）。defer 的 finally 与
        // 异步 finally 没有上下文，仍按原规则拒绝。
        var inLanguageFinally = local.IsInFinallyBlock &&
                                local.FinallyCompletionStack.Count > 0 &&
                                local.ReturnLabel is not null;
        if (local.IsInFinallyBlock && !inLanguageFinally)
        {
            throw new CompilerException("在finally块中不允许使用return语句", node.Position);
        }

        // 获取返回值表达式的类型
        var returnType = node.Expression.Accept(new TypeInferenceVisitor(local));

        // 返回表达式在所有可达路径上都抛出：没有返回值需要存储、转换或做类型校验。
        if (NoNormalExitType.Is(returnType))
        {
            node.Expression.Accept(this);
            return null;
        }

        var runtimeTypeErrorEmitted = false;

        // 验证返回类型是否与函数声明的返回类型匹配
        if (local.ReturnValueLocal is not null)
        {
            var expectedReturnType = local.ReturnValueLocal.LocalType;

            // 检查返回类型是否兼容
            if (returnType is not null && expectedReturnType != typeof(object))
            {
                // 检查类型是否兼容：完全匹配、可赋值、或基本类型转换
                bool isCompatible = expectedReturnType == returnType ||
                                   expectedReturnType.IsAssignableFrom(returnType) ||
                                   returnType == typeof(object) ||
                                   ReturnStatementRuntimeExtensions.IsBasicTypeConversionAllowed(expectedReturnType, returnType);

                // 如果返回类型不匹配且不能自动转换：不要生成无效 IL，也不做编译期拒绝——
                // 解释器/虚拟机是在运行期报 TYPE_ERROR。这里发射运行期 TypeError，
                // 并压入一个默认值占位（helper 不会返回）。
                if (!isCompatible)
                {
                    ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(expectedReturnType));
                    ilGenerator.Emit(OpCodes.Ldstr, IlTypeErrors.TypeName(returnType));
                    ilGenerator.Emit(OpCodes.Call,
                        typeof(IlTypeErrors).GetMethod(nameof(IlTypeErrors.ThrowReturnMismatch))!);

                    if (expectedReturnType.IsValueType)
                    {
                        var defaultLocal = ilGenerator.DeclareLocal(expectedReturnType);
                        ilGenerator.Emit(OpCodes.Ldloca, defaultLocal);
                        ilGenerator.Emit(OpCodes.Initobj, expectedReturnType);
                        ilGenerator.Emit(OpCodes.Ldloc, defaultLocal);
                    }
                    else
                    {
                        ilGenerator.Emit(OpCodes.Ldnull);
                    }

                    runtimeTypeErrorEmitted = true;
                }
            }
        }

        // 加载返回表达式的值到栈上（对于void类型，LoadIlValue不会加载任何值）。
        // 已经压入运行期 TypeError 的默认值占位时跳过求值。
        if (runtimeTypeErrorEmitted)
        {
            // 占位值已在栈上
        }
        else
        {
            if (node.Expression is FuncLangValue or LambdaExpression)
            {
                var prevReturnExpr = local.IsCompilingReturnExpression;
                local.IsCompilingReturnExpression = true;
                try
                {
                    node.Expression.Accept(this);
                }
                finally
                {
                    local.IsCompilingReturnExpression = prevReturnExpr;
                }
            }
            else
            {
                node.Expression.Accept(this);
            }
        }

        // 检查是否在异步状态机中且没有被 finally 块捕获
        if (local is { AsyncStateMachineGenerator: not null, ReturnLabel: null })
        {
            var type = node.Expression.Accept(new TypeInferenceVisitor(local)) ?? typeof(void);
            local.AsyncStateMachineGenerator.EmitReturn(ilGenerator, type);
            return null;
        }

        // 如果函数使用了try-finally结构（ReturnLabel不为null），必须使用Leave指令
        if (local.ReturnLabel is not null)
        {
            // 如果有返回值局部变量（非void函数），存储返回值
            if (local.ReturnValueLocal is not null)
            {
                // 获取返回值局部变量的类型
                var returnValueType = local.ReturnValueLocal.LocalType;

                // 如果返回表达式的类型与返回值局部变量的类型不匹配，进行类型转换
                if (!runtimeTypeErrorEmitted && ShouldValidateErasedNullableAnnotation(returnValueType, local.ReturnTypeAnnotation))
                {
                    EmitAnnotatedNullableReturnValidation(returnType, local.ReturnTypeAnnotation!);
                }
                else if (!runtimeTypeErrorEmitted && returnType != null && returnType != returnValueType)
                {
                    EmitReturnConversion(returnValueType, returnType);
                }

                EmitReturnReferenceCast(returnValueType);
                // 存储返回值到局部变量
                ilGenerator.Emit(OpCodes.Stloc, local.ReturnValueLocal);
            }
            else if (returnType is not null)
            {
                // 没有返回值局部变量（如顶层代码或void函数）时，返回表达式仍会留下一个语言值
                // （void 字面量是 VoidLangValue 单例），Leave 前必须清空求值栈。
                ilGenerator.Emit(OpCodes.Pop);
            }
            // 语言 finally 内不能 leave 出处理器：设置返回完成标志并跳到 finally 体末尾，
            // 由 endfinally 之后的派发执行 Leave ReturnLabel（T19）。
            if (inLanguageFinally)
            {
                var finallyContext = local.FinallyCompletionStack.Peek();
                ilGenerator.Emit(OpCodes.Ldc_I4_1);
                ilGenerator.Emit(OpCodes.Stloc, finallyContext.ReturnFlag);
                EmitHandlerSafeCompletionTransfer(finallyContext);
            }
            else
            {
                // 使用Leave指令退出try块，跳转到函数结束标签
                ilGenerator.Emit(OpCodes.Leave, local.ReturnLabel.Value);
            }
        }
        else
        {
            // 没有使用defer，直接返回
            // 只有当返回值类型是 Task<object> 时，才进行异步包装
            // 这表明当前函数是异步函数
            if (local.ReturnValueLocal is not null)
            {
                var expectedReturnType = local.ReturnValueLocal.LocalType;
                if (!runtimeTypeErrorEmitted && ShouldValidateErasedNullableAnnotation(expectedReturnType, local.ReturnTypeAnnotation))
                {
                    EmitAnnotatedNullableReturnValidation(returnType, local.ReturnTypeAnnotation!);
                }
                else if (!runtimeTypeErrorEmitted && returnType != null && returnType != expectedReturnType)
                {
                    EmitReturnConversion(expectedReturnType, returnType);
                }

                EmitReturnReferenceCast(expectedReturnType);
            }
            else if (returnType is not null)
            {
                // void 方法的返回表达式仍会留下一个语言值（如 VoidLangValue），
                // CLR void 方法 Ret 前必须清空求值栈。
                ilGenerator.Emit(OpCodes.Pop);
            }

            if (returnType == typeof(Task<object>))
            {
                // 返回值已经是 Task<object>，直接返回
                ilGenerator.Emit(OpCodes.Ret);
            }
            else
            {
                // 对于同步函数，直接返回值，不进行任何包装
                ilGenerator.Emit(OpCodes.Ret);
            }
        }
    
    
        return null;
    }

    /// <summary>
    /// 访问 ThrowStatement 节点（编译器）
    /// </summary>
    public object? VisitThrowStatement(ThrowStatement node)
    {
        if (node.IsBare)
        {
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, node.Position.FileName ?? string.Empty);
            ilGenerator.Emit(OpCodes.Call,
                typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.CreateRethrowException),
                    [typeof(int), typeof(int), typeof(string)])!);
            ilGenerator.Emit(OpCodes.Throw);
            return null;
        }

        var valueLocal = ilGenerator.DeclareLocal(typeof(object));
        node.Expression!.Accept(this);
        var exprType = node.Expression.Accept(new TypeInferenceVisitor(local));
        if (exprType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, exprType);
        }
        ilGenerator.Emit(OpCodes.Stloc, valueLocal);

        if (node.HasExplicitCause)
        {
            var causeLocal = ilGenerator.DeclareLocal(typeof(object));
            node.CauseExpression!.Accept(this);
            var causeType = node.CauseExpression.Accept(new TypeInferenceVisitor(local));
            if (causeType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, causeType);
            }
            ilGenerator.Emit(OpCodes.Stloc, causeLocal);

            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            ilGenerator.Emit(OpCodes.Ldloc, causeLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, node.Position.FileName ?? string.Empty);
            ilGenerator.Emit(OpCodes.Call,
                typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.CreateThrowException),
                    [typeof(object), typeof(object), typeof(bool), typeof(int), typeof(int), typeof(string)])!);
            ilGenerator.Emit(OpCodes.Throw);
            return null;
        }

        ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Column);
        ilGenerator.Emit(OpCodes.Ldstr, node.Position.FileName ?? string.Empty);
        ilGenerator.Emit(OpCodes.Call,
            typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.CreateThrowException),
                [typeof(object), typeof(int), typeof(int), typeof(string)])!);
        ilGenerator.Emit(OpCodes.Throw);

        return null;
    }

    /// <summary>
    /// 访问 ThrowExpression 节点（编译器）：与 throw 语句相同的载荷/原因桥接，求值即抛出、不产生正常值。
    /// </summary>
    public object? VisitThrowExpression(ThrowExpression node)
    {
        var valueLocal = ilGenerator.DeclareLocal(typeof(object));
        node.Expression.Accept(this);
        var exprType = node.Expression.Accept(new TypeInferenceVisitor(local));
        if (exprType is { IsValueType: true })
        {
            ilGenerator.Emit(OpCodes.Box, exprType);
        }
        ilGenerator.Emit(OpCodes.Stloc, valueLocal);

        if (node.HasExplicitCause)
        {
            var causeLocal = ilGenerator.DeclareLocal(typeof(object));
            node.CauseExpression!.Accept(this);
            var causeType = node.CauseExpression.Accept(new TypeInferenceVisitor(local));
            if (causeType is { IsValueType: true })
            {
                ilGenerator.Emit(OpCodes.Box, causeType);
            }
            ilGenerator.Emit(OpCodes.Stloc, causeLocal);

            ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
            ilGenerator.Emit(OpCodes.Ldloc, causeLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4_1);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Line);
            ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Column);
            ilGenerator.Emit(OpCodes.Ldstr, node.Position.FileName ?? string.Empty);
            ilGenerator.Emit(OpCodes.Call,
                typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.CreateThrowException),
                    [typeof(object), typeof(object), typeof(bool), typeof(int), typeof(int), typeof(string)])!);
            ilGenerator.Emit(OpCodes.Throw);
            return null;
        }

        ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
        ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Line);
        ilGenerator.Emit(OpCodes.Ldc_I4, node.Position.Column);
        ilGenerator.Emit(OpCodes.Ldstr, node.Position.FileName ?? string.Empty);
        ilGenerator.Emit(OpCodes.Call,
            typeof(LangErrorBridge).GetMethod(nameof(LangErrorBridge.CreateThrowException),
                [typeof(object), typeof(int), typeof(int), typeof(string)])!);
        ilGenerator.Emit(OpCodes.Throw);

        return null;
    }

    /// <summary>defer 闭包命名计数器（仅用于生成可读的方法名）。</summary>
    private int _ilDeferClosureIndex;

    /// <summary>
    /// 访问 DeferStatement 节点（编译器）
    /// </summary>
    /// <remarks>
    /// defer 属于函数作用域：本语句所在位置只「注册」动作，执行发生在函数出口
    /// （<c>LocalManager.GenerateDeferIL</c> 在 finally 中统一按 LIFO 执行）。
} 
