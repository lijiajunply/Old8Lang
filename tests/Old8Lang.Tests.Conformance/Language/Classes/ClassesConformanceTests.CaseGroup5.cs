using Old8Lang.Tests.Conformance.Infrastructure;

namespace Old8Lang.Tests.Conformance.Language.Classes;

/// <summary>
/// 类、继承、接口、mixin、泛型类、运算符重载与枚举语法族（SYN-OOP-001..007）公共行为契约。
/// </summary>
[Trait("Category", "Conformance")]
[Trait("Phase", "P2Syntax")]
public partial class ClassesConformanceTests
{

    private static ConformanceCase[] CaseGroup5() =>
    [
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N7",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:normal"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class GreeterD {
                    func hello(name:string, title: "Mr.") -> string { return "Hi " + title + " " + name }
                    func repeat(msg:string, times: 2) -> string {
                        out <- ""
                        for i <- 1, i <= times, i++ { out <- out + msg }
                        return out
                    }
                }
                class Statistics {
                    public count:int <- 0
                    public sum:int <- 0
                    func init(values:list) -> void {
                        this.count <- len(values)
                        total <- 0
                        for v in values { total <- total + v }
                        this.sum <- total
                    }
                    func Average() -> double { return this.sum / this.count }
                }
                class BankAccount {
                    public balance:double <- 0.0
                    public active:bool <- true
                    func init(initial:double) -> void {
                        if initial < 0 {
                            throw "Initial balance cannot be negative"
                        }
                        this.balance <- initial
                    }
                }
                class Address {
                    public street:string <- ""
                    public city:string <- ""
                    func init(s:string, c:string) -> void {
                        this.street <- s
                        this.city <- c
                    }
                    func Full() -> string { return this.street + "," + this.city }
                }
                class PersonN {
                    public name:string <- ""
                    public address:Address <- null
                    func init(n:string, street:string, city:string) -> void {
                        this.name <- n
                        this.address <- Address(street, city)
                    }
                    func Info() -> string { return this.name + "@" + this.address.Full() }
                }
                g <- GreeterD()
                a <- g.hello("Smith")
                b <- g.hello("Jones", "Dr.")
                c <- g.repeat("ab")
                d <- g.repeat("x", 3)
                s <- Statistics({3, 7, 5})
                ok <- BankAccount(1000.50)
                caught <- false
                msg <- ""
                try {
                    bad <- BankAccount(-5.0)
                } catch (e) {
                    caught <- true
                    msg <- "negative balance"
                }
                pn <- PersonN("Alice", "123 Main St", "New York")
                PrintLine($"{a}|{b}|{c}|{d}|{s.count},{s.sum},{s.Average()}|{ok.balance},{ok.active},{caught},{msg}|{pn.Info()}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "Hi Mr. Smith|Hi Dr. Jones|abab|xxx|3,15,5|1000.5,true,true,negative balance|Alice@123 Main St,New York\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N8",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:normal", "SYN-OOP-005:explicit_instantiation"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class MyValue {
                    public text:string <- "empty"
                    func init() -> void { this.text <- "made" }
                }
                class Factory3<T: new()> {
                    private defaultValue:T
                    func init(v:T) -> void { this.defaultValue <- v }
                    func getDefault() -> T { return this.defaultValue }
                }
                class Item {
                    public name:string <- "auto"
                    func init() -> void { this.name <- "made" }
                }
                class Repository<T: class & new()> {
                    private items:list
                    func init() -> void { this.items <- {} }
                    func add(item:T) -> void { this.items.Add(item) }
                    func get(i:int) -> T { return this.items[i] }
                    func count() -> int { return this.items.Count() }
                }
                class ValueHolder<T: struct> {
                    private value:T
                    func init(v:T) -> void { this.value <- v }
                    func getValue() -> T { return this.value }
                }
                f <- Factory3<MyValue>(MyValue())
                r <- f.getDefault()
                repo <- Repository<Item>()
                repo.add(Item())
                repo.add(Item())
                first <- repo.get(0)
                vh <- ValueHolder<int>(999)
                PrintLine($"{r.text}|{repo.count()},{first.name}|{vh.getValue()}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "made|2,made|999\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-005-N9",
            FeatureIds = ["SYN-OOP-005"],
            ScenarioIds = ["SYN-OOP-005:normal", "SYN-OOP-005:explicit_instantiation", "SYN-OOP-005:nullable_generic_field"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Pair<T, U> {
                    public first:T
                    public second:U
                    func init(a:T, b:U) -> void {
                        this.first <- a
                        this.second <- b
                    }
                    func Swap() -> Pair<U, T> { return Pair<U, T>(this.second, this.first) }
                }
                class Triple<A, B, C> {
                    public a:A
                    public b:B
                    public c:C
                    func init(a:A, b:B, c:C) -> void { this.a <- a; this.b <- b; this.c <- c }
                }
                class Maybe2<T?> {
                    public v:T?
                    func init(x:T?) -> void { this.v <- x }
                    func HasValue() -> bool { return this.v != null }
                }
                class Entry<K, V> {
                    public key:K
                    public value:V
                    func init(k:K, v:V) -> void { this.key <- k; this.value <- v }
                }
                class Registry<T> {
                    public entries <- {}
                    func init() -> void { this.entries <- dict() }
                    func Put(key:string, e:T) -> void { this.entries[key] <- e }
                    func Size() -> int { return this.entries.Count() }
                }
                p <- Pair<string, int>("age", 25)
                sp <- p.Swap()
                t1 <- Triple<int, string, int>(1, "one", 3)
                m1 <- Maybe2<int>(42)
                m2 <- Maybe2<int>(null)
                nested <- Registry<Entry<string, int>>()
                nested.Put("a", Entry<string, int>("a", 1))
                nested.Put("b", Entry<string, int>("b", 2))
                e0 <- nested.entries["a"]
                PrintLine($"{p.first},{p.second}|{sp.first},{sp.second}|{t1.a},{t1.b},{t1.c}|{m1.HasValue()},{m1.v},{m2.HasValue()}|{nested.Size()},{e0.key},{e0.value}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "age,25|25,age|1,one,3|true,42,false|2,a,1\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-002-N3",
            FeatureIds = ["SYN-OOP-002"],
            ScenarioIds = ["SYN-OOP-002:multi_level_inheritance"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                class Grandparent {
                    public generation:int <- 1
                    public parentField:string <- "gp"
                    func GetGeneration() -> int { return 1 }
                    func Label() -> string { return "gp-label" }
                }
                class Parent extends Grandparent {
                    public generation:int <- 2
                    public parentField:string <- "parent"
                    func GetGeneration() -> int { return 2 }
                    func Label() -> string { return "parent-label" }
                }
                class Child extends Parent {
                    public generation:int <- 3
                    public childField:string <- "child"
                    func GetGeneration() -> int { return 3 }
                    func Label() -> string { return "child-label" }
                }
                c <- Child()
                PrintLine($"{c.generation},{c.parentField},{c.childField},{c.GetGeneration()},{c.Label()}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "3,parent,child,3,child-label\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-003-N3",
            FeatureIds = ["SYN-OOP-003"],
            ScenarioIds = ["SYN-OOP-003:normal", "SYN-OOP-003:multiple_interfaces"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                interface Identifiable {
                    Id <- string
                    func GetInfo() -> string
                }
                interface Factory2 {
                    static func Create() -> int
                    func Kind2() -> string
                }
                class Employee implements Identifiable {
                    public Id:string <- ""
                    public name:string <- ""
                    func init(id:string, n:string) -> void {
                        this.Id <- id
                        this.name <- n
                    }
                    func GetInfo() -> string { return this.Id + ": " + this.name }
                }
                class Widget implements Factory2 {
                    public id2:int <- 0
                    func init() -> void { this.id2 <- 42 }
                    static func Create() -> int { return 7 }
                    func Kind2() -> string { return "Widget" }
                }
                interface ISwimmable {
                    func Swim() -> string
                }
                class Animal2 {
                    public name:string <- ""
                    func init(n:string) -> void { this.name <- n }
                    func Kind() -> string { return "animal:" + this.name }
                }
                class Duck extends Animal2 implements ISwimmable {
                    func init(n:string) -> void { super.init(n) }
                    func Swim() -> string { return this.name + " swims" }
                }
                interface IRepository {
                    func save(item:object) -> void
                    func getById(id:int) -> object?
                    func getAll() -> list
                }
                class InMemoryRepository implements IRepository {
                    private items <- {}
                    private nextId <- 1
                    func save(item:object) -> void {
                        this.items.Add(item)
                    }
                    func getById(id:int) -> object? {
                        if id >= 0 && id < this.items.Count() {
                            return this.items[id]
                        }
                        return null
                    }
                    func getAll() -> list {
                        return this.items
                    }
                }
                e <- Employee("EMP001", "John")
                w <- Widget()
                du <- Duck("Don")
                repo <- InMemoryRepository()
                repo.save("Item 1")
                repo.save("Item 2")
                i1 <- repo.getById(0)
                i2 <- repo.getById(1)
                i3 <- repo.getById(9)
                all <- repo.getAll()
                PrintLine($"{e.Id}|{e.GetInfo()}|{w.Kind2()},{Widget.Create()},{w.id2}|{du.Kind()},{du.Swim()}")
                PrintLine($"{all.Count()},{i1},{i2},{i3}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "EMP001|EMP001: John|Widget,7,42|animal:Don,Don swims\n2,Item 1,Item 2,null\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-001-N9",
            FeatureIds = ["SYN-OOP-001"],
            ScenarioIds = ["SYN-OOP-001:instance_collection_field_isolation"],
            ScenarioKind = ScenarioKind.SideEffect,
            SourceCode = """
                class Nested {
                    public inner <- {}
                    public tags <- {}
                    public arr <- [1, 2, 3]
                    func init() -> void {
                        this.inner <- {"k": 1}
                        this.tags <- {"a"}
                    }
                }
                class DataProcessor {
                    public data_list <- {}
                    public data_dict <- {}
                    func init() {
                        this.data_list <- {1, 2, 3}
                        this.data_dict <- {"key1": "value1", "key2": "value2"}
                    }
                    func addItem(item:int) -> void {
                        this.data_list.Add(item)
                    }
                    func addDictEntry(key:string, value:string) -> void {
                        this.data_dict[key] <- value
                    }
                    func getListCount() -> int { return this.data_list.Count() }
                    func getDictValue(key:string) -> string {
                        return this.data_dict.GetOrElse(key, "default")
                    }
                }
                n1 <- Nested()
                n2 <- Nested()
                n1.inner["k"] <- 99
                n1.tags.Add("b")
                n1.arr[0] <- 99
                k1 <- n1.inner["k"]
                k2 <- n2.inner["k"]
                c1 <- n1.tags.Count()
                c2 <- n2.tags.Count()
                a1 <- n1.arr[0]
                a2 <- n2.arr[0]
                p <- DataProcessor()
                p.addItem(4)
                p.addDictEntry("key3", "value3")
                lc <- p.getListCount()
                dv1 <- p.getDictValue("key1")
                dv3 <- p.getDictValue("key3")
                dvm <- p.getDictValue("missing")
                PrintLine($"{k1},{k2},{c1},{c2}|{a1},{a2}|{lc},{dv1},{dv3},{dvm}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "99,1,2,1|99,1|4,value1,value3,default\n")
        },
        new ConformanceCase
        {
            CaseId = "SYN-OOP-004-N3",
            FeatureIds = ["SYN-OOP-004"],
            ScenarioIds = ["SYN-OOP-004:normal", "SYN-OOP-004:multiple_mixins"],
            ScenarioKind = ScenarioKind.Normal,
            SourceCode = """
                result <- "none"
                mixin Timed {
                    public createdAt:string <- ""
                    func Timed() -> void { this.createdAt <- "stamped" }
                }
                mixin Loggable {
                    func Log(msg:string) -> string { return "[LOG] " + msg }
                    func Report() -> void { result <- "reported" }
                }
                class Animal3 {
                    public name:string <- ""
                    func init(n:string) -> void { this.name <- n }
                    func Speak() -> string { return this.name + " speaks" }
                }
                class Job with Timed {
                    public name:string <- ""
                    func init(n:string) -> void {
                        this.name <- n
                        this.Timed()
                    }
                }
                class Dog extends Animal3 with Loggable {
                    func init(n:string) -> void { super.init(n) }
                }
                interface IPrintable {
                    func print2() -> void
                }
                mixin Loggable2 {
                    func log2(message:string) -> void {
                        result1 <- "[LOG] " + message
                    }
                }
                result1 <- ""
                class Article implements IPrintable with Loggable2 {
                    public content:string <- ""
                    func init(c:string) -> void { this.content <- c }
                    func print2() -> void {
                        result2 <- "Printing: " + this.content
                    }
                }
                result2 <- ""
                mixin Persistence {
                    public recordId:int <- 0
                    func Save(id:int) -> string {
                        this.recordId <- id
                        return "saved:" + this.recordId.ToStr()
                    }
                }
                class DatabaseObject with Persistence {
                }
                class FileSystemObject with Persistence {
                }
                j <- Job("build")
                dg <- Dog("Rex")
                dg.Report()
                a <- Article("Hello World")
                a.log2("Article created")
                a.print2()
                db <- DatabaseObject()
                fs <- FileSystemObject()
                r1 <- db.Save(123)
                r2 <- fs.Save(456)
                PrintLine($"{j.name},{j.createdAt}|{dg.Log(dg.Speak())}|{result}")
                PrintLine($"{a.content}|{result1}|{result2}")
                PrintLine($"{r1},{r2},{db.recordId},{fs.recordId}")

                """,
            CommonExpectation = ModeExpectation.Success(stdout: "build,stamped|[LOG] Rex speaks|reported\nHello World|[LOG] Article created|Printing: Hello World\nsaved:123,saved:456,123,456\n")
        },
    ];
}
