# Old8Lang 三端与 C# 性能基线报告（stage4-entry）

## 环境信息
- 生成时间 (UTC): `2026-12-05T03:14:08.8461580Z`
- Git Commit: `3d8a076110f12ba79198c79c4adb60a3dafdb764`
- 工作区状态: `clean`
- 构建配置: `Release`
- OS / 架构: `macOS 27.2.1` (`Arm64`, `10` 核)
- 运行时: `.NET 10.0.0`
- 采样配置: Warmup=`30`, Iterations=`51`, Error 定义=`99.9% 置信区间半宽 (3.2905 * StdDev / sqrt(N))`

## 1. 热执行汇总（HotExecute & VM Construct+Execute）

| Scenario | Backend/Phase | Mean (ms) | Median (ms) | StdDev (ms) | Error99.9 (ms) | CV% | Median Alloc (B) | B/op | Gen0/1/2 | Status |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|
| CollectionList_10k | CSharp.HotExecute | 0.036 | 0.029 | 0.035 | 0.016 | 97.3% | 131,440 | 13.14 | 0/0/0 | OK |
| CollectionList_10k | CSharpDynamic.HotExecute | 0.072 | 0.066 | 0.029 | 0.013 | 40.5% | 502,496 | 50.25 | 0/0/0 | OK |
| CollectionList_10k | IL.HotExecute | 0.794 | 0.405 | 0.648 | 0.298 | 81.6% | 1,865,072 | 186.51 | 14/0/0 | OK |
| CollectionList_10k | VM.HotExecute | 1.318 | 1.320 | 0.042 | 0.020 | 3.2% | 404,656 | 40.47 | 0/0/0 | OK |
| CollectionList_10k | VM.ConstructAndExecute | 1.545 | 1.373 | 0.473 | 0.218 | 30.6% | 408,584 | 40.86 | 8/4/4 | OK |
| CollectionList_10k | Interpreter.HotExecute | 7.495 | 7.350 | 0.864 | 0.398 | 11.5% | 10,365,496 | 1036.55 | 60/19/8 | OK |

## 2. 解析与编译阶段耗时（CompilePhases）

| Scenario | Phase | Mean (ms) | Median (ms) | StdDev (ms) | Median Alloc (B) | Status |
|---|---|---:|---:|---:|---:|---|
| CollectionList_10k | Frontend.ParseAST | 0.075 | 0.049 | 0.072 | 38,920 | OK |
| CollectionList_10k | VM.CompileBytecode | 0.053 | 0.050 | 0.020 | 31,808 | OK |
| CollectionList_10k | IL.CompileIL | 0.458 | 0.283 | 0.322 | 118,824 | OK |
