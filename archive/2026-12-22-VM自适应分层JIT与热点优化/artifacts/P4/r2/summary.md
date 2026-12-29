环境：macOS 27.2.1 Arm64，.NET 10.0.0；1 进程 × 5 轮，预热 1 轮。单位 ms，括号内为进程间离散度。

### M1 新字节码首次

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 86.5067 (0 %) | 56.3715 (0 %) |
| PolymorphicDispatch_10k | 11.0992 (0 %) | 14.593 (0 %) |
| Polymorphic_4Types | 17.7367 (0 %) | 11.1223 (0 %) |
| Polymorphic_8Types | 20.0623 (0 %) | 34.4758 (0 %) |
| ClosureWriteBack_10k（保留） | 9.012 (0 %) | 2.8653 (0 %) |

### M2 同 VM 稳定段

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 38.6771 (0 %) | 0.4899 (0 %) |
| PolymorphicDispatch_10k | 14.6746 (0 %) | 1.4805 (0 %) |
| Polymorphic_4Types | 9.8756 (0 %) | 0.5629 (0 %) |
| Polymorphic_8Types | 20.5463 (0 %) | 11.5252 (0 %) |
| ClosureWriteBack_10k（保留） | 8.4175 (0 %) | 1.1319 (0 %) |

### M3 跨 VM Execute

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 39.3777 (0 %) | 35.3875 (0 %) |
| PolymorphicDispatch_10k | 26.1252 (0 %) | 11.8807 (0 %) |
| Polymorphic_4Types | 8.2243 (0 %) | 11.0821 (0 %) |
| Polymorphic_8Types | 20.9784 (0 %) | 24.0795 (0 %) |
| ClosureWriteBack_10k（保留） | 8.2463 (0 %) | 2.5088 (0 %) |

### M3 构造加执行

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 30.134 (0 %) | 35.3928 (0 %) |
| PolymorphicDispatch_10k | 30.1461 (0 %) | 11.9439 (0 %) |
| Polymorphic_4Types | 7.9262 (0 %) | 10.6307 (0 %) |
| Polymorphic_8Types | 20.6577 (0 %) | 24.0981 (0 %) |
| ClosureWriteBack_10k（保留） | 8.0798 (0 %) | 2.5485 (0 %) |

### M2 每次调用分配（字节）

| 负载 | off | adaptive |
|---|---:|---:|
| FunctionCall_8Args_30k | 15362528 (0 %) | 536 (0 %) |
| PolymorphicDispatch_10k | 5363280 (0 %) | 240680 (0 %) |
| Polymorphic_4Types | 4916824 (0 %) | 912 (0 %) |
| Polymorphic_8Types | 18042320 (0 %) | 13432544 (0 %) |
| ClosureWriteBack_10k（保留） | 5153864 (0 %) | 1680 (0 %) |
