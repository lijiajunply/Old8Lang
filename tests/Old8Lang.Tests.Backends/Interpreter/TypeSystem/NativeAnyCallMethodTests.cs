using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.TypeSystem;

[Collection("Sequential")]
public class NativeAnyCallMethodTests
{
    [Fact]
    public void NativeAnyLangValue_CallMethod_ReturnsCorrectResult()
    {
        // Arrange
        var customObj = new TestCustomClass { Id = 1, Name = "Test", Value = 1.0 };
        var langValue = LangValueType.ObjToValue(customObj) as AST.Expression.Intermediates.NativeAnyLangValue;

        Assert.NotNull(langValue);

        var manager = new Old8Lang.Interpreter.VariateManager();

        // Act - 调用无参数方法
        var descInstance = new Instance(new LangId("GetDescription"), []);
        var descResult = langValue.Dot(descInstance, manager);

        // Assert
        Assert.IsType<StringLangValue>(descResult);
        var descStr = ((StringLangValue)descResult).Value;
        Assert.Contains("TestCustomClass", descStr);
        Assert.Contains("Id=1", descStr);
        Assert.Contains("Name=Test", descStr);

        // Act - 调用带参数方法
        var addInstance = new Instance(
            new LangId("Add"),
            [new IntLangValue(10), new IntLangValue(20)]
        );
        var addResult = langValue.Dot(addInstance, manager);

        // Assert
        Assert.IsType<IntLangValue>(addResult);
        Assert.Equal(30, ((IntLangValue)addResult).Value);
    }

    private sealed class TestCustomClass
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public double Value { get; set; }
        public string GetDescription() => $"{GetType().Name}: Id={Id}, Name={Name}, Value={Value}";
        public int Add(int a, int b) => a + b;
    }
}
