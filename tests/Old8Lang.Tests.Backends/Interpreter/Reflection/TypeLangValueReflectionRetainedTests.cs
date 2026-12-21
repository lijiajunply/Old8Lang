using Old8Lang.AST;
using Old8Lang.AST.Expression;
using Old8Lang.AST.Expression.Value;
using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Interpreter.Reflection;

/// <summary>
/// TypeLangValue 反射系统测试（解释器模式）
/// 测试 TypeLangValue 与反射系统的集成
/// </summary>
public class TypeLangValueReflectionRetainedTests
{
    #region GetType 测试


    [Fact]
    public void GetType_WithNonExistentType_ThrowsError()
    {
        // Arrange
        var code = @"
            personType <- GetType(""NonExistentClass"")
        ";
        var interpreter = new LangInterpreter();

        // Act & Assert
        var ast = interpreter.Build(code);
        Assert.Throws<Old8Lang.Error.InvalidOperationError>(() => ast.Run(interpreter.Manager));
    }

    #endregion

    #region GetAllTypes 测试


    #endregion

    #region TypeOf 测试


    #endregion

    #region TypeLangValue.GetMethodNames 测试


    #endregion

    #region TypeLangValue.GetFieldNames 测试


    #endregion

    #region TypeLangValue.CreateInstance 测试

    [Fact]
    public void TypeLangValue_CreateInstance_CreatesValidInstance()
    {
        // Arrange
        var code = @"
            class Person {
                public name <- ""default""
                public func init(n) {
                    name <- n
                }
            }
            personType <- GetType(""Person"")
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        var typeValue = interpreter.Manager.GetValue(new LangId("personType")) as TypeLangValue;
        Assert.NotNull(typeValue); Assert.NotSame(null, typeValue);

        var nameArg = new StringLangValue("Alice");
        var args = new List<LangExpression> { nameArg };
        var instance = typeValue.CreateInstance(interpreter.Manager, args);

        // Assert
        Assert.NotNull(instance); Assert.NotSame(null, instance);
        Assert.Equal("Person", instance.ClassId.IdName);
    }

    #endregion

    #region TypeLangValue.IsAssignableFrom 测试



    #endregion

    #region TypeLangValue.GetBaseType 测试



    #endregion

    #region TypeLangValue.GetInterfaces 测试


    #endregion

    #region GetTypeInfo 测试


    #endregion

    #region 类型属性测试


    [Fact]
    public void TypeLangValue_IsInterface_ReturnsTrue()
    {
        // Arrange
        var code = @"
            interface IDrawable {
                public func draw()
            }
            drawableType <- GetType(""IDrawable"")
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        var typeValue = interpreter.Manager.GetValue(new LangId("drawableType")) as TypeLangValue;
        Assert.NotNull(typeValue); Assert.NotSame(null, typeValue);

        var isInterface = typeValue.IsInterface(interpreter.Manager);

        // Assert
        Assert.Equal(true, isInterface);
    }



    #endregion
}
