# A2 BDN 三轮基线汇总

| Scenario | Method | r1 Mean ms | r2 Mean ms | r3 Mean ms | median-of-means ms | r1 Median ms | r2 Median ms | r3 Median ms | median-of-medians ms | Alloc B (r1/r2/r3) | Mean 跨轮极差 % |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---|---:|
| ClosureCall_8Captures_50k | CSharp_Native | 0.0271 | 0.0265 | 0.0262 | 0.0265 | 0.0273 | 0.0265 | 0.0262 | 0.0265 | 48/48/48 | 3.56 |
| ClosureCall_8Captures_50k | Il_HotExecute | 3.6712 | 3.7795 | 3.9609 | 3.7795 | 3.6491 | 3.7581 | 3.9598 | 3.7581 | 7,652/7,652/7,656 | 7.67 |
| ClosureCall_8Captures_50k | Vm_HotExecute | 9.0033 | 9.1027 | 9.0229 | 9.0229 | 9.0112 | 9.0617 | 9.0084 | 9.0112 | 792/792/24 | 1.10 |
| ClosureCall_8Captures_50k | Vm_ConstructAndExecute | 9.4859 | 9.2128 | 9.1102 | 9.2128 | 9.4347 | 9.1960 | 9.1044 | 9.1960 | 5,560/5,560/5,560 | 4.08 |
| ClosureCall_8Captures_50k | Interpreter_HotExecute | 49.2775 | 46.5476 | 46.6617 | 46.6617 | 49.0718 | 46.5644 | 46.6793 | 46.6793 | 111,624,392/111,624,392/111,624,392 | 5.85 |
| ClosureCreateAndCall_10k | CSharp_Native | 0.0658 | 0.0649 | 0.0693 | 0.0658 | 0.0657 | 0.0644 | 0.0693 | 0.0657 | 880,000/880,000/880,000 | 6.61 |
| ClosureCreateAndCall_10k | Il_HotExecute | 1.6022 | 1.5953 | 1.5376 | 1.5953 | 1.6044 | 1.5899 | 1.5373 | 1.5899 | 1,441,723/1,441,723/1,441,723 | 4.05 |
| ClosureCreateAndCall_10k | Vm_HotExecute | 3.0911 | 2.9696 | 2.9297 | 2.9696 | 3.1110 | 2.9762 | 2.9274 | 2.9762 | 1,440,792/1,440,792/1,440,792 | 5.44 |
| ClosureCreateAndCall_10k | Vm_ConstructAndExecute | 3.1466 | 3.0460 | 3.0012 | 3.0460 | 3.1432 | 3.0479 | 2.9952 | 3.0479 | 1,445,104/1,445,104/1,445,104 | 4.78 |
| ClosureCreateAndCall_10k | Interpreter_HotExecute | 41.3843 | 35.8345 | 34.4881 | 35.8345 | 40.6470 | 35.8171 | 34.4991 | 35.8171 | 62,663,225/62,663,222/62,663,210 | 19.24 |
| FunctionCall_8Args_30k | CSharp_Native | 0.0158 | 0.0152 | 0.0149 | 0.0152 | 0.0157 | 0.0151 | 0.0149 | 0.0151 | 0/0/0 | 5.64 |
| FunctionCall_8Args_30k | Il_HotExecute | 0.1418 | 0.1411 | 0.1373 | 0.1411 | 0.1413 | 0.1411 | 0.1373 | 0.1411 | 1,544/1,544/1,544 | 3.15 |
| FunctionCall_8Args_30k | Vm_HotExecute | 6.8152 | 6.8217 | 6.6502 | 6.8152 | 6.7387 | 6.8204 | 6.6623 | 6.7387 | 792/792/792 | 2.52 |
| FunctionCall_8Args_30k | Vm_ConstructAndExecute | 6.5540 | 6.7201 | 6.3503 | 6.5540 | 6.5014 | 6.6878 | 6.3536 | 6.5014 | 5,112/5,112/5,112 | 5.64 |
| FunctionCall_8Args_30k | Interpreter_HotExecute | 43.9018 | 43.9026 | 43.0837 | 43.9018 | 43.5155 | 43.9029 | 43.1285 | 43.5155 | 84,022,768/84,022,768/84,022,768 | 1.87 |
| ObjectCreateAndField_10k | CSharp_Native | 0.0240 | 0.0227 | 0.0224 | 0.0227 | 0.0236 | 0.0227 | 0.0224 | 0.0227 | 240,000/240,000/240,000 | 7.00 |
| ObjectCreateAndField_10k | Il_HotExecute | 0.0724 | 0.0712 | 0.0704 | 0.0712 | 0.0724 | 0.0713 | 0.0703 | 0.0713 | 241,574/241,574/241,574 | 2.94 |
| ObjectCreateAndField_10k | Vm_HotExecute | 3.5700 | 3.4193 | 3.3991 | 3.4193 | 3.5331 | 3.4271 | 3.4120 | 3.4271 | 1,440,792/1,440,792/1,440,792 | 5.00 |
| ObjectCreateAndField_10k | Vm_ConstructAndExecute | 3.3032 | 3.3687 | 3.1692 | 3.3032 | 3.3070 | 3.3592 | 3.1706 | 3.3070 | 1,449,152/1,449,152/1,449,152 | 6.04 |
| ObjectCreateAndField_10k | Interpreter_HotExecute | 33.2449 | 31.3319 | 30.6970 | 31.3319 | 33.1367 | 31.3556 | 30.7059 | 31.3556 | 115,463,560/115,463,560/115,463,560 | 8.13 |
| ObjectFieldAndMethod_20k | CSharp_Native | 0.0057 | 0.0052 | 0.0051 | 0.0052 | 0.0055 | 0.0052 | 0.0051 | 0.0052 | 0/0/0 | 11.56 |
| ObjectFieldAndMethod_20k | Il_HotExecute | 0.0670 | 0.0658 | 0.0648 | 0.0658 | 0.0669 | 0.0659 | 0.0648 | 0.0659 | 1,544/1,544/1,544 | 3.32 |
| ObjectFieldAndMethod_20k | Vm_HotExecute | 3.6808 | 3.7044 | 3.6218 | 3.6808 | 3.6943 | 3.6906 | 3.6273 | 3.6906 | 912/912/912 | 2.25 |
| ObjectFieldAndMethod_20k | Vm_ConstructAndExecute | 3.3271 | 3.3935 | 3.3307 | 3.3307 | 3.3279 | 3.3919 | 3.3121 | 3.3279 | 8,176/8,176/8,176 | 1.99 |
| ObjectFieldAndMethod_20k | Interpreter_HotExecute | 32.9193 | 32.4026 | 31.1610 | 32.4026 | 33.0320 | 32.2028 | 31.1871 | 32.2028 | 110,266,216/110,266,216/110,266,216 | 5.43 |

- 每个 launch 30 个 benchmark，三个独立进程串行；BDN 单一 job `IterationCount=10, WarmupCount=3`，迭代时间使用默认值。
- 原始逐次测量保留在各 launch 的 `*-full-compressed.json` 的 `Benchmarks[].Measurements`；CSV/Markdown 为同目录导出。
- `Mean`/`Median` 由 BDN 统计（已按默认 RemoveUpper 处理离群值），不跨工具合并；跨轮极差仅描述同版本噪声。
