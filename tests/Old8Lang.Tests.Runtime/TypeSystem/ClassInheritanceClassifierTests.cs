using Old8Lang.AST.Expression;
using Old8Lang.AST.Statement;
using Old8Lang.Error;
using Old8Lang.TypeSystem;

namespace Old8Lang.Tests.Runtime.TypeSystem;

/// <summary>
/// 冒号继承列表共享分类器单元测试（独立于后端，覆盖分类、顺序、错误处理与多上下文隔离）。
/// </summary>
public class ClassInheritanceClassifierTests
{
    private static ClassSyntax CreateColonSyntax(
        string className,
        List<BaseTypeReference> refs,
        List<GenericParameter>? genericParams = null) =>
        new(
            className,
            new BlockStatement([]),
            genericParameters: genericParams,
            baseTypeReferences: refs,
            inheritanceSyntaxKind: ClassInheritanceSyntaxKind.Colon);

    [Fact]
    public void Classify_MixedOrder_PreservesPerKindSourceOrderAndSingleBase()
    {
        var syntax = CreateColonSyntax("Child", [
            new BaseTypeReference("I1", null, new SourcePosition(1, 15)),
            new BaseTypeReference("M2", null, new SourcePosition(1, 19)),
            new BaseTypeReference("Base", null, new SourcePosition(1, 23)),
            new BaseTypeReference("I2", null, new SourcePosition(1, 29)),
            new BaseTypeReference("M1", null, new SourcePosition(1, 33))
        ]);

        var symbols = new Dictionary<string, ResolvedInheritableSymbol>
        {
            ["Base"] = new(InheritableSymbolKind.Class, "Base"),
            ["I1"] = new(InheritableSymbolKind.Interface, "I1"),
            ["I2"] = new(InheritableSymbolKind.Interface, "I2"),
            ["M1"] = new(InheritableSymbolKind.Mixin, "M1"),
            ["M2"] = new(InheritableSymbolKind.Mixin, "M2")
        };

        var result = ClassInheritanceClassifier.Classify(
            syntax,
            name => symbols.TryGetValue(name, out var s) ? s : new(InheritableSymbolKind.Unknown, name));

        Assert.Equal("Base", result.ParentClassName);
        Assert.Equal(["I1", "I2"], result.ImplementsNames);
        Assert.Equal(["M2", "M1"], result.MixinNames);
    }

    [Fact]
    public void Classify_SameAstAcrossDifferentContexts_ProducesIsolatedResultsWithoutMutatingAst()
    {
        var syntax = CreateColonSyntax("Child", [
            new BaseTypeReference("Target", null, new SourcePosition(1, 15))
        ]);

        var asClass = ClassInheritanceClassifier.Classify(
            syntax,
            _ => new(InheritableSymbolKind.Class, "Target"));
        var asInterface = ClassInheritanceClassifier.Classify(
            syntax,
            _ => new(InheritableSymbolKind.Interface, "Target"));
        var asMixin = ClassInheritanceClassifier.Classify(
            syntax,
            _ => new(InheritableSymbolKind.Mixin, "Target"));

        Assert.Equal("Target", asClass.ParentClassName);
        Assert.Empty(asClass.ImplementsNames);
        Assert.Empty(asClass.MixinNames);

        Assert.Null(asInterface.ParentClassName);
        Assert.Equal(["Target"], asInterface.ImplementsNames);
        Assert.Empty(asInterface.MixinNames);

        Assert.Null(asMixin.ParentClassName);
        Assert.Empty(asMixin.ImplementsNames);
        Assert.Equal(["Target"], asMixin.MixinNames);

        // 共享 AST 保持未被污染
        Assert.Null(syntax.ParentClassName);
        Assert.Empty(syntax.ImplementsNames);
        Assert.Empty(syntax.MixinNames);
    }

    [Fact]
    public void Classify_MultipleBaseClasses_ThrowsTypeErrorAtSecondBase()
    {
        var syntax = CreateColonSyntax("Child", [
            new BaseTypeReference("Base1", null, new SourcePosition(2, 10)),
            new BaseTypeReference("Base2", null, new SourcePosition(2, 17))
        ]);

        var ex = Assert.Throws<TypeError>(() => ClassInheritanceClassifier.Classify(
            syntax,
            name => new(InheritableSymbolKind.Class, name)));

        Assert.Equal(2, ex.Position.Line);
        Assert.Contains("多个基类", ex.Message);
    }

    [Fact]
    public void Classify_DuplicateReference_ThrowsTypeError()
    {
        var syntax = CreateColonSyntax("Child", [
            new BaseTypeReference("I1", null, new SourcePosition(3, 10)),
            new BaseTypeReference("I1", null, new SourcePosition(3, 14))
        ]);

        var ex = Assert.Throws<TypeError>(() => ClassInheritanceClassifier.Classify(
            syntax,
            name => new(InheritableSymbolKind.Interface, name)));

        Assert.Equal(3, ex.Position.Line);
        Assert.Contains("重复", ex.Message);
    }

    [Fact]
    public void Classify_UnknownOrNonInheritableOrSelfInheritance_ThrowsTypeError()
    {
        var unknownSyntax = CreateColonSyntax("Child", [
            new BaseTypeReference("Missing", null, new SourcePosition(4, 10))
        ]);
        var exUnknown = Assert.Throws<TypeError>(() => ClassInheritanceClassifier.Classify(
            unknownSyntax,
            name => new(InheritableSymbolKind.Unknown, name)));
        Assert.Contains("未知类型", exUnknown.Message);

        var nonInheritableSyntax = CreateColonSyntax("Child", [
            new BaseTypeReference("MyEnum", null, new SourcePosition(5, 10))
        ]);
        var exNon = Assert.Throws<TypeError>(() => ClassInheritanceClassifier.Classify(
            nonInheritableSyntax,
            name => new(InheritableSymbolKind.NonInheritable, name)));
        Assert.Contains("不可作为", exNon.Message);

        var selfSyntax = CreateColonSyntax("Child", [
            new BaseTypeReference("Child", null, new SourcePosition(6, 10))
        ]);
        var exSelf = Assert.Throws<TypeError>(() => ClassInheritanceClassifier.Classify(
            selfSyntax,
            name => new(InheritableSymbolKind.Class, name)));
        Assert.Contains("循环继承", exSelf.Message);
    }

    [Fact]
    public void Classify_GenericRules_HandledConsistently()
    {
        // 泛型子类继承带实参泛型基类
        var genericChild = CreateColonSyntax(
            "SubBox",
            [new BaseTypeReference("Box", ["T"], new SourcePosition(1, 20))],
            [new GenericParameter("T")]);
        var res1 = ClassInheritanceClassifier.Classify(
            genericChild,
            name => new(InheritableSymbolKind.Class, name, IsGeneric: true, GenericParameterCount: 1));
        Assert.Equal("Box", res1.ParentClassName);
        Assert.Equal(["T"], res1.ParentGenericTypeParameters);

        // 非泛型子类继承带实参泛型基类 -> 拒绝
        var nonGenericChild = CreateColonSyntax(
            "IntBox",
            [new BaseTypeReference("Box", ["int"], new SourcePosition(2, 20))]);
        Assert.Throws<TypeError>(() => ClassInheritanceClassifier.Classify(
            nonGenericChild,
            name => new(InheritableSymbolKind.Class, name, IsGeneric: true, GenericParameterCount: 1)));

        // 接口带泛型实参 -> 拒绝（不默默丢弃）
        var genericInterfaceRef = CreateColonSyntax(
            "Impl",
            [new BaseTypeReference("IComparable", ["T"], new SourcePosition(3, 20))],
            [new GenericParameter("T")]);
        Assert.Throws<TypeError>(() => ClassInheritanceClassifier.Classify(
            genericInterfaceRef,
            name => new(InheritableSymbolKind.Interface, name)));

        // Mixin 带泛型实参 -> 拒绝
        var genericMixinRef = CreateColonSyntax(
            "Mixed",
            [new BaseTypeReference("Logger", ["T"], new SourcePosition(4, 20))],
            [new GenericParameter("T")]);
        Assert.Throws<TypeError>(() => ClassInheritanceClassifier.Classify(
            genericMixinRef,
            name => new(InheritableSymbolKind.Mixin, name)));
    }
}
