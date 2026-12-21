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

partial class CompilerVisitor
{
    /// <summary>
    /// &amp;&amp;/|| 的右操作数无正常出口：左值可决定结果时正常退出，只有求值右侧的路径抛出。
    /// </summary>
    private object? EmitPatternCondition(PatternConditionExpression node)
    {
        var valueType = node.MatchedValue.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        node.MatchedValue.Accept(this);
        var valueLocal = ilGenerator.DeclareLocal(typeof(object));
        if (valueType.IsValueType)
            ilGenerator.Emit(OpCodes.Box, valueType);
        ilGenerator.Emit(OpCodes.Stloc, valueLocal);

        var bindingsLocal = ilGenerator.DeclareLocal(typeof(object[]));
        var id = IfPatternRegistry.Register(node);
        ilGenerator.Emit(OpCodes.Ldc_I4, id);
        ilGenerator.Emit(OpCodes.Ldloc, valueLocal);
        ilGenerator.Emit(OpCodes.Ldloca, bindingsLocal);
        ilGenerator.Emit(OpCodes.Call, typeof(IfPatternRegistry).GetMethod(nameof(IfPatternRegistry.TryMatch))!);

        var failLabel = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Brfalse, failLabel);

        var names = node.BindingNames;
        for (var index = 0; index < names.Count; index++)
        {
            var bindingType = PatternBindingType(node, names[index]);
            var bindingLocal = ilGenerator.DeclareLocal(bindingType);
            ilGenerator.Emit(OpCodes.Ldloc, bindingsLocal);
            ilGenerator.Emit(OpCodes.Ldc_I4, index);
            ilGenerator.Emit(OpCodes.Ldelem_Ref);
            Old8Lang.Compiler.Helpers.IlTypeCoercion.Emit(ilGenerator, typeof(object), bindingType);
            ilGenerator.Emit(OpCodes.Stloc, bindingLocal);
            local.AddLocalVar(names[index], bindingLocal);
            local.LocalVarTypes[names[index]] = bindingType;
            local.NarrowedVarTypes.Remove(names[index]);
        }

        ilGenerator.Emit(OpCodes.Ldc_I4_1);
        var endLabel = ilGenerator.DefineLabel();
        ilGenerator.Emit(OpCodes.Br, endLabel);
        ilGenerator.MarkLabel(failLabel);
        ilGenerator.Emit(OpCodes.Ldc_I4_0);
        ilGenerator.MarkLabel(endLabel);
        return typeof(bool);
    }

    private static Type PatternBindingType(PatternConditionExpression node, string bindingName)
    {
        if (node.Structure is not null || node.TypeName is null)
            return typeof(object);
        return node.TypeName.ToLowerInvariant() switch
        {
            "int" => typeof(int),
            "double" => typeof(double),
            "string" => typeof(string),
            "bool" => typeof(bool),
            "char" => typeof(char),
            _ => typeof(object)
        };
    }

    private Type EmitShortCircuitWithThrowingRight(Operation operation)
    {
        var shortCircuitLabel = ilGenerator.DefineLabel();

        ConditionIlHelper.EmitBoolOperand(operation.Left, ilGenerator, local);
        ilGenerator.Emit(operation.Opera == LangTokenType.And ? OpCodes.Brfalse : OpCodes.Brtrue,
            shortCircuitLabel);

        operation.Right!.Accept(new CompilerVisitor(ilGenerator, local));

        ilGenerator.MarkLabel(shortCircuitLabel);
        ilGenerator.Emit(operation.Opera == LangTokenType.And ? OpCodes.Ldc_I4_0 : OpCodes.Ldc_I4_1);
        return typeof(bool);
    }
} 
