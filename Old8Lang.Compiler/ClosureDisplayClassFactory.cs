using System.Reflection;
using System.Reflection.Emit;
using Old8Lang.AST.Expression.Value;
using Old8Lang.AST.Statement;
using Old8Lang.AST.Visitor;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.Error.Enhanced;
using Old8Lang.Execution;

namespace Old8Lang.Compiler;

/// <summary>
/// 同步 lambda 的内存编译模板：把函数体直接编译成普通类型上的方法，
/// 捕获值保存在显示类的 <c>object[]</c> 字段中。
/// 创建闭包时只需创建实例与委托，不再对 DynamicMethod 做逐次反射绑定，
/// 调用时委托直接指向方法体，不会多出一层转发。
/// </summary>
internal sealed record DisplayClosureTemplate(
    Type DelegateType,
    ConstructorInfo? Constructor,
    FieldInfo? EnvironmentField,
    MethodInfo InvokeMethod,
    FieldInfo[]? DirectFields = null);

internal static class ClosureDisplayClassFactory
{
    private static int _nextFallbackId;

    internal static DisplayClosureTemplate? TryBuild(
        FuncLangValue func,
        LocalManager local,
        string methodName,
        IReadOnlyList<FuncLangValueCaptureCellEmitter.CapturedLocalValue> capturedValues)
    {
        try
        {
            return Build(func, local, methodName, capturedValues);
        }
        catch (Exception caughtException) when (caughtException is not (OutOfMemoryException or StackOverflowException or AccessViolationException))
        {
            return null;
        }
    }

    private static DisplayClosureTemplate? Build(
        FuncLangValue func,
        LocalManager local,
        string methodName,
        IReadOnlyList<FuncLangValueCaptureCellEmitter.CapturedLocalValue> capturedValues)
    {
        var funcLocal = FuncLangValueIlCompilerExtensions.CreateChildLocalManager(local, func.BlockStatement);

        var parameterNames = new HashSet<string>(func.Ids!.Select(id => id.IdName), StringComparer.Ordinal);
        for (var i = 0; i < capturedValues.Count; i++)
        {
            var captured = capturedValues[i];
            if (parameterNames.Contains(captured.Name))
            {
                continue;
            }

            funcLocal.CapturedLocals[captured.Name] = new CapturedLocal(i, captured.Type, IsCell: captured.IsCell);
            funcLocal.LocalVarTypes[captured.Name] = captured.Type;
        }

        FuncLangValueIlCompilerExtensions.CopyCapturedDelegateSignatures(
            local, funcLocal, capturedValues, parameterNames);

        var expectedParamTypes = local.ExpectedLambdaParamTypes.Count > 0
            ? local.ExpectedLambdaParamTypes.Peek()
            : null;
        var parameterTypes = new Type[func.Ids!.Count];
        for (var i = 0; i < func.Ids.Count; i++)
        {
            var expectedType = expectedParamTypes is not null && i < expectedParamTypes.Length
                ? expectedParamTypes[i]
                : null;
            parameterTypes[i] = FuncLangValueIlCompilerExtensions.ResolveParameterType(
                func.Ids[i], funcLocal, expectedType);
            // lambda 的弃元形参不建立绑定，也不参与类型推断。
            if (!func.IsDiscardLambdaParameter(i))
            {
                funcLocal.LocalVarTypes[func.Ids[i].IdName] = parameterTypes[i];
            }
        }

        FuncLangValueIlCompilerExtensions.ApplyLambdaParameterSourceTypes(func, funcLocal,
            local.ExpectedLambdaParamTypeInfos.Count > 0 ? local.ExpectedLambdaParamTypeInfos.Peek() : null);

        var returnType = FuncReturnTypeInferenceHelper.GetItemType(func.BlockStatement, funcLocal);

        Type delegateType;
        try
        {
            delegateType = Persistence.PersistedAssemblyHelper.BuildDelegateType(parameterTypes, returnType);
        }
        catch (NotSupportedException)
        {
            return null;
        }

        var delegateCtor = delegateType.GetConstructor([typeof(object), typeof(IntPtr)]);
        if (delegateCtor is null)
        {
            return null;
        }

        var session = local.CompilationSession as CompilationSession;
        var dynamicModule = session is not null
            ? session.GetOrCreateDynamicModule()
            : local.EnsureDynamicModule();
        var id = session is not null
            ? session.NextClosureDisplayId()
            : Interlocked.Increment(ref _nextFallbackId);
        var useDirectFields =
            capturedValues.Count > 0 &&
            capturedValues.All(c =>
                !c.IsCell &&
                !local.MayBeDeleted(c.Name) &&
                c.Type is not TypeBuilder &&
                c.Type != typeof(void) &&
                !c.Type.IsByRef &&
                !c.Type.IsPointer) &&
            (local.BlockDepth > 1 || local.IsCompilingReturnExpression);

        var typeBuilder = capturedValues.Count > 0
            ? dynamicModule.DefineType(
                $"__Closure_{id}_{Sanitize(methodName)}",
                TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
                typeof(object))
            : dynamicModule.DefineType(
                $"__Closure_{id}_{Sanitize(methodName)}",
                TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.Abstract | TypeAttributes.BeforeFieldInit,
                typeof(object));

        if (useDirectFields)
        {
            var directFieldBuilders = new FieldBuilder[capturedValues.Count];
            for (var i = 0; i < capturedValues.Count; i++)
            {
                var captured = capturedValues[i];
                directFieldBuilders[i] = typeBuilder.DefineField(
                    $"__cap_{i}", captured.Type, FieldAttributes.Public);
                if (!parameterNames.Contains(captured.Name))
                {
                    funcLocal.CapturedLocals[captured.Name] = new CapturedLocal(i, captured.Type, directFieldBuilders[i]);
                }
            }

            _ = typeBuilder.DefineDefaultConstructor(MethodAttributes.Public);
            var invokeBuilder = typeBuilder.DefineMethod(
                "Invoke", MethodAttributes.Public, returnType, parameterTypes);
            var invokeIl = invokeBuilder.GetILGenerator(64 * 1024);

            funcLocal.CapturedEnvironmentLocal = null;
            funcLocal.ReturnValueLocal = returnType == typeof(void) ? null : invokeIl.DeclareLocal(returnType);

            for (var i = 0; i < func.Ids.Count; i++)
            {
                if (func.IsDiscardLambdaParameter(i))
                {
                    continue;
                }

                var parameterLocal = invokeIl.DeclareLocal(parameterTypes[i]);
                funcLocal.AddLocalVar(func.Ids[i].IdName, parameterLocal);
                invokeIl.Emit(OpCodes.Ldarg, i + 1);
                invokeIl.Emit(OpCodes.Stloc, parameterLocal);
                funcLocal.EmitMarkDeletionFlagValid(invokeIl, func.Ids[i].IdName);
            }

            EmitBody(func, funcLocal, invokeIl, returnType);
            var created = typeBuilder.CreateType();

            var createdFields = new FieldInfo[capturedValues.Count];
            for (var i = 0; i < capturedValues.Count; i++)
            {
                createdFields[i] = created.GetField($"__cap_{i}")!;
            }

            return new DisplayClosureTemplate(
                delegateType,
                created.GetConstructor(Type.EmptyTypes),
                null,
                created.GetMethod("Invoke")!,
                createdFields);
        }

        if (capturedValues.Count > 0)
        {
            var environmentField = typeBuilder.DefineField(
                "__environment", typeof(object[]), FieldAttributes.Public);
            _ = typeBuilder.DefineDefaultConstructor(MethodAttributes.Public);
            var invokeBuilder = typeBuilder.DefineMethod(
                "Invoke", MethodAttributes.Public, returnType, parameterTypes);
            var invokeIl = invokeBuilder.GetILGenerator(64 * 1024);

            var environmentLocal = invokeIl.DeclareLocal(typeof(object[]));
            funcLocal.CapturedEnvironmentLocal = environmentLocal;
            funcLocal.ReturnValueLocal = returnType == typeof(void) ? null : invokeIl.DeclareLocal(returnType);
            invokeIl.Emit(OpCodes.Ldarg_0);
            invokeIl.Emit(OpCodes.Ldfld, environmentField);
            invokeIl.Emit(OpCodes.Stloc, environmentLocal);

            for (var i = 0; i < func.Ids.Count; i++)
            {
                if (func.IsDiscardLambdaParameter(i))
                {
                    continue;
                }

                var parameterLocal = invokeIl.DeclareLocal(parameterTypes[i]);
                funcLocal.AddLocalVar(func.Ids[i].IdName, parameterLocal);
                invokeIl.Emit(OpCodes.Ldarg, i + 1);
                invokeIl.Emit(OpCodes.Stloc, parameterLocal);
                funcLocal.EmitMarkDeletionFlagValid(invokeIl, func.Ids[i].IdName);
            }

            EmitBody(func, funcLocal, invokeIl, returnType);
            var created = typeBuilder.CreateType();

            return new DisplayClosureTemplate(
                delegateType,
                created.GetConstructor(Type.EmptyTypes),
                created.GetField("__environment"),
                created.GetMethod("Invoke")!);
        }
        else
        {
            var invokeBuilder = typeBuilder.DefineMethod(
                "Invoke",
                MethodAttributes.Public | MethodAttributes.Static,
                returnType,
                parameterTypes);
            var invokeIl = invokeBuilder.GetILGenerator(64 * 1024);
            funcLocal.ReturnValueLocal = returnType == typeof(void) ? null : invokeIl.DeclareLocal(returnType);

            for (var i = 0; i < func.Ids.Count; i++)
            {
                if (func.IsDiscardLambdaParameter(i))
                {
                    continue;
                }

                var parameterLocal = invokeIl.DeclareLocal(parameterTypes[i]);
                funcLocal.AddLocalVar(func.Ids[i].IdName, parameterLocal);
                invokeIl.Emit(OpCodes.Ldarg, i);
                invokeIl.Emit(OpCodes.Stloc, parameterLocal);
                funcLocal.EmitMarkDeletionFlagValid(invokeIl, func.Ids[i].IdName);
            }

            EmitBody(func, funcLocal, invokeIl, returnType);
            var created = typeBuilder.CreateType();

            return new DisplayClosureTemplate(
                delegateType,
                null,
                null,
                created.GetMethod("Invoke")!);
        }
    }

    private static void EmitBody(
        FuncLangValue func,
        LocalManager funcLocal,
        ILGenerator ilGenerator,
        Type returnType)
    {
        _ = returnType;
        // 统一出口标签：保护区域（try/catch/finally）内的 return 必须用 leave 离开。
        funcLocal.ReturnLabel = ilGenerator.DefineLabel();
        ilGenerator.BeginExceptionBlock();
        // 纯计算闭包（无 try/throw）保持无分配入口：不登记调用帧，避免每次调用分配。
        var functionScopeLocal = ErrorSyntaxScanner.ContainsTryOrThrow(func.BlockStatement)
            ? LangErrorBridge.EmitBeginFunctionScope(ilGenerator,
                func.Id?.IdName ?? "anonymous", func.Position)
            : LangErrorBridge.EmitBeginFunctionScope(ilGenerator);
        func.BlockStatement.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, funcLocal));

        var lastStatement = func.BlockStatement.Count > 0 ? func.BlockStatement[^1] : null;
        if (lastStatement is not ReturnStatement)
        {
            if (funcLocal.ReturnValueLocal is not null)
            {
                FuncLangValueIlCompilerExtensions.EmitDefaultReturnValue(
                    ilGenerator, funcLocal.ReturnValueLocal.LocalType);
                ilGenerator.Emit(OpCodes.Stloc, funcLocal.ReturnValueLocal);
            }

            ilGenerator.Emit(OpCodes.Leave, funcLocal.ReturnLabel.Value);
        }

        ilGenerator.BeginFinallyBlock();
        LangErrorBridge.EmitDisposeFunctionScope(ilGenerator, functionScopeLocal);
        ilGenerator.EndExceptionBlock();

        ilGenerator.MarkLabel(funcLocal.ReturnLabel!.Value);
        if (funcLocal.ReturnValueLocal is not null)
        {
            ilGenerator.Emit(OpCodes.Ldloc, funcLocal.ReturnValueLocal);
        }

        ilGenerator.Emit(OpCodes.Ret);
    }

    private static string Sanitize(string name)
    {
        var chars = name.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_').ToArray();
        return new string(chars);
    }
}
