using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Interpreter.Classes;

/// <summary>
/// 继承和接口解释模式测试
/// </summary>
[Collection("Sequential")]
public class InheritanceRetainedTests
{

    [Fact]
    public void ClassInheritance_MultipleInheritanceLevels_AccessesAncestorMethods()
    {
        // Arrange
        var code = """

                               class Vehicle {
                                   public speed <- 0
                                   public brand <- ""

                                   func init(b:string) {
                                       this.brand <- b
                                   }

                                   func accelerate(amount) {
                                       this.speed <- this.speed + amount
                                   }

                                   func getInfo() -> string {
                                       return this.brand + " vehicle at " + this.speed + " km/h"
                                   }
                               }

                               class Car extends Vehicle {
                                   public doors <- 4

                                   func openDoors() -> string {
                                       return "Opening " + this.doors + " doors"
                                   }

                                   func getInfo() -> string {
                                       return this.brand + " car with " + this.doors + " doors at " + this.speed + " km/h"
                                   }
                               }

                               class SportsCar extends Car {
                                   func accelerate(amount) {
                                       this.speed <- this.speed + amount * 2  // Sports cars accelerate faster
                                   }

                                   func turboBoost() -> string {
                                       this.speed <- this.speed + 50
                                       return "Turbo boost activated!"
                                   }
                               }

                               sportsCar <- SportsCar("Ferrari")
                               sportsCar.doors <- 2
                               sportsCar.accelerate(30)
                               carInfo <- sportsCar.getInfo()
                               turboResult <- sportsCar.turboBoost()
                               finalInfo <- sportsCar.getInfo()
                           
                   """;
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var carInfo = interpreter.Manager.GetValue(new LangId("carInfo"));
        var turboResult = interpreter.Manager.GetValue(new LangId("turboResult"));
        var finalInfo = interpreter.Manager.GetValue(new LangId("finalInfo"));

        Assert.NotNull(carInfo);
        Assert.NotNull(turboResult);
        Assert.NotNull(finalInfo);

        Assert.IsType<StringLangValue>(carInfo);
        Assert.IsType<StringLangValue>(turboResult);
        Assert.IsType<StringLangValue>(finalInfo);

        Assert.Equal("Ferrari car with 2 doors at 60 km/h", ((StringLangValue)carInfo).Value); // 30 * 2 = 60
        Assert.Equal("Turbo boost activated!", ((StringLangValue)turboResult).Value);
        Assert.Equal("Ferrari car with 2 doors at 110 km/h", ((StringLangValue)finalInfo).Value); // 60 + 50 = 110
    }





    [Fact]
    public void ClassInheritance_MethodOverriding_CallsChildMethod()
    {
        // Arrange
        var code = """

                               class Employee {
                                   public name <- ""
                                   public salary <- 0.0

                                   func init(n:string, s:double) {
                                       this.name <- n
                                       this.salary <- s
                                   }

                                   func calculateBonus() -> double {
                                       return this.salary * 0.1  // 10% bonus for regular employee
                                   }

                                   func getInfo() -> string {
                                       return this.name + " earns " + this.salary + " with bonus " + this.calculateBonus()
                                   }
                               }

                               class Manager extends Employee {
                                   private teamSize <- 0

                                   func init(n:string, s:double, team:int) {
                                       this.name <- n
                                       this.salary <- s
                                       this.teamSize <- team
                                   }

                                   func calculateBonus() -> double {
                                       return this.salary * 0.2 + this.teamSize * 100  // 20% bonus + team bonus
                                   }

                                   func getTeamSize() -> int {
                                       return this.teamSize
                                   }

                                   func getInfo() -> string {
                                       return this.name + " (Manager) with team of " + this.teamSize + " earns " + this.salary + " with bonus " + this.calculateBonus()
                                   }
                               }

                               employee <- Employee("John", 50000.0)
                               manager <- Manager("Sarah", 80000.0, 5)

                               employeeInfo <- employee.getInfo()
                               managerInfo <- manager.getInfo()
                               teamSize <- manager.getTeamSize()
                           
                   """;
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var employeeInfo = interpreter.Manager.GetValue(new LangId("employeeInfo"));
        var managerInfo = interpreter.Manager.GetValue(new LangId("managerInfo"));
        var teamSize = interpreter.Manager.GetValue(new LangId("teamSize"));

        Assert.NotNull(employeeInfo);
        Assert.NotNull(managerInfo);
        Assert.NotNull(teamSize);

        Assert.IsType<StringLangValue>(employeeInfo);
        Assert.IsType<StringLangValue>(managerInfo);
        Assert.IsType<IntLangValue>(teamSize);

        Assert.Contains("John earns 50000 with bonus 5000", ((StringLangValue)employeeInfo).Value);
        Assert.Contains("Sarah (Manager) with team of 5 earns 80000", ((StringLangValue)managerInfo).Value);
        Assert.Equal(5, ((IntLangValue)teamSize).Value);
    }

    [Fact]
    public void ClassInheritance_BaseClassConstructor_CalledCorrectly()
    {
        // Arrange
        var code = """

                               class Person {
                                   public name <- ""
                                   public age <- 0

                                   func init(n:string, a:int) {
                                       this.name <- n
                                       this.age <- a
                                   }

                                   func getBasicInfo() -> string {
                                       return this.name + " is " + this.age + " years old"
                                   }
                               }

                               class Student extends Person {
                                   public studentId <- ""
                                   public grade <- 0

                                   func init(n:string, a:int, id:string, g:int) {
                                       this.name <- n  // 直接赋值父类字段
                                       this.age <- a
                                       this.studentId <- id
                                       this.grade <- g
                                   }

                                   func getStudentInfo() -> string {
                                       return this.getBasicInfo() + ", Student ID: " + this.studentId + ", Grade: " + this.grade
                                   }
                               }

                               student <- Student("Alice", 20, "S12345", 10)
                               basicInfo <- student.getBasicInfo()
                               studentInfo <- student.getStudentInfo()
                           
                   """;
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var basicInfo = interpreter.Manager.GetValue(new LangId("basicInfo"));
        var studentInfo = interpreter.Manager.GetValue(new LangId("studentInfo"));

        Assert.NotNull(basicInfo);
        Assert.NotNull(studentInfo);

        Assert.IsType<StringLangValue>(basicInfo);
        Assert.IsType<StringLangValue>(studentInfo);

        Assert.Equal("Alice is 20 years old", ((StringLangValue)basicInfo).Value);
        Assert.Equal("Alice is 20 years old, Student ID: S12345, Grade: 10", ((StringLangValue)studentInfo).Value);
    }


}