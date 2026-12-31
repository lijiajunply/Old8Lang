using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Compiler.Roslyn.Infrastructure;
using Old8Lang.LangParser;
using Old8Lang.Runtime.Contracts;
using Old8Lang.Syntax;
namespace Old8Lang.Compiler.Roslyn.Transpilation;

public sealed partial class CSharpTranspiler
{
    private void EmitMissingInterfaceGuard(CSharpSourceWriter writer, ClassDecl decl)
    {
        var missing = FindMissingInterfaceMethods(decl);
        if (missing.Count == 0) return;
        var (ifaceName, methodName) = missing[0];
        var message = $"类 '{decl.Name}' 未实现接口 '{ifaceName}' 的方法 '{methodName}'";
        writer.WriteLine(
            $"global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.ThrowTypeErrorIf(" +
            $"typeof({decl.CSharpName}) is not null, {PositionExpression(decl.Node.Position)}, " +
            $"{CSharpLiteralEncoder.String(message)});");
    }

    private void WriteClassFactory(CSharpSourceWriter writer, ClassDecl decl)
    {
        var genericMark = PushGenericParameters(ClassGenericParameters(decl));
        WriteTypedConstructor(writer, decl);
        var guarded = TracksInitialization(decl);
        writer.WriteLine();
        writer.WriteLine(
            $"{ModuleMemberVisibility} object? {decl.FactoryName}(" +
            $"global::Old8Lang.Runtime.IlSupport.IlCallArguments __call, bool __skipRequired = false)");
        writer.WriteLine("{");
        writer.Indent();
        EmitMissingInterfaceGuard(writer, decl);
        writer.WriteLine($"var __instance = new {decl.CSharpName}();");
        writer.WriteLine("__instance.__module = this;");
        if (decl.IsBusinessError)
        {
            writer.WriteLine(
                "global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.BindBusinessInstance(__instance);");
        }
        if (guarded)
        {
            writer.WriteLine("global::Old8Lang.Execution.PropertyInitGuard.Begin(__instance);");
            writer.WriteLine("try");
        }

        writer.WriteLine("{");
        writer.Indent();
        writer.WriteLine("__instance.__initFields();");
        var initMethods = CollectClassMethods(decl, "init", false);
        if (initMethods.Count > 0)
        {
            if (initMethods.Count > 1)
            {
                writer.WriteLine(
                    EmitClassMethodOverloadInvocation("init", decl.Node.Position, initMethods, "__instance.", "__call") +
                    ";");
            }
            else
            {
                writer.WriteLine($"__instance.{initMethods[0].CSharpMethodName}(__call);");
            }
            if (decl.IsBusinessError)
            {
                writer.WriteLine(
                    $"global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.EnsureBusinessInitialized(" +
                    $"__instance, {PositionExpression(decl.Node.Position)});");
            }
        }
        else if (decl.IsBusinessError)
        {
            writer.WriteLine(
                $"global::Old8Lang.Runtime.IlSupport.IlErrorIntrinsics.InitializeBusinessDefault(" +
                $"__instance, __call, {PositionExpression(decl.Node.Position)});");
        }
        else
        {
            writer.WriteLine(
                $"global::Old8Lang.Runtime.IlSupport.IlArgumentBinder.Validate(__call, 0, " +
                $"global::System.Array.Empty<string>(), false, {CSharpLiteralEncoder.String(decl.Name)}, " +
                $"{PositionExpression(decl.Node.Position)});");
            if (decl.InvariantContract is { HasInvariants: true })
            {
                EmitInvariantCheck(writer, decl, "__instance");
            }
        }

        writer.WriteLine(
            $"if (!__skipRequired) global::Old8Lang.Runtime.IlSupport.IlObjectInitializerIntrinsics.ValidateRequired(" +
            $"__instance, {PositionExpression(decl.Node.Position)});");
        writer.Dedent();
        writer.WriteLine("}");
        if (guarded)
            writer.WriteLine("finally { global::Old8Lang.Execution.PropertyInitGuard.End(__instance); }");
        writer.WriteLine("return __instance;");
        writer.Dedent();
        writer.WriteLine("}");
        PopGenericParameters(genericMark);
    }
}
