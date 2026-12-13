using Old8Lang.LanguageServer.Services;

namespace Old8Lang.Tests.LanguageServer.Services;

/// <summary>
/// LSP 符号表与引用解析回归测试：覆盖冒号继承分类、前向引用、未知符号不猜测及 switch 表达式。
/// </summary>
public class ColonInheritanceAndSwitchLspTests
{
    [Fact]
    public void SymbolTableBuilder_ColonInheritance_ClassifiesKnownSymbolsAndLeavesUnknownUnresolved()
    {
        var code = """
            class Child : Drawable, Logger, Base, ExternalUnknown {
                public func draw() -> string {
                    return switch 1 {
                        case 1 -> "one"
                        default -> "other"
                    }
                }
            }
            class Base {}
            interface Drawable {
                func draw() -> string
            }
            mixin Logger {}
            """;

        var documentManager = new DocumentManager();
        var doc = documentManager.UpdateDocument("file:///colon_lsp_test.old8", code);

        Assert.NotNull(doc.SymbolTable);
        Assert.True(doc.SymbolTable!.TryGetValue("Child", out var childSymbol));
        Assert.Equal("Base", childSymbol.BaseClassName);
        Assert.Equal(["Drawable"], childSymbol.InterfaceNames);
        Assert.Equal(["Logger"], childSymbol.MixinNames);

        // 验证引用位置已登记到基类、接口、mixin 符号
        Assert.True(doc.SymbolTable.TryGetValue("Base", out var baseSymbol));
        Assert.NotEmpty(baseSymbol.References);
        Assert.True(doc.SymbolTable.TryGetValue("Drawable", out var drawableSymbol));
        Assert.NotEmpty(drawableSymbol.References);
        Assert.True(doc.SymbolTable.TryGetValue("Logger", out var loggerSymbol));
        Assert.NotEmpty(loggerSymbol.References);

        // 未知符号不猜测进入任何列表
        Assert.DoesNotContain("ExternalUnknown", childSymbol.InterfaceNames);
        Assert.DoesNotContain("ExternalUnknown", childSymbol.MixinNames);
        Assert.NotEqual("ExternalUnknown", childSymbol.BaseClassName);
    }
}
