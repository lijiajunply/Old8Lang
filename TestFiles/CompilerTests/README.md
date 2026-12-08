# IL 模式测试用例

Old8Lang 项目（`o8package.json`）—— 运行时模式：`compiler`。

## 内容

- 用例数量：**285** 个 `.old8` 文件（2026-12-08 运行器实测 285/285 通过）
- 入口文件：`01_basic_literals.old8`

## 运行

整套用例由 `TestFiles/run_compiler_tests.sh` 驱动（**从 `TestFiles/` 目录运行**）：

```bash
cd TestFiles && run_compiler_tests.sh
```

单个文件可用项目脚本运行（在**本目录**下执行）：

```bash
old8lang run start          # 运行 o8package.json 中的 start 脚本
old8lang run <file.old8>    # 单文件，模式由 old8lang.runtime 决定
```

> 注意：`runtime` 只在 `old8lang run <file>` 时生效，取值为 `il`（旧值 `compiler` 仍兼容）
> （其余值一律按解释模式执行）。需要显式指定模式时，直接调用 `old8lang -f|-c|-s <file>`。

## 备注

另有 `run_comprehensive_compiler_tests.sh` 会逐个文件编译并把结果写入 `Reports/<时间戳>-编译器全面测试.md`（该脚本依赖 stdout 中出现 `[编译错误]` / `编译成功`，且自身不会以非零码退出）。

> 历史记录：命名元组字段访问等 IL 缺口曾导致部分用例失败；2026-12-08 双跑已 285/285 全部通过。

跨模式共享契约见 `TestFiles/Conformance/` 与 [TESTING_GUIDE §3.3](../../Docs/TESTING_GUIDE.md#33-共享文件契约与组合覆盖p4)。
