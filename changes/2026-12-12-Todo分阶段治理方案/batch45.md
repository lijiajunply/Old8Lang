# 第四十五批：继承静态字段、裸泛型父类、Task 静态类与 `super` 运行期错误（2026-12-13）

四个代理并行，子报告：`batch45-static.md`、`batch45-baregen.md`、`batch45-taskstatic.md`、`batch45-super.md`。
代理均在独立 worktree 中修改、未提交；合并方式为 `git diff` + `git apply --3way`，冲突按「保留批次 44 语义 + 叠加父链解析」手工解决。

## 1. 修复清单

| # | 问题 | 子报告 |
|---|---|---|
| 1 | 静态字段裸名不沿父类链继承：IL 按实例字段发射（静态方法体无 `this`）、VM 编译期 `NAME_ERROR`/运行期 `ATTRIBUTE_ERROR`、解释器只认导入表里的模板 | `batch45-static.md` |
| 2 | 子类方法裸名写继承静态字段不落声明类存储；`派生类.父类静态字段` 限定名不一致 | `batch45-static.md` |
| 3 | 子类重声明同名静态字段的遮蔽/词法绑定三模式不一致 | `batch45-static.md` |
| 4 | 非泛型子类继承裸泛型父类（`class IntBox extends Box`）三模式不一致（契约：未写实参按 `object`） | `batch45-baregen.md` |
| 5 | 约束不接受 `object` 时（`where T: struct` + 裸父类）三模式统一 `TYPE_ERROR` | `batch45-baregen.md` |
| 6 | IL `Task.Delay(...).Await()` 得原生 null，`ToStr()` 为 `"null"`（另两模式为空串） | `batch45-taskstatic.md` |
| 7 | IL `Task.Factory.StartNew(...).Result` 报 `ATTRIBUTE_ERROR` | `batch45-taskstatic.md` |
| 8 | IL `Thread.Sleep` / `TaskScheduler.Default` / `Thread.CurrentThread` 触发编译期非法 IL | `batch45-taskstatic.md` |
| 9 | IL `super` 缺失目标为编译期 `INVALID_OPERATION_ERROR`，语言层 `try/catch` 看不到 | `batch45-super.md` |

附带：IL 桥接实例方法调用结果保留 `VoidLangValue`（`IlNativeCollectionBridge`），修掉
`Task.Delay(5).Await().ToStr()` 在桥接分派路径上仍得到 `null` 的最后一处偏差；
`await` 非泛型 `Task` 也压 `VoidLangValue.Instance`。

## 2. 回归

- `InheritedStaticFieldCrossModeTests`（5 例，三模式逐行断言）。
- `BareGenericParentInheritanceCrossModeTests`（7 例）。
- `ApiTaskStaticClassConformanceTests`（22 例，strict 下通过；删除 3 条 `KnownDefectLink` 与 `conformanceEntries` 中的 10 条基线，保留 `API-STC-003` 分类 Fact）。
- `SuperMissingTargetCrossModeTests` 扩为三模式断言（6 例）。

## 3. 门禁

见 test.md §8.79。

## 4. 遗留

见 `changes/Todo.md`「批次 45 探针顺带发现」与各子报告「遗留」段。
