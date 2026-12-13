# 验证记录

- 四组原 Backends 三端回归（重复键、块作用域、mixin 前向调用、模块同名变量）：26/26 通过。
- Conformance 五个相关套件的首批验证：254/254 通过；补充模块、块作用域和清单后，场景清单首次检查按预期发现新增映射，生成清单后恢复。
- 完整 Conformance 项目：1009/1009 通过。
- `python3 tests/Tools/check_layout.py`：通过；`git diff --check`：通过。
- 重建场景清单：3017 个适用场景、2725 个已覆盖、292 个声明项、0 个未覆盖；清除 5 条已过期的维度排除。
- 保留原 Backends 和既有直接运行的 Conformance 回归，它们包含此次代表性契约尚未逐断言替代的变体；不宣称完成全部去重。
- `python3 tests/Tools/run_tests.py --profile default --configuration Release --gate pr`：通过，runId `20261213T100519Z-4ed88b58`；七项目共 5484 通过、2 跳过、0 失败。
- 门禁后清理已修复的逃逸闭包历史缺陷备注、重建清单，再运行 `ScenarioInventoryTests`：1/1 通过。该调整仅改变目录备注，不改变测试或预期。
