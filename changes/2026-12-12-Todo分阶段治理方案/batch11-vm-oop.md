# 批次 11（VM OOP）：接口默认方法与父 mixin 合并

基线：`7a31a185`。两项缺陷均先在 `-vm` 复现（`METHOD_NOT_FOUND_ERROR` / `FIELD_NOT_DECLARED`），修复后三模式一致。

## 1. VM 接口默认方法在未覆盖类上不可见

- 探针 `/tmp/b11oop/p1.old8`：`interface IResettable { func describe() -> string { return "default" } }` + `class Plain implements IResettable {}` + `Plain().describe()`。
- 修复前：`-f` 输出 `default`；`-vm` 报 `METHOD_NOT_FOUND_ERROR`。
- 修复后三模式均为 `default`。
- 做法：接口编译时缓存 `TypeTemplate`，把带方法体的默认方法（含父接口、递归）并入实现类的类方法表；类自身方法优先，mixin 已提供的方法名跳过。类写在接口之前时，接口编译后回查已声明类补合并。默认方法按类方法约定编译（首个形参 `this` 为类名），字段名正常解析为 `this.字段`。字节码格式不改，因此无需版本升级。

## 2. VM 父 mixin（`mixin B extends A`）字段与方法未合并

- 探针 `/tmp/b11oop/p2.old8`：`mixin Tagged`（字段 `tag` + `describe`）、`mixin Counted extends Tagged`（字段 `count` + `countDescribe`）、`class Item with Counted`。
- 修复前：`-f` 输出 `tag:base|count:0|base/0`；`-vm` 父 mixin 的方法与字段不可见。
- 修复后三模式均为 `tag:base|count:0|base/0`。
- 做法：
  - 编译 mixin 时把 `ParentClassName` 一并记为父 mixin（原先只读 `MixinNames`），字段递归合并与运行期方法回退都能看到父 mixin。
  - mixin 方法体编译时临时以「mixin 自身 + 父 mixin」的字段集合作为类上下文，`return "tag:" + tag` 这类裸字段名不再退化成全局变量查找。
  - `CheckTypeMatch` 的 object 重载补 `Layout.IsAssignableTo` 快速判断，父 mixin 方法收到类实例 `this` 时不再误报「期望 Mixin，但得到类」。

## 验证

- 探针 p3（`interface IDerived extends IBase` + `class Sub extends Plain`）三模式均为 `base-default,derived-default`。
- 新增 `tests/Old8Lang.Tests.Backends/VirtualMachine/Classes/VMInterfaceDefaultAndMixinInheritanceTests.cs`（10 例：默认方法回退、显式实现优先、父接口继承、读取实现类字段、子类继承、单/父 mixin 字段与方法、类成员优先级、字节码保存/加载往返）。
- `--filter VMInterfaceDefaultAndMixinInheritanceTests`：10/10 通过。

## 变更文件

- `Old8Lang.VirtualMachine/Bytecode/BytecodeCompiler.cs`：抽出 `CompileClassMethod`；新增 `AppendInterfaceDefaultMethods`、`DeclaredClasses`、`CollectMixinMethodNames`；`DeclareMixin` 支持父 mixin 字段上下文。
- `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Special.cs`：接口模板缓存与默认方法收集/回填，父 mixin 名登记。
- `Old8Lang.VirtualMachine/Visitors/BytecodeVisitor.Statements.Definitions.cs`：类编译后合并接口默认方法。
- `Old8Lang.VirtualMachine/VM/Instructions/VirtualMachine.Instructions.Main.cs`：`CheckTypeMatch` object 重载走 Layout 可赋值集合。
- 新增回归测试文件（见上）。
