# 第四十二批：VM 泛型特化类的父链元数据（2026-12-13）

## 1. 修复清单

| Todo | 子项 | 处置 |
|---|---|---|
| 1621 剩余③（批次 41 遗留） | VM 泛型特化类不继承父类成员 | `BytecodeVisitor.Generics.GenerateSpecializedClass` 原来把 `DeclareClass` 的 `parentClassName` 固定写成 `null`，特化类的 `BaseClassName` 为空：方法查找（`METHOD_NOT_FOUND`）、字段布局（父类字段缺失/默认值）、`super` 分派都断在特化类这一层。新增 `ResolveSpecializedParentClassName`：父类是非泛型类时直接沿用父类名；父类是泛型类（`extends Base<T>`）时把 `ParentGenericTypeParameters` 按当前类型实参替换，指向并预先登记父类特化名（`Base$int`，复用 `EnsureSpecializedClass` 的命名规则） |

改动文件：

- `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Generics.cs`（新增 `ResolveSpecializedParentClassName`，`DeclareClass` 传入解析后的父类名）
- `tests/Old8Lang.Tests.Backends/Compiler/Classes/GenericInheritanceParentChainCrossModeTests.cs`（新增 3 例，三模式同跑）

边界与回退：

- 父类泛型实参个数与父类声明不匹配、或 `extends Base` 未写实参时保持原样（`parentClassName` 仍是裸父类名），即回到修复前行为，不臆造特化。
- 自继承（`class Node<T> extends Node<T>`）时父类特化名等于自身，不递归生成。
- 接口/Mixin 名照旧随特化类登记（批次 41）；父链补齐后，父类实现的接口在 `is`/`as` 里也能沿 `BaseClassName` 看到（探针 p5）。

## 2. 修复前后探针（/tmp/b42/）

**探针 p1 `p1.old8`**：`class Derived<T> extends Base`（`Base` 非泛型，有字段 `val` 与方法 `describe`），子类写自己的字段与方法。

| 输出行 | 修复前 -f | 修复前 -il | 修复前 -vm | 修复后三模式 |
|---|---|---|---|---|
| `d.describe()` | base:10 | base:10 | **METHOD_NOT_FOUND describe** | base:10 |
| `d.val` | 10 | 10 | （未执行） | 10 |
| `d.getExtra()` | 42 | 42 | （未执行） | 42 |

**探针 p3 `p3.old8`**：`class JumboBox<T> extends BaseBox<T>`（泛型父类），调用继承来的 `setBase`/`getBase` 与字段 `baseVal`。

| 输出行 | 修复前 -f | 修复前 -il | 修复前 -vm | 修复后三模式 |
|---|---|---|---|---|
| `b.getBase()` | 7 | 7 | **METHOD_NOT_FOUND setBase** | 7 |
| `b.baseVal` | 7 | 7 | （未执行） | 7 |

**探针 p2 `p2.old8`**：子类覆盖父类方法，直接经子类调用（MRO）。

| 输出行 | 修复前 -f | 修复前 -il | 修复前 -vm | 修复后 -f / -vm / -il |
|---|---|---|---|---|
| `d.hello()`（覆盖） | derived | derived | derived | derived / derived / derived |
| `d.callHello()`（父类方法内裸调 `hello()`） | derived | base | **METHOD_NOT_FOUND callHello** | derived / derived / base（见遗留 2） |

**探针 p5 `p5.old8`**：泛型父类参数名不同（`BaseBox<E>` / `Derived<T> extends BaseBox<T>`）+ 父类 `implements Tagged`。

| 输出行 | -f | -il | -vm 修复后 |
|---|---|---|---|
| `d.baseVal` | 报错（见遗留 3） | 0（见遗留 3） | 3 |
| `d.tag()` | tagged | tagged | tagged |
| `d is Tagged` | true | true | true |

## 3. 回归用例

`tests/Old8Lang.Tests.Backends/Compiler/Classes/GenericInheritanceParentChainCrossModeTests.cs`（`[Collection("Sequential")]`，解释器 / IL / VM 同跑，剥离 IL `[编译信息]` 横幅）：

1. `GenericChildOfNonGenericParent_InheritsFieldAndMethod_AcrossAllModes`：泛型子类继承非泛型父类的字段与方法，父类方法读父类字段；
2. `GenericChild_OverridesBaseMethod_AndKeepsUnoverriddenBaseMethod_AcrossAllModes`：子类覆盖 `hello` 后经子类调用走覆盖实现，未被覆盖的父类方法仍可调用；
3. `GenericChildOfGenericParent_InheritsMethodsAndField_AcrossAllModes`：`JumboBox<T> extends BaseBox<T>` 继承父类方法/字段。

修复前三条全部在 VM 段失败（`git stash` 掉补丁后 3/3 失败），修复后 3/3 通过。

## 4. 测试结果

- 定向：`dotnet test tests/Old8Lang.Tests.Backends -c Release --filter "FullyQualifiedName~GenericInheritanceParentChainCrossModeTests"` → 3/3 通过（去掉补丁时 0/3）。
- 全量（worktree 内）：`dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj --configuration Release` → **2254 通过 / 2 跳过 / 0 失败**。
- 一致性语料：`dotnet test tests/Old8Lang.Tests.Conformance -c Release` → **996 通过 / 0 失败**。

## 5. 遗留

1. **VM：方法体裸名读父类实例字段仍是 NAME_ERROR**（与父链元数据无关的编译期识别缺口）。
   `class A { x <- 1 } class B extends A { func readX() -> int { return x } }` 在 `-vm` 报
   `名称 'x' 未定义`（`-f`/`-il` 均为 1）；泛型子类读父类字段同样（探针 p6/p7、p4 的 `getB()`）。
   根因是 `BytecodeCompiler.IsClassField` 只看 `_currentClass` 自身字段、不沿 `BaseClassName` 上溯
   （运行期 `GetField` 已能沿链解析，是编译期没发成取字段指令）。会牵动 `IsStaticClassField` 的
   静态字段继承语义，未在本批扩大改动。
2. **IL：父类方法内裸调被覆盖方法按静态绑定**。p2 的 `d.callHello()`：`-f`/`-vm` 为 `derived`
   （动态分派），`-il` 为 `base`。Todo 1598 只修了「子类方法体内裸调」，父类方法体内的裸调 IL 仍非虚调用。
3. **解释器 / IL：泛型父类字段在子类特化下的字段类型与初值**。p5 中解释器报
   `字段 'Derived.baseVal' 类型不匹配: 期望 E，但得到 int`（父类字段按未替换的类型参数校验、且挂在子类名下），
   IL 同场景输出 `0`（父类字段初值 3 丢失）。VM 修复后为 3（正确）。两者均为既存缺口，未改。
4. **解释器：`super.init()` 调到没有 init 的父类时静默通过**，IL/VM 报 `METHOD_NOT_FOUND init`
   （探针 p4 初版）。属跨模式既有差异，未纳入本批。
