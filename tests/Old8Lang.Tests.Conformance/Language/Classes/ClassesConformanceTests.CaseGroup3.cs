using Old8Lang.Tests.Conformance.Infrastructure;

namespace Old8Lang.Tests.Conformance.Language.Classes;

/// <summary>
/// 类、继承、接口、mixin、泛型类、运算符重载与枚举语法族（SYN-OOP-001..007）公共行为契约。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public partial class ClassesConformanceTests
{

    private static ConformanceCase[] CaseGroup3() =>
    [
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N4",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:normal", "SYN-OOP-005:explicit_instantiation", "SYN-OOP-005:inferred_instantiation"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Box<T> {
                    public value:T
                }

                class NumericBox<T> where T: int {
                    public value:T
                }

                class Pair<K, V> {
                    public key:K
                    public value:V
                }

                class Wrapper<T> {
                    public content:T
                }

                class Container<T> {
                    public data:T

                    func init(d:T) -> void {
                        this.data <- d
                    }

                    func getData() -> T {
                        return this.data
                    }
                }

                class BoxHolder<T> {
                    public box:Box<T>

                    func init(v:T) -> void {
                        this.box <- Box<T>()
                        this.box.value <- v
                    }

                    func getBoxedValue() -> T {
                        return this.box.value
                    }
                }

                class Level1<T> {
                    public value:T

                    func init(v:T) -> void {
                        this.value <- v
                    }
                }

                class Level2<T> {
                    public level1:Level1<T>

                    func init(v:T) -> void {
                        this.level1 <- Level1<T>(v)
                    }
                }

                class Level3<T> {
                    public level2:Level2<T>

                    func init(v:T) -> void {
                        this.level2 <- Level2<T>(v)
                    }

                    func getValue() -> T {
                        return this.level2.level1.value
                    }
                }

                numeric <- NumericBox<int>()
                numeric.value <- 42

                boxInt <- Box<int>()
                boxInt.value <- 42
                boxStr <- Box<string>()
                boxStr.value <- "Hello Generic"

                intBox <- Box<int>()
                intBox.value <- 42
                stringBox <- Box<string>()
                stringBox.value <- "Test"

                box1 <- Box<int>()
                box1.value <- 10
                box2 <- Box<int>()
                box2.value <- 20
                box3 <- Box<int>()
                box3.value <- 30

                pair1 <- Pair<string, int>()
                pair1.key <- "age"
                pair1.value <- 30
                pair2 <- Pair<int, string>()
                pair2.key <- 100
                pair2.value <- "score"

                innerPair <- Pair<string, int>()
                innerPair.key <- "age"
                innerPair.value <- 25
                outerPair <- Container<Pair<string, int>>(innerPair)

                intContainer <- Container<int>(42)
                doubleContainer <- Container<double>(3.14)

                innerWrapper <- Wrapper<int>()
                innerWrapper.content <- 100
                outerWrapper <- Wrapper<Wrapper<int>>()
                outerWrapper.content <- innerWrapper

                boxed <- BoxHolder<int>(42)
                nestedInt <- Container<int>(42)
                nestedContainer <- Container<Container<int>>(nestedInt)
                level3 <- Level3<string>("nested")

                PrintLine(numeric.value.ToStr() + "," + boxInt.value.ToStr() + "," + boxStr.value + "," + intBox.value.ToStr() + "," + stringBox.value)
                PrintLine((box1.value + box2.value + box3.value).ToStr() + "," + pair1.key + "," + pair1.value.ToStr() + "," + pair2.key.ToStr() + "," + pair2.value)
                PrintLine(intContainer.getData().ToStr() + "," + doubleContainer.getData().ToStr() + "," + outerPair.getData().key + "," + outerPair.getData().value.ToStr())
                PrintLine(outerWrapper.content.content.ToStr() + "," + boxed.getBoxedValue().ToStr() + "," + nestedContainer.getData().getData().ToStr() + "," + level3.getValue())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "42,42,Hello Generic,42,Test\n60,age,30,100,score\n42,3.14,age,25\n100,42,42,nested\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N5",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:normal", "SYN-OOP-005:explicit_instantiation"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Box<T> {
                    public value:T
                }

                class Container<T> {
                    public data:T
                }

                class ArrayWrapper<T> {
                    public data:object
                }

                func createBox<T>(val:T) -> object {
                    box <- Box<T>()
                    box.value <- val
                    return box
                }

                func wrap<T>(value:T) -> object {
                    container <- Container<T>()
                    container.data <- value
                    return container
                }

                func unwrap<T>(container:object) -> T {
                    return container.data
                }

                func createPair<T>(key:string, value:T) -> object {
                    result <- {"key": key, "value": value}
                    return result
                }

                intBox <- createBox<int>(42)
                strBox <- createBox<string>("test")
                wrappedInt <- wrap<int>(7)
                wrappedText <- wrap<string>("hi")

                intWrapper <- ArrayWrapper<int>()
                arr1 <- [1, 2, 3, 4, 5]
                intWrapper.data <- arr1
                stringWrapper <- ArrayWrapper<string>()
                arr2 <- ["a", "b", "c"]
                stringWrapper.data <- arr2
                temp1 <- intWrapper.data
                temp2 <- stringWrapper.data

                intPair <- createPair<int>("age", 25)
                stringPair <- createPair<string>("name", "Alice")

                PrintLine(intBox.value.ToStr() + "," + strBox.value)
                PrintLine(unwrap<int>(wrappedInt).ToStr() + "," + unwrap<string>(wrappedText))
                PrintLine(temp1[2].ToStr() + "," + temp2[1])
                PrintLine(intPair["value"].ToStr() + "," + stringPair["value"])

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "42,test\n7,hi\n3,b\n25,Alice\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N6",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:nullable_generic_field", "SYN-OOP-005:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Container<T?> {
                    public value:T?

                    func init(v:T?) -> void {
                        this.value <- v
                    }

                    func hasValue() -> bool {
                        return this.value != null
                    }

                    func getValue() -> string {
                        if this.value == null {
                            return "no value"
                        } else {
                            return this.value.ToStr()
                        }
                    }
                }

                class Pair<K?, V?> {
                    public key:K?
                    public value:V?

                    func init(k:K?, v:V?) -> void {
                        this.key <- k
                        this.value <- v
                    }

                    func toString() -> string {
                        keyStr <- "null"
                        valueStr <- "null"
                        if this.key != null {
                            keyStr <- this.key.ToStr()
                        }
                        if this.value != null {
                            valueStr <- this.value.ToStr()
                        }
                        return keyStr + ":" + valueStr
                    }
                }

                class Box<T?> {
                    public value:T?

                    func init(v:T?) -> void {
                        this.value <- v
                    }

                    func hasValue() -> bool {
                        return this.value != null
                    }

                    func getValue() -> T? {
                        return this.value
                    }
                }

                class NullableList<T?> {
                    public items:list

                    func init() -> void {
                        this.items <- {}
                    }

                    func add(item:T?) -> void {
                        this.items.Add(item)
                    }

                    func get(index:int) -> T? {
                        return this.items[index]
                    }

                    func count() -> int {
                        return this.items.Count()
                    }

                    func countNonNull() -> int {
                        count <- 0
                        for item in this.items {
                            if item != null {
                                count <- count + 1
                            }
                        }
                        return count
                    }
                }

                container1 <- Container<int?>(null)
                container2 <- Container<int?>(100)
                boxValue <- Box<int?>(7)
                boxNull <- Box<int?>(null)

                pair1 <- Pair<int?, string?>(1, "one")
                pair2 <- Pair<int?, string?>(null, "two")
                pair3 <- Pair<int?, string?>(3, null)
                pair4 <- Pair<int?, string?>(null, null)

                list <- NullableList<int?>()
                list.add(1)
                list.add(null)
                list.add(3)
                list.add(null)
                list.add(5)

                PrintLine(container1.hasValue().ToStr() + "," + container2.hasValue().ToStr() + "," + container2.getValue())
                PrintLine(pair1.toString() + "|" + pair2.toString() + "|" + pair3.toString() + "|" + pair4.toString())
                PrintLine(boxValue.hasValue().ToStr() + "," + boxValue.getValue().ToStr() + "," + boxNull.hasValue().ToStr())
                PrintLine(list.count().ToStr() + "," + list.countNonNull().ToStr() + "," + list.get(0).ToStr() + "," + (list.get(1) == null).ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "false,true,100\n1:one|null:two|3:null|null:null\ntrue,7,false\n5,3,1,true\n")
        },
    ];
}
