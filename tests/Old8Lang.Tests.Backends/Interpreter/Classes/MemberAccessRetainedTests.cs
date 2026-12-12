using Old8Lang.AST.Expression;
using Old8Lang.Interpreter;
using Old8Lang.AST.Expression.Value;

namespace Old8Lang.Tests.Interpreter.Classes;

/// <summary>
/// 成员访问解释模式测试
/// </summary>
[Collection("Sequential")]
public class MemberAccessRetainedTests
{





    [Fact]
    public void MemberAccess_StaticMember_AccessesClassLevelMember()
    {
        // Arrange
        var code = @"
            class Counter {
                static count <- 0
                public instanceId <- 0

                func init() {
                    Counter.count <- Counter.count + 1
                    this.instanceId <- count
                }

                static func GetCount() -> int {
                    return Counter.count
                }

                static func Reset() {
                    Counter.count <- 0
                }
            }

            counter1 <- Counter()
            counter2 <- Counter()

            totalCount1 <- Counter.GetCount()
            id1 <- counter1.instanceId
            id2 <- counter2.instanceId

            Counter.Reset()
            totalCount2 <- Counter.GetCount()
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var totalCount1 = interpreter.Manager.GetValue(new LangId("totalCount1"));
        var id1 = interpreter.Manager.GetValue(new LangId("id1"));
        var id2 = interpreter.Manager.GetValue(new LangId("id2"));
        var totalCount2 = interpreter.Manager.GetValue(new LangId("totalCount2"));

        Assert.NotNull(totalCount1);
        Assert.IsType<IntLangValue>(totalCount1);
        Assert.Equal(2, ((IntLangValue)totalCount1).Value);

        Assert.NotNull(id1);
        Assert.IsType<IntLangValue>(id1);
        Assert.Equal(1, ((IntLangValue)id1).Value);

        Assert.NotNull(id2);
        Assert.IsType<IntLangValue>(id2);
        Assert.Equal(2, ((IntLangValue)id2).Value);

        Assert.NotNull(totalCount2);
        Assert.IsType<IntLangValue>(totalCount2);
        Assert.Equal(0, ((IntLangValue)totalCount2).Value);
    }






    [Fact]
    public void MemberAccess_WithCollections_AccessesCollectionMembers()
    {
        // Arrange
        var code = """

                               class Library {
                                   public books <- {}
                                   public members <- []

                                   func init() {
                                       this.books <- {
                                           {"title": "1984", "author": "Orwell", "year": 1949},
                                           {"title": "Brave New World", "author": "Huxley", "year": 1932},
                                           {"title": "Fahrenheit 451", "author": "Bradbury", "year": 1953}
                                       }
                                       this.members <- ["Alice", "Bob", "Charlie"]
                                   }

                                   func GetBook(index:int) -> any {
                                       return this.books[index]
                                   }

                                   func AddBook(title:string, author:string, year:int) {
                                       this.books.Add({"title": title, "author": author, "year": year})
                                   }

                                   func GetMemberCount() -> int {
                                       return len(this.members)
                                   }

                                   func GetBookTitles() -> list {
                                       titles <- {}
                                       for book in this.books {
                                           titles.Add(book["title"])
                                       }
                                       return titles
                                   }
                               }

                               library <- Library()
                               book1 <- library.GetBook(0)
                               title1 <- book1["title"]
                               author1 <- book1["author"]

                               library.AddBook("Animal Farm", "Orwell", 1945)
                               totalBooks <- len(library.books)

                               memberCount <- library.GetMemberCount()
                               allTitles <- library.GetBookTitles()
                           
                   """;
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var title1 = interpreter.Manager.GetValue(new LangId("title1"));
        var author1 = interpreter.Manager.GetValue(new LangId("author1"));
        var totalBooks = interpreter.Manager.GetValue(new LangId("totalBooks"));
        var memberCount = interpreter.Manager.GetValue(new LangId("memberCount"));

        Assert.NotNull(title1);
        Assert.IsType<StringLangValue>(title1);
        Assert.Equal("1984", ((StringLangValue)title1).Value);

        Assert.NotNull(author1);
        Assert.IsType<StringLangValue>(author1);
        Assert.Equal("Orwell", ((StringLangValue)author1).Value);

        Assert.NotNull(totalBooks);
        Assert.IsType<IntLangValue>(totalBooks);
        Assert.Equal(4, ((IntLangValue)totalBooks).Value);

        Assert.NotNull(memberCount);
        Assert.IsType<IntLangValue>(memberCount);
        Assert.Equal(3, ((IntLangValue)memberCount).Value);
    }

    [Fact]
    public void MemberAccess_WithInheritance_AccessesInheritedMembers()
    {
        // Arrange
        var code = @"
            class Vehicle {
                public brand <- """"
                public model <- """"
                public year <- 0

                func init(brand:string, model:string, year:int) {
                    this.brand <- brand
                    this.model <- model
                    this.year <- year
                }

                func GetInfo() -> string {
                    return year.ToStr() + "" "" + brand + "" "" + model
                }
            }

            class Car extends Vehicle {
                public doors <- 0
                public fuelType <- """"

                func init(brand:string, model:string, year:int, doors:int, fuelType:string) {
                    super.init(brand, model, year)
                    this.doors <- doors
                    this.fuelType <- fuelType
                }

                func GetCarInfo() -> string {
                    return GetInfo() + "" ("" + doors.ToStr() + "" doors, "" + fuelType + "")""
                }
            }

            car <- Car(""Toyota"", ""Camry"", 2022, 4, ""gasoline"")
            vehicleInfo <- car.GetInfo()
            carInfo <- car.GetCarInfo()
            brand <- car.brand
            doors <- car.doors
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var vehicleInfo = interpreter.Manager.GetValue(new LangId("vehicleInfo"));
        var carInfo = interpreter.Manager.GetValue(new LangId("carInfo"));
        var brand = interpreter.Manager.GetValue(new LangId("brand"));
        var doors = interpreter.Manager.GetValue(new LangId("doors"));

        Assert.NotNull(vehicleInfo);
        Assert.IsType<StringLangValue>(vehicleInfo);
        Assert.Equal("2022 Toyota Camry", ((StringLangValue)vehicleInfo).Value);

        Assert.NotNull(carInfo);
        Assert.IsType<StringLangValue>(carInfo);
        Assert.Equal("2022 Toyota Camry (4 doors, gasoline)", ((StringLangValue)carInfo).Value);

        Assert.NotNull(brand);
        Assert.IsType<StringLangValue>(brand);
        Assert.Equal("Toyota", ((StringLangValue)brand).Value);

        Assert.NotNull(doors);
        Assert.IsType<IntLangValue>(doors);
        Assert.Equal(4, ((IntLangValue)doors).Value);
    }


    [Fact]
    public void MemberAccess_WithDynamicProperties_HandlesRuntimePropertyAccess()
    {
        // Arrange
        var code = @"
            class DynamicObject {
                public properties

                func init() {
                    this.properties <- dict()
                }

                func SetProperty(name:string, value:any) {
                    properties[name] <- value
                }

                func GetProperty(name:string) -> any {
                    return properties[name]
                }

                func HasProperty(name:string) -> bool {
                    return properties.ContainsKey(name)
                }

                func GetAllProperties() -> any {
                    return properties
                }
            }

            dynamicObj <- DynamicObject()
            dynamicObj.SetProperty(""name"", ""Dynamic"")
            dynamicObj.SetProperty(""value"", 42)
            dynamicObj.SetProperty(""isActive"", true)

            hasName <- dynamicObj.HasProperty(""name"")
            hasMissing <- dynamicObj.HasProperty(""missing"")

            nameValue <- dynamicObj.GetProperty(""name"")
            valueValue <- dynamicObj.GetProperty(""value"")
            isActiveValue <- dynamicObj.GetProperty(""isActive"")
        ";
        var interpreter = new LangInterpreter();

        // Act
        var ast = interpreter.Build(code);
        ast.Run(interpreter.Manager);

        // Assert
        var hasName = interpreter.Manager.GetValue(new LangId("hasName"));
        var hasMissing = interpreter.Manager.GetValue(new LangId("hasMissing"));
        var nameValue = interpreter.Manager.GetValue(new LangId("nameValue"));
        var valueValue = interpreter.Manager.GetValue(new LangId("valueValue"));
        var isActiveValue = interpreter.Manager.GetValue(new LangId("isActiveValue"));

        Assert.NotNull(hasName);
        Assert.IsType<BoolLangValue>(hasName);
        Assert.True(((BoolLangValue)hasName).Value);

        Assert.NotNull(hasMissing);
        Assert.IsType<BoolLangValue>(hasMissing);
        Assert.False(((BoolLangValue)hasMissing).Value);

        Assert.NotNull(nameValue);
        Assert.IsType<StringLangValue>(nameValue);
        Assert.Equal("Dynamic", ((StringLangValue)nameValue).Value);

        Assert.NotNull(valueValue);
        Assert.IsType<IntLangValue>(valueValue);
        Assert.Equal(42, ((IntLangValue)valueValue).Value);

        Assert.NotNull(isActiveValue);
        Assert.IsType<BoolLangValue>(isActiveValue);
        Assert.True(((BoolLangValue)isActiveValue).Value);
    }
}
