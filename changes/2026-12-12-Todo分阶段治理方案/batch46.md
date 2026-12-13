# 第四十六批：`super` 错误分类、VM 继承静态方法、Task 值对象与约束文本（2026-12-13）

三个代理并行（super / vm / task），各自在独立 worktree 中修改、不提交；第四个条目组（E1 约束文本、F1 资源索引）由主代理直接完成。
合并方式为 `git diff` + `git apply --3way`。任务代理在 150 轮上限处中断（代码已写完未自测），主代理合并后独立复验。

## 1. 修复清单（10 项）

| # | 问题 | 处置 |
|---|---|---|
| 1 | `super` 目标存在但实参不匹配：IL 报 `METHOD_NOT_FOUND_ERROR`，另两模式 `ARGUMENT_ERROR` | IL 区分「名字缺席 → `ThrowMethodNotFound`」与「签名不匹配 → 新 `IlTypeErrors.ThrowParameterMismatchAt`」；VM `CallSuperMethod` 调用前 `ValidateSuperArguments` |
| 2 | 无父类类里 `super`：IL `METHOD_NOT_FOUND_ERROR`、`-f` `INVALID_OPERATION_ERROR`、VM `TYPE_ERROR` | 统一 `INVALID_OPERATION_ERROR` + `类 'X' 没有父类`；解释器 `SuperProxy.CreateNoParentClassError`（解析起点类名）、IL `ThrowNoParentClass`、VM `InvalidOperationError` |
| 3 | `super.父类名(...)` 只有解释器映射父类 `init` | IL/VM 的 `lookupNames` 改为 `["init", 父类名]`，先查 `init` 再退回同名旧式构造 |
| 4 | VM 经子类名调用继承的静态方法报 `METHOD_NOT_FOUND_ERROR` | 新增 `FindStaticMethodInHierarchy`（沿 `BaseClassName` 返回声明类，最近层优先、子类重声明遮蔽父类），裸名静态回落与静态分派同用 |
| 5 | VM 泛型类静态方法体内裸名写静态字段报 `NAME_ERROR` | `BytecodeCompiler.ResolveGenericStaticShellName`：特化静态字段属主回退到未特化静态外壳（`Holder$int` → `Holder`） |
| 6 | `Task.WhenAny([无结果任务]).Result`：`-f`/`-vm` 空串、IL `null` | IL `RuntimeWhenAny` 返回 `VoidLangValue.Instance`，`.Result` 桥接按空串投影 |
| 7 | 裸 `Task.Factory` 值三模式建模不一致（`ATTRIBUTE_ERROR` / `NativeObject(...)` / `TaskFactory`） | 裁决为语言值：IL 取值处生成 `TaskFactoryClassLangValue`，未知成员 `ThrowMethodNotFound` 桩；类型推断同步 |
| 8 | `StartNew` 第二实参：IL 忽略任意类型；命名表第二形参仍写 `cancellationToken` | IL 插入 `EnsureTaskSchedulerArgument`/`EmitTaskSchedulerArgumentCheck`（非 `TaskScheduler` → 运行期 `TYPE_ERROR`）；共享表改为 `scheduler`，VM 值分派按新表重排 |
| 9 | IL 泛型约束错误文本用 CLR 名 `Object` | `GenericConstraintValidator` 四条消息走 `ToLanguageTypeName`；`CompilerVisitor.ToLanguageTypeName` 补 `object` |
| 10 | 资源索引与三后端 `g7_string_forin.old8` 哈希不一致 | 核对语料同 MD5 后 `refresh_resource_index.py`（1064 文件 / 1026 条目 / 新增 7），`check_layout.py` 通过 |

## 2. 回归

- `SuperMissingTargetCrossModeTests` 扩为 11 例（新增实参过少/过多两例与 `super.父类名` 构造映射）。
- 新增 `InheritedStaticMethodAndGenericStaticFieldCrossModeTests` 7 例。
- 新增 `TaskFactoryValueCrossModeTests` 6 例；一致性目录新增 `TASK017`–`TASK020`，删除 `TaskStaticKnownDefects_AreCategorized` 分类 Fact。
- `BareGenericParentInheritanceCrossModeTests` 7 例（约束消息断言改为含 `'object'`、不含 `'Object'`）。

## 3. 门禁

见 test.md §8.80。

## 4. 遗留

见 `changes/Todo.md`「批次 46 探针顺带发现」：解释器继承来的父类静态方法体读不到父类静态字段、无父类 `super.字段` 三模式不同、`super` 命名实参不支持（-f/-il）。
