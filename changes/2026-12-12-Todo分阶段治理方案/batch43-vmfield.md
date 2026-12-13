# 第四十三批：VM 方法体内裸名读写父类实例字段（2026-12-13）

## 1. 现象

`class B extends A` 的实例方法体内直接用裸名读/写父类 `A` 声明的实例字段：

```old8
class A { x:int <- 5 }
class B extends A { func readX() -> int { return x } }
```

- `-f`、`-il`：正常输出 `5`；
- `-vm`：编译期报 `NAME_ERROR 名称 'x' 未定义`（`readX` 方法体里 `return x`）。
- 裸名写（`x <- x + 1`）同样走不到字段指令；多级继承（`C extends B extends A` 读 `a`）与外层泛型子类
  （`Child<T> extends Base<T>` 读写父类字段）同样复现。

运行期本身没有问题：VM 的 `GetField`/`SetField` 经 `ClassMetadata.BaseClassName` 沿父链找到字段
（`VirtualMachine.Instructions.Exception.cs` 的 `TryGetFieldVmValue` 与字段元数据查找），
坏在编译期没把裸名发成取字段指令。

## 2. 根因

`Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs` 的 `IsClassField` 只查 `_currentClass.Fields` 与
`_currentClass.StaticFields`，不沿 `BaseClassName` 上溯。父类字段名因此落入 `VisitLangId` 的最后一条分支
（`LoadGlobal`），运行期按全局变量找不到 → `NAME_ERROR`。

泛型特化类的父类名在批次 42 已替换为特化名（`Base$int`）并登记进同一张类表，所以只需复用
`GetClassMetadata` 沿链查找，不需要重做布局。

## 3. 修复

`BytecodeCompiler.cs`：

- `IsClassField` 先查 `_currentClass.Fields`（本类字段），再沿 `BaseClassName` 上溯父类实例字段，
  静态字段判定保持只认本类（静态字段继承语义是另一个缺口，见 §6 遗留 2，本批不动）。
- 新增私有 `IsInstanceFieldInBaseChain(className, fieldName)`：从父类名起按 `BaseClassName` 逐级查
  `ClassMetadata.Fields`，带 `visitedClasses` 防环（与既有 `IsInstanceMethodInClassChain` 同一条上溯写法）。
- 本类字段必须直接查 `_currentClass.Fields`，不能改成 `GetClassMetadata(_currentClass.Name)`：mixin 方法体
  编译时用的是「mixin 字段 + 父 mixin 字段」的**合成 `ClassMetadata`**（`DeclareMixin` 里临时构造，不登记进
  `_bytecodeFile.Classes`），按类名查表会落空，`version <- version + 1` 之类的 mixin 方法体会退回全局查找。
  第一版实现正是这样写的，全量 Backends 里 4 个 mixin 用例（`BareCallToMixinMethod_MutatesMixinField_AllModes`、
  `VMInterfaceDefaultAndMixinInheritanceTests` 3 例）当场失败，改为「本类字段直查 + 父链查表」后恢复。
- `VisitLangId` 读路径与 `VisitSetStatement` 写路径都用 `IsClassField`，因此读、写一次修好，
  不需要改 Visitor。

改动文件（实现）：`Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs`。

## 4. 探针（/tmp/b43field/，三模式前后）

**p1 普通类读 + 写父类字段**

```old8
class A { x:int <- 5 }
class B extends A {
    func readX() -> int { return x }
    func bump() -> int { x <- x + 1; return x }
}
b <- B(); PrintLine(b.readX()); PrintLine(b.bump()); PrintLine(b.readX())
```

| | -f | -il | -vm |
|---|---|---|---|
| 修复前 | 5/6/6 | 5/6/6 | **NAME_ERROR 'x'**（readX） |
| 修复后 | 5/6/6 | 5/6/6 | 5/6/6 |

**p3 多级继承（`C extends B extends A`，`return a + b`）**

| | -f | -il | -vm |
|---|---|---|---|
| 修复前 | 3 | 3 | **NAME_ERROR 'a'** |
| 修复后 | 3 | 3 | 3 |

**p8 泛型父类（`Child<T> extends Base<T>`，`init` 里裸名写 `v`，`read` 裸名读 `v`）**

| | -f | -il | -vm |
|---|---|---|---|
| 修复前 | 4 | 4 | **NAME_ERROR 'v'**（init） |
| 修复后 | 4 | 4 | 4 |

## 5. 回归用例

`tests/Old8Lang.Tests.Backends/Compiler/Classes/InheritedFieldBareNameCrossModeTests.cs`（`[Collection("Sequential")]`，
解释器 / IL / VM 同跑，IL 段剥离 `[编译信息]` 横幅）：

1. `BareReadOfParentField_AcrossAllModes`：子类方法裸名读父类字段；
2. `BareWriteOfParentField_PersistsAcrossCalls_AcrossAllModes`：裸名写父类字段（`x <- x + 1`）并跨调用持久；
3. `BareFieldFromGrandparent_ReadsAndWrites_AcrossAllModes`：多级继承读祖父字段、写父兄弟字段；
4. `BareFieldOfGenericParent_ReadsAndWrites_AcrossAllModes`：泛型父类字段在子类特化里的裸名读写。

把实现补丁 `git stash` 掉后，前 3 例 3/3 失败（VM 段 `NAME_ERROR`）；第 4 例对应的 p8 探针在修复前 VM 段同为
`NAME_ERROR`。恢复补丁后 4/4 通过。

## 6. 测试结果

- 定向：`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~InheritedFieldBareNameCrossModeTests"` → 4/4 通过。
- mixin 邻近回归：`ImplicitThisMethodCallCrossModeTests` + `VMInterfaceDefaultAndMixinInheritanceTests` → 20/20 通过。
- 全量 Backends：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release`
  → **2269 通过 / 2 跳过 / 0 失败**（2271 例）。
- 一致性语料：`dotnet test tests/Old8Lang.Tests.Conformance -c Release` → **996 通过 / 0 失败**。

> 说明：本次工作区与「批次 43 super 缺失目标」任务共用同一棵工作树，全量跑分时另有该任务的在途改动
> （`SuperProxy`、`GenericClassSpecializer`、`SuperExpressionTests`）。第一版实现因 mixin 合成类上下文
> 曾出现 4 个 mixin 用例失败（见 §3），修正后全量为 0 失败；失败项均与本批改动可一一对应，没有归因不明的用例。

## 7. 遗留（未在本批处理）

1. **非泛型子类 `extends 泛型父类特化` 三模式都不完整**（与裸名无关的既存缺口）。
   `class IntBox extends Box<int>`：`-f` 报 `TYPE_ERROR 期望 T 但得到 int`（父类 `init` 的形参注解未替换，
   即批次 42 §遗留 3）；`-il` 报 `变量 'value' 未声明` / 父类方法 `METHOD_NOT_FOUND`；`-vm` 的
   `BaseClassName` 仍是字面量 `Box<int>`，类表里没有这个类名（特化名是 `Box$int`），父链解析不到。
   根因是非泛型子类声明时没有走 `ResolveSpecializedParentClassName` 那套父类特化名替换。
2. **VM 泛型特化子类不执行继承来的 `init`**。
   `class MyBox<T> extends Box<T>` 且 `init` 只在 `Box<T>` 里：修复前 VM `NAME_ERROR`（本批裸名缺口），
   修复后 VM 输出 `null`（`-f`/`-il` 为 9）。字段读写已通，但特化子类实例化没有调用父类构造。
3. **静态字段与 mixin 字段的裸名**：`IsStaticClassField` 仍只认本类，mixin 静态字段裸名仍是
   `changes/Todo.md` 已登记的独立缺口，本批未改。
