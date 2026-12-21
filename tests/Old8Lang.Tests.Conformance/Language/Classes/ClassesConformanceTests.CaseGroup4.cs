using Old8Lang.Tests.Conformance.Infrastructure;

namespace Old8Lang.Tests.Conformance.Language.Classes;

/// <summary>
/// 类、继承、接口、mixin、泛型类、运算符重载与枚举语法族（SYN-OOP-001..007）公共行为契约。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public partial class ClassesConformanceTests
{

    private static ConformanceCase[] CaseGroup4() =>
    [
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N7",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:normal", "SYN-OOP-005:explicit_instantiation"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Matrix<T> {
                    public rows:list

                    func init() -> void {
                        this.rows <- {}
                    }

                    func addRow(row:list) -> void {
                        this.rows.Add(row)
                    }

                    func get(row:int, col:int) -> T {
                        rowData <- this.rows[row]
                        return rowData[col]
                    }

                    func rowCount() -> int {
                        return this.rows.Count()
                    }
                }

                class GroupedData<K, V> {
                    public groups:dict

                    func init() {
                        this.groups <- dict()
                    }

                    func addToGroup(key:K, value:V) -> void {
                        if this.groups.ContainsKey(key) {
                            group1 <- this.groups[key]
                            group1.Add(value)
                        } else {
                            newGroup <- {}
                            newGroup.Add(value)
                            this.groups[key] <- newGroup
                        }
                    }

                    func getGroup(key:K) -> list {
                        return this.groups[key]
                    }

                    func groupCount() -> int {
                        return this.groups.Count()
                    }
                }

                class DataStore<K, V> {
                    public records:list

                    func init() -> void {
                        this.records <- {}
                    }

                    func addRecord(item:dict) -> void {
                        this.records.Add(item)
                    }

                    func getRecord(index:int) -> dict {
                        return this.records[index]
                    }

                    func recordCount() -> int {
                        return this.records.Count()
                    }
                }

                func createNestedList<T>() -> list {
                    outer <- {}
                    inner1 <- {}
                    inner2 <- {}
                    outer.Add(inner1)
                    outer.Add(inner2)
                    return outer
                }

                func flattenList<T>(nestedList:list) -> list {
                    result <- {}
                    for innerList in nestedList {
                        for item in innerList {
                            result.Add(item)
                        }
                    }
                    return result
                }

                matrix <- Matrix<int>()
                row1 <- {1, 2, 3}
                row2 <- {4, 5, 6}
                matrix.addRow(row1)
                matrix.addRow(row2)

                data <- GroupedData<string, int>()
                data.addToGroup("A", 1)
                data.addToGroup("A", 2)
                data.addToGroup("B", 3)
                data.addToGroup("A", 4)

                store <- DataStore<string, int>()
                record1 <- {"a": 1, "b": 2}
                record2 <- {"c": 3, "d": 4}
                store.addRecord(record1)
                store.addRecord(record2)
                r1 <- store.getRecord(0)
                r2 <- store.getRecord(1)

                nested <- createNestedList<int>()
                flattened <- flattenList<int>({{1, 2}, {3, 4}, {5, 6}})
                groupA <- data.getGroup("A")
                groupB <- data.getGroup("B")

                PrintLine(matrix.get(0, 0).ToStr() + "," + matrix.get(0, 2).ToStr() + "," + matrix.get(1, 1).ToStr() + "," + matrix.rowCount().ToStr())
                PrintLine(flattened.Count().ToStr() + "," + flattened[0].ToStr() + "," + flattened[5].ToStr())
                PrintLine(groupA.Count().ToStr() + "," + groupB.Count().ToStr() + "," + data.groupCount().ToStr())
                PrintLine(r1["a"].ToStr() + "," + r2["c"].ToStr() + "," + store.recordCount().ToStr() + "," + nested.Count().ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "1,3,5,2\n6,1,6\n3,1,2\n1,3,2,2\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N6",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal", "SYN-OOP-001:public_private_static"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Counter {
                    public static count:int <- 0

                    public func init() -> void {
                        Counter.count <- Counter.count + 1
                    }
                }

                class Math {
                    public static func add(a:int, b:int) -> int {
                        return a + b
                    }

                    public static func multiply(a:int, b:int) -> int {
                        return a * b
                    }
                }

                class Config {
                    public static appName:string <- "MyApp"
                    public static version:string <- "1.0"

                    public func getInfo() -> string {
                        return Config.appName + " v" + Config.version
                    }
                }

                class Logger {
                    private static logCount:int <- 0

                    public static func log(message:string) -> void {
                        Logger.logCount <- Logger.logCount + 1
                        PrintLine("[" + Logger.logCount.ToStr() + "] " + message)
                    }

                    public static func getLogCount() -> int {
                        return Logger.logCount
                    }
                }

                class Person {
                    private name:string
                    private age:int

                    private func init(n:string, a:int) -> void {
                        this.name <- n
                        this.age <- a
                    }

                    public static func create(n:string, a:int) -> Person {
                        return Person(n, a)
                    }

                    public func getName() -> string {
                        return this.name
                    }

                    public func getAge() -> int {
                        return this.age
                    }
                }

                class Constants {
                    public static PI:double <- 3.14159
                    public static E:double <- 2.71828
                    public static MAX_SIZE:int <- 100
                }

                class StringUtils {
                    public static func reverse(str:string) -> string {
                        result <- ""
                        for i in [str.Length - 1~0] {
                            result <- result + str[i]
                        }
                        return result
                    }

                    public static func toUpperCase(str:string) -> string {
                        return str.ToUpper()
                    }

                    public static func toLowerCase(str:string) -> string {
                        return str.ToLower()
                    }
                }

                class Singleton {
                    private static instance:Singleton? <- null
                    private value:int

                    private func init() -> void {
                        this.value <- 42
                    }

                    public static func getInstance() -> Singleton {
                        if Singleton.instance == null {
                            Singleton.instance <- Singleton()
                        }
                        return Singleton.instance
                    }

                    public func getValue() -> int {
                        return this.value
                    }
                }

                obj1 <- Counter()
                obj2 <- Counter()
                obj3 <- Counter()

                Logger.log("First message")
                Logger.log("Second message")
                Logger.log("Third message")

                person <- Person.create("Alice", 25)
                objA <- Singleton.getInstance()
                objB <- Singleton.getInstance()
                objC <- Config()
                infoBefore <- objC.getInfo()
                Config.version <- "2.0"
                objD <- Config()

                PrintLine(Counter.count.ToStr() + "," + Math.add(10, 20).ToStr() + "," + Math.multiply(5, 6).ToStr() + "," + infoBefore + "," + objD.getInfo())
                PrintLine(Logger.getLogCount().ToStr() + "," + person.getName() + "," + person.getAge().ToStr())
                PrintLine((Constants.PI * 2).ToStr() + "," + (Constants.E + 1).ToStr() + "," + (Constants.MAX_SIZE / 2).ToStr())
                PrintLine(StringUtils.reverse("hello") + "," + StringUtils.toUpperCase("hello") + "," + StringUtils.toLowerCase("HELLO"))
                PrintLine(objA.getValue().ToStr() + "," + objB.getValue().ToStr())

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "[1] First message\n[2] Second message\n[3] Third message\n3,30,30,MyApp v1.0,MyApp v2.0\n3,Alice,25\n6.28318,3.71828,50\nolleh,HELLO,hello\n42,42\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N8",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal", "SYN-OOP-001:public_private_static"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class AccessMods {
                    public pub <- 100
                    private priv <- 200
                    protected prot <- 300
                    static stat <- 400
                    func Sum() -> int {
                        total <- this.pub + this.priv
                        total <- total + this.prot
                        return total + this.stat
                    }
                    static func GetStat() -> int { return AccessMods.stat }
                }
                class 计数器 {
                    public 名称:string <- ""
                    func init(n:string) -> void { this.名称 <- n }
                    func 增加(x:int) -> int { return x + 1 }
                }
                a <- AccessMods()
                c <- 计数器("测试")
                PrintLine($"{a.pub},{a.Sum()},{AccessMods.GetStat()},{c.名称},{c.增加(41)},{Type(a)}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "100,1000,400,测试,42,AccessMods\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N11",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class SB {
                    private content <- ""
                    func Append(text:string) -> SB {
                        this.content <- this.content + text
                        return this
                    }
                    func AppendLine(text:string) -> SB {
                        this.content <- this.content + text + "|"
                        return this
                    }
                    func ToString2() -> string { return this.content }
                }
                class MathOps2 {
                    public result:double <- 1.0
                    func Power(base:double, exponent:int) -> double {
                        this.result <- 1.0
                        for i <- 1, i <= exponent, i++ {
                            this.result <- this.result * base
                        }
                        return this.result
                    }
                }
                class DynBag {
                    public props
                    func init() -> void { this.props <- dict() }
                    func Set(name:string, value:any) -> void { this.props[name] <- value }
                    func Has(name:string) -> bool { return this.props.ContainsKey(name) }
                }
                b <- SB()
                chain <- b.Append("Hello").AppendLine(" World").Append("!").ToString2()
                m <- MathOps2()
                p <- m.Power(2.0, 8)
                d <- DynBag()
                d.Set("name", "Dynamic")
                hn <- d.Has("name")
                PrintLine($"{chain}|{len(chain)}|{p}|{hn}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "Hello World|!|13|256|true\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N10",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Server {
                    public host:string <- ""
                    public port:int <- 0
                    public debug:bool <- false
                    func init(host: "localhost", port: 8080, debug: false) -> void {
                        this.host <- host
                        this.port <- port
                        this.debug <- debug
                    }
                    func Url() -> string {
                        return this.host + ":" + this.port.ToStr() + ":" + this.debug.ToStr()
                    }
                }
                class Node2 {
                    public name:string <- ""
                    public next <- null
                    func init(n:string) -> void { this.name <- n }
                    func SetNext(other:Node2) -> void { this.next <- other }
                }
                class Holder2 {
                    public items <- {}
                    public fn <- null
                    func init(items:list, fn) -> void {
                        this.items <- items
                        this.fn <- fn
                    }
                    func Apply(x:int) -> int { return this.fn(x) }
                }
                s1 <- Server()
                s2 <- Server("example.com")
                s3 <- Server("api", 9000, true)
                na <- Node2("a")
                nb <- Node2("b")
                na.SetNext(nb)
                h <- Holder2({1, 2, 3}, (x:int) -> x * 2)
                PrintLine($"{s1.Url()}|{s2.Url()}|{s3.Url()}|{na.next.name},{na.next == nb}|{h.items.Count()},{h.Apply(21)}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "localhost:8080:false|example.com:8080:false|api:9000:true|b,true|3,42\n")
        },
    ];
}
