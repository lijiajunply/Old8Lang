using Old8Lang.Interpreter;

namespace Old8Lang.Tests.Backends.Compiler.Classes;

/// <summary>
/// IL 模式下的高级类功能测试 - 继承
/// </summary>
public class InheritanceRetainedTests
{


    [Fact]
    public void MultiLevelInheritance_CompilesAndExecutesCorrectly()
    {
        var code = @"
            class Vehicle {
                public speed <- 0
                
                func init(speed:int) {
                    this.speed <- speed
                }
                
                func move() -> string {
                    return ""Moving at "" + this.speed.ToStr() + "" km/h""
                }
            }
            
            class Car extends Vehicle {
                public fuel <- 0
                
                func init(speed:int, fuel:int) {
                    super.init(speed)
                    this.fuel <- fuel
                }
                
                func drive() -> string {
                    return ""Driving with "" + this.fuel.ToStr() + ""L fuel""
                }
            }
            
            class ElectricCar extends Car {
                public battery <- 0
                
                func init(speed:int, fuel:int, battery:int) {
                    super.init(speed, fuel)
                    this.battery <- battery
                }
                
                func charge() -> string {
                    return ""Charging to "" + this.battery.ToStr() + ""%""
                }
            }
            
            ev <- ElectricCar(100, 0, 80)
            Assert.Equal(100, ev.speed)
            Assert.Equal(0, ev.fuel)
            Assert.Equal(80, ev.battery)
            Assert.Equal(""Moving at 100 km/h"", ev.move())
            Assert.Equal(""Driving with 0L fuel"", ev.drive())
            Assert.Equal(""Charging to 80%"", ev.charge())
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }


    [Fact]
    public void InheritanceWithSuperMethodCall_CompilesAndExecutesCorrectly()
    {
        var code = @"
            class Parent {
                func greet() -> string {
                    return ""Hello from Parent""
                }
                
                func process() -> string {
                    return ""Parent processing""
                }
            }
            
            class Child extends Parent {
                func greet() -> string {
                    parentGreeting <- super.greet()
                    return parentGreeting + "" and Child""
                }
                
                func process() -> string {
                    parentResult <- super.process()
                    return parentResult + "" enhanced by Child""
                }
            }
            
            child <- Child()
            Assert.Equal(""Hello from Parent and Child"", child.greet())
            Assert.Equal(""Parent processing enhanced by Child"", child.process())
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }


    [Fact]
    public void InheritanceWithConstructorChaining_CompilesAndExecutesCorrectly()
    {
        var code = @"
            class Grandparent {
                public generation <- 1
                
                func init() {
                    this.generation <- 1
                }
                
                func getGeneration() -> string {
                    return ""Grandparent""
                }
            }
            
            class Parent extends Grandparent {
                public parentField <- ""parent""
                
                func init() {
                    super.init()
                    this.generation <- 2
                }
                
                func getGeneration() -> string {
                    return ""Parent""
                }
            }
            
            class Child extends Parent {
                public childField <- ""child""
                
                func init() {
                    super.init()
                    this.generation <- 3
                }
                
                func getGeneration() -> string {
                    return ""Child""
                }
            }
            
            child <- Child()
            Assert.Equal(3, child.generation)
            Assert.Equal(""parent"", child.parentField)
            Assert.Equal(""child"", child.childField)
            Assert.Equal(""Child"", child.getGeneration())
        ";
        var interpreter = new LangInterpreter();

        var ast = interpreter.Build(code);
        var compiledAction = Old8Lang.Compiler.Compiler.Compile(ast, "test", interpreter);

        var exception = Record.Exception(() => compiledAction());
        Assert.Null(exception);
    }



}
