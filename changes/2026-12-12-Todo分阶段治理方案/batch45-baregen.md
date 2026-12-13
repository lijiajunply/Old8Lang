# 第四十五批：非泛型子类继承裸泛型父类（`class IntBox extends Box`）（2026-12-13）

对应 `changes/Todo.md`「批次 44 探针顺带发现」条目。本批在批次 44（HEAD `a0c4495b`）之上实现，
worktree 起始提交较旧（`44291e53`），已 `git merge --ff-only master` 对齐到批次 44 之后再动手。

## 1. 契约裁决

**缺少实参的类型参数按动态类型处理**（优先方案，已实现）：

- 非泛型子类没有类型参数可绑定，父类模板的每个类型参数映射为 `object`；
  父类字段注解 `val: T` 变为 `object`，父类方法形参/返回注解里的 `T` 也按 `object` 校验（接受任意值）。
- IL：非泛型子类的基类取父类模板的 `object` 特化 `Box_Object`（复用既有 `GenericClassSpecializer`
  与 `Box$int` 同一套特化机制）。
- VM：`ClassMetadata.BaseClassName` 指向父类模板的 `object` 特化 `Box$object`
  （与裸类名静态方法调用的默认 object 特化同名）。
- 解释器：保留「未绑定」行为，但把父类未绑定的类型参数在成员表与实例映射里替换为 `object`，
  使字段写入、`init` 实参、`-> T` 返回值不再按裸 `T` 误报 `TYPE_ERROR`；语义与 IL/VM 的动态特化对齐。
- 与 `class C<T> extends Box`（批次 44 位置绑定）衔接：子类无类型参数 → 实参为空 → 全部按动态。
- 父类类型参数带约束且不接受 `object`（如 `where T: struct`）时，三模式统一 `TYPE_ERROR`，
  并提示「让子类声明类型参数或继承非泛型父类」——这是该契约唯一的结构性失败形态，
  没有选择「三模式统一拒绝裸泛型父类」，因为无约束情形完全可以按动态跑通且实现成本低。

## 2. 修复文件

| 文件 | 改动 |
|---|---|
| `Old8Lang.Compiler/Visitors/CompilerVisitor.Statements2.cs` | 非泛型子类找不到 `ClassVar` 里的父类时，若父类是 `GenericClasses` 里的泛型模板，则按「全部类型参数 → `object`」调用 `GenericClassSpecializer.CreateSpecialization` 作为基类；约束拒绝时包装成同口径 `TypeError`。父类名同时命中泛型模板与静态外壳时优先泛型模板（否则会继承只含静态成员的外壳、丢掉实例字段）。 |
| `Old8Lang.Runtime/Compiler/Specialization/GenericClassSpecializer.cs` | 父类特化改为逐参数绑定：已写出的实参按位置解析，未写出的实参映射为 `object`（原先整组实参个数不匹配时直接回退 `typeof(object)` 基类，父链与字段全丢）。 |
| `Old8Lang.Runtime/Execution/LegacyNodeExtensions/Declarations/ClassInitRuntimeExtensions.cs` | `DefineFields` 优先按 `TypeBuilder.BaseType` 收集继承字段（父类是 `Box_Object` 这类不在 `ClassVar` 里的特化时，原来查不到字段，子类方法报「变量 'val' 未声明」）；`ClassVar` 分支保留作为回退。 |
| `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Definitions.cs` | 非泛型类声明的 `DeclareClass` 改用 `ResolveDeclaredParentClassName`。 |
| `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Generics.cs` | 新增 `ResolveDeclaredParentClassName`：父类是泛型模板时 `EnsureSpecializedClass(父类, 全 object)` 并作为 `BaseClassName`；约束拒绝时抛同口径 `TypeError`。 |
| `Old8Lang.Runtime/AST/Expression/AnyValues/TypeTemplate.cs` | `BuildParentTypeParameterSubstitution` 与 `CollectInheritedTypeArgumentMapping` 把未写出的父类实参替换为 `object`（字段表、实例执行映射同源），并对未绑定实参跑 `GenericConstraintValidator`，约束不接受 `object` 时抛同口径 `TypeError`。 |

未改语法层：`class IntBox extends Box` 仍可解析（父类是否泛型解析期不可知），批次 44 的
「`extends Box<int>` 解析期拒绝」不受影响。

## 3. 探针前后（`/tmp/b45baregen/`，三模式 `-f` / `-il` / `-vm`）

| 探针 | 场景 | 修复前 | 修复后 |
|---|---|---|---|
| `p1_field` | 字段初值 `val <- 3`、子类读写、父类方法 `label()` 裸名读字段、子类方法 `double()` | `3` + `TYPE_ERROR`（写）/ 编译期「变量 'val' 未声明」/ `ATTRIBUTE_ERROR 'IntBox' 没有属性 'val'` | `3 7 14 box:7 7` / 同 / 同 |
| `p2_init` | 父类 `init(v: T)`，子类 `IntBox(11)` 后读/写字段 | `TYPE_ERROR`（参数 `v` 期望 `T`）/ 变量 'val' 未声明 / `ATTRIBUTE_ERROR` | `11 5 15` ×3 |
| `p3_tparam` | 父类方法形参与返回类型使用 `T`（`set(v: T)` / `get() -> T`），含写入 string | `TYPE_ERROR`（返回值期望 `T`）/ `METHOD_NOT_FOUND 'get'` / 同 | `3 9 hi` ×3 |
| `p4_regress` | `class C<T> extends Box<T>` 与 `class D<T> extends Box` | `3 3 3 3` ×3（批次 44 已修） | `3 3 3 3` ×3 |
| `p5f_shell` | 父类同时有静态成员（IL 会生成静态外壳）与实例字段 | `3` + `TYPE_ERROR`（写）/ 编译期未声明 'val' / `ATTRIBUTE_ERROR` | `3 6 5` ×3 |
| `p6_constraint` | `class Num<T> where T: struct` + `class IntNum extends Num` | `3`（静默按动态跑通）/ `ATTRIBUTE_ERROR 'IntNum' 没有属性 'val'` / 同 | 三模式 `TYPE_ERROR`（提示让子类声明类型参数） |
| `p7_chain` | 三级链：非泛型子类 → 泛型父类 → 非泛型祖父类 | `root 3` / `ATTRIBUTE_ERROR 'IntBox' 没有属性 'tag'` / 同 | `root 3` ×3 |

`p6` 的 IL 报错文本里类型名是 `Object`（CLR 类型名），其余两模式是 `object`；错误码与处置一致。

## 4. 回归

新增 `tests/Old8Lang.Tests.Backends/Compiler/Classes/BareGenericParentInheritanceCrossModeTests.cs`（7 例，
沿用批次 44 的 Capture/RunInterpreter/RunIl/RunVm 模式）：字段与方法、继承 `init`、`T` 注解动态化、
静态外壳下仍继承实例字段、三级继承、约束不兼容三模式 `TYPE_ERROR`、泛型子类两种写法回归。

定向测试（Release，`export PATH="/usr/local/share/dotnet:$PATH"`）：

| 命令 | 结果 |
|---|---|
| `dotnet build Old8Lang.sln -c Release` | 成功 |
| `dotnet test ...Tests.Backends --filter "FullyQualifiedName~BareGenericParentInheritanceCrossModeTests\|FullyQualifiedName~GenericInheritanceFieldAndInitCrossModeTests"` | 12/12 通过 |
| `dotnet test ...Tests.Backends --filter "Category!=Performance"` | 2302 通过 / 2 跳过（原有 StackOverflow 用例） |
| `dotnet test ...Tests.Conformance --filter "Category!=Performance"` | 996/996 通过 |
| `dotnet test ...Tests.Parser --filter "FullyQualifiedName~Generic"` | 116/116 通过 |
| `dotnet test ...Tests.Runtime --filter "FullyQualifiedName~Generic\|~TypeTemplate\|~Constraint"` | 8/8 通过 |
| `dotnet test ...Tests.Integration --filter "FullyQualifiedName~Old8Lang.Tests.Architecture"` | 74/74 通过 |

未跑全量门禁（按任务要求只跑定向）。

## 5. 遗留（与本次无关，未顺手修）

1. **父类后声明**（`class IntBox extends Box` 写在 `class Box` 之前）：IL/VM 的类表按源码顺序构建，
   后声明父类会丢父链；**非泛型父类同样如此**（`fwd_plain` 探针：`-f` 正常，`-il` 变量 'val' 未声明，
   `-vm` `NAME_ERROR`），属「类声明前向引用」的既有通用限制，不是本批契约的一部分。
   解释器因运行期解析父类，后声明也能工作，三模式在该形态仍不一致。
2. **VM 经子类名调用继承的静态方法**：`IntBox.bump()`（父类泛型或非泛型皆然）报
   `METHOD_NOT_FOUND_ERROR 类 'IntBox' 中未找到方法 'bump'`，解释器/IL 正常（`p5b_plainstatic`）。
3. **VM 泛型类静态方法体内裸名写静态字段**：`class Holder<T> { static count; static func bump() { count <- count + 1 } }`
   在 `-vm` 报 `NAME_ERROR 名称 'count' 未定义`（`p5d_genstatic`），与继承无关，普通类正常。
4. 非泛型子类继承泛型父类时，`-il` 的约束错误文本用 CLR 类型名 `Object`，与解释器/VM 的 `object` 字面不同。
