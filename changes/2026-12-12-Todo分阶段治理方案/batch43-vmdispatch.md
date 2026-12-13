# 第四十三批：IL 父类方法体内裸调被子类覆盖的方法（2026-12-13）

## 1. 现象

父类方法体内用裸名调用同类的实例方法，子类覆盖该方法后经子类实例调用：

```old8
class Base {
    func hello() -> string { return "base" }
    func callHello() -> string { return hello() }
}
class Derived<T> extends Base {
    func hello() -> string { return "derived" }
}
d <- Derived<int>()
PrintLine(d.hello())
PrintLine(d.callHello())
```

- `-f`、`-vm`：`derived / derived`；
- `-il`：`derived / base`（`callHello` 里的裸 `hello()` 静态绑到父类实现）。

关键点是**子类是泛型类**（`Derived<T>` 或 `Derived<T> extends Base<T>`）。
非泛型子类同场景在本批复测时已经正确（`B().callHello()` 三模式均 `derived`），
所以 Todo 里「IL 父类方法内裸调被覆盖方法按静态绑定」的实测触发条件是「子类为泛型特化」。
`this.hello()` 显式写法同样复现同一缺口。

## 2. 根因

裸名调用本身没有走错路径：批次 30 已让 IL 在 `VisitInstance` 未命中函数/类名时，
经 `LocalManager.TryResolveBuildingMethod` 命中本类/父类方法后复用 `this.method()` 的发射，
`TryEmitBuildingClassMethodCall` 发出的是 `callvirt`。问题在**虚表槽位**：

- 普通类的方法在 `ClassInitRuntimeExtensions.DefineMethods` 里统一用
  `Public | Virtual | HideBySig`（不带 `NewSlot`）定义，同签名方法会自动重写父类虚方法；
- 泛型特化类的方法在 `GenericClassSpecializer.GenerateInstanceMethods` 里只有运算符方法用
  `Virtual`，其余实例方法（含用户覆盖的 `hello`）只标 `Public`，是**非虚方法**。

于是 `Derived_int.hello` 只是隐藏了 `Base.hello`，没有占父类虚表槽位；
父类 `callHello` 里的 `callvirt Base::hello` 自然落到 `Base.hello`。
解释器/VM 按运行期接收者查类方法（MRO 优先子类），所以三模式不一致。

## 3. 修复

`Old8Lang.Runtime/Compiler/Specialization/GenericClassSpecializer.cs`：

```csharp
var methodAttributes = MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig;
```

把特化类的全部实例方法与普通类对齐为 virtual + HideBySig（不设 `NewSlot`）。
同签名覆盖自动重写父类（含泛型父类特化）的虚方法，`callvirt` 按运行期接收者分派；
没有被覆盖的父类方法、私有/非覆盖方法行为不变（仍然只有同签名才占槽位）。
运算符方法原本就是这个属性组合，改动后合并为一条。

## 4. 探针前后（/tmp/b43/）

| 探针 | 场景 | 修复前 -f / -il / -vm | 修复后三模式 |
|---|---|---|---|
| `probe.old8` | 非泛型子类覆盖，父类方法裸调（任务探针） | derived / derived / derived | derived / derived / derived |
| `/tmp/b42/p2.old8` | `Derived<T> extends Base` 覆盖，父类方法裸调 | derived / **base** / derived | derived / derived / derived |
| `g3.old8` | `Derived<T> extends Base<T>`，泛型父类方法裸调 | derived derived / **base base** / derived derived | derived derived ×3 |
| `g9.old8` | 多级继承 `C<T> extends B extends A`，根方法裸调 | B C A / **B B A** / B C A | B C A ×3 |
| `g12.old8` | 同名顶层函数存在时实例方法优先 | derived ×3 | derived ×3 |
| `g15.old8` | 显式 `d.hello()` + 父类方法裸调 | derived derived / **derived base** / derived derived | derived derived ×3 |
| `g16.old8` | 父类方法内 `this.hello()` + 裸调 | derived derived / **derived base** / derived derived | derived derived ×3 |
| `g5.old8` | 特化类内私有方法裸调、命名实参重排 | 7 7 ×3 | 7 7 ×3 |
| `g7.old8` | 父类 `-> object`、子类 `-> string` 的不同返回注解 | derived ×3 | derived ×3 |
| `g8.old8` | 子类自己的方法体内多次裸调 | derivedderived ×3 | derivedderived ×3 |

## 5. 回归

新增 `tests/Old8Lang.Tests.Backends/Compiler/Classes/ParentMethodImplicitOverrideDispatchCrossModeTests.cs`
（`[Collection("Sequential")]`，解释器 / IL / VM 同跑，剥离 IL `[编译信息]` 横幅）：

1. `NonGenericChild_ParentMethodBareCall_DispatchesToOverride_AcrossAllModes`：任务探针（非泛型，行为不回归）；
2. `GenericChild_ParentMethodBareCall_DispatchesToOverride_AcrossAllModes`：泛型子类覆盖 + 裸调 + `this.` 显式调用；
3. `UnoverriddenParentMethod_KeepsBaseImplementation_AcrossAllModes`：未覆盖时仍走父类实现，子类自有方法正常；
4. `MultiLevelInheritance_LeafOverrideReachedFromRootMethod_AcrossAllModes`：`Root <- Mid <- Leaf<T>`，叶子的特化覆盖生效；
5. `GenericClass_PrivateMethodBareCall_StillWorks_AcrossAllModes`：特化类私有方法仍可被同类方法裸调；
6. `GenericParentMethodBareCall_DispatchesToChildOverride_AcrossAllModes`：`BaseBox<T> <- JumboBox<T>`，泛型父类方法内裸调。

去掉补丁（`git stash` 掉 `GenericClassSpecializer.cs`）后 6 例中 3 例失败（
`GenericChild_*`、`MultiLevelInheritance_*`、`GenericParentMethodBareCall_*` 的 IL 段），
补丁恢复后 6/6 通过，说明用例确实锁定本次缺口且不误伤非泛型路径。

测试结果：

- `dotnet test tests/Old8Lang.Tests.Backends -c Release` → **2275 通过 / 2 跳过 / 0 失败**；
- `dotnet test tests/Old8Lang.Tests.Runtime -c Release` → **212 通过 / 0 失败**；
- `dotnet test tests/Old8Lang.Tests.Conformance -c Release` → **996 通过 / 0 失败**。

## 6. 遗留（本批未改，均与本缺口无关）

1. **VM：父类方法体内带实参的裸方法调用仍是 `NAME_ERROR`**：
   `class A { func greet(n:string) { return hello(n) } func hello(n:string) {...} }` 三模式中只有
   `-vm` 报 `名称 'hello' 未定义`（`-f`/`-il` 正常）。批次 30 的裸调分派只覆盖无实参/局部解析场景，
   属 VM 编译期识别缺口，本批只做 IL。
2. **IL/VM：`class C extends B<int>`（直接继承特化类）看不到继承来的方法**：
   `C().callHello()` 在 `-f` 为 `C`，`-il`/`-vm` 报 `METHOD_NOT_FOUND callHello`；父类名写成特化名时
   父链解析没有按模板名回退，与本次的虚表槽位无关。
3. **IL：泛型父类的实例字段初值在特化子类中丢失**：
   `class Base<T> { val <- 3 } class Child<T> extends Base<T> {}` 在 `-il` 报
   `TYPE_ERROR 期望 int，但得到 null`（`-f`/`-vm` 为 `base:3 3 42`）。`GenericClassSpecializer`
   只发射静态字段初始化器、构造器把实例字段置默认值，属 Todo 已登记的「泛型父类字段初值」缺口；
   本批 stash 复测确认与本次改动无关。
4. 不同返回注解（父 `-> object`、子 `-> string`）的特化覆盖在本批探针里三模式一致（`derived`），
   但未纳入回归用例锁定；若后续调整覆盖判定需要重新裁决契约。
