using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;
using Old8Lang.GlobalFunctions.Core;
using Old8Lang.Interpreter;

using Old8Lang.AST.Visitor;

namespace Old8Lang.GlobalFunctions.Implementations;

/// <summary>
/// Lock 函数 - 创建锁定变量以实现线程安全访问
/// </summary>
public sealed class LockFunction : BaseGlobalFunction
{
    public override string[] Names => ["Lock", "lock"];
    public override string[] ParameterNames => ["value"];
    public override int MinParameterCount => 1;
    public override int MaxParameterCount => 1;

    protected override LangValueType ExecuteInternal(List<LangExpression> parameters, VariateManager manager, SourcePosition position)
    {
        var expr = parameters[0];
        var result = expr.Accept(RuntimeVisitors.CreateInterpreter(manager));

        // 获取变量名（用于标识和调试）
        string varName;
        if (expr is LangId id)
        {
            varName = id.IdName;
        }
        else if (expr is ClassMemberId memberId)
        {
            varName = memberId.ToString();
        }
        else
        {
            varName = "anonymous";
        }

        // 创建锁定变量
        var lockedVar = new LockedVariableLangValue(result, varName, position);

        // 如果是变量引用，在管理器中注册
        if (expr is LangId idRef)
        {
            manager.RegisterLockedVariable(idRef.IdName, lockedVar);
        }

        return lockedVar;
    }

    protected override void GenerateIlInternal(List<LangExpression> parameters, ILGenerator ilGenerator, LocalManager local, SourcePosition position)
    {
        var value = parameters[0];
        value.Accept(RuntimeVisitors.CreateCompiler(ilGenerator, local));
        var valueType = value.Accept(new TypeInferenceVisitor(local)) ?? typeof(object);
        if (valueType.IsValueType)
        {
            ilGenerator.Emit(OpCodes.Box, valueType);
        }

        var variableName = value is LangId id ? id.IdName : "anonymous";
        if (value is LangId idRef)
        {
            // 登记绑定锁定标记（T10）：对该绑定的 `del` 会在编译期被拒绝。
            // 全局槽位由顶层代码与所有函数共享，标记放进共享的 GlobalVariableScope；
            // 函数局部绑定只在本函数的 LocalManager 内有效。
            if (local.Globals is { } globals &&
                (globals.IsSlotScoped(idRef.IdName) ||
                 (!local.IsTopLevelScope && globals.IsGlobalScoped(idRef.IdName))))
            {
                globals.LockedNames.Add(globals.ResolveSlotName(idRef.IdName));
            }
            else
            {
                local.LockedNames.Add(idRef.IdName);
            }
        }

        ilGenerator.Emit(OpCodes.Ldstr, variableName);
        ilGenerator.Emit(OpCodes.Call,
            typeof(LockedVariableLangValue).GetMethod(nameof(LockedVariableLangValue.CreateForIl))!);
    }

    protected override Type GetReturnTypeInternal(List<LangExpression> parameters, LocalManager local)
    {
        return typeof(LockedVariableLangValue);
    }
    protected override object? ExecuteInVMInternal(object?[] arguments)
    {
        return LockedVariableLangValue.CreateForIl(arguments[0], "anonymous");
    }
}
