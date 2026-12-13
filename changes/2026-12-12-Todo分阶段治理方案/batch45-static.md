# 第四十五批：继承的静态字段裸名读写（三模式）（2026-12-13）

对应 `changes/Todo.md`「静态字段裸名不沿父类链继承」（批次 43 条目）。
契约：**静态字段只有声明类一份存储**；子类实例方法/静态方法体内的裸名、以及
「派生类名.父类静态字段」限定名，都解析到声明该字段的类；子类重声明同名静态字段时
子类存储优先（遮蔽），父类方法仍按词法读写父类存储。

## 1. 现象（修复前）

| 模式 | 表现 |
|---|---|
| IL | 裸名命中 `FieldVar` 后一律按实例字段发射（`ldarg.0` + `ldfld/stfld`）：静态方法体里无 `this`、父类静态字段根本不在 `FieldVar` 里（「变量 'count' 未声明」），写入还会落到错误位置。 |
| VM | 编译期 `GetStaticFieldOwner` 只看本类静态字段与 mixin → `NAME_ERROR`；运行期 `GetField/SetField` 只查本类 `StaticFieldValues` → `ATTRIBUTE_ERROR`。 |
| 解释器 | 实例方法体注静态字段只遍历 `executionManager.ImportInfos` 里的类模板；父类模板不在导入表（间接继承/限定名场景）时子类方法读不到继承字段，写入也不写回声明类。 |

批次 43 只修了 VM 的「实例字段」沿父链；静态字段被显式排除，留待本批与 mixin 静态字段
（批次 44 已完成）一起裁决。

## 2. 修复

| 层 | 文件 | 内容 |
|---|---|---|
| 解释器 | `Old8Lang.Runtime/AST/Expression/AnyValues/TypeTemplate.cs` | 新增 `EnumerateStaticMembersAlongChain(manager)`：从当前模板沿 `ParentClassName` 上溯，每层先自身静态成员、再按声明顺序展开 mixin（含父 mixin），子类/自身同名成员遮蔽更远的父类与 mixin；方法成员按解释器值返回，字段成员返回类级当前值并携带声明者 `Owner`。`CallStaticMethod` 也改用该链注入与写回。 |
| 解释器 | `Old8Lang.Runtime/Execution/Nodes/FuncLangValue.Execution.cs` | 实例方法体按「当前执行类 → 父类」注入裸名静态字段；函数出口按 `ReferenceEquals(当前值, 注入快照)` 判定改动并 `Owner.SetStaticMember` 写回声明类。形参同名仍按 IL/VM 惯例遮蔽。类模板不可见时保留旧的 `ImportInfos` 回退。 |
| IL | `Old8Lang.Runtime/Execution/LegacyNodeExtensions/Declarations/ClassInitRuntimeExtensions.cs` | `DefineFields` 沿 CLR 基类链（`DeclaredOnly`、跳过 private、含静态）登记继承字段到 `FieldVar`；基类是泛型特化（`Box_Object`）时按 `TypeBuilder.BaseType` 收集，`ClassVar` 分支保留回退。 |
| IL | `Old8Lang.Compiler/Visitors/CompilerVisitor.Expressions.cs`、`CompilerVisitor.SetValueToIl.cs`、`CompilerVisitor.Statements.cs` | 裸名/运算赋值命中静态字段时不再压 `ldarg.0`，改发 `Ldsfld`/`Stsfld`；实例字段路径不变。 |
| VM（编译期） | `Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs` | `GetStaticFieldOwner` 按「本类静态字段 → 本层 mixin → 父类链（每层同样先字段后 mixin）」查找；新增 `EnumerateCurrentClassHierarchy`（`ClassMetadata.BaseClassName` 上溯带防环）、`IsInstanceFieldInClassChain`；`IsClassField = 实例字段链命中 || 静态字段有主`。裸名读/写按「编译中的实例方法体内才优先实例字段，否则静态」决定走 `LoadLocal 0 + GetField` 还是 `LoadGlobal owner + SetField`。 |
| VM（运行期） | `Old8Lang.VirtualMachine/VM/Helpers/VirtualMachine.Helpers.ModuleAndObject.cs`、`VM/Instructions/VirtualMachine.Instructions.Exception.cs` | 新增 `FindStaticFieldOwnerInHierarchy`；`GetField`/`SetField` 以类元数据或类对象为接收者时都解析到声明类，类型校验也针对声明类执行。 |

程序集边界未变：Runtime 未引用后端；VM 改动只在 `Old8Lang.VirtualMachine` 内部。

## 3. 回归

新增 `tests/Old8Lang.Tests.Backends/Compiler/Classes/InheritedStaticFieldCrossModeTests.cs`（5 例，
Capture + `-f`/`-il`/`-vm` 三模式逐行断言）：

| 用例 | 场景 | 三模式期望 |
|---|---|---|
| `ChildMethodBareAccess_WritesDeclaringClassStorage_AllModes` | 子类实例方法裸名读/写父类静态字段，再读 `A.count`/`B.count` | `5\n6\n6\n6\n6\n` |
| `ParentMethodBareAccess_StaysLexicallyBoundToParent_AllModes` | 父类方法词法绑定父类存储；子类用限定名 `A.count` 写入 | `5\n6\n6\n10\n10\n` |
| `ThreeLevelInheritance_ResolvesStaticFieldFromRoot_AllModes` | A→B→C，C 方法裸名访问根类字段 | `1\n2\n2\n2\n` |
| `StaticMethodBareAccessThroughChildClass_UsesRootStorage_AllModes` | 子类静态方法裸名读写（`IsCompilingClassMethodBody` 为假 → 静态路径） | `5\n6\n6\n6\n` |
| `ChildRedeclaredStaticField_ShadowsParent_AllModes` | 子类重声明 `count`；子类方法写子类存储，父类方法写父类存储 | `100\n110\n110\n5\n6\n6\n6\n110\n` |

实测（Release，`export PATH="/usr/local/share/dotnet:$PATH"`）：

```bash
dotnet test tests/Old8Lang.Tests.Backends/Old8Lang.Tests.Backends.csproj -c Release --no-build \
  --filter "FullyQualifiedName~InheritedStaticFieldCrossModeTests"
# Passed 5
```

本批全量门禁见 `test.md §8.79`。

## 4. 附带影响

- IL `DefineFields` 的祖先字段登记同时是「非泛型子类继承裸泛型父类」（`batch45-baregen.md`）
  能读写继承字段的前提，两份改动合并后一起验收。
- VM `IsClassField` 扩展后，批次 44 的 mixin 静态字段逻辑（`FindMixinStaticFieldOwner`）
  作为「每层优先 mixin」保留，未改变批次 44 的 `1/2/2` 结果（`MixinStaticFieldBareNameCrossModeTests` 复跑通过）。

## 5. 遗留（本批未改）

1. **类声明前向引用**：子类写在父类声明之前时，IL/VM 类表按源码顺序构建，父链丢失
   （非泛型父类同样）；解释器运行期解析可用。属既有通用限制，见 `batch45-baregen.md` §5.1。
2. **VM 经子类名调用继承的静态方法**（`IntBox.bump()`）：报
   `METHOD_NOT_FOUND_ERROR 类 'IntBox' 中未找到方法 'bump'`，解释器/IL 正常（`batch45-baregen.md` §5.2）。
3. **VM 泛型类静态方法体内裸名写静态字段**：`NAME_ERROR`，与继承无关（`batch45-baregen.md` §5.3）。
4. 私有（private）静态字段沿父链的可见性未单独裁决；本次登记祖先字段时跳过 private，
   语言层目前也没有跨类 private 访问检查。
