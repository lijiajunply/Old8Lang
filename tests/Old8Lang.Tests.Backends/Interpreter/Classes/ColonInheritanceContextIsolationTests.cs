using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.AnyValues;
using Old8Lang.AST.Statement;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Interpreter.Classes;

/// <summary>
/// 验证同一份冒号继承 ClassInit AST 在多个独立宿主/上下文中复用时，
/// 按各自作用域的符号种类独立绑定，不污染共享 AST 或跨宿主缓存。
/// </summary>
[Collection("Sequential")]
public class ColonInheritanceContextIsolationTests
{
    [Fact]
    public void SharedColonClassAst_ExecutedInDifferentHosts_BindsIndependentlyWithoutCachePollution()
    {
        // 解析一次共享的子类 AST：class Child : Target { ... }
        var parserHost = new LangInterpreter();
        var sharedChildBlock = parserHost.Build("""
            class Child : Target {
                public func own() -> string { return "own" }
            }
            """);
        var sharedChildInit = Assert.IsType<ClassInit>(Assert.Single(sharedChildBlock.ImportStatements));
        Assert.True(sharedChildInit.Syntax.UsesColonInheritance);

        // 宿主 1：Target 是 class
        var host1 = new LangInterpreter();
        var baseBlock = host1.Build("class Target { public func hi() -> string { return \"from-class\" } }");
        baseBlock.Run(host1.Manager);
        sharedChildInit.Run(host1.Manager);
        var child1 = Assert.IsType<TypeTemplate>(host1.Manager.GetAny(new LangId("Child")));
        Assert.Equal("Target", child1.ParentClassName);
        Assert.Empty(child1.ImplementsNames);
        Assert.Empty(child1.MixinNames);

        // 宿主 2：Target 是 interface
        var host2 = new LangInterpreter();
        var ifaceBlock = host2.Build("interface Target { func own() -> string }");
        ifaceBlock.Run(host2.Manager);
        sharedChildInit.Run(host2.Manager);
        var child2 = Assert.IsType<TypeTemplate>(host2.Manager.GetAny(new LangId("Child")));
        Assert.Null(child2.ParentClassName);
        Assert.Equal(["Target"], child2.ImplementsNames);
        Assert.Empty(child2.MixinNames);

        // 宿主 3：Target 是 mixin
        var host3 = new LangInterpreter();
        var mixinBlock = host3.Build("mixin Target { public func mix() -> string { return \"from-mixin\" } }");
        mixinBlock.Run(host3.Manager);
        sharedChildInit.Run(host3.Manager);
        var child3 = Assert.IsType<TypeTemplate>(host3.Manager.GetAny(new LangId("Child")));
        Assert.Null(child3.ParentClassName);
        Assert.Empty(child3.ImplementsNames);
        Assert.Equal(["Target"], child3.MixinNames);

        // 共享 AST 依然未被污染
        Assert.Null(sharedChildInit.Syntax.ParentClassName);
        Assert.Empty(sharedChildInit.Syntax.ImplementsNames);
        Assert.Empty(sharedChildInit.Syntax.MixinNames);
    }
}
