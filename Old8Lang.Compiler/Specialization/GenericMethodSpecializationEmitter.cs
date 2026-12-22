using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;
using Old8Lang.TypeSystem;

using Old8Lang.AST.Visitor;

namespace Old8Lang.Compiler.Specialization;

/// <summary>泛型方法特化发射辅助：创建 DynamicMethod、解析/验证泛型实参并生成方法体。</summary>
internal static class GenericMethodSpecializationEmitter
{
    /// <summary>
    /// 为泛型函数创建特化版本
    /// </summary>
    /// <param name="sourceTypeNames">参数。</param>
    /// <param name="funcValue">泛型函数值</param>
    /// <param name="typeArguments">类型参数映射</param>
    /// <param name="local">局部管理器</param>
    /// <returns>特化后的MethodInfo</returns>
    internal static MethodInfo CreateSpecialization(
        FuncLangValue funcValue, 
        Dictionary<string, Type> typeArguments, 
        LocalManager local,
        IReadOnlyDictionary<string, string>? sourceTypeNames = null)
    {
        if (!funcValue.IsGeneric || funcValue.GenericParameters is null)
        {
            throw new ArgumentException("函数必须是泛型函数");
        }

        // 构建特化键：优先使用源类型名，避免 list<User> 与 list<int> 都下沉为 List<object> 后冲突。
        var typeArgNames = funcValue.GenericParameters
            .Select(p =>
            {
                if (sourceTypeNames is not null && sourceTypeNames.TryGetValue(p.Name, out var sourceName))
                    return sourceName;
                return typeArguments.TryGetValue(p.Name, out var type) ? type.Name : "object";
            })
            .ToArray();
        var specializationKey = GenericMethodSpecializer.BuildSpecializationKey(
            funcValue.Id?.IdName ?? "anonymous", typeArgNames);

        // 检查是否已经存在特化
        if (local.GenericSpecializations.TryGetValue(specializationKey, out var existingMethod))
        {
            return existingMethod;
        }

        // 创建类型解析器
        var resolver = new GenericTypeResolver(typeArguments, local, local.Interpreter, sourceTypeNames);

        // 验证泛型约束（使用新的约束验证器）
        if (funcValue.GenericParameters != null)
        {
            foreach (var param in funcValue.GenericParameters)
            {
                if (typeArguments.TryGetValue(param.Name, out var actualType))
                {
                    var validationResult = GenericConstraintValidator.ValidateWithDotNetType(
                        param,
                        actualType,
                        typeArguments,
                        local.Interpreter?.Manager);

                    if (!validationResult.IsValid)
                    {
                        throw new TypeError(funcValue.Position, validationResult.ErrorMessage ?? "类型参数不满足泛型约束");
                    }
                }
            }
        }

        // 解析参数类型
        var parameterTypes = resolver.ResolveParameterTypes(funcValue.Ids!);

        // 解析返回类型
        var returnType = GenericMethodSpecializer.ResolveSpecializedReturnType(funcValue, resolver, local);

        // 创建特化方法
        var dynamicMethod = new DynamicMethod(
            $"{funcValue.Id?.IdName ?? "anonymous"}_{string.Join("_", typeArgNames)}",
            returnType,
            parameterTypes,
            true
        );

        // 先注册到缓存，避免递归泛型函数在生成方法体时无限递归特化自身
        local.GenericSpecializations[specializationKey] = dynamicMethod;

        try
        {
            // 创建方法的IL发射器
            var methodIl = dynamicMethod.GetILGenerator();

            // 创建专门的函数本地管理器（共享 GenericSpecializations 以支持递归和相互递归泛型调用）
            var funcLocal = GenericMethodSpecializer.CreateInferenceLocal(local, resolver);

            // 处理参数：为特化版本创建具体的参数局部变量
            for (var i = 0; i < funcValue.Ids!.Count; i++)
            {
                var id = funcValue.Ids[i];
                var paramType = parameterTypes[i];
                var localVar = methodIl.DeclareLocal(paramType);
                funcLocal.AddLocalVar(id.IdName, localVar);
                funcLocal.LocalVarTypes[id.IdName] = paramType;
                var parameterAnnotation = resolver.ResolveAnnotation(id.AssumptionType);
                if (!string.IsNullOrWhiteSpace(parameterAnnotation))
                {
                    funcLocal.LocalVarAnnotations[id.IdName] = parameterAnnotation;
                    funcLocal.LogicalVarTypes[id.IdName] =
                        GenericMethodSpecializer.ResolveSourceAnnotation(parameterAnnotation, local);
                }
                else
                {
                    funcLocal.LogicalVarTypes[id.IdName] = ClrTypeLowering.FromClrType(paramType);
                }
                
                // 加载参数并存储到局部变量
                methodIl.Emit(OpCodes.Ldarg, i);
                methodIl.Emit(OpCodes.Stloc, localVar);
            }

            // 创建函数结束标签
            var endLabel = methodIl.DefineLabel();
            funcLocal.ReturnLabel = endLabel;

            // 声明返回值局部变量（如果需要）
            funcLocal.ReturnTypeAnnotation = resolver.ResolveReturnTypeAnnotation(funcValue.Id?.AssumptionType);
            if (returnType != typeof(void))
            {
                funcLocal.ReturnValueLocal = methodIl.DeclareLocal(returnType);
            }

            // 开始 try-finally 块：隔离调用者异常处理器并支持 defer
            methodIl.BeginExceptionBlock();
            // 纯计算方法（无 try/throw）保持无分配入口：不登记调用帧，避免每次调用分配。
            var functionScopeLocal = ErrorSyntaxScanner.ContainsTryOrThrow(funcValue.BlockStatement)
                ? LangErrorBridge.EmitBeginFunctionScope(methodIl,
                    funcValue.Id?.IdName ?? "anonymous", funcValue.Position)
                : LangErrorBridge.EmitBeginFunctionScope(methodIl);

            // 生成方法体的IL代码，使用特化的类型信息
            GenerateSpecializedMethodBody(funcValue, methodIl, funcLocal);

            // 检查是否需要默认返回值
            var lastStatement = funcValue.BlockStatement.Count > 0
                ? funcValue.BlockStatement[^1]
                : null;

            if (lastStatement is not AST.Statement.ReturnStatement)
            {
                if (returnType != typeof(void))
                {
                    // 提供默认返回值
                    GenericIlEmitHelpers.EmitDefaultValue(methodIl, returnType);
                    methodIl.Emit(OpCodes.Stloc, funcLocal.ReturnValueLocal!);
                }
                
                // 显式离开 try 块，触发 finally 块执行
                methodIl.Emit(OpCodes.Leave, endLabel);
            }

            // Finally 块：执行 defer 语句
            methodIl.BeginFinallyBlock();
            funcLocal.IsInFinallyBlock = true;
            funcLocal.GenerateDeferIL(methodIl);
            funcLocal.IsInFinallyBlock = false;
            LangErrorBridge.EmitDisposeFunctionScope(methodIl, functionScopeLocal);
            methodIl.EndExceptionBlock();

            // 标记函数结束位置
            methodIl.MarkLabel(endLabel);

            // 加载返回值并返回
            if (returnType != typeof(void))
            {
                methodIl.Emit(OpCodes.Ldloc, funcLocal.ReturnValueLocal!);
            }

            methodIl.Emit(OpCodes.Ret);

            return dynamicMethod;
        }
        catch
        {
            local.GenericSpecializations.Remove(specializationKey);
            throw;
        }
    }

    /// <summary>
    /// 生成特化的方法体
    /// </summary>
    internal static void GenerateSpecializedMethodBody(
        FuncLangValue funcValue,
        ILGenerator methodIl,
        LocalManager funcLocal)
    {
        // 使用特化的类型信息生成方法体
        funcValue.BlockStatement.Accept(RuntimeVisitors.CreateCompiler(methodIl, funcLocal));
    }
}
