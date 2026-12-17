using System.Reflection.Emit;
using Old8Lang.AST;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Compiler.CodeGeneration;

namespace Old8Lang.InstanceMethods.Core;

/// <summary>IL 上需要保留源码求值顺序的命名参数实例方法。</summary>
public interface IIlNamedArgumentSourceOrderInstanceMethod
{
    void GenerateIlWithNamedArguments(
        LangExpression receiver,
        Instance invocation,
        ILGenerator ilGenerator,
        LocalManager local);
}
